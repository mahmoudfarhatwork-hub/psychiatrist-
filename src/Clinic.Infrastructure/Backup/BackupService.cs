using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;

namespace Clinic.Infrastructure.Backup;

public sealed record BackupFileEntry(string RelativePath, long SizeBytes, string Sha256);
public sealed record BackupManifest(int FormatVersion, int DatabaseSchemaVersion, DateTimeOffset CreatedAt,
    IReadOnlyList<BackupFileEntry> Files);

/// <summary>
/// Produces a portable backup containing an encrypted SQLCipher database, encrypted attachment blobs,
/// and a recovery-code-wrapped database key. The archive itself is not a substitute for authenticated
/// encryption: every sensitive payload inside is encrypted before it is added.
/// </summary>
public sealed class BackupService(SqlCipherDatabase database, string attachmentsDirectory,
    string recoveryEnvelopePath, string backupsDirectory)
{
    public async Task<string> CreateBackupAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        var destination = Path.GetFullPath(destinationPath);
        if (!string.Equals(Path.GetExtension(destination), ".pcbackup", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Backup extension must be .pcbackup.", nameof(destinationPath));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var working = CreatePrivateWorkingDirectory("Backup");
        var tempArchive = destination + ".partial";
        Directory.CreateDirectory(working);
        try
        {
            var dbPath = Path.Combine(working, "clinic.db");
            database.BackupTo(dbPath);
            var recoveryPath = Path.Combine(working, "recovery-envelope.json");
            File.Copy(recoveryEnvelopePath, recoveryPath, overwrite: false);
            var filesRoot = Path.Combine(working, "PatientFiles");
            if (Directory.Exists(attachmentsDirectory))
                CopyDirectory(attachmentsDirectory, filesRoot);
            else
                Directory.CreateDirectory(filesRoot);

            var entries = new List<BackupFileEntry>();
            foreach (var file in Directory.EnumerateFiles(working, "*", SearchOption.AllDirectories)
                         .Where(path => !string.Equals(Path.GetFileName(path), "manifest.json", StringComparison.OrdinalIgnoreCase)))
            {
                await using var stream = File.OpenRead(file);
                var hash = await SHA256.HashDataAsync(stream, cancellationToken);
                entries.Add(new BackupFileEntry(Path.GetRelativePath(working, file).Replace('\\', '/'),
                    stream.Length, Convert.ToHexString(hash)));
            }
            entries = entries.OrderBy(x => x.RelativePath, StringComparer.Ordinal).ToList();
            var databaseSchemaVersion = database.GetEncryptedDatabaseSchemaVersion(dbPath);
            var manifest = new BackupManifest(1, databaseSchemaVersion, DateTimeOffset.UtcNow, entries);
            await File.WriteAllTextAsync(Path.Combine(working, "manifest.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);

            if (File.Exists(tempArchive)) File.Delete(tempArchive);
            ZipFile.CreateFromDirectory(working, tempArchive, CompressionLevel.NoCompression, includeBaseDirectory: false);
            if (File.Exists(destination))
            {
                var previous = destination + ".previous";
                if (File.Exists(previous)) File.Delete(previous);
                File.Replace(tempArchive, destination, previous, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempArchive, destination);
            }
            await using (var archiveStream = File.OpenRead(destination))
            {
                var archiveHash = await SHA256.HashDataAsync(archiveStream, cancellationToken);
                RecordBackup(destination, archiveStream.Length, Convert.ToHexString(archiveHash));
            }
            return destination;
        }
        finally
        {
            try { Directory.Delete(working, recursive: true); } catch (IOException) { }
            TryDeleteFile(tempArchive);
        }
    }

    public Task<BackupManifest> VerifyBackupAsync(string backupPath, CancellationToken cancellationToken = default) =>
        VerifyBackupAsync(backupPath, recoveryCode: null, cancellationToken: cancellationToken);

    public async Task<BackupManifest> VerifyBackupAsync(string backupPath, string? recoveryCode, CancellationToken cancellationToken = default)
    {
        var working = CreatePrivateWorkingDirectory("Verify");
        Directory.CreateDirectory(working);
        try
        {
            ValidateArchiveLimits(backupPath);
            ZipFile.ExtractToDirectory(backupPath, working, overwriteFiles: false);
            var manifestPath = Path.Combine(working, "manifest.json");
            if (!File.Exists(manifestPath)) throw new InvalidDataException("Backup manifest is missing.");
            var manifestInfo = new FileInfo(manifestPath);
            if (manifestInfo.Length is <= 0 or > 1_048_576)
                throw new InvalidDataException("Backup manifest size is outside the allowed range.");
            var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath, cancellationToken))
                ?? throw new InvalidDataException("Backup manifest is invalid.");
            if (manifest.FormatVersion != 1 || manifest.DatabaseSchemaVersion < 1 || manifest.DatabaseSchemaVersion > ClinicSchema.Version)
                throw new InvalidDataException("Unsupported backup or database schema version.");
            if (manifest.CreatedAt == default || manifest.Files is null || manifest.Files.Count > 10_000)
                throw new InvalidDataException("Backup manifest contains invalid metadata or file list.");

            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in manifest.Files)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.Sha256))
                    throw new InvalidDataException("Backup manifest contains a null or incomplete file entry.");
                ValidateManifestPath(entry.RelativePath);
                if (!declared.Add(entry.RelativePath))
                    throw new InvalidDataException("Backup manifest contains duplicate file paths.");
                if (entry.SizeBytes < 0 || entry.SizeBytes > 1024L * 1024 * 1024 ||
                    entry.Sha256.Length != 64 || entry.Sha256.Any(c => !Uri.IsHexDigit(c)))
                    throw new InvalidDataException($"Backup manifest metadata is invalid: {entry.RelativePath}");

                var full = Path.GetFullPath(Path.Combine(working, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!full.StartsWith(working + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Backup contains an invalid path.");
                if (!File.Exists(full)) throw new InvalidDataException($"Backup file is missing: {entry.RelativePath}");
                await using var fileStream = File.OpenRead(full);
                if (fileStream.Length != entry.SizeBytes)
                    throw new InvalidDataException($"Backup size check failed: {entry.RelativePath}");
                var actualHash = await SHA256.HashDataAsync(fileStream, cancellationToken);
                if (!CryptographicOperations.FixedTimeEquals(actualHash, Convert.FromHexString(entry.Sha256)))
                    throw new InvalidDataException($"Backup integrity check failed: {entry.RelativePath}");
            }

            var archiveFiles = Directory.EnumerateFiles(working, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(working, path).Replace('\\', '/'))
                .Where(path => !string.Equals(path, "manifest.json", StringComparison.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!archiveFiles.SetEquals(declared))
                throw new InvalidDataException("Backup contains files missing from the manifest or undeclared extra files.");
            if (manifest.Files.Count(x => x.RelativePath == "clinic.db") != 1 ||
                manifest.Files.Count(x => x.RelativePath == "recovery-envelope.json") != 1)
                throw new InvalidDataException("Backup must contain exactly one database and one recovery envelope.");
            var databasePath = Path.Combine(working, "clinic.db");
            var attachmentsPath = Path.Combine(working, "PatientFiles");
            Directory.CreateDirectory(attachmentsPath);

            if (!string.IsNullOrWhiteSpace(recoveryCode))
            {
                var envelopeJson = await File.ReadAllTextAsync(Path.Combine(working, "recovery-envelope.json"), cancellationToken);
                var recoveryKey = SecurityBootstrap.UnwrapRecoveryEnvelopeJson(envelopeJson, recoveryCode);
                try
                {
                    using var recoveryVerifier = new SqlCipherDatabase(databasePath, recoveryKey);
                    var actualSchemaVersion = recoveryVerifier.GetEncryptedDatabaseSchemaVersion(databasePath);
                    if (actualSchemaVersion != manifest.DatabaseSchemaVersion)
                        throw new InvalidDataException(
                            $"Backup manifest schema version {manifest.DatabaseSchemaVersion} does not match the encrypted database schema version {actualSchemaVersion}.");
                    recoveryVerifier.VerifyEncryptedDatabase(databasePath);
                    await recoveryVerifier.VerifyAttachmentInventoryAsync(databasePath, attachmentsPath, cancellationToken);
                }
                finally { CryptographicOperations.ZeroMemory(recoveryKey); }
            }
            else
            {
                var actualSchemaVersion = database.GetEncryptedDatabaseSchemaVersion(databasePath);
                if (actualSchemaVersion != manifest.DatabaseSchemaVersion)
                    throw new InvalidDataException(
                        $"Backup manifest schema version {manifest.DatabaseSchemaVersion} does not match the encrypted database schema version {actualSchemaVersion}.");
                database.VerifyEncryptedDatabase(databasePath);
                await database.VerifyAttachmentInventoryAsync(databasePath, attachmentsPath, cancellationToken);
            }
            return manifest;
        }
        finally { try { Directory.Delete(working, true); } catch (IOException) { } }
    }

    /// <summary>
    /// Restores a backup created by this installation. The current installation key must unlock the backup.
    /// A verified pre-restore backup is created before any live file is replaced.
    /// </summary>
    public async Task<string> RestoreBackupAsync(string backupPath, CancellationToken cancellationToken = default)
    {
        await VerifyBackupAsync(backupPath, cancellationToken);
        Directory.CreateDirectory(backupsDirectory);
        var safetyBackup = Path.Combine(backupsDirectory, $"PreRestore-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.pcbackup");
        await CreateBackupAsync(safetyBackup, cancellationToken);

        var working = CreatePrivateWorkingDirectory("Restore");
        Directory.CreateDirectory(working);
        var stagedDatabase = database.DatabasePath + ".restore-staging";
        var stagedAttachments = attachmentsDirectory + ".restore-staging";
        var previousDatabase = database.DatabasePath + ".pre-restore";
        var previousAttachments = attachmentsDirectory + ".pre-restore";
        var oldDatabaseMoved = false;
        var newDatabaseInstalled = false;
        var oldAttachmentsMoved = false;
        var newAttachmentsInstalled = false;
        try
        {
            ValidateArchiveLimits(backupPath);
            ZipFile.ExtractToDirectory(backupPath, working, overwriteFiles: false);
            var restoredDb = Path.Combine(working, "clinic.db");
            var restoredFiles = Path.Combine(working, "PatientFiles");
            if (!File.Exists(restoredDb) || !Directory.Exists(restoredFiles))
                throw new InvalidDataException("Backup is missing its database or attachment directory.");

            if (File.Exists(stagedDatabase)) File.Delete(stagedDatabase);
            File.Copy(restoredDb, stagedDatabase);
            if (Directory.Exists(stagedAttachments)) Directory.Delete(stagedAttachments, true);
            CopyDirectory(restoredFiles, stagedAttachments);

            database.CheckpointForFileReplacement();
            DeleteSqliteSidecars(database.DatabasePath);
            if (File.Exists(previousDatabase) || Directory.Exists(previousAttachments))
                throw new IOException("A previous restore rollback folder already exists. Review it before retrying.");

            Directory.Move(attachmentsDirectory, previousAttachments);
            oldAttachmentsMoved = true;
            Directory.Move(stagedAttachments, attachmentsDirectory);
            newAttachmentsInstalled = true;

            File.Move(database.DatabasePath, previousDatabase);
            oldDatabaseMoved = true;
            File.Move(stagedDatabase, database.DatabasePath);
            newDatabaseInstalled = true;

            database.Initialize(); // Apply any supported schema migration before declaring restore complete.
            database.VerifyEncryptedDatabase(database.DatabasePath);
            await database.VerifyAttachmentInventoryAsync(database.DatabasePath, attachmentsDirectory, cancellationToken);

            TryDeleteFile(previousDatabase);
            TryDeleteDirectory(previousAttachments);
            return safetyBackup;
        }
        catch (Exception restoreError)
        {
            Exception? rollbackError = null;

            // SQLite may create WAL/SHM/journal sidecars while Initialize or verification
            // opens the newly installed database. They belong to that database and must
            // never be left beside the previous database after rollback.
            if (newDatabaseInstalled)
            {
                try
                {
                    TryDeleteFile(database.DatabasePath);
                    DeleteSqliteSidecars(database.DatabasePath);
                }
                catch (Exception ex)
                {
                    rollbackError = ex;
                }
            }

            // Do not put the old database back while sidecars from the failed database
            // remain: SQLite could replay those pages into the restored database.
            if (rollbackError is null && oldDatabaseMoved && File.Exists(previousDatabase))
            {
                try { File.Move(previousDatabase, database.DatabasePath); }
                catch (Exception ex) { rollbackError = ex; }
            }

            if (newAttachmentsInstalled) TryDeleteDirectory(attachmentsDirectory);
            if (oldAttachmentsMoved && Directory.Exists(previousAttachments))
            {
                try { Directory.Move(previousAttachments, attachmentsDirectory); }
                catch (Exception ex) { rollbackError ??= ex; }
            }

            if (rollbackError is not null)
                throw new AggregateException(
                    "Backup restore failed and rollback was incomplete. Preserve the .pre-restore files for recovery.",
                    restoreError, rollbackError);

            throw;
        }
        finally
        {
            TryDeleteFile(stagedDatabase);
            TryDeleteDirectory(stagedAttachments);
            try { Directory.Delete(working, recursive: true); } catch (IOException) { }
        }
    }

    internal static void DeleteSqliteSidecars(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = databasePath + suffix;
            if (File.Exists(sidecar))
                File.Delete(sidecar);
        }
    }

    private static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } }
    private static void TryDeleteDirectory(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { } }

    private static void ValidateManifestPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains('\\') ||
            relativePath.StartsWith("/", StringComparison.Ordinal) || relativePath.Contains(':'))
            throw new InvalidDataException("Backup manifest contains an invalid path.");

        var segments = relativePath.Split('/');
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
            throw new InvalidDataException("Backup manifest contains a path traversal entry.");

        var allowed = relativePath.Equals("clinic.db", StringComparison.Ordinal) ||
                      relativePath.Equals("recovery-envelope.json", StringComparison.Ordinal) ||
                      (relativePath.StartsWith("PatientFiles/", StringComparison.Ordinal) &&
                       relativePath.EndsWith(".pcatt", StringComparison.OrdinalIgnoreCase));
        if (!allowed)
            throw new InvalidDataException("Backup manifest contains an unexpected file type or location.");
    }

    internal static void ValidateArchiveLimits(string backupPath)
    {
        using var archive = ZipFile.OpenRead(backupPath);
        if (archive.Entries.Count > 10_000)
            throw new InvalidDataException("Backup contains too many entries.");
        long total = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.FullName) || entry.FullName.Contains('\\'))
                throw new InvalidDataException("Backup contains an invalid path.");
            var parts = entry.FullName.Split('/');
            if (entry.FullName.StartsWith('/') || entry.FullName.Contains(':') || parts.Any(x => x == ".." || x == "."))
                throw new InvalidDataException("Backup contains a path traversal entry.");
            if (!names.Add(entry.FullName))
                throw new InvalidDataException("Backup contains duplicate paths.");
            total = checked(total + entry.Length);
            if (total > 4L * 1024 * 1024 * 1024)
                throw new InvalidDataException("Backup uncompressed size exceeds the 4 GB safety limit.");
            if (entry.Length > 1024L * 1024 * 1024)
                throw new InvalidDataException("A backup entry exceeds the 1 GB safety limit.");
        }
    }

    private string CreatePrivateWorkingDirectory(string operation)
    {
        var backupRoot = Path.GetFullPath(backupsDirectory);
        var dataRoot = Directory.GetParent(backupRoot)?.FullName
            ?? throw new InvalidOperationException("Backup directory must be inside a clinic data root.");

        WindowsDataDirectorySecurity.EnsurePrivateDirectory(dataRoot);
        var stagingRoot = Path.Combine(dataRoot, ".staging");
        WindowsDataDirectorySecurity.EnsurePrivateDirectory(stagingRoot);

        var working = Path.Combine(stagingRoot, operation + "-" + Guid.NewGuid().ToString("N"));
        WindowsDataDirectorySecurity.EnsurePrivateDirectory(working);
        return working;
    }

    private void RecordBackup(string destination, long size, string hash)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO BackupHistory(BackupId,CreatedAt,Destination,Result,SizeBytes,Sha256,SchemaVersion) VALUES($id,$at,$destination,'Created',$size,$sha,$schema);";
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$destination", destination);
        command.Parameters.AddWithValue("$size", size);
        command.Parameters.AddWithValue("$sha", hash);
        command.Parameters.AddWithValue("$schema", database.GetEncryptedDatabaseSchemaVersion(database.DatabasePath));
        command.ExecuteNonQuery();
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            if (!string.Equals(Path.GetExtension(file), ".pcatt", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Backup stopped: an attachment in the protected folder is not in the encrypted .pcatt format.");
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }
}
