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
            Assert.ThrowsAny<Exception>(() => { wrongDatabase.VerifyEncryptedDatabase(path); });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(wrongKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void DatabaseAndWriteAheadLogDoNotContainSyntheticPlaintext()
    {
        var version = SqlCipherNativeProvider.Initialize();
        Assert.Contains("4.21.0", version, StringComparison.Ordinal);

        var root = Path.Combine(Path.GetTempPath(), "ClinicSqlCipherTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "clinic.db");
        var key = RandomNumberGenerator.GetBytes(32);
        const string markerText = "SYNTHETIC-PLAINTEXT-MUST-NEVER-APPEAR-IN-DATABASE-FILES-7F29C1";

        try
        {
            using var database = new SqlCipherDatabase(path, key);
            database.Initialize();
            using var connection = database.OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE PrivacyProbe(Value TEXT NOT NULL); INSERT INTO PrivacyProbe(Value) VALUES($value);";
            command.Parameters.AddWithValue("$value", markerText);
            command.ExecuteNonQuery();

            var markerBytes = Encoding.UTF8.GetBytes(markerText);
            var databaseBytes = ReadSharedFile(path);
            Assert.True(databaseBytes.AsSpan().IndexOf(markerBytes) < 0);

            var walPath = path + "-wal";
            Assert.True(File.Exists(walPath), "WAL should exist while the database connection is open.");
            var walBytes = ReadSharedFile(walPath);
            Assert.True(walBytes.Length > 32, "WAL should contain the committed synthetic write.");
            Assert.True(walBytes.AsSpan().IndexOf(markerBytes) < 0);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static byte[] ReadSharedFile(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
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
