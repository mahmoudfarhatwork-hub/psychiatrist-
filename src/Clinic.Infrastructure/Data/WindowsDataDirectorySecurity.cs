using System.Security.AccessControl;
using System.Security.Principal;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// Applies a private Windows DACL to clinic data and staging paths.
/// Only the current Windows user and LocalSystem receive explicit access.
/// Reparse points are rejected so the recursive hardening never escapes the data root.
/// </summary>
public static class WindowsDataDirectorySecurity
{
    public static void EnsurePrivateTree(string rootPath)
    {
        EnsureWindows();
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);

        var root = Path.GetFullPath(rootPath);
        Directory.CreateDirectory(root);
        RejectReparsePoint(root);
        ApplyDirectoryAcl(root);

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                RejectReparsePoint(entry);
                if (Directory.Exists(entry))
                {
                    ApplyDirectoryAcl(entry);
                    pending.Push(entry);
                }
                else if (File.Exists(entry))
                {
                    ApplyFileAcl(entry);
                }
            }
        }
    }

    public static void EnsurePrivateDirectory(string directoryPath)
    {
        EnsureWindows();
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var fullPath = Path.GetFullPath(directoryPath);
        Directory.CreateDirectory(fullPath);
        RejectReparsePoint(fullPath);
        ApplyDirectoryAcl(fullPath);
    }

    private static void ApplyDirectoryAcl(string path)
    {
        var user = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The current Windows user SID is unavailable.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            system,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        new DirectoryInfo(path).SetAccessControl(security);
    }

    private static void ApplyFileAcl(string path)
    {
        var user = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The current Windows user SID is unavailable.");
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            system, FileSystemRights.FullControl, AccessControlType.Allow));

        new FileInfo(path).SetAccessControl(security);
    }

    private static void RejectReparsePoint(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Clinic data path contains a reparse point; refusing to follow it: {path}");
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Private clinic data ACLs require Windows.");
    }
}
