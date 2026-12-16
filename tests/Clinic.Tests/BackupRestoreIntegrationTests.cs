using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Clinic.Domain.Models;
using Clinic.Infrastructure.Backup;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;
using Xunit;

namespace Clinic.Tests;

public sealed class BackupRestoreIntegrationTests
{
    [Fact]
    public async Task SameInstallRestoreReturnsDatabaseAndEncryptedAttachmentsToBackupState()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicBackupRestore", Guid.NewGuid().ToString("N"));
        byte[]? databaseKey = null;
        string? recoveryCode = null;
        try
        {
            var paths = new ClinicPaths(root);
            var security = new SecurityBootstrap(paths);
            using (var setup = security.PrepareFirstRun("Clinic-Backup-Integration-Password-2026"))
            {
                databaseKey = setup.Result.DatabaseKey.ToArray();
                recoveryCode = setup.Result.RecoveryCode;
                security.CommitFirstRun(setup);
            }

            using var database = new SqlCipherDatabase(paths.DatabasePath, databaseKey);
            database.Initialize();
            var patients = new SqlitePatientRepository(database);
            var patient = patients.Create(new PatientDraft("Synthetic Patient Before Restore", null, null, null, null, null, null));

            var attachmentRepository = new SqliteAttachmentRepository(database, paths.PatientFilesPath);
            var pdf = Encoding.ASCII.GetBytes("%PDF-1.4\nSynthetic encrypted attachment for automated restore test\n%%EOF");
            PatientAttachment attachment;
            await using (var source = new MemoryStream(pdf))
                attachment = await attachmentRepository.AddForPatientAsync(patient.PatientId, "synthetic-consent.pdf", source);

            var backups = new BackupService(database, paths.PatientFilesPath, paths.RecoveryEnvelopePath, paths.BackupsPath);
            var backupPath = Path.Combine(paths.BackupsPath, "restore-test.pcbackup");
            await backups.CreateBackupAsync(backupPath);
            await backups.VerifyBackupAsync(backupPath);
            await backups.VerifyBackupAsync(backupPath, recoveryCode);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => backups.VerifyBackupAsync(backupPath, new string('0', 64)));

            patients.Update(patient.PatientId, new PatientDraft("Synthetic Patient After Backup", null, null, null, null, null, null));
            await using (var extra = new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.4\nExtra file after backup\n%%EOF")))
                await attachmentRepository.AddForPatientAsync(patient.PatientId, "extra-after-backup.pdf", extra);

            await backups.RestoreBackupAsync(backupPath);

            Assert.Equal("Synthetic Patient Before Restore", patients.Get(patient.PatientId)?.FullName);
            var restoredAttachments = attachmentRepository.ListForPatient(patient.PatientId);
            var restoredAttachment = Assert.Single(restoredAttachments);
            Assert.Equal(attachment.AttachmentId, restoredAttachment.AttachmentId);
            var read = await attachmentRepository.ReadForPatientAsync(patient.PatientId, restoredAttachment.AttachmentId);
            try
            {
                Assert.Equal(pdf, read.Content);
                Assert.Equal("synthetic-consent.pdf", read.Attachment.DisplayName);
            }
            finally { CryptographicOperations.ZeroMemory(read.Content); }

            database.VerifyEncryptedDatabase(paths.DatabasePath);
        }
        finally
        {
            if (databaseKey is not null) CryptographicOperations.ZeroMemory(databaseKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
    [Fact]
    public void RestoreRollbackCleanupRemovesAllSqliteSidecars()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicRestoreRollback", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "clinic.db");
        try
        {
            File.WriteAllText(databasePath, "database");
            foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
                File.WriteAllText(databasePath + suffix, "stale sidecar");

            BackupService.DeleteSqliteSidecars(databasePath);

            Assert.True(File.Exists(databasePath));
            Assert.All(new[] { "-wal", "-shm", "-journal" },
                suffix => Assert.False(File.Exists(databasePath + suffix)));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task FailedRestoreWithUnsupportedSchemaRestoresPreviousDatabaseWithoutStaleSidecars()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicRestoreRollback", Guid.NewGuid().ToString("N"));
        var tamperRoot = Path.Combine(Path.GetTempPath(), "ClinicRestoreRollback", Guid.NewGuid().ToString("N"));
        byte[]? databaseKey = null;
        try
        {
            var paths = new ClinicPaths(root);
            var security = new SecurityBootstrap(paths);
            using (var setup = security.PrepareFirstRun("Clinic-Restore-Rollback-Password-2026"))
            {
                databaseKey = setup.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(setup);
            }

            using var database = new SqlCipherDatabase(paths.DatabasePath, databaseKey);
            database.Initialize();
            var patients = new SqlitePatientRepository(database);
            var patient = patients.Create(new PatientDraft("Patient Before Failed Restore", null, null, null, null, null, null));
            var backups = new BackupService(database, paths.PatientFilesPath, paths.RecoveryEnvelopePath, paths.BackupsPath);
            var validBackup = Path.Combine(paths.BackupsPath, "rollback-source.pcbackup");
            await backups.CreateBackupAsync(validBackup);

            Directory.CreateDirectory(tamperRoot);
            ZipFile.ExtractToDirectory(validBackup, tamperRoot);
            var tamperedDatabasePath = Path.Combine(tamperRoot, "clinic.db");
            using (var tamperedDatabase = new SqlCipherDatabase(tamperedDatabasePath, databaseKey))
            {
                using var connection = tamperedDatabase.OpenConnection();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE SchemaInfo SET Version=999 WHERE Id=1;";
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            using (var tamperedDatabase = new SqlCipherDatabase(tamperedDatabasePath, databaseKey))
                tamperedDatabase.CheckpointForFileReplacement();

            foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            {
                var sidecar = tamperedDatabasePath + suffix;
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }

            var manifestPath = Path.Combine(tamperRoot, "manifest.json");
            var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath))
                ?? throw new InvalidDataException("Synthetic backup manifest could not be loaded.");
            var dbInfo = new FileInfo(tamperedDatabasePath);
            var dbHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(tamperedDatabasePath)));
            var updatedEntries = manifest.Files.Select(entry => entry.RelativePath == "clinic.db"
                ? entry with { SizeBytes = dbInfo.Length, Sha256 = dbHash }
                : entry).ToList();
            var updatedManifest = manifest with { Files = updatedEntries };
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(updatedManifest));

