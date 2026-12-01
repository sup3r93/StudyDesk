using System.Buffers.Binary;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;

namespace StudyDesk.Backup.Tests;

/// <summary>Validates ownership and DACL policy using synthetic descriptors without assigning foreign filesystem owners.</summary>
public sealed class BackupPrivacyDescriptorTests
{
    /// <summary>Verifies the three explicitly allowed owner categories remain valid with a private canonical DACL.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void CurrentSystemAndAdministratorOwnersAreExplicitlyAllowed(int ownerKind)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        SecurityIdentifier owner = ownerKind switch
        {
            1 => new(WellKnownSidType.LocalSystemSid, null),
            2 => new(WellKnownSidType.BuiltinAdministratorsSid, null),
            _ => user,
        };
        BackupPrivacy.ValidateDescriptor(Binary(owner, PrivateAcl(user)), user);
    }

    /// <summary>Verifies permitted ACEs cannot hide a foreign descriptor owner who can later change access grants.</summary>
    [Fact]
    public void ForeignOwnerIsRejectedEvenWhenEveryAceIsOtherwiseAllowed()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        SecurityIdentifier foreign = new("S-1-5-21-111-222-333-444");
        Assert.NotEqual(user, foreign);
        AssertRejected(Binary(foreign, PrivateAcl(user)), user);
    }

    /// <summary>Verifies ownership must be present rather than guessed from an allowed access entry.</summary>
    [Fact]
    public void MissingOwnerIsRejected()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        AssertRejected(Binary(null, PrivateAcl(user)), user);
    }

    /// <summary>Verifies neither an absent DACL nor a present null DACL is treated as an empty private allowlist.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrNullDaclIsRejected(bool present)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        AssertRejected(Binary(user, null, present), user);
    }

    /// <summary>Verifies actual DACL presence is mandatory even if an offset still points at valid ACL bytes.</summary>
    [Fact]
    public void MissingDaclPresentFlagIsRejectedEvenWithAclBytes()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        byte[] binary = Binary(user, PrivateAcl(user));
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(2));
        flags = (ushort)(flags & ~(ushort)ControlFlags.DiscretionaryAclPresent);
        BinaryPrimitives.WriteUInt16LittleEndian(binary.AsSpan(2), flags);
        AssertRejected(binary, user);
    }

    /// <summary>Verifies malformed descriptor and DACL offsets fail closed with the same content-free policy error.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedDescriptorOrDaclIsRejected(bool badOffset)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        byte[] binary = badOffset ? Binary(user, PrivateAcl(user)) : new byte[3];
        if (badOffset) { BinaryPrimitives.WriteUInt32LittleEndian(binary.AsSpan(16), (uint)binary.Length + 256); }
        AssertRejected(binary, user);
    }

    /// <summary>Verifies noncanonical access order is not accepted as a demonstrably private valid DACL.</summary>
    [Fact]
    public void NoncanonicalDaclIsRejected()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        RawAcl acl = PrivateAcl(user);
        acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessDenied,
            (int)FileSystemRights.ReadData, new SecurityIdentifier(WellKnownSidType.WorldSid, null), false, null));
        AssertRejected(Binary(user, acl), user);
    }

    /// <summary>Verifies foreign sensitive grants remain rejected after adding owner and DACL validation.</summary>
    [Fact]
    public void ForeignReadGrantIsRejectedWithAnAllowedOwner()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        RawAcl acl = PrivateAcl(user);
        acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed,
            (int)FileSystemRights.ReadData, new SecurityIdentifier(WellKnownSidType.WorldSid, null), false, null));
        AssertRejected(Binary(user, acl), user);
    }

    /// <summary>Verifies real private temporary directories and inherited file permissions remain accepted without ACL mutation.</summary>
    [Fact]
    public void PrivateTemporaryStorageIsAcceptedWithoutChangingDescriptorOrBytes()
    {
        using var fixture = new BackupFixture();
        string file = Path.Combine(fixture.Source, "private-inherited.txt");
        File.WriteAllText(file, "Synthetic inherited privacy sentinel.");
        byte[] directoryBefore = new DirectoryInfo(fixture.Source).GetAccessControl().GetSecurityDescriptorBinaryForm();
        byte[] fileBefore = new FileInfo(file).GetAccessControl().GetSecurityDescriptorBinaryForm();
        Assert.Equal(fixture.Source, BackupPrivacy.Directory(fixture.Source));
        BackupPrivacy.File(file);
        Assert.Equal(directoryBefore, new DirectoryInfo(fixture.Source).GetAccessControl().GetSecurityDescriptorBinaryForm());
        Assert.Equal(fileBefore, new FileInfo(file).GetAccessControl().GetSecurityDescriptorBinaryForm());
        Assert.Equal("Synthetic inherited privacy sentinel.", File.ReadAllText(file));
        fixture.AssertSentinel();
    }

    private static RawAcl PrivateAcl(SecurityIdentifier user)
    {
        RawAcl acl = new(GenericAcl.AclRevision, 3);
        foreach (SecurityIdentifier principal in new[] { user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
        {
            acl.InsertAce(acl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed,
                (int)FileSystemRights.FullControl, principal, false, null));
        }
        return acl;
    }
    private static byte[] Binary(SecurityIdentifier? owner, RawAcl? dacl, bool present = true)
    {
        ControlFlags flags = ControlFlags.SelfRelative;
        if (present) { flags |= ControlFlags.DiscretionaryAclPresent; }
        RawSecurityDescriptor descriptor = new(flags, owner, owner, null, dacl);
        byte[] binary = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(binary, 0);
        return binary;
    }
    private static void AssertRejected(byte[] descriptor, SecurityIdentifier user)
    {
        BackupException error = Assert.Throws<BackupException>(() => BackupPrivacy.ValidateDescriptor(descriptor, user));
        Assert.Equal("private_storage_required", error.Code);
    }
}
