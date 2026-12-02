using System.Security.Cryptography;
using System.Text.Json;

namespace Clinic.Infrastructure.Security;

public sealed partial class SecurityBootstrap
{
    /// <summary>
    /// Prepares a new Windows profile from an encrypted backup recovery envelope.
    /// The recovered database key is immediately re-wrapped for this Windows user using DPAPI,
    /// and a new one-time recovery code is generated. Existing configured profiles are never replaced.
    /// </summary>
    public PendingSecurityChange PrepareNewDeviceRestore(
        string recoveryEnvelopeJson,
        string recoveryCode,
        string newPassword)
    {
        ValidatePassword(newPassword);
        if (IsConfigured)
            throw new InvalidOperationException("This Windows profile already has clinic security configured. Clean-install restore cannot overwrite it.");

        if (string.IsNullOrWhiteSpace(recoveryEnvelopeJson) ||
            System.Text.Encoding.UTF8.GetByteCount(recoveryEnvelopeJson) > 64 * 1024)
            throw new InvalidDataException("The backup recovery envelope is empty or exceeds the allowed size.");

        RecoveryEnvelopeDocument envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<RecoveryEnvelopeDocument>(recoveryEnvelopeJson)
                ?? throw new InvalidDataException("The backup recovery envelope is invalid.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The backup recovery envelope is not valid JSON.", ex);
        }

        ValidateRecoveryEnvelope(envelope);
        var recoveredKey = UnwrapRecoveryCode(envelope, recoveryCode);
        try
        {
            var replacement = CreateState(newPassword, recoveredKey, out var newRecoveryCode);
            return new PendingSecurityChange(
                _ownerToken,
                "new-device-restore",
                replacement,
                recoveredKey,
                newRecoveryCode);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveredKey);
        }
    }

    /// <summary>
    /// Commits the new-device security state only after the caller has staged and validated
    /// the encrypted database and attachments. This operation refuses to replace an existing profile.
    /// </summary>
    public void CommitNewDeviceRestore(PendingSecurityChange pending)
    {
        ValidatePending(pending, "new-device-restore");
        if (IsConfigured)
            throw new InvalidOperationException("Clinic security is already configured; restore was not committed.");

        // Prepare the recovery envelope before writing the authoritative state. If the state
        // write fails, remove the mirror so the next first-run attempt remains clean.
        SyncRecoveryEnvelopeMirror(pending.State);
        try
        {
            WriteState(pending.State);
            pending.MarkCommitted();
        }
        catch
        {
            if (!IsConfigured)
            {
                try { if (File.Exists(_paths.RecoveryEnvelopePath)) File.Delete(_paths.RecoveryEnvelopePath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }
}
