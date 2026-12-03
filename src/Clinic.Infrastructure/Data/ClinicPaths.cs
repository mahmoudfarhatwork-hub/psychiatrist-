namespace Clinic.Infrastructure.Data;

/// <summary>
/// Keeps clinic data under the current Windows user's local application data directory.
/// No patient information is stored beside the executable or in the repository.
/// </summary>
public sealed class ClinicPaths
{
    public string RootPath { get; }
    public string DatabasePath => Path.Combine(RootPath, "clinic.db");
    public string SecurityStatePath => Path.Combine(RootPath, "security-state.json");
    public string RecoveryEnvelopePath => Path.Combine(RootPath, "recovery-envelope.json");
    public string SqlCipherLicensePath => Path.Combine(RootPath, "sqlcipher-license.dpapi");
    public string PatientFilesPath => Path.Combine(RootPath, "PatientFiles");
    public string BackupsPath => Path.Combine(RootPath, "Backups");
    public string BackupSchedulePath => Path.Combine(RootPath, "backup-schedule.json");

    public ClinicPaths(string? rootPath = null)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
                throw new InvalidOperationException("Windows Local Application Data is unavailable.");
            RootPath = Path.GetFullPath(Path.Combine(local, "PsychiatricClinic"));
        }
        else
        {
            RootPath = Path.GetFullPath(rootPath);
        }

        Directory.CreateDirectory(RootPath);
        Directory.CreateDirectory(PatientFilesPath);
        Directory.CreateDirectory(BackupsPath);
    }
}
