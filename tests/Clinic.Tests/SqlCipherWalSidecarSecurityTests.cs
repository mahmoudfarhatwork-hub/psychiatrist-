using System.Security.Cryptography;
using System.Text;
using Clinic.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Clinic.Tests;

public sealed class SqlCipherWalSidecarSecurityTests
{
    [Fact]
    public void LiveWalAndShmFilesContainNoSyntheticClinicalText()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicWalSecurity", Guid.NewGuid().ToString("N"));
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[]? walBytes = null;
        byte[]? shmBytes = null;
        const string marker = "Synthetic-WAL-Plaintext-Leak-Marker-Not-Real-Patient";
        try
        {
            var paths = new ClinicPaths(root);
            using var database = new SqlCipherDatabase(paths.DatabasePath, key);
            database.Initialize();

            var walPath = paths.DatabasePath + "-wal";
            var shmPath = paths.DatabasePath + "-shm";
            using (var connection = database.OpenConnection())
            {
                using (var journal = connection.CreateCommand())
                {
                    journal.CommandText = "PRAGMA journal_mode;";
                    Assert.Equal("wal", Convert.ToString(journal.ExecuteScalar()), ignoreCase: true);
                }

                using (var write = connection.CreateCommand())
                {
                    write.CommandText = "CREATE TABLE SyntheticSecurityProbe (Id INTEGER PRIMARY KEY, Payload TEXT NOT NULL);";
                    write.ExecuteNonQuery();
                }

                using (var write = connection.CreateCommand())
                {
                    write.CommandText = "INSERT INTO SyntheticSecurityProbe(Payload) VALUES($payload);";
                    write.Parameters.AddWithValue("$payload", marker);
                    Assert.Equal(1, write.ExecuteNonQuery());
                }

                using var cipherVersion = connection.CreateCommand();
                cipherVersion.CommandText = "PRAGMA cipher_version;";
                Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(cipherVersion.ExecuteScalar())));

                Assert.True(File.Exists(walPath), "An active WAL database should retain a WAL file while its connection is open.");
                Assert.True(File.Exists(shmPath), "An active WAL database should retain a shared-memory index while its connection is open.");

                // SQLite keeps its database handle open while this connection is alive.
                // Open sidecars with compatible sharing and read them before the connection closes.
                walBytes = ReadSharedFile(walPath);
                shmBytes = ReadSharedFile(shmPath);
            }

            // Once the last SQLite connection is disposed, the main database can be
            // read normally. The WAL/SHM snapshots above were captured while they existed.
            var databaseBytes = File.ReadAllBytes(paths.DatabasePath);
            try
            {
                Assert.False(Contains(databaseBytes, marker), "Synthetic marker leaked in clinic.db.");
                Assert.False(Encoding.ASCII.GetString(databaseBytes, 0, Math.Min(16, databaseBytes.Length))
                    .StartsWith("SQLite format 3", StringComparison.Ordinal));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(databaseBytes);
            }

            Assert.False(Contains(walBytes, marker), "Synthetic marker leaked in clinic.db-wal.");
            Assert.False(Contains(shmBytes, marker), "Synthetic marker leaked in clinic.db-shm.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (walBytes is not null) CryptographicOperations.ZeroMemory(walBytes);
            if (shmBytes is not null) CryptographicOperations.ZeroMemory(shmBytes);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static byte[] ReadSharedFile(string path)
    {
        using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > int.MaxValue)
            throw new InvalidDataException("Synthetic SQLCipher sidecar unexpectedly exceeds the test size limit.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static bool Contains(byte[] bytes, string value)
    {
        var utf8 = Encoding.UTF8.GetBytes(value);
        try
        {
            return bytes.AsSpan().IndexOf(utf8) >= 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8);
        }
    }
}
