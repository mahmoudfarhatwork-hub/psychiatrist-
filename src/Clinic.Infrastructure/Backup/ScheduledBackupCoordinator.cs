using System.Globalization;
using System.Text.Json;

namespace Clinic.Infrastructure.Backup;

public sealed record BackupScheduleSettings(
    bool Enabled,
    string LocalTime,
    int RetentionCount,
    DateOnly? LastSuccessLocalDate = null,
    DateTimeOffset? LastAttemptUtc = null,
    string? LastFailure = null)
{
    public static BackupScheduleSettings Default => new(true, "18:00", 14);
}

public enum ScheduledBackupStatus
{
    Disabled,
    NotDue,
    AlreadyCompleted,
    RetryDeferred,
    Busy,
    Completed,
    Failed
}

public sealed record ScheduledBackupResult(
    ScheduledBackupStatus Status,
    string Message,
    string? BackupPath = null);

public interface IBackupArchiveService
{
    Task<string> CreateBackupAsync(string destinationPath, CancellationToken cancellationToken = default);
    Task<BackupManifest> VerifyBackupAsync(string backupPath, CancellationToken cancellationToken = default);
}

/// <summary>
/// Stores non-clinical backup preferences. The schedule contains no patient information or secrets.
/// </summary>
public sealed class BackupScheduleStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FilePath { get; }

    public BackupScheduleStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("A backup schedule path is required.", nameof(filePath));
        FilePath = Path.GetFullPath(filePath);
    }

    public BackupScheduleSettings Load()
    {
        if (!File.Exists(FilePath))
            return BackupScheduleSettings.Default;

        var json = File.ReadAllText(FilePath);
        var settings = JsonSerializer.Deserialize<BackupScheduleSettings>(json)
            ?? throw new InvalidDataException("Backup schedule settings are empty or invalid.");
        Validate(settings);
        return settings;
    }

    public void Save(BackupScheduleSettings settings)
    {
        Validate(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
        }
    }

    public static void Validate(BackupScheduleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!TimeOnly.TryParseExact(settings.LocalTime, "HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
            throw new ArgumentException("Backup time must use 24-hour HH:mm format.", nameof(settings));
        if (settings.RetentionCount is < 1 or > 90)
            throw new ArgumentOutOfRangeException(nameof(settings), "Backup retention must be between 1 and 90 files.");
        if (settings.LastFailure?.Length > 500)
            throw new ArgumentException("The stored backup error message is too long.", nameof(settings));
    }
}

/// <summary>
/// Runs a daily encrypted backup while the clinic application is open, verifies it, and
/// applies retention only to files created by this scheduler. Manual backups are never pruned.
/// </summary>
public sealed class ScheduledBackupCoordinator(
    IBackupArchiveService backup,
    BackupScheduleStore store,
    string backupsDirectory)
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _backupsDirectory = Path.GetFullPath(backupsDirectory);

    public async Task<ScheduledBackupResult> RunIfDueAsync(
        DateTimeOffset localNow,
        CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
            return new ScheduledBackupResult(ScheduledBackupStatus.Busy, "A scheduled backup is already running.");

        string? destination = null;
        try
        {
            var settings = store.Load();
            if (!settings.Enabled)
                return new ScheduledBackupResult(ScheduledBackupStatus.Disabled, "Automatic backup is disabled.");

            if (!TimeOnly.TryParseExact(settings.LocalTime, "HH:mm", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var scheduledTime))
                throw new InvalidDataException("The saved automatic-backup time is invalid.");

            var localDate = DateOnly.FromDateTime(localNow.DateTime);
            if (localNow.TimeOfDay < scheduledTime.ToTimeSpan())
                return new ScheduledBackupResult(ScheduledBackupStatus.NotDue, "The scheduled time has not arrived.");

            if (settings.LastSuccessLocalDate == localDate)
                return new ScheduledBackupResult(ScheduledBackupStatus.AlreadyCompleted, "Today's scheduled backup is already verified.");

            var nowUtc = localNow.ToUniversalTime();
            if (settings.LastFailure is not null && settings.LastAttemptUtc is DateTimeOffset lastAttempt &&
                nowUtc - lastAttempt < RetryDelay)
                return new ScheduledBackupResult(ScheduledBackupStatus.RetryDeferred, "A previous attempt failed; the next retry is delayed to avoid repeated failures.");

            Directory.CreateDirectory(_backupsDirectory);
            store.Save(settings with { LastAttemptUtc = nowUtc, LastFailure = null });

            destination = Path.Combine(_backupsDirectory,
                $"Scheduled-{localDate:yyyyMMdd}-{localNow:HHmmss}-{Guid.NewGuid():N}.pcbackup");

            var created = await backup.CreateBackupAsync(destination, cancellationToken);
            await backup.VerifyBackupAsync(created, cancellationToken);

            var (retentionWarning, retainedCount) = PruneScheduledBackups(settings.RetentionCount);
            store.Save(settings with
            {
                LastSuccessLocalDate = localDate,
                LastAttemptUtc = null,
                LastFailure = null
            });

            var message = retentionWarning is null
                ? $"Daily encrypted backup created and verified. Retained scheduled copies: {retainedCount}."
                : $"Daily encrypted backup was verified. Retention cleanup warning: {retentionWarning}";
            return new ScheduledBackupResult(ScheduledBackupStatus.Completed, message, created);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (destination is not null)
            {
                try { if (File.Exists(destination)) File.Delete(destination); }
                catch (IOException) { }
            }

            try
            {
                var current = store.Load();
                store.Save(current with
                {
                    LastAttemptUtc = localNow.ToUniversalTime(),
                    LastFailure = SafeError(ex)
                });
            }
            catch (Exception settingsError) when (settingsError is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return new ScheduledBackupResult(ScheduledBackupStatus.Failed,
                    $"Backup failed ({ex.GetType().Name}); backup schedule state could not be saved ({settingsError.GetType().Name}).");
            }

            return new ScheduledBackupResult(ScheduledBackupStatus.Failed,
                $"Automatic backup failed: {SafeError(ex)}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private (string? Warning, int Count) PruneScheduledBackups(int retentionCount)
    {
        try
        {
            var files = Directory.EnumerateFiles(_backupsDirectory, "Scheduled-*.pcbackup", SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenByDescending(file => file.Name, StringComparer.Ordinal)
                .ToList();

            foreach (var oldFile in files.Skip(retentionCount))
                oldFile.Delete();

            return (null, Math.Min(files.Count, retentionCount));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (ex.GetType().Name, CountScheduledBackupsSafely());
        }
    }

    private int CountScheduledBackupsSafely()
    {
        try { return Directory.EnumerateFiles(_backupsDirectory, "Scheduled-*.pcbackup", SearchOption.TopDirectoryOnly).Count(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static string SafeError(Exception exception)
    {
        var message = $"{exception.GetType().Name}: {exception.Message}";
        return message.Length <= 500 ? message : message[..500];
    }
}
