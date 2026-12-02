using System.Security.Cryptography;
using System.Text;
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
