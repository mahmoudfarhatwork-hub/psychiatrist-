namespace Clinic.Infrastructure.Data;

/// <summary>
/// Keeps clinic data under the current Windows user's local application data directory.
/// Every directory and existing file in the data tree receives a protected DACL that
/// grants access only to the current Windows user and LocalSystem.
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
    public string StagingPath => Path.Combine(RootPath, ".staging");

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
        WindowsDataDirectorySecurity.EnsurePrivateTree(RootPath);

        Directory.CreateDirectory(PatientFilesPath);
        Directory.CreateDirectory(BackupsPath);
        Directory.CreateDirectory(StagingPath);

        // Re-apply the protected DACL to newly created folders and any pre-existing files.
        // This also hardens data left behind by earlier versions that relied on inherited ACLs.
        WindowsDataDirectorySecurity.EnsurePrivateTree(RootPath);
    }
}
