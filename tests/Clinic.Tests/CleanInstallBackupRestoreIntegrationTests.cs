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

public sealed class CleanInstallBackupRestoreIntegrationTests
{
    [Fact]
    public async Task EncryptedBackupCanBeRestoredOnNewWindowsProfileWithRotatedRecoveryCode()
    {
        SqlCipherNativeProvider.Initialize();

        var sourceRoot = Path.Combine(Path.GetTempPath(), "ClinicBackupIntegration", Guid.NewGuid().ToString("N"));
        var destinationRoot = Path.Combine(Path.GetTempPath(), "ClinicBackupIntegration", Guid.NewGuid().ToString("N"));
        var archiveRoot = Path.Combine(Path.GetTempPath(), "ClinicBackupIntegration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(archiveRoot);
        var archivePath = Path.Combine(archiveRoot, "clinic-portable.pcbackup");

        byte[]? sourceKey = null;
        byte[]? restoredKey = null;
        byte[]? unlockedKey = null;
        try
        {
            var sourcePaths = new ClinicPaths(sourceRoot);
            var sourceSecurity = new SecurityBootstrap(sourcePaths);
            string oldRecoveryCode;
            using (var setup = sourceSecurity.PrepareFirstRun("Clinic-Test-Password-2026"))
            {
                oldRecoveryCode = setup.Result.RecoveryCode;
                sourceKey = setup.Result.DatabaseKey.ToArray();
                sourceSecurity.CommitFirstRun(setup);
            }

            Guid patientId;
            Guid attachmentId;
            var attachmentContent = Encoding.ASCII.GetBytes(
                "%PDF-1.4\nSynthetic portable attachment for clean-install restore test\n%%EOF");
            using (var sourceDatabase = new SqlCipherDatabase(sourcePaths.DatabasePath, sourceKey))
            {
                sourceDatabase.Initialize();
                var patientRepository = new SqlitePatientRepository(sourceDatabase);
                var patient = patientRepository.Create(new PatientDraft(
                    "Synthetic Clean Install Patient", null, null, null, null, null, null));
                patientId = patient.PatientId;

                var attachmentRepository = new SqliteAttachmentRepository(sourceDatabase, sourcePaths.PatientFilesPath);
                PatientAttachment attachment;
                await using (var source = new MemoryStream(attachmentContent))
                    attachment = await attachmentRepository.AddForPatientAsync(
                        patientId, "portable-consent.pdf", source);
                attachmentId = attachment.AttachmentId;

                // Simulate a supported v1 database snapshot. The manifest must record the
                // database's real schema marker, and clean-install restore must migrate the staged
                // copy to the current schema before committing the new profile.
                using (var migrationSource = sourceDatabase.OpenConnection())
                using (var migrationCommand = migrationSource.CreateCommand())
                {
                    migrationCommand.CommandText = "UPDATE SchemaInfo SET Version=1 WHERE Id=1;";
                    Assert.Equal(1, migrationCommand.ExecuteNonQuery());
                }
                sourceDatabase.CheckpointForFileReplacement();

                var backup = new BackupService(
                    sourceDatabase,
                    sourcePaths.PatientFilesPath,
                    sourcePaths.RecoveryEnvelopePath,
                    sourcePaths.BackupsPath);
                await backup.CreateBackupAsync(archivePath);
                await backup.VerifyBackupAsync(archivePath);
            }

            var destinationPaths = new ClinicPaths(destinationRoot);
            var destinationSecurity = new SecurityBootstrap(destinationPaths);
            var restoreService = new CleanInstallBackupRestoreService(destinationPaths, destinationSecurity);

            using var pending = await restoreService.PrepareAsync(
                archivePath,
                oldRecoveryCode,
                "New-Device-Password-2026");

            var newRecoveryCode = pending.NewRecoveryCode;
            Assert.NotEqual(oldRecoveryCode, newRecoveryCode);
            restoredKey = await restoreService.CommitAsync(pending, newRecoveryCode[^8..]);

            Assert.True(destinationSecurity.IsConfigured);
            unlockedKey = destinationSecurity.VerifyAndUnlock("New-Device-Password-2026");
            Assert.Equal(sourceKey, restoredKey);
            Assert.Equal(sourceKey, unlockedKey);

            using var restoredDatabase = new SqlCipherDatabase(destinationPaths.DatabasePath, restoredKey);
            restoredDatabase.VerifyEncryptedDatabase(destinationPaths.DatabasePath);
            Assert.Equal(2, restoredDatabase.GetEncryptedDatabaseSchemaVersion(destinationPaths.DatabasePath));

            // The destination profile has a different absolute root. Attachment lookup must
            // resolve by AttachmentId under the destination's PatientFiles directory.
            var restoredAttachmentRepository = new SqliteAttachmentRepository(
                restoredDatabase, destinationPaths.PatientFilesPath);
            var restoredAttachments = restoredAttachmentRepository.ListForPatient(patientId);
            var restoredAttachment = Assert.Single(restoredAttachments);
            Assert.Equal(attachmentId, restoredAttachment.AttachmentId);
            var restoredContent = await restoredAttachmentRepository.ReadForPatientAsync(
                patientId, attachmentId);
            try
            {
                Assert.Equal(attachmentContent, restoredContent.Content);
                Assert.Equal("portable-consent.pdf", restoredContent.Attachment.DisplayName);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(restoredContent.Content);
                CryptographicOperations.ZeroMemory(attachmentContent);
            }

            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                using var invalid = destinationSecurity.PrepareRecoveryAndResetPassword(
                    oldRecoveryCode,
                    "Invalid-Old-Recovery-Password-2026");
            });

            using var rotated = destinationSecurity.PrepareRecoveryAndResetPassword(
                newRecoveryCode,
                "Rotated-Device-Password-2026");
            Assert.Equal(sourceKey, rotated.Result.DatabaseKey);
        }
        finally
        {
            if (sourceKey is not null) CryptographicOperations.ZeroMemory(sourceKey);
            if (restoredKey is not null) CryptographicOperations.ZeroMemory(restoredKey);
            if (unlockedKey is not null) CryptographicOperations.ZeroMemory(unlockedKey);
            try { Directory.Delete(sourceRoot, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destinationRoot, recursive: true); } catch (IOException) { }
            try { Directory.Delete(archiveRoot, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task CleanInstallRestoreRejectsManifestSchemaMismatchBeforeCommittingSecurityState()
    {
        SqlCipherNativeProvider.Initialize();

        var sourceRoot = Path.Combine(Path.GetTempPath(), "ClinicCleanRestoreSchema", Guid.NewGuid().ToString("N"));
        var destinationRoot = Path.Combine(Path.GetTempPath(), "ClinicCleanRestoreSchema", Guid.NewGuid().ToString("N"));
        var archiveRoot = Path.Combine(Path.GetTempPath(), "ClinicCleanRestoreSchema", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(archiveRoot);
        var validBackup = Path.Combine(archiveRoot, "valid.pcbackup");
        var tamperedBackup = Path.Combine(archiveRoot, "schema-mismatch.pcbackup");
        byte[]? sourceKey = null;
        string? recoveryCode = null;
        try
        {
            var sourcePaths = new ClinicPaths(sourceRoot);
            var sourceSecurity = new SecurityBootstrap(sourcePaths);
            using (var setup = sourceSecurity.PrepareFirstRun("Clinic-Clean-Restore-Schema-Password-2026"))
            {
                sourceKey = setup.Result.DatabaseKey.ToArray();
                recoveryCode = setup.Result.RecoveryCode;
                sourceSecurity.CommitFirstRun(setup);
            }

            using (var sourceDatabase = new SqlCipherDatabase(sourcePaths.DatabasePath, sourceKey))
            {
                sourceDatabase.Initialize();
                var backup = new BackupService(
                    sourceDatabase,
                    sourcePaths.PatientFilesPath,
                    sourcePaths.RecoveryEnvelopePath,
                    sourcePaths.BackupsPath);
                await backup.CreateBackupAsync(validBackup);
            }

            var tamperRoot = Path.Combine(archiveRoot, "tampered");
            ZipFile.ExtractToDirectory(validBackup, tamperRoot);
            var databasePath = Path.Combine(tamperRoot, "clinic.db");
            using (var tamperedDatabase = new SqlCipherDatabase(databasePath, sourceKey))
            using (var connection = tamperedDatabase.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE SchemaInfo SET Version=1 WHERE Id=1;";
                Assert.Equal(1, command.ExecuteNonQuery());
            }
            using (var tamperedDatabase = new SqlCipherDatabase(databasePath, sourceKey))
                tamperedDatabase.CheckpointForFileReplacement();

            foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            {
                var sidecar = databasePath + suffix;
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }

            var manifestPath = Path.Combine(tamperRoot, "manifest.json");
            var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath))
                ?? throw new InvalidDataException("Synthetic backup manifest could not be loaded.");
            var databaseInfo = new FileInfo(databasePath);
            var databaseHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(databasePath)));
            var files = manifest.Files.Select(entry => entry.RelativePath == "clinic.db"
                ? entry with { SizeBytes = databaseInfo.Length, Sha256 = databaseHash }
                : entry).ToList();
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest with { Files = files }));
            ZipFile.CreateFromDirectory(tamperRoot, tamperedBackup, CompressionLevel.NoCompression, includeBaseDirectory: false);

            var destinationPaths = new ClinicPaths(destinationRoot);
            var destinationSecurity = new SecurityBootstrap(destinationPaths);
            var restore = new CleanInstallBackupRestoreService(destinationPaths, destinationSecurity);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                restore.PrepareAsync(tamperedBackup, recoveryCode!, "New-Device-Schema-Password-2026"));

            Assert.False(destinationSecurity.IsConfigured);
            Assert.False(File.Exists(destinationPaths.DatabasePath));
            Assert.False(File.Exists(destinationPaths.SecurityStatePath));
        }
        finally
        {
            if (sourceKey is not null) CryptographicOperations.ZeroMemory(sourceKey);
            try { Directory.Delete(sourceRoot, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destinationRoot, recursive: true); } catch (IOException) { }
            try { Directory.Delete(archiveRoot, recursive: true); } catch (IOException) { }
        }
    }
}
