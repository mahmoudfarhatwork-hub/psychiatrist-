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
            Assert.Equal(3, Convert.ToInt32(verifyCommand.ExecuteScalar()));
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

    [Fact]
    public void StatusTriggersRejectInvalidEnumsAndTerminalStateReopening()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicStatusConstraintTests", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var database = new SqlCipherDatabase(paths.DatabasePath, key);
            database.Initialize();

            var patients = new SqlitePatientRepository(database);
            var patient = patients.Create(new Clinic.Domain.Models.PatientDraft(
                "Synthetic Status Constraint Patient", null, null, null, null, null, null));
            using (var connection = database.OpenConnection())
            using (var invalidPatientStatus = connection.CreateCommand())
            {
                invalidPatientStatus.CommandText = "UPDATE Patients SET Status=99 WHERE PatientId=$id;";
                invalidPatientStatus.Parameters.AddWithValue("$id", patient.PatientId.ToString("D"));
                Assert.Throws<SqliteException>(() => invalidPatientStatus.ExecuteNonQuery());
            }

            var sessions = new SqliteSessionRepository(database);
            var sessionId = sessions.Create(new Clinic.Domain.Models.SessionDraft(
                patient.PatientId, DateTimeOffset.UtcNow, 30, "Synthetic status constraint",
                "Subjective", "Assessment", "Progress", "Goal", "Plan", "Follow-up"));
            using (var connection = database.OpenConnection())
            using (var complete = connection.CreateCommand())
            {
                complete.CommandText = "UPDATE Sessions SET Status=1 WHERE SessionId=$id;";
                complete.Parameters.AddWithValue("$id", sessionId.ToString("D"));
                Assert.Equal(1, complete.ExecuteNonQuery());
            }
            using (var connection = database.OpenConnection())
            using (var reopen = connection.CreateCommand())
            {
                reopen.CommandText = "UPDATE Sessions SET Status=2 WHERE SessionId=$id;";
                reopen.Parameters.AddWithValue("$id", sessionId.ToString("D"));
                Assert.Throws<SqliteException>(() => reopen.ExecuteNonQuery());
            }

            var appointments = new SqliteAppointmentRepository(database);
            var appointmentId = appointments.Create(new Clinic.Domain.Models.AppointmentDraft(
                patient.PatientId, DateTimeOffset.Now.AddDays(5), 30, "Synthetic status constraint"));
            using (var connection = database.OpenConnection())
            using (var attend = connection.CreateCommand())
            {
                attend.CommandText = "UPDATE Appointments SET Status=1 WHERE AppointmentId=$id;";
                attend.Parameters.AddWithValue("$id", appointmentId.ToString("D"));
                Assert.Equal(1, attend.ExecuteNonQuery());
            }
            using (var connection = database.OpenConnection())
            using (var reopen = connection.CreateCommand())
            {
                reopen.CommandText = "UPDATE Appointments SET Status=3 WHERE AppointmentId=$id;";
                reopen.Parameters.AddWithValue("$id", appointmentId.ToString("D"));
                Assert.Throws<SqliteException>(() => reopen.ExecuteNonQuery());
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void VersionTwoDatabaseReceivesStatusConstraintsDuringV2ToV3Migration()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicSchemaVersionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var paths = new ClinicPaths(root);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using (var initial = new SqlCipherDatabase(paths.DatabasePath, key))
                initial.Initialize();

            using (var editor = new SqlCipherDatabase(paths.DatabasePath, key))
            using (var connection = editor.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    DROP TRIGGER TR_Patients_StatusRange_Insert;
                    DROP TRIGGER TR_Patients_StatusRange_Update;
                    DROP TRIGGER TR_Sessions_StatusRange_Insert;
                    DROP TRIGGER TR_Sessions_StatusTransition;
                    DROP TRIGGER TR_Appointments_StatusRange_Insert;
                    DROP TRIGGER TR_Appointments_StatusTransition;
                    UPDATE SchemaInfo SET Version=2 WHERE Id=1;
                    """;
                command.ExecuteNonQuery();
            }

            using (var migrated = new SqlCipherDatabase(paths.DatabasePath, key))
                migrated.Initialize();

            using (var verify = new SqlCipherDatabase(paths.DatabasePath, key))
            using (var connection = verify.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT COUNT(*) FROM sqlite_master
                    WHERE type='trigger' AND name IN (
                      'TR_Patients_StatusRange_Insert',
                      'TR_Patients_StatusRange_Update',
                      'TR_Sessions_StatusRange_Insert',
                      'TR_Sessions_StatusTransition',
                      'TR_Appointments_StatusRange_Insert',
                      'TR_Appointments_StatusTransition'
                    );
                    """;
                Assert.Equal(6, Convert.ToInt32(command.ExecuteScalar()));

                command.CommandText = "SELECT Version FROM SchemaInfo WHERE Id=1;";
                Assert.Equal(3, Convert.ToInt32(command.ExecuteScalar()));

                var patient = new SqlitePatientRepository(verify).Create(
                    new Clinic.Domain.Models.PatientDraft("Synthetic V3 Migration Patient", null, null, null, null, null, null));
                command.CommandText = "UPDATE Patients SET Status=99 WHERE PatientId=$id;";
                command.Parameters.AddWithValue("$id", patient.PatientId.ToString("D"));
                Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CurrentSchemaStillRejectsOutOfRangePersistedStatusesAtStartup()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicSchemaVersionTests", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            Guid patientId;
            using (var database = new SqlCipherDatabase(paths.DatabasePath, key))
            {
                database.Initialize();
                patientId = new SqlitePatientRepository(database).Create(
                    new Clinic.Domain.Models.PatientDraft("Synthetic Corrupted Status Patient", null, null, null, null, null, null)).PatientId;
            }

            using (var editor = new SqlCipherDatabase(paths.DatabasePath, key))
            using (var connection = editor.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    DROP TRIGGER TR_Patients_StatusRange_Insert;
                    DROP TRIGGER TR_Patients_StatusRange_Update;
                    UPDATE Patients SET Status=99 WHERE PatientId=$id;
                    """;
                command.Parameters.AddWithValue("$id", patientId.ToString("D"));
                command.ExecuteNonQuery();
            }

            using var candidate = new SqlCipherDatabase(paths.DatabasePath, key);
            Assert.Throws<InvalidDataException>(() => candidate.Initialize());
            Assert.Throws<InvalidDataException>(() => candidate.VerifyEncryptedDatabase(paths.DatabasePath));

            using var verifyConnection = candidate.OpenConnection();
            using var verifyCommand = verifyConnection.CreateCommand();
            verifyCommand.CommandText = "SELECT Status FROM Patients WHERE PatientId=$id;";
            verifyCommand.Parameters.AddWithValue("$id", patientId.ToString("D"));
            Assert.Equal(99, Convert.ToInt32(verifyCommand.ExecuteScalar()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
