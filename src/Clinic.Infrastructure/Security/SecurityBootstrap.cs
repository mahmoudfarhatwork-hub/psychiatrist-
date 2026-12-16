using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Clinic.Infrastructure.Data;

namespace Clinic.Infrastructure.Security;

/// <summary>
/// Local single-user authentication and key recovery. Password verifiers use PBKDF2-HMAC-SHA256;
/// the database key is protected by Windows DPAPI and separately wrapped by a one-time recovery code.
/// This class does not initialize SQLCipher; the database layer remains fail-closed.
/// </summary>
public sealed partial class SecurityBootstrap
{
    private const int StateVersion = 1;
    private const int PasswordIterations = 600_000;
    private const int RecoveryIterations = 900_000;
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int MaxStateFileBytes = 1_048_576;

    private static readonly byte[] DatabaseKeyEntropy =
        Encoding.UTF8.GetBytes("PsychiatricClinic|DatabaseKey|CurrentUser|v1");
    private static readonly byte[] RecoveryAssociatedData =
        Encoding.UTF8.GetBytes("PsychiatricClinic|RecoveryEnvelope|v1");
    private static readonly byte[] LoginThrottleEntropy =
        Encoding.UTF8.GetBytes("PsychiatricClinic|LoginThrottle|CurrentUser|v1");
    private const string LoginThrottleFileName = "login-throttle.bin";

    private sealed record LoginThrottleState(int FailedAttempts, DateTimeOffset LockedUntilUtc);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ClinicPaths _paths;
    private readonly object _ownerToken = new();

    public bool IsConfigured => File.Exists(_paths.SecurityStatePath);

    public SecurityBootstrap(ClinicPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        Directory.CreateDirectory(_paths.RootPath);
        // The authoritative security state contains the recovery envelope. Recreate its export
        // mirror at startup so backup creation never depends on a stale or manually edited copy.
        if (IsConfigured)
            SyncRecoveryEnvelopeMirror(LoadState());
    }

