using System.Security.Cryptography;
using Clinic.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Clinic.Tests;

public sealed class SqlCipherSchemaVersionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void UnsupportedSchemaVersionsAreRejectedWithoutBeingRewritten(int unsupportedVersion)
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicSchemaVersionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "clinic.db");
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using (var initial = new SqlCipherDatabase(databasePath, key))
                initial.Initialize();

            using (var markerEditor = new SqlCipherDatabase(databasePath, key))
            using (var connection = markerEditor.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE SchemaInfo SET Version=$version WHERE Id=1;";
                command.Parameters.AddWithValue("$version", unsupportedVersion);
                Assert.Equal(1, command.ExecuteNonQuery());
            }

            using var candidate = new SqlCipherDatabase(databasePath, key);
            var exception = Assert.Throws<InvalidDataException>(() => candidate.Initialize());
            Assert.Contains("schema version", exception.Message, StringComparison.OrdinalIgnoreCase);

            using var verifyConnection = candidate.OpenConnection();
            using var verifyCommand = verifyConnection.CreateCommand();
            verifyCommand.CommandText = "SELECT Version FROM SchemaInfo WHERE Id=1;";
            Assert.Equal(unsupportedVersion, Convert.ToInt32(verifyCommand.ExecuteScalar()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void VersionOneDatabaseIsMigratedSequentiallyToCurrentSchemaVersion()
    {
        SqlCipherNativeProvider.Initialize();
        var root = Path.Combine(Path.GetTempPath(), "ClinicSchemaVersionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "clinic.db");
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using (var initial = new SqlCipherDatabase(databasePath, key))
                initial.Initialize();

            using (var editor = new SqlCipherDatabase(databasePath, key))
            using (var connection = editor.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE SchemaInfo SET Version=1 WHERE Id=1;";
                Assert.Equal(1, command.ExecuteNonQuery());
            }

            using (var candidate = new SqlCipherDatabase(databasePath, key))
                candidate.Initialize();

            using var verify = new SqlCipherDatabase(databasePath, key);
            using var verifyConnection = verify.OpenConnection();
            using var verifyCommand = verifyConnection.CreateCommand();
            verifyCommand.CommandText = "SELECT Version FROM SchemaInfo WHERE Id=1;";
            Assert.Equal(2, Convert.ToInt32(verifyCommand.ExecuteScalar()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void ExistingDatabaseWithoutSchemaMarkerIsNotAutomaticallyInitializedOver()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicSchemaVersionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "clinic.db");
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using (var legacy = new SqlCipherDatabase(databasePath, key))
            using (var connection = legacy.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TABLE ExistingClinicData (Id INTEGER PRIMARY KEY, Value TEXT NOT NULL);";
                command.ExecuteNonQuery();
            }

            using var candidate = new SqlCipherDatabase(databasePath, key);
            var exception = Assert.Throws<InvalidDataException>(() => candidate.Initialize());
            Assert.Contains("no schema-version marker", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
