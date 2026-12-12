using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Clinic.Infrastructure.Data;

/// <summary>Fail-closed SQLCipher database. It never falls back to plain SQLite.</summary>
public sealed class SqlCipherDatabase : IDisposable
{
    private readonly string _databasePath;
    private readonly byte[] _databaseKey;
    private bool _disposed;
    private readonly string? _sqlCipherLicense;
    private static readonly object ValidationLock = new();
    private static bool _cipherRuntimeValidated;

    public string DatabasePath => _databasePath;

    public SqlCipherDatabase(string databasePath, byte[] databaseKey, string? sqlCipherLicense = null)
    {
        if (databaseKey is null || databaseKey.Length != 32)
            throw new ArgumentException("A 256-bit database key is required.", nameof(databaseKey));
        if (sqlCipherLicense is not null &&
            (sqlCipherLicense.Length > 4096 || sqlCipherLicense.Any(char.IsControl)))
            throw new ArgumentException("The optional SQLCipher commercial license value is invalid.", nameof(sqlCipherLicense));
        _databasePath = Path.GetFullPath(databasePath);
        _databaseKey = databaseKey.ToArray();
        _sqlCipherLicense = string.IsNullOrWhiteSpace(sqlCipherLicense) ? null : sqlCipherLicense.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
    }

