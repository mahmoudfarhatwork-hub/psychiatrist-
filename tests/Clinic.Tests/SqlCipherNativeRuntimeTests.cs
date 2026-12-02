using System.Security.Cryptography;
using System.Text;
using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

public sealed class SqlCipherNativeRuntimeTests
{
    [Fact]
    public void NativeLibraryCreatesEncryptedDatabaseAndRejectsWrongKey()
    {
        var version = SqlCipherNativeProvider.Initialize();
        Assert.Contains("4.21.0", version, StringComparison.Ordinal);

        var root = Path.Combine(Path.GetTempPath(), "ClinicSqlCipherTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "clinic.db");
        var key = RandomNumberGenerator.GetBytes(32);
        var wrongKey = RandomNumberGenerator.GetBytes(32);

        try
        {
            using (var database = new SqlCipherDatabase(path, key))
            {
                database.Initialize();
                database.VerifyEncryptedDatabase(path);
            }

            Assert.True(File.Exists(path));
            using (var file = File.OpenRead(path))
            {
                var header = new byte[16];
                Assert.Equal(16, file.Read(header, 0, header.Length));
                Assert.False(header.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes("SQLite format 3\0")));
            }

            using var wrongDatabase = new SqlCipherDatabase(path, wrongKey);
            Assert.ThrowsAny<Exception>(() => wrongDatabase.VerifyEncryptedDatabase(path));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(wrongKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void MissingNativeLibraryFailsBeforeOpeningDatabase()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicSqlCipherTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "clinic.db");
        try
        {
            Assert.Throws<FileNotFoundException>(() =>
                SqlCipherNativeProvider.Initialize(Path.Combine(root, "missing-sqlcipher.dll")));
            Assert.False(File.Exists(path));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
