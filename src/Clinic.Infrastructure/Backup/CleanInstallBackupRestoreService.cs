using System.Security.Cryptography;
using System.Text;
using System.IO.Compression;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;

namespace Clinic.Infrastructure.Backup;

/// <summary>
/// Two-phase clean-install restore. The backup is fully checked with the recovery-derived key
/// before the clinic database/files are installed. No configured profile or existing clinic data
/// may be overwritten.
/// </summary>
public sealed class CleanInstallBackupRestoreService
{
    private readonly ClinicPaths _paths;
    private readonly SecurityBootstrap _security;
    private readonly string? _sqlCipherLicense;
    private readonly object _ownerToken = new();

    public CleanInstallBackupRestoreService(
        ClinicPaths paths,
        SecurityBootstrap security,
        string? sqlCipherLicense = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _security = security ?? throw new ArgumentNullException(nameof(security));
        _sqlCipherLicense = string.IsNullOrWhiteSpace(sqlCipherLicense) ? null : sqlCipherLicense.Trim();
    }

    public async Task<PendingCleanInstallRestore> PrepareAsync(
        string backupPath,
        string recoveryCode,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (_security.IsConfigured)
            throw new InvalidOperationException("This Windows profile already contains a configured clinic. Restore cannot overwrite it.");
        EnsureEmptyInstallTarget();

        var archivePath = Path.GetFullPath(backupPath);
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Backup file was not found.", archivePath);

        var stagingRoot = Path.Combine(_paths.RootPath, ".restore-" + Guid.NewGuid().ToString("N"));
        PendingSecurityChange? securityChange = null;
        try
        {
            BackupService.ValidateArchiveLimits(archivePath);
            Directory.CreateDirectory(stagingRoot);
            WindowsDataDirectorySecurity.EnsurePrivateDirectory(stagingRoot);
            ZipFile.ExtractToDirectory(archivePath, stagingRoot, overwriteFiles: false);

            var stagedDatabase = Path.Combine(stagingRoot, "clinic.db");
            var stagedRecoveryEnvelope = Path.Combine(stagingRoot, "recovery-envelope.json");
            var stagedAttachments = Path.Combine(stagingRoot, "PatientFiles");
            if (!File.Exists(stagedDatabase) || !File.Exists(stagedRecoveryEnvelope))
                throw new InvalidDataException("Backup must contain a database and a recovery envelope.");

            var envelopeInfo = new FileInfo(stagedRecoveryEnvelope);
            if (envelopeInfo.Length is <= 0 or > 64 * 1024)
                throw new InvalidDataException("Backup recovery envelope size is invalid.");
            var envelopeJson = await File.ReadAllTextAsync(stagedRecoveryEnvelope, Encoding.UTF8, cancellationToken);
            Directory.CreateDirectory(stagedAttachments);

            securityChange = _security.PrepareNewDeviceRestore(envelopeJson, recoveryCode, newPassword);

            // Verify the archive manifest, exact file set, sizes, hashes, SQLCipher authentication,
            // database integrity, foreign keys, and every encrypted attachment before installation.
            using (var verifierDatabase = new SqlCipherDatabase(
                       _paths.DatabasePath, securityChange.Result.DatabaseKey, _sqlCipherLicense))
            {
                var verifier = new BackupService(
                    verifierDatabase,
                    stagedAttachments,
                    stagedRecoveryEnvelope,
                    _paths.BackupsPath);
                var manifest = await verifier.VerifyBackupAsync(archivePath, recoveryCode, cancellationToken);

                var archivedSchemaVersion = verifierDatabase.GetEncryptedDatabaseSchemaVersion(stagedDatabase);
                if (archivedSchemaVersion != manifest.DatabaseSchemaVersion)
                    throw new InvalidDataException(
                        $"Backup manifest schema version {manifest.DatabaseSchemaVersion} does not match the staged database schema version {archivedSchemaVersion}.");

                // Migrate only the staged database. The live profile remains untouched until the
                // migration, SQLCipher integrity, foreign keys, and attachment index all pass.
                using var stagedDatabaseVerifier = new SqlCipherDatabase(
                    stagedDatabase, securityChange.Result.DatabaseKey, _sqlCipherLicense);
                stagedDatabaseVerifier.Initialize();
                stagedDatabaseVerifier.VerifyEncryptedDatabase(stagedDatabase);
                await stagedDatabaseVerifier.VerifyAttachmentInventoryAsync(stagedDatabase, stagedAttachments, cancellationToken);
                stagedDatabaseVerifier.CheckpointForFileReplacement();
                BackupService.DeleteSqliteSidecars(stagedDatabase);
            }

            EnsureEmptyInstallTarget();
            var pending = new PendingCleanInstallRestore(
                _ownerToken,
                archivePath,
                stagingRoot,
                stagedDatabase,
                stagedAttachments,
                securityChange);
            securityChange = null;
            return pending;
        }
        catch
        {
            securityChange?.Dispose();
            TryDeleteDirectory(stagingRoot);
            throw;
        }
    }

