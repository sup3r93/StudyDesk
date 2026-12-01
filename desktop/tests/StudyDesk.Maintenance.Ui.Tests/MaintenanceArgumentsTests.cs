using StudyDesk.Maintenance.Ui;
using Xunit;

namespace StudyDesk.Maintenance.Ui.Tests;

/// <summary>Checks that automation has only strict, explicit read-only routes and no unattended apply route.</summary>
public sealed class MaintenanceArgumentsTests
{
    /// <summary>Rejects every attempted silent or recovery switch before a frontend can start.</summary>
    [Theory]
    [InlineData("--apply")]
    [InlineData("--silent")]
    [InlineData("--yes")]
    [InlineData("--recover")]
    [InlineData("--unknown")]
    public void UnsafeOrUnknownSwitchIsRejected(string argument)
    {
        Assert.Throws<ArgumentException>(() => Parse(MaintenanceTool.Updater, argument));
    }

    /// <summary>Prevents ambiguous launch modes, duplicate values and omitted option arguments.</summary>
    [Theory]
    [InlineData("--diagnose", "--plan")]
    [InlineData("--plan", "--plan")]
    [InlineData("--root", "C:\\StudyDesk", "--root", "C:\\Other")]
    [InlineData("--root")]
    [InlineData("--root", "--plan")]
    public void AmbiguousArgumentsAreRejected(params string[] arguments)
    {
        Assert.Throws<ArgumentException>(() => Parse(MaintenanceTool.Updater, arguments));
    }

    /// <summary>Rejects relative, drive-relative and rooted-but-not-qualified paths.</summary>
    [Theory]
    [InlineData("StudyDesk")]
    [InlineData("C:StudyDesk")]
    [InlineData("\\StudyDesk")]
    [InlineData("")]
    public void RootMustBeFullyQualified(string root)
    {
        Assert.Throws<ArgumentException>(() => Parse(MaintenanceTool.Uninstaller, "--plan", "--root", root));
    }

    /// <summary>Requires an independent key and all 64 hexadecimal SPKI digits to plan an update.</summary>
    [Fact]
    public void UpdatePlanningRequiresAllThreeTrustInputs()
    {
        string[] complete = ["--plan", "--bundle", "C:\\Input\\update.zip", "--key", "C:\\Trust\\release.pem", "--fingerprint", new string('a', 64)];
        MaintenanceArguments parsed = Parse(MaintenanceTool.Updater, complete);
        Assert.Equal(MaintenanceLaunchMode.Plan, parsed.Mode);
        Assert.Equal(new string('A', 64), parsed.Input.Fingerprint);
        for (int first = 1; first < complete.Length; first += 2)
        {
            string[] incomplete = complete.Where((_, index) => index != first && index != first + 1).ToArray();
            Assert.Throws<ArgumentException>(() => Parse(MaintenanceTool.Updater, incomplete));
        }
    }

    /// <summary>Rejects shortened hashes, separators, nonhex characters and whitespace instead of auto-trusting a key.</summary>
    [Theory]
    [InlineData("abcd")]
    [InlineData("AA:BB")]
    [InlineData("                                                                ")]
    [InlineData("GGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGG")]
    public void FingerprintMustBeAnExactFullHexPin(string fingerprint)
    {
        Assert.Throws<ArgumentException>(() => MaintenanceArguments.NormalizeFingerprint(fingerprint));
    }

    /// <summary>Uninstaller and diagnostics never accept update secrets, bundles or fingerprint inputs.</summary>
    [Theory]
    [InlineData(MaintenanceTool.Uninstaller, "--plan", "--key", "C:\\Trust\\release.pem")]
    [InlineData(MaintenanceTool.Updater, "--diagnose", "--bundle", "C:\\Input\\update.zip")]
    [InlineData(MaintenanceTool.Updater, "--diagnose", "--fingerprint", "abcdef")]
    public void ReadOnlyModesRejectIrrelevantInputs(MaintenanceTool tool, params string[] arguments)
    {
        Assert.Throws<ArgumentException>(() => Parse(tool, arguments));
    }

    /// <summary>Allows prefilled interactive inputs without offering any implicit verification or application.</summary>
    [Fact]
    public void InteractiveInputsRemainInteractive()
    {
        MaintenanceArguments parsed = Parse(MaintenanceTool.Updater, "--bundle", "C:\\Input\\update.zip");
        Assert.Equal(MaintenanceLaunchMode.Interactive, parsed.Mode);
        Assert.Equal(string.Empty, parsed.Input.Fingerprint);
    }

    private static MaintenanceArguments Parse(MaintenanceTool tool, params string[] arguments) =>
        MaintenanceArguments.Parse(tool, arguments, "C:\\StudyDesk");
}
