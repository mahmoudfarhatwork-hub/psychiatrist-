using System.Security.Cryptography;
using System.Text;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Imports a process-scoped SQLCipher license once and stores only a DPAPI-protected
/// representation for the current Windows user. The license is never written as text.
/// </summary>
public static class SqlCipherLicenseStore
{
    private const string EnvironmentVariableName = "PSYCHIATRIC_CLINIC_SQLCIPHER_LICENSE";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PsychiatricClinic|SQLCipherLicense|v1");

    public static string? LoadOrImport(ClinicPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var supplied = Environment.GetEnvironmentVariable(EnvironmentVariableName, EnvironmentVariableTarget.Process);
        try
        {
            if (File.Exists(paths.SqlCipherLicensePath))
            {
                var protectedBytes = File.ReadAllBytes(paths.SqlCipherLicensePath);
                try
                {
                    var clearBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                    try
                    {
                        var license = new UTF8Encoding(false, true).GetString(clearBytes);
                        Validate(license);
                        return license;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(clearBytes);
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(protectedBytes);
                }
            }

            if (string.IsNullOrWhiteSpace(supplied))
                return null;

            Validate(supplied);
            var bytes = Encoding.UTF8.GetBytes(supplied);
            try
            {
                var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
                try
                {
                    WriteAtomically(paths.SqlCipherLicensePath, protectedBytes);
                    try
                    {
                        File.SetAttributes(paths.SqlCipherLicensePath, File.GetAttributes(paths.SqlCipherLicensePath) | FileAttributes.Hidden);
                    }
                    catch (IOException) { }
                    return supplied;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(protectedBytes);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        finally
        {
            // The development-time import value must not remain in the process environment.
            Environment.SetEnvironmentVariable(EnvironmentVariableName, null, EnvironmentVariableTarget.Process);
        }
    }

    private static void Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value.Any(char.IsControl))
            throw new InvalidOperationException("The SQLCipher license value is invalid.");
    }

    private static void WriteAtomically(string path, byte[] content)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temporary, path, null, ignoreMetadataErrors: true);
            else
                File.Move(temporary, path);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { }
        }
    }
}
