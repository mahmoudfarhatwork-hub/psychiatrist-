using Clinic.Infrastructure.Backup;
using Clinic.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Clinic.Tests;

public sealed class AutomaticBackupServiceTests
{
    [Theory]
    [InlineData(11, true)]  // SQLITE_CORRUPT
    [InlineData(26, true)]  // SQLITE_NOTADB
    [InlineData(5, false)]  // SQLITE_BUSY
    [InlineData(6, false)]  // SQLITE_LOCKED
    [InlineData(10, false)] // SQLITE_IOERR
    public void ExistingDailyBackupIsOnlyDiscardedForConfirmedDatabaseCorruption(int errorCode, bool expected)
    {
        var exception = new SqliteException("Synthetic SQLite result.", errorCode, errorCode);

        Assert.Equal(expected, AutomaticBackupService.IsInvalidBackupException(exception));
    }

    [Fact]
    public void ExistingDailyBackupValidationDoesNotTreatTransientIoAsCorruption()
    {
        Assert.True(AutomaticBackupService.IsInvalidBackupException(new InvalidDataException("Invalid archive.")));
        Assert.True(AutomaticBackupService.IsInvalidBackupException(new System.Text.Json.JsonException("Invalid manifest.")));
        Assert.False(AutomaticBackupService.IsInvalidBackupException(new IOException("Temporary storage error.")));
    }

    [Fact]
    public void RetentionRemovesOnlyExpiredAppManagedDailyBackups()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicAutoBackupTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var expiredAutomatic = Path.Combine(root, "Automatic-20261101.pcbackup");
            var retainedAutomatic = Path.Combine(root, "Automatic-20261104.pcbackup");
            var recentAutomatic = Path.Combine(root, "Automatic-20261203.pcbackup");
            var manualBackup = Path.Combine(root, "ClinicBackup-20261101.pcbackup");
            var malformedAutomatic = Path.Combine(root, "Automatic-not-a-date.pcbackup");

            foreach (var path in new[] { expiredAutomatic, retainedAutomatic, recentAutomatic, manualBackup, malformedAutomatic })
                File.WriteAllText(path, "synthetic test marker");

            var removed = AutomaticBackupService.PruneExpiredAutomaticBackups(
                root, new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.FromHours(2)), retentionDays: 30);

            Assert.Equal(1, removed);
            Assert.False(File.Exists(expiredAutomatic));
            Assert.True(File.Exists(retainedAutomatic));
            Assert.True(File.Exists(recentAutomatic));
            Assert.True(File.Exists(manualBackup));
            Assert.True(File.Exists(malformedAutomatic));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(366)]
    public void RetentionRejectsUnsafeOrUnreasonableValues(int retentionDays)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AutomaticBackupService.PruneExpiredAutomaticBackups(
                Path.GetTempPath(), DateTimeOffset.Now, retentionDays));
    }
    [Fact]
    public async Task DailyBackupCreatesVerifiedArchiveOncePerDay()
    {
        SqlCipherNativeProvider.Initialize();

        var root = Path.Combine(Path.GetTempPath(), "ClinicDailyBackupIntegrationTests", Guid.NewGuid().ToString("N"));
        byte[]? key = null;
        try
        {
            var paths = new ClinicPaths(root);
            var security = new Clinic.Infrastructure.Security.SecurityBootstrap(paths);
            using (var setup = security.PrepareFirstRun("Clinic-Test-Password-2026"))
            {
                key = setup.Result.DatabaseKey.ToArray();
                security.CommitFirstRun(setup);
            }

            using var database = new SqlCipherDatabase(paths.DatabasePath, key);
            database.Initialize();

            var backup = new BackupService(database, paths.PatientFilesPath, paths.RecoveryEnvelopePath, paths.BackupsPath);
            var automatic = new AutomaticBackupService(backup, paths.BackupsPath, retentionDays: 30);
            var now = DateTimeOffset.Now;

            var first = await automatic.RunDailyBackupAsync(now);
            var second = await automatic.RunDailyBackupAsync(now);

            Assert.True(first.Created);
            Assert.False(second.Created);
            Assert.Equal(first.BackupPath, second.BackupPath);
            Assert.True(File.Exists(first.BackupPath));
            Assert.Contains(first.Manifest.Files, x => x.RelativePath == "clinic.db");
            Assert.Contains(first.Manifest.Files, x => x.RelativePath == "recovery-envelope.json");
            Assert.Empty(Directory.GetFileSystemEntries(paths.StagingPath));
        }
        finally
        {
            if (key is not null)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

}
