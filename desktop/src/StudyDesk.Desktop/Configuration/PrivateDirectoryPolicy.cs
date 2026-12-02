using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace StudyDesk.Desktop.Configuration;

/// <summary>Creates private Windows directories and rejects existing paths readable by unrelated users.</summary>
public static class PrivateDirectoryPolicy
{
    /// <summary>Rejects an existing private file with a foreign access grant or a redirected filesystem target.</summary>
    public static void ValidateExistingFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        FileInfo file = new(Path.GetFullPath(path));
        file.Refresh();
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Private files cannot be symbolic links or reparse points.");
        }

        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw new InvalidOperationException("A Windows user identity is required.");
        ValidateDescriptor(file.GetAccessControl().GetSecurityDescriptorBinaryForm(), user);
    }

    private const FileSystemRights SensitiveRights = FileSystemRights.ReadData | FileSystemRights.WriteData | FileSystemRights.AppendData
        | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    /// <summary>Ensures only the current Windows user, system and local administrators can access private files.</summary>
    public static void Ensure(string path)
    {
        string fullPath = Path.GetFullPath(path);
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw new InvalidOperationException("A Windows user identity is required.");
        SecurityIdentifier system = new(WellKnownSidType.LocalSystemSid, null);
        SecurityIdentifier administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        DirectoryInfo directory = new(fullPath);
        if (!directory.Exists)
        {
            DirectorySecurity security = new();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(user);
            foreach (SecurityIdentifier allowed in new[] { user, system, administrators })
            {
                security.AddAccessRule(new FileSystemAccessRule(allowed, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            }

            directory.Create(security);
        }

        directory.Refresh();
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Private directories cannot be symbolic links or junctions.");
        }

        ValidateDescriptor(directory.GetAccessControl().GetSecurityDescriptorBinaryForm(), user);
    }

    /// <summary>Checks complete ownership and access rules without changing the permissions of an existing path.</summary>
    internal static void ValidateDescriptor(byte[] binaryDescriptor, SecurityIdentifier user)
    {
        ArgumentNullException.ThrowIfNull(binaryDescriptor);
        ArgumentNullException.ThrowIfNull(user);
        RawSecurityDescriptor descriptor;
        try
        {
            descriptor = new RawSecurityDescriptor(binaryDescriptor, 0);
        }
        catch (ArgumentException)
        {
            throw InvalidDescriptor();
        }

        SecurityIdentifier system = new(WellKnownSidType.LocalSystemSid, null);
        SecurityIdentifier administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        bool Allowed(SecurityIdentifier principal) => principal == user || principal == system || principal == administrators;
        if (descriptor.Owner is not SecurityIdentifier owner || !Allowed(owner)
            || !descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclPresent)
            || descriptor.DiscretionaryAcl is not RawAcl discretionaryAcl)
        {
            throw InvalidDescriptor();
        }

        CommonSecurityDescriptor canonical;
        try
        {
            canonical = new CommonSecurityDescriptor(isContainer: false, isDS: false, descriptor);
        }
        catch (ArgumentException)
        {
            throw InvalidDescriptor();
        }
        if (!canonical.IsDiscretionaryAclCanonical)
        {
            throw InvalidDescriptor();
        }
        foreach (GenericAce ace in discretionaryAcl)
        {
            // Ordinary non-callback allow/deny entries are the only file rules this policy can verify.
            if (ace is not CommonAce rule || rule.IsCallback
                || rule.AceQualifier is not (AceQualifier.AccessAllowed or AceQualifier.AccessDenied))
            {
                throw InvalidDescriptor();
            }
            const uint genericRights = 0xf0000000;
            bool sensitive = ((FileSystemRights)rule.AccessMask & SensitiveRights) != 0
                || ((uint)rule.AccessMask & genericRights) != 0;
            if (rule.AceQualifier == AceQualifier.AccessAllowed && sensitive && !Allowed(rule.SecurityIdentifier))
            {
                throw InvalidDescriptor();
            }
        }
    }

    private static InvalidOperationException InvalidDescriptor() =>
        new("A private application path requires a permitted owner and a valid private access control list.");
}