    public async Task<byte[]> CommitAsync(
        PendingCleanInstallRestore pending,
        string recoveryCodeConfirmation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        pending.EnsurePending();
        if (!ReferenceEquals(pending.OwnerToken, _ownerToken))
            throw new InvalidOperationException("This restore was not prepared by this service.");

        var expectedConfirmation = pending.SecurityChange.Result.RecoveryCode[^8..];
        if (!string.Equals(recoveryCodeConfirmation?.Trim(), expectedConfirmation, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Recovery-code confirmation does not match.");

        if (_security.IsConfigured)
            throw new InvalidOperationException("A clinic profile was configured while restore was pending. Nothing was replaced.");
        EnsureEmptyInstallTarget();

        var databaseKey = pending.SecurityChange.Result.DatabaseKey.ToArray();
        var emptyAttachmentsBackup = Path.Combine(pending.StagingRoot, "PatientFiles.empty");
        var attachmentsMoved = false;
        var databaseMoved = false;
        var committed = false;

        try
        {
            using (var verifierDatabase = new SqlCipherDatabase(
                       _paths.DatabasePath, databaseKey, _sqlCipherLicense))
            {
                var verifier = new BackupService(
                    verifierDatabase,
                    pending.StagedAttachments,
                    Path.Combine(pending.StagingRoot, "recovery-envelope.json"),
                    _paths.BackupsPath);
                var manifest = await verifier.VerifyBackupAsync(pending.ArchivePath, cancellationToken);
                var stagedSchemaVersion = verifierDatabase.GetEncryptedDatabaseSchemaVersion(pending.StagedDatabase);
                if (stagedSchemaVersion != ClinicSchema.Version)
                    throw new InvalidDataException(
                        $"Staged database schema version {stagedSchemaVersion} was not migrated to the current version {ClinicSchema.Version}.");
                if (manifest.DatabaseSchemaVersion < 1 || manifest.DatabaseSchemaVersion > ClinicSchema.Version)
                    throw new InvalidDataException("Backup manifest declares an unsupported database schema version.");
                using (var stagedVerifier = new SqlCipherDatabase(
                           pending.StagedDatabase, databaseKey, _sqlCipherLicense))
                {
                    stagedVerifier.VerifyEncryptedDatabase(pending.StagedDatabase);
                    await stagedVerifier.VerifyAttachmentInventoryAsync(pending.StagedDatabase, pending.StagedAttachments, cancellationToken);
                    stagedVerifier.CheckpointForFileReplacement();
                }
                BackupService.DeleteSqliteSidecars(pending.StagedDatabase);
            }

            // Both target paths are on the same volume. Renames are used instead of merge/copy,
            // so a partially restored attachment directory is never exposed as a completed restore.
            Directory.Move(_paths.PatientFilesPath, emptyAttachmentsBackup);
            attachmentsMoved = true;
            Directory.Move(pending.StagedAttachments, _paths.PatientFilesPath);

            File.Move(pending.StagedDatabase, _paths.DatabasePath);
            databaseMoved = true;

            using (var finalVerifier = new SqlCipherDatabase(_paths.DatabasePath, databaseKey, _sqlCipherLicense))
            {
                finalVerifier.VerifyEncryptedDatabase(_paths.DatabasePath);
                await finalVerifier.VerifyAttachmentInventoryAsync(_paths.DatabasePath, _paths.PatientFilesPath, cancellationToken);
            }

            // The new DPAPI-protected key, new password verifier, and rotated recovery envelope
            // are persisted only after the restored database and attachments pass verification.
            _security.CommitNewDeviceRestore(pending.SecurityChange);

            committed = true;
            pending.MarkCommitted();
            var result = databaseKey.ToArray();
            pending.Dispose();
            TryDeleteDirectory(pending.StagingRoot);
            return result;
        }
        catch (Exception restoreError)
        {
            // If the security-state file exists, the commit point has been crossed; keep the
            // matching database/files in place rather than leaving a valid state without its data.
            // Before that point, attempt every rollback action independently so one failed move
            // cannot prevent the remaining data from being returned or preserved for recovery.
            if (!_security.IsConfigured)
            {
                var rollbackErrors = new List<Exception>();

                if (databaseMoved && File.Exists(_paths.DatabasePath))
                {
                    try { File.Move(_paths.DatabasePath, pending.StagedDatabase); }
                    catch (Exception ex) { rollbackErrors.Add(ex); }
                }

                if (Directory.Exists(_paths.PatientFilesPath) && attachmentsMoved)
                {
                    try { Directory.Move(_paths.PatientFilesPath, pending.StagedAttachments); }
                    catch (Exception ex) { rollbackErrors.Add(ex); }
                }

                if (attachmentsMoved && Directory.Exists(emptyAttachmentsBackup))
                {
                    try { Directory.Move(emptyAttachmentsBackup, _paths.PatientFilesPath); }
                    catch (Exception ex) { rollbackErrors.Add(ex); }
                }

                if (rollbackErrors.Count > 0)
                    throw new AggregateException(
                        "Clean-install restore failed and rollback was incomplete. Preserve the staging directory and PatientFiles.empty material for manual recovery.",
                        new[] { restoreError }.Concat(rollbackErrors));
            }

            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(databaseKey);
            if (!committed && !_security.IsConfigured)
            {
                // Keep the staged archive available for retry; only remove files moved into the live path.
            }
        }
    }

    private void EnsureEmptyInstallTarget()
    {
        if (_security.IsConfigured || File.Exists(_paths.SecurityStatePath) ||
            File.Exists(_paths.RecoveryEnvelopePath) || File.Exists(_paths.DatabasePath))
            throw new IOException("A configured profile or existing clinic database was found. Restore will not overwrite it.");

        if (Directory.Exists(_paths.PatientFilesPath) &&
            Directory.EnumerateFileSystemEntries(_paths.PatientFilesPath).Any())
            throw new IOException("Existing patient files were found. Restore will not merge or overwrite them.");
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (IOException) { }
    }
}

/// <summary>
/// Staged new-device restore awaiting the user confirmation of the newly generated recovery code.
/// Disposing the object clears key material and removes the staged extraction.
/// </summary>
public sealed class PendingCleanInstallRestore : IDisposable
{
    private bool _disposed;
    private bool _committed;

    internal object OwnerToken { get; }
    internal string ArchivePath { get; }
    internal string StagingRoot { get; }
    internal string StagedDatabase { get; }
    internal string StagedAttachments { get; }
    internal PendingSecurityChange SecurityChange { get; }

    public string NewRecoveryCode => SecurityChange.Result.RecoveryCode;

    internal PendingCleanInstallRestore(
        object ownerToken,
        string archivePath,
        string stagingRoot,
        string stagedDatabase,
        string stagedAttachments,
        PendingSecurityChange securityChange)
    {
        OwnerToken = ownerToken;
        ArchivePath = archivePath;
        StagingRoot = stagingRoot;
        StagedDatabase = stagedDatabase;
        StagedAttachments = stagedAttachments;
        SecurityChange = securityChange;
    }

    internal void EnsurePending()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_committed) throw new InvalidOperationException("This restore has already been committed.");
        SecurityChange.EnsurePending();
        if (!Directory.Exists(StagingRoot) || !File.Exists(StagedDatabase) || !Directory.Exists(StagedAttachments))
            throw new InvalidOperationException("The staged backup is no longer available.");
    }

    internal void MarkCommitted()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_committed) throw new InvalidOperationException("This restore has already been committed.");
        _committed = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        SecurityChange.Dispose();
        try { if (Directory.Exists(StagingRoot)) Directory.Delete(StagingRoot, recursive: true); } catch (IOException) { }
        _disposed = true;
    }
}
