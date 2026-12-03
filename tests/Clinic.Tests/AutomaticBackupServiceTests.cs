using Clinic.Infrastructure.Backup;
using Xunit;

namespace Clinic.Tests;

public sealed class AutomaticBackupServiceTests
{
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
}