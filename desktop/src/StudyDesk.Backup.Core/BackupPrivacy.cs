using System.Security.AccessControl;
using System.Security.Principal;
using StudyDesk.Maintenance;

namespace StudyDesk.Backup;

/// <summary>Requires ordinary private Windows storage without changing existing directories or their permissions.</summary>
internal static class BackupPrivacy
{
    private const FileSystemRights Sensitive = FileSystemRights.ReadData | FileSystemRights.WriteData | FileSystemRights.AppendData
        | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    internal static string Directory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) { throw Invalid(); }
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        MaintenanceFileSystem.CanonicalDirectoryPath(full);
        Check(new DirectoryInfo(full).GetAccessControl());
        return full;
    }

    internal static void File(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) { throw Invalid(); }
        string full = Path.GetFullPath(path);
        string checkedPath = MaintenanceFileSystem.PathInRoot(Path.GetDirectoryName(full)!, Path.GetFileName(full));
        using IDisposable parents = MaintenanceFileSystem.GuardParents(checkedPath);
        using FileStream input = MaintenanceFileSystem.OpenChecked(checkedPath);
        Check(new FileInfo(checkedPath).GetAccessControl());
    }

    internal static string CreatePrivateDirectory(string parent, string name)
    {
        string full = MaintenanceFileSystem.PathInRoot(parent, name, requireFile: false);
        using IDisposable parents = MaintenanceFileSystem.GuardParents(full);
        if (System.IO.Directory.Exists(full) || System.IO.File.Exists(full)) { throw new BackupException("output_exists", "A new private directory must not replace an existing path."); }
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw Invalid();
        DirectorySecurity security = new();
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(user);
        foreach (SecurityIdentifier allowed in new[] { user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
        {
            security.AddAccessRule(new FileSystemAccessRule(allowed, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        new DirectoryInfo(full).Create(security);
        return Directory(full);
    }

    internal static void RequireOutside(string source, string destinationParent)
    {
        string from = MaintenanceFileSystem.CanonicalDirectoryPath(source);
        string to = MaintenanceFileSystem.CanonicalDirectoryPath(destinationParent);
        if (from.Equals(to, StringComparison.OrdinalIgnoreCase) || to.StartsWith(from + "\\", StringComparison.OrdinalIgnoreCase))
        { throw new BackupException("output_in_source", "Backup output must be physically outside its source data directory."); }
    }

    private static void Check(FileSystemSecurity security)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw Invalid();
        ValidateDescriptor(security.GetSecurityDescriptorBinaryForm(), user);
    }

    /// <summary>Checks a complete descriptor without changing any file or inferring ownership from access rules.</summary>
    internal static void ValidateDescriptor(byte[] binaryDescriptor, SecurityIdentifier user)
    {
        ArgumentNullException.ThrowIfNull(binaryDescriptor);
        ArgumentNullException.ThrowIfNull(user);
        RawSecurityDescriptor descriptor;
        try { descriptor = new RawSecurityDescriptor(binaryDescriptor, 0); }
        catch (ArgumentException) { throw Invalid(); }

        SecurityIdentifier system = new(WellKnownSidType.LocalSystemSid, null);
        SecurityIdentifier administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        if (descriptor.Owner is not SecurityIdentifier owner || !Allowed(owner, user, system, administrators)
            || !descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclPresent)
            || descriptor.DiscretionaryAcl is not RawAcl discretionaryAcl)
        {
            throw Invalid();
        }

        CommonSecurityDescriptor canonical;
        try { canonical = new CommonSecurityDescriptor(isContainer: false, isDS: false, descriptor); }
        catch (ArgumentException) { throw Invalid(); }
        if (!canonical.IsDiscretionaryAclCanonical) { throw Invalid(); }
        foreach (GenericAce ace in discretionaryAcl)
        {
            if (ace is not QualifiedAce rule || rule.IsCallback
                || rule.AceQualifier is not (AceQualifier.AccessAllowed or AceQualifier.AccessDenied))
            {
                throw Invalid();
            }
            const uint genericAccess = 0xf0000000;
            bool grantsSensitiveAccess = ((FileSystemRights)rule.AccessMask & Sensitive) != 0
                || ((uint)rule.AccessMask & genericAccess) != 0;
            if (rule.AceQualifier == AceQualifier.AccessAllowed && grantsSensitiveAccess
                && !Allowed(rule.SecurityIdentifier, user, system, administrators))
            {
                throw Invalid();
            }
        }
    }

    private static bool Allowed(SecurityIdentifier principal, SecurityIdentifier user,
        SecurityIdentifier system, SecurityIdentifier administrators) =>
        principal == user || principal == system || principal == administrators;

    private static BackupException Invalid() => new("private_storage_required", "An ordinary private Windows directory or file is required.");
}
