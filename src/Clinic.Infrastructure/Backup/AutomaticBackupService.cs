using System.Globalization;

namespace Clinic.Infrastructure.Backup;

public sealed record AutomaticBackupResult(
    bool Created,
    string BackupPath,
    BackupManifest Manifest,
    int PrunedCount);

/// <summary>
/// Creates and verifies one encrypted automatic backup per local calendar day.
/// Only files with the exact Automatic-yyyyMMdd.pcbackup name are subject to retention.
/// </summary>
public sealed class AutomaticBackupService
{
    private readonly BackupService _backup;
    private readonly string _backupDirectory;
    private readonly int _retentionDays;

    public AutomaticBackupService(BackupService backup, string backupDirectory, int retentionDays = 30)
    {
        _backup = backup ?? throw new ArgumentNullException(nameof(backup));
        if (string.IsNullOrWhiteSpace(backupDirectory))
            throw new ArgumentException("A backup directory is required.", nameof(backupDirectory));
        if (retentionDays is < 7 or > 365)
            throw new ArgumentOutOfRangeException(nameof(retentionDays), "Automatic backup retention must be between 7 and 365 days.");

        _backupDirectory = Path.GetFullPath(backupDirectory);
        _retentionDays = retentionDays;
    }

    public async Task<AutomaticBackupResult> RunDailyBackupAsync(
        DateTimeOffset localNow,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_backupDirectory);
        var localDate = localNow.ToLocalTime().Date;
        var fileName = $"Automatic-{localDate:yyyyMMdd}.pcbackup";
        var destination = Path.Combine(_backupDirectory, fileName);
        var created = false;

        if (File.Exists(destination))
        {
            try
            {
                var existingManifest = await _backup.VerifyBackupAsync(destination, cancellationToken);
                var removedExisting = PruneExpiredAutomaticBackups(_backupDirectory, localNow, _retentionDays);
                return new AutomaticBackupResult(false, destination, existingManifest, removedExisting);
            }
            catch (Exception ex) when (IsInvalidBackupException(ex))
            {
                // Replace only this exact app-managed daily backup after archive or SQLCipher verification proves it invalid.
                File.Delete(destination);
            }
        }

        await _backup.CreateBackupAsync(destination, cancellationToken);
        var manifest = await _backup.VerifyBackupAsync(destination, cancellationToken);
        created = true;

        var previous = destination + ".previous";
        if (File.Exists(previous))
            File.Delete(previous);

        var pruned = PruneExpiredAutomaticBackups(_backupDirectory, localNow, _retentionDays);
        return new AutomaticBackupResult(created, destination, manifest, pruned);
    }

    /// <summary>
    /// Only treat explicit archive/data validation errors or SQLite CORRUPT/NOTADB results
    /// as evidence that an existing daily backup is invalid. Busy, locked, I/O, and access
    /// errors must leave the existing backup untouched.
    /// </summary>
    internal static bool IsInvalidBackupException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is InvalidDataException or System.Text.Json.JsonException ||
               exception is Microsoft.Data.Sqlite.SqliteException sqlite &&
               sqlite.SqliteErrorCode is 11 or 26; // SQLITE_CORRUPT or SQLITE_NOTADB
    }

    public static int PruneExpiredAutomaticBackups(
        string backupDirectory,
        DateTimeOffset localNow,
        int retentionDays = 30)
    {
        if (string.IsNullOrWhiteSpace(backupDirectory))
            throw new ArgumentException("A backup directory is required.", nameof(backupDirectory));
        if (retentionDays is < 7 or > 365)
            throw new ArgumentOutOfRangeException(nameof(retentionDays));

        var directory = Path.GetFullPath(backupDirectory);
        if (!Directory.Exists(directory))
            return 0;

        var cutoff = localNow.ToLocalTime().Date.AddDays(-(retentionDays - 1));
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(directory, "Automatic-*.pcbackup", SearchOption.TopDirectoryOnly))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (!stem.StartsWith("Automatic-", StringComparison.Ordinal))
                continue;

            var dateText = stem["Automatic-".Length..];
            if (!DateTime.TryParseExact(dateText, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var backupDate))
                continue;

            if (backupDate.Date >= cutoff)
                continue;

            File.Delete(file);
            removed++;
        }

        return removed;
    }
}