    public static void ValidatePassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var normalized = password.Normalize(NormalizationForm.FormKC);
        if (normalized.Length < 12)
            throw new ArgumentException("كلمة المرور يجب ألا تقل عن 12 حرفًا.", nameof(password));
        if (normalized.Length > 1024)
            throw new ArgumentException("كلمة المرور أطول من الحد المسموح.", nameof(password));
        if (normalized.Any(char.IsControl))
            throw new ArgumentException("كلمة المرور لا يمكن أن تحتوي على محارف تحكم.", nameof(password));
    }

    public PendingSecurityChange PrepareFirstRun(string password)
    {
        ValidatePassword(password);
        if (IsConfigured)
            throw new InvalidOperationException("Security has already been configured. Use recovery to reset access.");

        var databaseKey = RandomNumberGenerator.GetBytes(KeyBytes);
        try
        {
            var state = CreateState(password, databaseKey, out var recoveryCode);
            return new PendingSecurityChange(_ownerToken, "first-run", state, databaseKey, recoveryCode);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(databaseKey);
        }
    }

    public void CommitFirstRun(PendingSecurityChange pending)
    {
        ValidatePending(pending, "first-run");
        if (IsConfigured)
            throw new InvalidOperationException("Security state already exists; first-run setup cannot overwrite it.");
        WriteState(pending.State);
        pending.MarkCommitted();
        SyncRecoveryEnvelopeMirror(pending.State);
    }

    public TimeSpan GetLoginLockoutRemaining()
    {
        var state = LoadLoginThrottleState();
        var remaining = state.LockedUntilUtc - DateTimeOffset.UtcNow;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private void RecordFailedLogin()
    {
        var previous = LoadLoginThrottleState();
        var attempts = Math.Min(previous.FailedAttempts + 1, 5);
        var delaySeconds = Math.Min(30, 2 * (1 << (attempts - 1)));
        SaveLoginThrottleState(new LoginThrottleState(attempts, DateTimeOffset.UtcNow.AddSeconds(delaySeconds)));
    }

    private LoginThrottleState LoadLoginThrottleState()
    {
        var path = Path.Combine(_paths.RootPath, LoginThrottleFileName);
        if (!File.Exists(path))
            return new LoginThrottleState(0, DateTimeOffset.MinValue);

        byte[]? protectedBytes = null;
        byte[]? plaintext = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length is <= 0 or > 4096)
                throw new InvalidDataException("Login throttle state size is invalid.");
            protectedBytes = Convert.FromBase64String(File.ReadAllText(path));
            plaintext = ProtectedData.Unprotect(protectedBytes, LoginThrottleEntropy, DataProtectionScope.CurrentUser);
            var state = JsonSerializer.Deserialize<LoginThrottleState>(plaintext)
                ?? throw new InvalidDataException("Login throttle state is invalid.");
            if (state.FailedAttempts is < 0 or > 5)
                throw new InvalidDataException("Login throttle attempt count is invalid.");
            return state;
        }
        catch
        {
            // Corrupt or unreadable throttle state must not silently reset the delay.
            // Anchor the temporary lockout to the file timestamp so the same corrupt
            // record does not extend the lockout forever on every read.
            var writtenUtc = File.GetLastWriteTimeUtc(path);
            return new LoginThrottleState(5, new DateTimeOffset(writtenUtc, TimeSpan.Zero).AddSeconds(30));
        }
        finally
        {
            if (protectedBytes is not null) CryptographicOperations.ZeroMemory(protectedBytes);
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private void SaveLoginThrottleState(LoginThrottleState state)
    {
        var path = Path.Combine(_paths.RootPath, LoginThrottleFileName);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(state);
        byte[]? protectedBytes = null;
        try
        {
            protectedBytes = ProtectedData.Protect(plaintext, LoginThrottleEntropy, DataProtectionScope.CurrentUser);
            WriteAtomically(path, Convert.ToBase64String(protectedBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (protectedBytes is not null) CryptographicOperations.ZeroMemory(protectedBytes);
        }
    }

    private void ClearLoginThrottleState()
    {
        var path = Path.Combine(_paths.RootPath, LoginThrottleFileName);
        if (File.Exists(path)) File.Delete(path);
    }

    public byte[] VerifyAndUnlock(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var remainingLockout = GetLoginLockoutRemaining();
        if (remainingLockout > TimeSpan.Zero)
            throw new UnauthorizedAccessException($"انتظر {Math.Ceiling(remainingLockout.TotalSeconds)} ثانية قبل المحاولة التالية.");
        var state = LoadState();
        var normalized = password.Normalize(NormalizationForm.FormKC);
        // Bound attacker-controlled input before the deliberately expensive PBKDF2 operation.
        if (normalized.Length > 1024 || normalized.Any(char.IsControl))
        {
            RecordFailedLogin();
            throw new UnauthorizedAccessException("كلمة المرور غير صحيحة.");
        }
        var salt = DecodeFixedLength(state.PasswordSalt, SaltBytes, "password salt");
        var expected = DecodeFixedLength(state.PasswordVerifier, KeyBytes, "password verifier");
        var actual = Rfc2898DeriveBytes.Pbkdf2(normalized, salt, PasswordIterations,
            HashAlgorithmName.SHA256, KeyBytes);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            {
                RecordFailedLogin();
                throw new UnauthorizedAccessException("كلمة المرور غير صحيحة.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(expected);
            CryptographicOperations.ZeroMemory(actual);
        }

        var protectedKey = DecodeBounded(state.ProtectedDatabaseKey, KeyBytes, 16 * 1024, "protected database key");
        try
        {
            var databaseKey = ProtectedData.Unprotect(protectedKey, DatabaseKeyEntropy, DataProtectionScope.CurrentUser);
            if (databaseKey.Length != KeyBytes)
            {
                CryptographicOperations.ZeroMemory(databaseKey);
                throw new CryptographicException("The protected database key has an invalid length.");
            }
            try
            {
                ClearLoginThrottleState();
                return databaseKey;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(databaseKey);
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedKey);
        }
    }

    public PendingSecurityChange PrepareRecoveryAndResetPassword(string recoveryCode, string newPassword)
    {
        ValidatePassword(newPassword);
        if (!IsConfigured)
            throw new InvalidOperationException("Security has not been configured.");

        var state = LoadState();
        var databaseKey = UnwrapRecoveryCode(state.RecoveryEnvelope, recoveryCode);
        try
        {
            var replacement = CreateState(newPassword, databaseKey, out var newRecoveryCode);
            return new PendingSecurityChange(_ownerToken, "recovery-reset", replacement, databaseKey, newRecoveryCode);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(databaseKey);
        }
    }

    public void CommitRecoveryReset(PendingSecurityChange pending)
    {
        ValidatePending(pending, "recovery-reset");
        if (!IsConfigured)
            throw new InvalidOperationException("Security state is missing; recovery reset cannot continue.");
        WriteState(pending.State);
        pending.MarkCommitted();
        SyncRecoveryEnvelopeMirror(pending.State);
    }

    private SecurityStateDocument CreateState(string password, byte[] databaseKey, out string recoveryCode)
    {
        if (databaseKey.Length != KeyBytes)
            throw new ArgumentException("A 256-bit database key is required.", nameof(databaseKey));

        var normalized = password.Normalize(NormalizationForm.FormKC);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var verifier = Rfc2898DeriveBytes.Pbkdf2(normalized, salt, PasswordIterations,
            HashAlgorithmName.SHA256, KeyBytes);
        var protectedKey = ProtectedData.Protect(databaseKey, DatabaseKeyEntropy, DataProtectionScope.CurrentUser);
        try
        {
            var recoveryCodeBytes = RandomNumberGenerator.GetBytes(KeyBytes);
            try
            {
                recoveryCode = Convert.ToHexString(recoveryCodeBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(recoveryCodeBytes);
            }
            return new SecurityStateDocument
            {
                Version = StateVersion,
                PasswordIterations = PasswordIterations,
                PasswordSalt = Convert.ToBase64String(salt),
                PasswordVerifier = Convert.ToBase64String(verifier),
                ProtectedDatabaseKey = Convert.ToBase64String(protectedKey),
                RecoveryEnvelope = WrapDatabaseKey(databaseKey, recoveryCode)
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(verifier);
            CryptographicOperations.ZeroMemory(protectedKey);
        }
    }

    private static RecoveryEnvelopeDocument WrapDatabaseKey(byte[] databaseKey, string recoveryCode)
    {
        var normalizedCode = NormalizeRecoveryCode(recoveryCode);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var tag = new byte[TagBytes];
        var ciphertext = new byte[KeyBytes];
        var wrappingKey = DeriveRecoveryKey(normalizedCode, salt);
        try
        {
            using var aes = new AesGcm(wrappingKey, TagBytes);
            aes.Encrypt(nonce, databaseKey, ciphertext, tag, RecoveryAssociatedData);
            return new RecoveryEnvelopeDocument
            {
                Version = 1,
                Iterations = RecoveryIterations,
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Tag = Convert.ToBase64String(tag),
                Ciphertext = Convert.ToBase64String(ciphertext)
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(tag);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(wrappingKey);
        }
    }

    internal static byte[] UnwrapRecoveryEnvelopeJson(string envelopeJson, string recoveryCode)
    {
        ArgumentNullException.ThrowIfNull(envelopeJson);
        if (Encoding.UTF8.GetByteCount(envelopeJson) is <= 0 or > MaxStateFileBytes)
            throw new InvalidDataException("Recovery envelope size is outside the allowed range.");
        var envelope = JsonSerializer.Deserialize<RecoveryEnvelopeDocument>(envelopeJson)
            ?? throw new InvalidDataException("Recovery envelope is invalid.");
        ValidateRecoveryEnvelope(envelope);
        return UnwrapRecoveryCode(envelope, recoveryCode);
    }

    private static byte[] UnwrapRecoveryCode(RecoveryEnvelopeDocument envelope, string recoveryCode)
    {
        var normalizedCode = NormalizeRecoveryCode(recoveryCode);
        if (envelope.Version != 1 || envelope.Iterations != RecoveryIterations)
            throw new InvalidDataException("Unsupported recovery-envelope version or work factor.");

        var salt = DecodeFixedLength(envelope.Salt, SaltBytes, "recovery salt");
        var nonce = DecodeFixedLength(envelope.Nonce, NonceBytes, "recovery nonce");
        var tag = DecodeFixedLength(envelope.Tag, TagBytes, "recovery tag");
        var ciphertext = DecodeFixedLength(envelope.Ciphertext, KeyBytes, "recovery ciphertext");
        var wrappingKey = DeriveRecoveryKey(normalizedCode, salt);
        var databaseKey = new byte[KeyBytes];
        try
        {
            using var aes = new AesGcm(wrappingKey, TagBytes);
            aes.Decrypt(nonce, ciphertext, tag, databaseKey, RecoveryAssociatedData);
            return databaseKey;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(databaseKey);
            throw new UnauthorizedAccessException("مفتاح الاستعادة غير صحيح أو تالف.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(tag);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(wrappingKey);
        }
    }

    private static byte[] DeriveRecoveryKey(string recoveryCode, byte[] salt)
    {
        var bytes = Encoding.ASCII.GetBytes(recoveryCode);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(bytes, salt, RecoveryIterations, HashAlgorithmName.SHA256, KeyBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static string NormalizeRecoveryCode(string recoveryCode)
    {
        if (string.IsNullOrWhiteSpace(recoveryCode) || recoveryCode.Length > 96)
            throw new UnauthorizedAccessException("مفتاح الاستعادة غير صحيح.");
        var normalized = recoveryCode.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new UnauthorizedAccessException("مفتاح الاستعادة يجب أن يتكون من 64 رمزًا سداسيًا.");
        return normalized;
    }

    private void ValidatePending(PendingSecurityChange pending, string purpose)
    {
        ArgumentNullException.ThrowIfNull(pending);
        pending.EnsurePending();
        if (!ReferenceEquals(pending.OwnerToken, _ownerToken) || !string.Equals(pending.Purpose, purpose, StringComparison.Ordinal))
            throw new InvalidOperationException("This security change was not created by this security service.");
    }

    private SecurityStateDocument LoadState()
    {
        var info = new FileInfo(_paths.SecurityStatePath);
        if (!info.Exists)
            throw new InvalidOperationException("Security state is missing. Do not create a new profile over existing clinic data.");
        if (info.Length is <= 0 or > MaxStateFileBytes)
            throw new InvalidDataException("Local security state has an invalid size.");

        var state = JsonSerializer.Deserialize<SecurityStateDocument>(File.ReadAllText(_paths.SecurityStatePath))
            ?? throw new InvalidDataException("Local security state is invalid.");
        if (state.Version != StateVersion || state.PasswordIterations != PasswordIterations ||
            state.RecoveryEnvelope is null || state.RecoveryEnvelope.Version != 1 ||
            state.RecoveryEnvelope.Iterations != RecoveryIterations)
            throw new InvalidDataException("Unsupported or incomplete local security state.");
        // Validate encodings and lengths, then clear all temporary decoded byte arrays.
        var salt = DecodeFixedLength(state.PasswordSalt, SaltBytes, "password salt");
        var verifier = DecodeFixedLength(state.PasswordVerifier, KeyBytes, "password verifier");
        var protectedKey = DecodeBounded(state.ProtectedDatabaseKey, KeyBytes, 16 * 1024, "protected database key");
        try
        {
            ValidateRecoveryEnvelope(state.RecoveryEnvelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(verifier);
            CryptographicOperations.ZeroMemory(protectedKey);
        }
        return state;
    }

    private static void ValidateRecoveryEnvelope(RecoveryEnvelopeDocument envelope)
    {
        byte[]? salt = null;
        byte[]? nonce = null;
        byte[]? tag = null;
        byte[]? ciphertext = null;
        try
        {
            salt = DecodeFixedLength(envelope.Salt, SaltBytes, "recovery salt");
            nonce = DecodeFixedLength(envelope.Nonce, NonceBytes, "recovery nonce");
            tag = DecodeFixedLength(envelope.Tag, TagBytes, "recovery tag");
            ciphertext = DecodeFixedLength(envelope.Ciphertext, KeyBytes, "recovery ciphertext");
        }
        finally
        {
            if (salt is not null) CryptographicOperations.ZeroMemory(salt);
            if (nonce is not null) CryptographicOperations.ZeroMemory(nonce);
            if (tag is not null) CryptographicOperations.ZeroMemory(tag);
            if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
        }
    }

    private void WriteState(SecurityStateDocument state)
    {
        var json = JsonSerializer.Serialize(state, JsonOptions);
        if (Encoding.UTF8.GetByteCount(json) > MaxStateFileBytes)
            throw new InvalidDataException("Local security state exceeds the maximum allowed size.");
        WriteAtomically(_paths.SecurityStatePath, json);
        try
        {
            File.SetAttributes(_paths.SecurityStatePath,
                File.GetAttributes(_paths.SecurityStatePath) | FileAttributes.Hidden);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SyncRecoveryEnvelopeMirror(SecurityStateDocument state)
    {
        var json = JsonSerializer.Serialize(state.RecoveryEnvelope, JsonOptions);
        WriteAtomically(_paths.RecoveryEnvelopePath, json);
    }

    private static void WriteAtomically(string path, string content)
    {
        var directory = Path.GetDirectoryName(path) ?? throw new InvalidOperationException("Security path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temporary, path, null, ignoreMetadataErrors: true);
            else
                File.Move(temporary, path);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { }
        }
    }

    private static byte[] DecodeFixedLength(string value, int expectedLength, string fieldName)
    {
        var bytes = DecodeBounded(value, expectedLength, expectedLength * 2, fieldName);
        if (bytes.Length != expectedLength)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new InvalidDataException($"Invalid {fieldName} length.");
        }
        return bytes;
    }

    private static byte[] DecodeBounded(string value, int minimum, int maximum, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum * 2)
            throw new InvalidDataException($"Invalid {fieldName}.");
        try
        {
            var bytes = Convert.FromBase64String(value);
            if (bytes.Length < minimum || bytes.Length > maximum)
            {
                CryptographicOperations.ZeroMemory(bytes);
                throw new InvalidDataException($"Invalid {fieldName} length.");
            }
            return bytes;
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"Invalid {fieldName} encoding.", ex);
        }
    }
}
