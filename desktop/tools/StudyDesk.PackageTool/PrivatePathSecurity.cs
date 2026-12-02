using System.Security.AccessControl;
using System.Security.Principal;

namespace StudyDesk.PackageTool;

/// <summary>Requires owner-only Windows ACLs before importing a private signing key or trusting a staging directory.</summary>
internal static class PrivatePathSecurity
{
    /// <summary>Creates a unique owner-only directory; callers subsequently pin it against parent substitution.</summary>
    internal static void CreateDirectory(string path)
    {
        if (Directory.Exists(path) || File.Exists(path)) { throw new PackageBuildException("staging_invalid"); }
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier owner = identity.User ?? throw new PackageBuildException("security_unavailable");
        DirectorySecurity security = new();
        security.SetOwner(owner);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl,
            InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).Create(security);
    }

    /// <summary>Checks permissions on the exact already-open key handle, never a second reusable file path.</summary>
    internal static void RequirePrivateKey(FileStream stream) => RequireOwnerOnly(stream.GetAccessControl());

    /// <summary>Checks an already pinned ordinary staging directory created with a private initial descriptor.</summary>
    internal static void RequirePrivateDirectory(string path) => RequireOwnerOnly(new DirectoryInfo(path).GetAccessControl());

    /// <summary>Rejects inherited, null, foreign-owner, foreign-grant and unusual callback ACLs conservatively.</summary>
    private static void RequireOwnerOnly(FileSystemSecurity security)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier owner = identity.User ?? throw new PackageBuildException("security_unavailable");
        if (!owner.Equals(security.GetOwner(typeof(SecurityIdentifier))) || !security.AreAccessRulesProtected)
        {
            throw new PackageBuildException("private_acl_required");
        }
        RawSecurityDescriptor descriptor = new(security.GetSecurityDescriptorBinaryForm(), 0);
        RawAcl? acl = descriptor.DiscretionaryAcl;
        if (acl is null || acl.Count == 0) { throw new PackageBuildException("private_acl_required"); }
        bool readable = false;
        foreach (GenericAce entry in acl)
        {
            if (entry is not CommonAce { AceQualifier: AceQualifier.AccessAllowed, IsCallback: false } rule
                || !owner.Equals(rule.SecurityIdentifier))
            {
                throw new PackageBuildException("private_acl_required");
            }
            readable |= (rule.AccessMask & (int)FileSystemRights.ReadData) != 0;
        }
        if (!readable) { throw new PackageBuildException("private_acl_required"); }
    }
}
