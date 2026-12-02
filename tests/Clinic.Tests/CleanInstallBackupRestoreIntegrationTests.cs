using System.Security.Cryptography;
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

            using (var sourceDatabase = new SqlCipherDatabase(sourcePaths.DatabasePath, sourceKey))
            {
                sourceDatabase.Initialize();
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
}
