using System.Security.Cryptography;
using System.Text;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;
using Clinic.Infrastructure.Storage;
using Xunit;

namespace Clinic.Tests;

public sealed class InfrastructureTests
{
    [Fact]
    public void WeakPasswordIsRejected()
    {
        Assert.Throws<ArgumentException>(() => SecurityBootstrap.ValidatePassword("weak"));
    }

    [Fact]
    public void StrongPasswordPassesMinimumPolicy()
    {
        SecurityBootstrap.ValidatePassword("Clinic-Test-Password-2026");
    }

    [Fact]
    public void FirstRunCreatesProtectedKeyAndLoginUnlocksSameKey()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var security = new SecurityBootstrap(paths);
        var expectedKey = Array.Empty<byte>();
        try
        {
            using var pending = security.PrepareFirstRun("Clinic-Test-Password-2026");
            expectedKey = pending.Result.DatabaseKey.ToArray();
            security.CommitFirstRun(pending);

            Assert.True(security.IsConfigured);
            Assert.True(File.Exists(paths.SecurityStatePath));
            Assert.True(File.Exists(paths.RecoveryEnvelopePath));
            var unlocked = security.VerifyAndUnlock("Clinic-Test-Password-2026");
            try { Assert.Equal(expectedKey, unlocked); }
            finally { CryptographicOperations.ZeroMemory(unlocked); }
            Assert.Throws<UnauthorizedAccessException>(() => security.VerifyAndUnlock("Wrong-Clinic-Password-2026"));
        }
        finally
        {
            if (expectedKey.Length > 0) CryptographicOperations.ZeroMemory(expectedKey);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void RecoveryRotatesPasswordButPreservesDatabaseKeyAndInvalidatesOldCode()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var security = new SecurityBootstrap(paths);
        byte[]? originalDatabaseKey = null;
        try
        {
            string oldRecoveryCode;
            using (var firstRun = security.PrepareFirstRun("Clinic-Test-Password-2026"))
            {
                oldRecoveryCode = firstRun.Result.RecoveryCode;
                originalDatabaseKey = firstRun.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(firstRun);
            }

            using var reset = security.PrepareRecoveryAndResetPassword(oldRecoveryCode, "New-Clinic-Password-2026");
            var newRecoveryCode = reset.Result.RecoveryCode;
            security.CommitRecoveryReset(reset);

            var unlocked = security.VerifyAndUnlock("New-Clinic-Password-2026");
            try { Assert.Equal(originalDatabaseKey, unlocked); }
            finally { CryptographicOperations.ZeroMemory(unlocked); }

            Assert.Throws<UnauthorizedAccessException>(() => security.VerifyAndUnlock("Clinic-Test-Password-2026"));
            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                using var invalid = security.PrepareRecoveryAndResetPassword(oldRecoveryCode, "Another-Clinic-Password-2026");
            });
            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                using var invalid = security.PrepareRecoveryAndResetPassword(new string('A', 4096), "Another-Clinic-Password-2026");
            });
            Assert.NotEqual(oldRecoveryCode, newRecoveryCode);
            Assert.Throws<InvalidOperationException>(() => security.PrepareFirstRun("Another-Clinic-Password-2026"));
        }
        finally
        {
            if (originalDatabaseKey is not null) CryptographicOperations.ZeroMemory(originalDatabaseKey);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void DisposingPendingSetupClearsItsDatabaseKeyBuffer()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var security = new SecurityBootstrap(new ClinicPaths(root));
        byte[]? exposedKey = null;
        try
        {
            var pending = security.PrepareFirstRun("Clinic-Test-Password-2026");
            exposedKey = pending.Result.DatabaseKey;
            Assert.Contains(exposedKey, value => value != 0);
            pending.Dispose();
            Assert.All(exposedKey, value => Assert.Equal((byte)0, value));
        }
        finally
        {
            if (exposedKey is not null) CryptographicOperations.ZeroMemory(exposedKey);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task AttachmentRoundTripIsAuthenticatedAndEncrypted()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var key = RandomNumberGenerator.GetBytes(32);
        var plaintext = Encoding.UTF8.GetBytes("SYNTHETIC TEST DATA - NOT A PATIENT RECORD");
        try
        {
            using var store = new EncryptedAttachmentStore(root, key);
            await using var input = new MemoryStream(plaintext);
            var saved = await store.SaveAsync(input);
            var encrypted = await File.ReadAllBytesAsync(saved.StoredPath);
            Assert.True(encrypted.AsSpan().IndexOf(plaintext.AsSpan()) < 0);
            var recovered = await store.ReadAsync(saved.AttachmentId, saved.StoredPath);
            try { Assert.Equal(plaintext, recovered); }
            finally { CryptographicOperations.ZeroMemory(recovered); }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task AttachmentTamperingIsRejected()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var store = new EncryptedAttachmentStore(root, key);
            await using var input = new MemoryStream(Encoding.UTF8.GetBytes("synthetic"));
            var saved = await store.SaveAsync(input);
            var bytes = await File.ReadAllBytesAsync(saved.StoredPath);
            bytes[^1] ^= 0x20;
            await File.WriteAllBytesAsync(saved.StoredPath, bytes);
            await Assert.ThrowsAnyAsync<CryptographicException>(() => store.ReadAsync(saved.AttachmentId, saved.StoredPath));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