            var invalidBackup = Path.Combine(paths.BackupsPath, "unsupported-schema.pcbackup");
            ZipFile.CreateFromDirectory(tamperRoot, invalidBackup, CompressionLevel.NoCompression, includeBaseDirectory: false);

            await Assert.ThrowsAsync<InvalidDataException>(() => backups.RestoreBackupAsync(invalidBackup));

            Assert.Equal("Patient Before Failed Restore", patients.Get(patient.PatientId)?.FullName);
            Assert.False(File.Exists(paths.DatabasePath + "-wal"));
            Assert.False(File.Exists(paths.DatabasePath + "-shm"));
            Assert.False(File.Exists(paths.DatabasePath + "-journal"));
            database.VerifyEncryptedDatabase(paths.DatabasePath);
        }
        finally
        {
            if (databaseKey is not null) CryptographicOperations.ZeroMemory(databaseKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            try { Directory.Delete(tamperRoot, recursive: true); } catch (IOException) { }
        }
    }


    [Fact]
    public async Task BackupVerificationRejectsMissingAttachmentStillReferencedByDatabase()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicBackupInventory", Guid.NewGuid().ToString("N"));
        var tamperRoot = Path.Combine(Path.GetTempPath(), "ClinicBackupInventory", Guid.NewGuid().ToString("N"));
        byte[]? databaseKey = null;
        try
        {
            var paths = new ClinicPaths(root);
            var security = new SecurityBootstrap(paths);
            using (var setup = security.PrepareFirstRun("Clinic-Backup-Inventory-Password-2026"))
            {
                databaseKey = setup.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(setup);
            }

            using var database = new SqlCipherDatabase(paths.DatabasePath, databaseKey);
            database.Initialize();
            var patient = new SqlitePatientRepository(database).Create(
                new PatientDraft("Synthetic Attachment Inventory Patient", null, null, null, null, null, null));
            var attachments = new SqliteAttachmentRepository(database, paths.PatientFilesPath);
            await using (var source = new MemoryStream(Encoding.ASCII.GetBytes(
                "%PDF-1.4\nSynthetic attachment inventory test\n%%EOF")))
            {
                await attachments.AddForPatientAsync(patient.PatientId, "inventory.pdf", source);
            }

            var backups = new BackupService(database, paths.PatientFilesPath, paths.RecoveryEnvelopePath, paths.BackupsPath);
            var validBackup = Path.Combine(paths.BackupsPath, "inventory-valid.pcbackup");
            await backups.CreateBackupAsync(validBackup);

            Directory.CreateDirectory(tamperRoot);
            ZipFile.ExtractToDirectory(validBackup, tamperRoot);
            var archivedAttachments = Path.Combine(tamperRoot, "PatientFiles");
            foreach (var file in Directory.EnumerateFiles(archivedAttachments, "*.pcatt", SearchOption.AllDirectories))
                File.Delete(file);

            var manifestPath = Path.Combine(tamperRoot, "manifest.json");
            var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath))
                ?? throw new InvalidDataException("Synthetic backup manifest could not be loaded.");
            var retainedFiles = manifest.Files
                .Where(entry => !entry.RelativePath.StartsWith("PatientFiles/", StringComparison.Ordinal))
                .ToList();
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest with { Files = retainedFiles }));

            var invalidBackup = Path.Combine(paths.BackupsPath, "inventory-missing-attachment.pcbackup");
            ZipFile.CreateFromDirectory(tamperRoot, invalidBackup, CompressionLevel.NoCompression, includeBaseDirectory: false);

            await Assert.ThrowsAsync<InvalidDataException>(() => backups.VerifyBackupAsync(invalidBackup));
        }
        finally
        {
            if (databaseKey is not null) CryptographicOperations.ZeroMemory(databaseKey);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            try { Directory.Delete(tamperRoot, recursive: true); } catch (IOException) { }
        }
    }
}
