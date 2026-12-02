using System.Security.Cryptography;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Security;
using Xunit;

namespace Clinic.Tests;

public sealed class CleanInstallRecoveryTests
{
    [Fact]
    public void NewDeviceRestoreRewrapsDatabaseKeyAndRotatesRecoveryCode()
    {
        var sourceRoot = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var destinationRoot = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        byte[]? sourceKey = null;
        byte[]? destinationKey = null;

        try
        {
            var sourcePaths = new ClinicPaths(sourceRoot);
            var sourceSecurity = new SecurityBootstrap(sourcePaths);
            string originalRecoveryCode;
            using (var firstRun = sourceSecurity.PrepareFirstRun("Clinic-Test-Password-2026"))
            {
                originalRecoveryCode = firstRun.Result.RecoveryCode;
                sourceKey = firstRun.Result.DatabaseKey.ToArray();
                sourceSecurity.CommitFirstRun(firstRun);
            }

            var recoveryEnvelope = File.ReadAllText(sourcePaths.RecoveryEnvelopePath);
            var destinationPaths = new ClinicPaths(destinationRoot);
            var destinationSecurity = new SecurityBootstrap(destinationPaths);
            Assert.False(destinationSecurity.IsConfigured);

            using var restore = destinationSecurity.PrepareNewDeviceRestore(
                recoveryEnvelope,
                originalRecoveryCode,
                "New-Device-Password-2026");
            Assert.NotEqual(originalRecoveryCode, restore.Result.RecoveryCode);
            Assert.Equal(sourceKey, restore.Result.DatabaseKey);

            destinationSecurity.CommitNewDeviceRestore(restore);
            Assert.True(destinationSecurity.IsConfigured);

            destinationKey = destinationSecurity.VerifyAndUnlock("New-Device-Password-2026");
            Assert.Equal(sourceKey, destinationKey);
            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                using var invalid = destinationSecurity.PrepareRecoveryAndResetPassword(
                    originalRecoveryCode,
                    "Another-Device-Password-2026");
            });

            using var rotated = destinationSecurity.PrepareRecoveryAndResetPassword(
                restore.Result.RecoveryCode,
                "Rotated-Device-Password-2026");
            Assert.Equal(sourceKey, rotated.Result.DatabaseKey);
        }
        finally
        {
            if (sourceKey is not null) CryptographicOperations.ZeroMemory(sourceKey);
            if (destinationKey is not null) CryptographicOperations.ZeroMemory(destinationKey);
            try { Directory.Delete(sourceRoot, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destinationRoot, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void NewDeviceRestoreCannotOverwriteConfiguredProfile()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicTests", Guid.NewGuid().ToString("N"));
        var paths = new ClinicPaths(root);
        var security = new SecurityBootstrap(paths);
        try
        {
            using var setup = security.PrepareFirstRun("Clinic-Test-Password-2026");
            security.CommitFirstRun(setup);

            Assert.Throws<InvalidOperationException>(() =>
                security.PrepareNewDeviceRestore(
                    "{\"Version\":1}",
                    new string('A', 64),
                    "New-Device-Password-2026"));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
