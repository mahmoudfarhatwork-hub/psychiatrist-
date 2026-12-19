using System.Security.AccessControl;
using System.Security.Principal;
using Clinic.Infrastructure.Data;
using Xunit;

namespace Clinic.Tests;

public sealed class WindowsDataDirectorySecurityTests
{
    [Fact]
    public void ClinicPathsRemovesBroadAccessFromExistingDataAndFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClinicAclAudit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var existingFile = Path.Combine(root, "legacy-clinic-data.bin");
        File.WriteAllText(existingFile, "Synthetic legacy data marker");

        try
        {
            // Deliberately add an Everyone read ACE to simulate data created by an older
            // installation under permissive inherited ACLs.
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            var fileSecurity = new FileSecurity();
            fileSecurity.AddAccessRule(new FileSystemAccessRule(
                everyone, FileSystemRights.ReadData, AccessControlType.Allow));
            fileSecurity.AddAccessRule(new FileSystemAccessRule(
                everyone, FileSystemRights.ChangePermissions, AccessControlType.Allow));
            new FileInfo(existingFile).SetAccessControl(fileSecurity);

            var paths = new ClinicPaths(root);

            AssertPrivateDirectory(paths.RootPath);
            AssertPrivateDirectory(paths.PatientFilesPath);
            AssertPrivateDirectory(paths.BackupsPath);
            AssertPrivateDirectory(paths.StagingPath);
            AssertPrivateFile(existingFile);
            Assert.DoesNotContain(
                GetFileRules(existingFile),
                rule => rule.AccessControlType == AccessControlType.Allow &&
                        ResolveSid(rule.IdentityReference).IsWellKnown(WellKnownSidType.WorldSid));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void AssertPrivateDirectory(string path)
    {
        var security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        Assert.True(security.AreAccessRulesProtected);

        var currentUser = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Current user SID is unavailable.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();

        Assert.Contains(rules, rule => rule.AccessControlType == AccessControlType.Allow &&
            ResolveSid(rule.IdentityReference).Equals(currentUser) &&
            (rule.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl);
        Assert.Contains(rules, rule => rule.AccessControlType == AccessControlType.Allow &&
            ResolveSid(rule.IdentityReference).Equals(system) &&
            (rule.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl);
        Assert.DoesNotContain(rules, rule => IsBroadPrincipal(ResolveSid(rule.IdentityReference)) &&
            rule.AccessControlType == AccessControlType.Allow &&
            (rule.FileSystemRights & (FileSystemRights.ReadData | FileSystemRights.WriteData |
                                      FileSystemRights.Modify | FileSystemRights.FullControl |
                                      FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership)) != 0);
    }

    private static void AssertPrivateFile(string path)
    {
        var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        Assert.True(security.AreAccessRulesProtected);
        var rules = GetFileRules(path);
        Assert.DoesNotContain(rules, rule => IsBroadPrincipal(ResolveSid(rule.IdentityReference)) &&
            rule.AccessControlType == AccessControlType.Allow &&
            (rule.FileSystemRights & (FileSystemRights.ReadData | FileSystemRights.WriteData |
                                      FileSystemRights.Modify | FileSystemRights.FullControl |
                                      FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership)) != 0);
    }

    private static FileSystemAccessRule[] GetFileRules(string path) =>
        new FileInfo(path).GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();

    private static SecurityIdentifier ResolveSid(IdentityReference identity) =>
        identity as SecurityIdentifier ?? (SecurityIdentifier)identity.Translate(typeof(SecurityIdentifier));

    private static bool IsBroadPrincipal(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.WorldSid) ||
        sid.IsWellKnown(WellKnownSidType.AuthenticatedUserSid) ||
        sid.IsWellKnown(WellKnownSidType.BuiltinUsersSid) ||
        sid.IsWellKnown(WellKnownSidType.InteractiveSid) ||
        sid.IsWellKnown(WellKnownSidType.NetworkSid);
}