    public SqliteConnection OpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureCipherRuntimeAvailable();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            Password = Convert.ToBase64String(_databaseKey)
        };
        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            using var cipherCheck = connection.CreateCommand();
            cipherCheck.CommandText = "PRAGMA cipher_version;";
            var cipherVersion = Convert.ToString(cipherCheck.ExecuteScalar());
            if (string.IsNullOrWhiteSpace(cipherVersion))
                throw new InvalidOperationException("SQLCipher was not loaded. Refusing to open or create a plaintext database.");
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys=ON; PRAGMA secure_delete=ON; PRAGMA cipher_memory_security=ON; PRAGMA synchronous=FULL; PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }


    private void EnsureCipherRuntimeAvailable()
    {
        if (_cipherRuntimeValidated) return;
        lock (ValidationLock)
        {
            if (_cipherRuntimeValidated) return;

            using var probe = new SqliteConnection("Data Source=:memory:;Mode=Memory;Cache=Private;Pooling=False");
            probe.Open();
            if (!string.IsNullOrWhiteSpace(_sqlCipherLicense))
            {
                // Optional for a vendor Commercial/Enterprise runtime. Community Edition builds
                // omit this pragma and are validated by the mandatory SQLCipher crypto probe below.
                using var license = probe.CreateCommand();
                license.CommandText = $"PRAGMA cipher_license = '{_sqlCipherLicense.Replace("'", "''", StringComparison.Ordinal)}';";
                license.ExecuteNonQuery();
            }

            // Force an actual keyed write, then require SQLCipher's own version pragma. A stock
            // SQLite library, even if it silently ignores unknown pragmas, cannot pass this gate.
            using (var cryptoProbe = probe.CreateCommand())
            {
                cryptoProbe.CommandText = "PRAGMA key = 'PsychiatricClinic-Runtime-Probe-v1'; CREATE TABLE _cipher_probe (Id INTEGER PRIMARY KEY); INSERT INTO _cipher_probe(Id) VALUES(1);";
                cryptoProbe.ExecuteNonQuery();
            }
            using var command = probe.CreateCommand();
            command.CommandText = "PRAGMA cipher_version;";
            var cipherVersion = Convert.ToString(command.ExecuteScalar());
            if (string.IsNullOrWhiteSpace(cipherVersion))
                throw new InvalidOperationException("SQLCipher native runtime is unavailable. No file database has been opened or created.");
            _cipherRuntimeValidated = true;
        }
    }

    public Clinic.Infrastructure.Storage.EncryptedAttachmentStore CreateAttachmentStore(string storageDirectory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new Clinic.Infrastructure.Storage.EncryptedAttachmentStore(storageDirectory, _databaseKey);
    }

    public void Initialize()
    {
        using var connection = OpenConnection();
        EnsureCompatibleSchemaVersion(connection);

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL;" + ClinicSchema.Sql;
        command.ExecuteNonQuery();

        EnsureCompatibleSchemaVersion(connection);
        VerifyDatabaseIntegrity(connection);
    }

    private static void EnsureCompatibleSchemaVersion(SqliteConnection connection)
    {
        using var markerCommand = connection.CreateCommand();
        markerCommand.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SchemaInfo';";
        var hasSchemaMarker = Convert.ToInt32(markerCommand.ExecuteScalar()) == 1;

        if (!hasSchemaMarker)
        {
            using var existingTablesCommand = connection.CreateCommand();
            existingTablesCommand.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";
            if (Convert.ToInt32(existingTablesCommand.ExecuteScalar()) != 0)
                throw new InvalidDataException(
                    "The clinic database has tables but no schema-version marker. Automatic initialization was stopped to protect existing data.");
            return;
        }

        using var versionCommand = connection.CreateCommand();
        versionCommand.CommandText = "SELECT Version FROM SchemaInfo WHERE Id=1;";
        var versionValue = versionCommand.ExecuteScalar();
        if (versionValue is null || versionValue is DBNull)
            throw new InvalidDataException("The clinic database schema-version marker is missing or invalid.");

        var databaseVersion = Convert.ToInt32(versionValue);
        if (databaseVersion > ClinicSchema.Version)
            throw new InvalidDataException(
                $"Database schema version {databaseVersion} is newer than this application supports ({ClinicSchema.Version}). The database was not modified.");

        // Every schema change must have an explicit, sequential migration here.
        // Version 1 -> 2 establishes the migration pipeline without changing table shape.
        // Version 2 -> 3 adds enum-range and terminal-transition triggers in ClinicSchema.Sql.
        while (databaseVersion < ClinicSchema.Version)
        {
            using var transaction = connection.BeginTransaction();

            if (databaseVersion == 2)
            {
                using var statusCheck = connection.CreateCommand();
                statusCheck.Transaction = transaction;
                statusCheck.CommandText = """
                    SELECT
                      (SELECT COUNT(*) FROM Patients WHERE Status NOT BETWEEN 0 AND 2) +
                      (SELECT COUNT(*) FROM Sessions WHERE Status NOT BETWEEN 0 AND 2) +
                      (SELECT COUNT(*) FROM Appointments WHERE Status NOT BETWEEN 0 AND 4);
                    """;
                if (Convert.ToInt64(statusCheck.ExecuteScalar()) != 0)
                    throw new InvalidDataException(
                        "The clinic database contains invalid patient, session, or appointment status values. The v3 migration was stopped without changing the schema marker.");
            }

            using var migration = connection.CreateCommand();
            migration.Transaction = transaction;
            switch (databaseVersion)
            {
                case 1:
                    migration.CommandText = "UPDATE SchemaInfo SET Version=2, UpdatedAt=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE Id=1 AND Version=1;";
                    break;
                case 2:
                    migration.CommandText = "UPDATE SchemaInfo SET Version=3, UpdatedAt=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE Id=1 AND Version=2;";
                    break;
                default:
                    throw new InvalidDataException($"No database migration is registered from schema version {databaseVersion}.");
            }
            if (migration.ExecuteNonQuery() != 1)
                throw new InvalidDataException($"Database migration from schema version {databaseVersion} could not update its version marker.");
            transaction.Commit();
            databaseVersion++;
        }

        // Re-check persisted values on every startup, including databases already marked v3.
        // This catches corruption or out-of-band edits even when the version marker is current.
        VerifyPersistedStatusValues(connection);
    }

    private static void VerifyPersistedStatusValues(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
              (SELECT COUNT(*) FROM Patients WHERE Status NOT BETWEEN 0 AND 2) +
              (SELECT COUNT(*) FROM Sessions WHERE Status NOT BETWEEN 0 AND 2) +
              (SELECT COUNT(*) FROM Appointments WHERE Status NOT BETWEEN 0 AND 4);
            """;
        if (Convert.ToInt64(command.ExecuteScalar()) != 0)
            throw new InvalidDataException(
                "The clinic database contains invalid patient, session, or appointment status values.");
    }

    /// <summary>
    /// Reads the actual schema marker from an encrypted database without modifying or migrating it.
    /// A caller must compare this value with the backup manifest and explicitly initialize/migrate
    /// a staged restore before it is installed.
    /// </summary>
    public int GetEncryptedDatabaseSchemaVersion(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Encrypted database file is missing.", fullPath);

        using var verifier = new SqlCipherDatabase(fullPath, _databaseKey, _sqlCipherLicense);
        using var connection = verifier.OpenConnection();
        using var schema = connection.CreateCommand();
        schema.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SchemaInfo';";
        if (Convert.ToInt32(schema.ExecuteScalar()) != 1)
            throw new InvalidDataException("Encrypted database schema marker is missing.");

        using var version = connection.CreateCommand();
        version.CommandText = "SELECT Version FROM SchemaInfo WHERE Id=1;";
        var value = version.ExecuteScalar();
        if (value is null || value is DBNull)
            throw new InvalidDataException("Encrypted database schema version is missing or invalid.");

        var schemaVersion = Convert.ToInt32(value);
        if (schemaVersion < 1 || schemaVersion > ClinicSchema.Version)
            throw new InvalidDataException(
                $"Encrypted database schema version {schemaVersion} is not supported by this application (current: {ClinicSchema.Version}).");
        return schemaVersion;
    }

    public void VerifyEncryptedDatabase(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);
        _ = GetEncryptedDatabaseSchemaVersion(fullPath);
        using var verifier = new SqlCipherDatabase(fullPath, _databaseKey, _sqlCipherLicense);
        using var connection = verifier.OpenConnection();
        VerifyDatabaseIntegrity(connection);
        VerifyPersistedStatusValues(connection);
    }

    /// <summary>
    /// Checks a one-to-one relationship between Attachments rows and encrypted .pcatt files,
    /// then authenticates each file and verifies its plaintext size and SHA-256 against the row.
    /// This detects missing files, orphan files, duplicate IDs, and stale/corrupt content.
    /// </summary>
    /// <summary>
    /// Synchronous compatibility wrapper. Application workflows should use the async method.
    /// </summary>
    public void VerifyAttachmentInventory(string databasePath, string attachmentsDirectory) =>
        VerifyAttachmentInventoryAsync(databasePath, attachmentsDirectory).GetAwaiter().GetResult();

    /// <summary>
    /// Checks a one-to-one relationship between Attachments rows and encrypted .pcatt files,
    /// then asynchronously authenticates each file and verifies plaintext size and SHA-256.
    /// </summary>
    public async Task VerifyAttachmentInventoryAsync(
        string databasePath,
        string attachmentsDirectory,
        CancellationToken cancellationToken = default)
    {
        var fullDatabasePath = Path.GetFullPath(databasePath);
        var fullAttachmentsDirectory = Path.GetFullPath(attachmentsDirectory);
        if (!File.Exists(fullDatabasePath))
            throw new FileNotFoundException("Encrypted database file is missing.", fullDatabasePath);
        if (!Directory.Exists(fullAttachmentsDirectory))
            throw new DirectoryNotFoundException("Encrypted attachment directory is missing.");

        var records = new Dictionary<Guid, (long PlainSize, string Sha256)>();
        using (var verifier = new SqlCipherDatabase(fullDatabasePath, _databaseKey, _sqlCipherLicense))
        using (var connection = verifier.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT AttachmentId,PlainSize,Sha256 FROM Attachments;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Guid.TryParse(reader.GetString(0), out var attachmentId) || attachmentId == Guid.Empty)
                    throw new InvalidDataException("Attachment table contains an invalid attachment ID.");
                var plainSize = reader.GetInt64(1);
                if (plainSize < 0)
                    throw new InvalidDataException($"Attachment {attachmentId:D} has an invalid plaintext size.");
                var sha256 = reader.GetString(2);
                if (sha256.Length != 64 || sha256.Any(c => !Uri.IsHexDigit(c)))
                    throw new InvalidDataException($"Attachment {attachmentId:D} has an invalid SHA-256 value.");
                if (!records.TryAdd(attachmentId, (plainSize, sha256)))
                    throw new InvalidDataException($"Attachment ID {attachmentId:D} is duplicated in the database.");
            }
        }

        var filesById = new Dictionary<Guid, string>();
        foreach (var file in Directory.EnumerateFiles(fullAttachmentsDirectory, "*.pcatt", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), fullAttachmentsDirectory,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new InvalidDataException("Encrypted attachments must be stored directly inside the PatientFiles root.");

            var fileName = Path.GetFileNameWithoutExtension(file);
            if (!Guid.TryParseExact(fileName, "N", out var attachmentId) || attachmentId == Guid.Empty)
                throw new InvalidDataException($"Encrypted attachment file has an invalid ID: {Path.GetRelativePath(fullAttachmentsDirectory, file)}");
            if (!filesById.TryAdd(attachmentId, file))
                throw new InvalidDataException($"More than one encrypted file exists for attachment {attachmentId:D}.");
        }

        if (records.Count != filesById.Count)
            throw new InvalidDataException(
                $"Attachment inventory mismatch: database contains {records.Count} records and storage contains {filesById.Count} encrypted files.");

        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!filesById.TryGetValue(record.Key, out var file))
                throw new InvalidDataException($"Encrypted file for attachment {record.Key:D} is missing.");

            using var store = new Clinic.Infrastructure.Storage.EncryptedAttachmentStore(
                Path.GetDirectoryName(file)!, _databaseKey);
            var plaintext = await store.ReadAsync(record.Key, file, cancellationToken).ConfigureAwait(false);
            try
            {
                if (plaintext.LongLength != record.Value.PlainSize)
                    throw new InvalidDataException($"Plaintext size mismatch for attachment {record.Key:D}.");

                var expectedHash = Convert.FromHexString(record.Value.Sha256);
                var actualHash = SHA256.HashData(plaintext);
                try
                {
                    if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
                        throw new CryptographicException($"Plaintext SHA-256 mismatch for attachment {record.Key:D}.");
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(expectedHash);
                    CryptographicOperations.ZeroMemory(actualHash);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    public void VerifyEncryptedAttachment(string attachmentPath)
    {
        var fullPath = Path.GetFullPath(attachmentPath);
        var idText = Path.GetFileNameWithoutExtension(fullPath);
        if (!Guid.TryParseExact(idText, "N", out var attachmentId))
            throw new InvalidDataException("Encrypted attachment filename is not a GUID.");
        using var store = new Clinic.Infrastructure.Storage.EncryptedAttachmentStore(
            Path.GetDirectoryName(fullPath)!, _databaseKey);
        var plaintext = store.ReadAsync(attachmentId, fullPath).GetAwaiter().GetResult();
        CryptographicOperations.ZeroMemory(plaintext);
    }

    public void CheckpointForFileReplacement()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        using var reader = command.ExecuteReader();
        if (reader.Read() && reader.FieldCount >= 3)
        {
            var busy = Convert.ToInt32(reader.GetValue(0));
            if (busy != 0) throw new IOException("Database is busy; safe replacement was not performed.");
        }
    }

    public void BackupTo(string destinationPath)
    {
        var destination = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = destination,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            Password = Convert.ToBase64String(_databaseKey)
        };
        using var source = OpenConnection();
        using var target = new SqliteConnection(builder.ToString());
        target.Open();
        using var cipherCheck = target.CreateCommand();
        cipherCheck.CommandText = "PRAGMA cipher_version;";
        var cipherVersion = Convert.ToString(cipherCheck.ExecuteScalar());
        if (string.IsNullOrWhiteSpace(cipherVersion))
            throw new InvalidOperationException("Backup target is not using SQLCipher.");
        source.BackupDatabase(target);
        VerifyDatabaseIntegrity(target);
    }

    private static void VerifyDatabaseIntegrity(SqliteConnection connection)
    {
        // SQLCipher reports integrity failures as result rows; success is an empty result set.
        using (var cipher = connection.CreateCommand())
        {
            cipher.CommandText = "PRAGMA cipher_integrity_check;";
            using var reader = cipher.ExecuteReader();
            if (reader.Read())
                throw new InvalidDataException("SQLCipher page authentication/integrity check reported an error.");
        }

        using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            using var reader = integrity.ExecuteReader();
            if (!reader.Read() || !string.Equals(Convert.ToString(reader.GetValue(0)), "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SQLite logical integrity check failed.");
            if (reader.Read())
                throw new InvalidDataException("SQLite logical integrity check returned additional errors.");
        }

        using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_key_check;";
            using var reader = foreignKeys.ExecuteReader();
            if (reader.Read())
                throw new InvalidDataException("Database foreign-key integrity check failed.");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_databaseKey);
        _disposed = true;
    }
}

