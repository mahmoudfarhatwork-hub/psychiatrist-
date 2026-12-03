using Clinic.Infrastructure.Backup;
using Xunit;

namespace Clinic.Tests;

public sealed class ScheduledBackupCoordinatorTests
{
    [Fact]
    public async Task BackupWaitsUntilConfiguredLocalTimeAndRunsOnlyOncePerDay()
    {
        var root = NewRoot();
        try
        {
            var backups = Path.Combine(root, "Backups");
            var store = new BackupScheduleStore(Path.Combine(root, "backup-schedule.json"));
            store.Save(new BackupScheduleSettings(true, "18:00", 14));
            var archive = new FakeBackupArchiveService();
            var coordinator = new ScheduledBackupCoordinator(archive, store, backups);

            var early = await coordinator.RunIfDueAsync(LocalTime(2026, 12, 3, 17, 59));
            Assert.Equal(ScheduledBackupStatus.NotDue, early.Status);
            Assert.Empty(Directory.Exists(backups) ? Directory.GetFiles(backups) : []);

            var due = await coordinator.RunIfDueAsync(LocalTime(2026, 12, 3, 18, 0));
            Assert.Equal(ScheduledBackupStatus.Completed, due.Status);
            Assert.True(File.Exists(due.BackupPath));
            Assert.Equal(DateOnly.FromDateTime(new DateTime(2026, 12, 3)), store.Load().LastSuccessLocalDate);

            var second = await coordinator.RunIfDueAsync(LocalTime(2026, 12, 3, 21, 0));
            Assert.Equal(ScheduledBackupStatus.AlreadyCompleted, second.Status);
            Assert.Single(Directory.GetFiles(backups, "Scheduled-*.pcbackup"));
            Assert.Equal(1, archive.CreateCount);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task RetentionRemovesOnlyOldScheduledBackupsAndKeepsManualCopies()
    {
        var root = NewRoot();
        try
        {
            var backups = Path.Combine(root, "Backups");
            Directory.CreateDirectory(backups);
            var manual = Path.Combine(backups, "Manual-ClinicBackup.pcbackup");
            await File.WriteAllTextAsync(manual, "manual backup");

            var store = new BackupScheduleStore(Path.Combine(root, "backup-schedule.json"));
            store.Save(new BackupScheduleSettings(true, "18:00", 2));
            var archive = new FakeBackupArchiveService();
            var coordinator = new ScheduledBackupCoordinator(archive, store, backups);

            for (var day = 3; day <= 5; day++)
            {
                var result = await coordinator.RunIfDueAsync(LocalTime(2026, 12, day, 18, 0));
                Assert.Equal(ScheduledBackupStatus.Completed, result.Status);
            }

            Assert.Equal(2, Directory.GetFiles(backups, "Scheduled-*.pcbackup").Length);
            Assert.True(File.Exists(manual));
            Assert.Equal(3, archive.CreateCount);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public async Task FailedBackupIsRecordedAndRetriedAfterCooldown()
    {
        var root = NewRoot();
        try
        {
            var backups = Path.Combine(root, "Backups");
            var store = new BackupScheduleStore(Path.Combine(root, "backup-schedule.json"));
            store.Save(new BackupScheduleSettings(true, "18:00", 14));
            var archive = new FakeBackupArchiveService { FailNextCreate = true };
            var coordinator = new ScheduledBackupCoordinator(archive, store, backups);
            var firstAttempt = LocalTime(2026, 12, 3, 18, 0);

            var failed = await coordinator.RunIfDueAsync(firstAttempt);
            Assert.Equal(ScheduledBackupStatus.Failed, failed.Status);
            Assert.NotNull(store.Load().LastFailure);

            var tooSoon = await coordinator.RunIfDueAsync(firstAttempt.AddMinutes(10));
            Assert.Equal(ScheduledBackupStatus.RetryDeferred, tooSoon.Status);
            Assert.Equal(1, archive.CreateCount);

            var retry = await coordinator.RunIfDueAsync(firstAttempt.AddMinutes(31));
            Assert.Equal(ScheduledBackupStatus.Completed, retry.Status);
            Assert.Null(store.Load().LastFailure);
            Assert.Equal(2, archive.CreateCount);
        }
        finally { TryDelete(root); }
    }

    [Fact]
    public void ScheduleStoreRejectsInvalidTimeAndRetention()
    {
        var root = NewRoot();
        try
        {
            var store = new BackupScheduleStore(Path.Combine(root, "backup-schedule.json"));
            Assert.Throws<ArgumentException>(() => store.Save(new BackupScheduleSettings(true, "25:75", 14)));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(new BackupScheduleSettings(true, "18:00", 0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(new BackupScheduleSettings(true, "18:00", 91)));
        }
        finally { TryDelete(root); }
    }

    private static DateTimeOffset LocalTime(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(2));

    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "ClinicScheduledBackupTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
    }

    private sealed class FakeBackupArchiveService : IBackupArchiveService
    {
        public int CreateCount { get; private set; }
        public bool FailNextCreate { get; set; }

        public async Task<string> CreateBackupAsync(string destinationPath, CancellationToken cancellationToken = default)
        {
            CreateCount++;
            if (FailNextCreate)
            {
                FailNextCreate = false;
                throw new IOException("Synthetic backup failure.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            await File.WriteAllTextAsync(destinationPath, "synthetic encrypted archive");
            return destinationPath;
        }

        public Task<BackupManifest> VerifyBackupAsync(string backupPath, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(backupPath))
                throw new FileNotFoundException("Synthetic backup is missing.", backupPath);
            return Task.FromResult(new BackupManifest(1, 1, DateTimeOffset.UtcNow, []));
        }
    }
}
