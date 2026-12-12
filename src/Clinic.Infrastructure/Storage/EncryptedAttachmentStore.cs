using System.Security.Cryptography;
using System.Text;

namespace Clinic.Infrastructure.Storage;

/// <summary>Per-attachment AES-256-GCM encryption. Patient names are never used in disk filenames.</summary>
public sealed class EncryptedAttachmentStore(string rootDirectory, byte[] databaseKey) : IDisposable
{
    private static readonly byte[] Magic = "PCAT1"u8.ToArray();
    private const int MaxAttachmentBytes = 50 * 1024 * 1024;
    private readonly string _root = Path.GetFullPath(rootDirectory);
    private readonly byte[] _rootKey = databaseKey.ToArray();
    private bool _disposed;

    public async Task<(Guid AttachmentId, string StoredPath, string Sha256, long Size)> SaveAsync(
        Stream source, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);
        Directory.CreateDirectory(_root);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        byte[]? plaintext = null;
        byte[]? key = null;
        byte[]? ciphertext = null;
        try
        {
            int read;
            while ((read = await source.ReadAsync(chunk.AsMemory(), cancellationToken)) > 0)
            {
                if (buffer.Length + read > MaxAttachmentBytes)
                    throw new InvalidDataException("Attachment exceeds the 50 MB limit.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
            }

            plaintext = buffer.ToArray();
            var id = Guid.NewGuid();
            var idBytes = id.ToByteArray();
            key = DeriveAttachmentKey(idBytes);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            ciphertext = new byte[plaintext.Length];
            using (var aes = new AesGcm(key, 16))
                aes.Encrypt(nonce, plaintext, ciphertext, tag, idBytes);

            var path = Path.Combine(_root, id.ToString("N") + ".pcatt");
            var partial = path + ".partial";
            try
            {
                await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    await output.WriteAsync(Magic, cancellationToken);
                    await output.WriteAsync(nonce, cancellationToken);
                    await output.WriteAsync(tag, cancellationToken);
                    await output.WriteAsync(ciphertext, cancellationToken);
                    await output.FlushAsync(cancellationToken);
                    output.Flush(flushToDisk: true);
                }
                File.Move(partial, path);
            }
            finally { try { if (File.Exists(partial)) File.Delete(partial); } catch (IOException) { } }

            var sha = Convert.ToHexString(SHA256.HashData(plaintext));
            return (id, path, sha, plaintext.LongLength);
        }
        finally
        {
            if (buffer.TryGetBuffer(out var segment) && segment.Array is not null)
                CryptographicOperations.ZeroMemory(segment.Array.AsSpan(segment.Offset, segment.Count));
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (ciphertext is not null) CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(chunk);
        }
    }

    public async Task<byte[]> ReadAsync(Guid attachmentId, string storedPath, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (attachmentId == Guid.Empty) throw new ArgumentException("Attachment ID is required.", nameof(attachmentId));
        var fullPath = Path.GetFullPath(storedPath);
        if (!fullPath.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Attachment path is outside the protected storage folder.");
        if (!string.Equals(Path.GetFileName(fullPath), attachmentId.ToString("N") + ".pcatt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Attachment filename does not match its record ID.");
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length < Magic.Length + 12 + 16 || info.Length > MaxAttachmentBytes + Magic.Length + 28)
            throw new InvalidDataException("Attachment file size is invalid.");

        var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
        var idBytes = attachmentId.ToByteArray();
        var key = DeriveAttachmentKey(idBytes);
        var plaintext = new byte[bytes.Length - Magic.Length - 28];
        try
        {
            if (!bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                throw new InvalidDataException("Attachment format is invalid.");
            var nonce = bytes.AsSpan(Magic.Length, 12);
            var tag = bytes.AsSpan(Magic.Length + 12, 16);
            var cipher = bytes.AsSpan(Magic.Length + 28);
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plaintext, idBytes);
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private byte[] DeriveAttachmentKey(byte[] attachmentId) =>
        HMACSHA256.HashData(_rootKey, Encoding.UTF8.GetBytes("attachment:").Concat(attachmentId).ToArray());

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_rootKey);
        _disposed = true;
    }
}
