using System.Text.RegularExpressions;
using System.Windows;
using StudyDesk.Maintenance;
using StudyDesk.Maintenance.Ui;
using Xunit;

namespace StudyDesk.Maintenance.Ui.Tests;

/// <summary>Tests bilingual review content and approval guards without constructing or showing a WPF window.</summary>
public sealed partial class MaintenancePresentationTests
{
    /// <summary>Every localized resource is present and retains the same formatting arguments in both languages.</summary>
    [Fact]
    public void BothLanguagesHaveCompleteMatchingResources()
    {
        MaintenanceStrings english = new("en");
        MaintenanceStrings italian = new("it");
        Assert.Equal(english.Translations.Keys.Order(StringComparer.Ordinal), italian.Translations.Keys.Order(StringComparer.Ordinal));
        foreach ((string resource, string text) in english.Translations)
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.False(string.IsNullOrWhiteSpace(italian[resource]));
            Assert.Equal(Placeholders().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal),
                Placeholders().Matches(italian[resource]).Select(match => match.Value).Order(StringComparer.Ordinal));
            Assert.NotEmpty(english.Format(resource, "A", 1, 2));
            Assert.NotEmpty(italian.Format(resource, "A", 1, 2));
        }
        Assert.Equal("it", new MaintenanceStrings().Language);
        Assert.Throws<ArgumentException>(() => new MaintenanceStrings("de"));
    }

    /// <summary>Includes the complete source, destination, version pair, independent pin and every file/hash.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void UpdateReviewNeverTruncatesIdentityOrTrustData(string language)
    {
        MaintenancePreview plan = CreatePreview(MaintenanceTool.Updater);
        string review = MaintenancePreviewText.Format(plan, new MaintenanceStrings(language));
        foreach (string expected in new[] { plan.Input.Root, plan.Input.BundlePath, plan.Input.PublicKeyPath, plan.PlanId,
            plan.InstallationId, plan.CurrentVersion, plan.TargetVersion, plan.KeyFingerprint })
        {
            Assert.Contains(expected, review, StringComparison.Ordinal);
        }
        foreach (MaintenanceFile file in plan.Files)
        {
            Assert.Contains(file.RelativePath, review, StringComparison.Ordinal);
            Assert.Contains(file.Sha256, review, StringComparison.Ordinal);
        }
    }

    /// <summary>Lists exact retained paths and the uninstaller residue without promising complete folder deletion.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void RemovalReviewIncludesUnknownSelfAndPersonalDataNotice(string language)
    {
        MaintenanceStrings strings = new(language);
        MaintenancePreview plan = CreatePreview(MaintenanceTool.Uninstaller);
        string review = MaintenancePreviewText.Format(plan, strings);
        Assert.Contains("notes\\personal.txt", review, StringComparison.Ordinal);
        Assert.Contains("Uninstaller.exe", review, StringComparison.Ordinal);
        Assert.Contains("runtime/state/installation.lock", review, StringComparison.Ordinal);
        Assert.Contains(strings["personalData"], review, StringComparison.Ordinal);
        Assert.Contains(strings["uninstallResidue"], review, StringComparison.Ordinal);
        Assert.DoesNotContain(plan.KeyFingerprint, review, StringComparison.Ordinal);
    }

    /// <summary>Approval and apply remain unavailable until Core has successfully verified an exact plan.</summary>
    [Fact]
    public async Task MissingOrInvalidPlanCannotBeAcknowledgedOrApplied()
    {
        using MaintenanceController controller = new(MaintenanceTool.Updater,
            new MaintenanceInput("relative-root", string.Empty, string.Empty, string.Empty), new MaintenanceStrings("en"));
        bool confirmationCalled = false;
        controller.AcknowledgeReview(true);
        await controller.ApplyAsync(_ => confirmationCalled = true);
        Assert.False(confirmationCalled);
        Assert.False(controller.CanApply);
        await controller.VerifyAsync();
        Assert.Null(controller.Preview);
        Assert.False(controller.IsBusy);
        Assert.False(controller.CanCancel);
        Assert.False(controller.RecoveryRequired);
        Assert.Equal(controller.Strings["error.validation"], controller.Status);
        controller.AcknowledgeReview(true);
        Assert.False(controller.ReviewAcknowledged);
        controller.ChangeInput(new MaintenanceInput("C:\\Other", string.Empty, string.Empty, string.Empty));
        Assert.Equal(controller.Strings["status.changed"], controller.Status);
        Assert.False(controller.CanApply);
        Assert.Null(Application.Current);
    }

    private static MaintenancePreview CreatePreview(MaintenanceTool tool) => new(tool,
        new MaintenanceInput("C:\\StudyDesk", "C:\\Input\\update.zip", "C:\\Trust\\release.pem", new string('A', 64)),
        "plan-identity", "installation-identity", "1.0.0", "1.1.0", new string('A', 64),
        [new MaintenanceFile("runtime/app/1.1.0/app/StudyDesk.Desktop.exe", 1024, new string('1', 64)),
            new MaintenanceFile("runtime/app/1.1.0/app/Localization/it.json", 256, new string('2', 64))],
        ["notes\\personal.txt"], ["Uninstaller.exe", "runtime/state/installation.lock"], 1280);

    [GeneratedRegex(@"\{\d+(?:[^}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholders();
}
