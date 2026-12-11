using System.Security.Cryptography;
using System.Text;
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

}
