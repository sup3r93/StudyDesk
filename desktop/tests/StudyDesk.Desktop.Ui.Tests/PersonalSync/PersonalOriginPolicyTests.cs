using StudyDesk.Desktop.Synchronization;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.PersonalSync;

/// <summary>Checks canonical endpoint equivalence while retaining exact persisted authority and port boundaries.</summary>
public sealed class PersonalOriginPolicyTests
{
    /// <summary>Treats slash, case and default-port URI spellings as one configured authority.</summary>
    [Theory]
    [InlineData("https://center.example")]
    [InlineData("https://center.example/")]
    [InlineData("HTTPS://CENTER.EXAMPLE/")]
    [InlineData("https://center.example:443/")]
    public void ConfiguredUriVariantsMatchTheCanonicalStoredAuthority(string configured)
    {
        Uri origin = ServerEndpointPolicy.Validate(configured, false);
        Assert.Equal("https://center.example", PersonalOriginPolicy.Canonical(origin));
        Assert.True(PersonalOriginPolicy.Matches("https://center.example", origin));
    }

    /// <summary>Preserves the authority boundary between distinct explicit ports.</summary>
    [Fact]
    public void DifferentPortCannotReuseAStoredAuthority()
    {
        Uri origin = ServerEndpointPolicy.Validate("https://center.example:444/", false);
        Assert.False(PersonalOriginPolicy.Matches("https://center.example", origin));
        Assert.True(PersonalOriginPolicy.Matches("https://center.example:444", origin));
    }

    /// <summary>Rejects noncanonical saved metadata rather than rewriting an association during a comparison.</summary>
    [Fact]
    public void PersistedMetadataIsComparedExactlyInsteadOfSilentlyRebound()
    {
        Uri origin = new("https://center.example/");
        Assert.False(PersonalOriginPolicy.Matches("https://center.example/", origin));
        Assert.False(PersonalOriginPolicy.Matches("HTTPS://CENTER.EXAMPLE", origin));
    }
}
