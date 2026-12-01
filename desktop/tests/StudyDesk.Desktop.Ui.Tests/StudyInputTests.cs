using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Checks date and reference behavior without opening a window or taking desktop focus.</summary>
public sealed partial class NativeBindingTests
{
    /// <summary>A typed date is available immediately, without a Tab key or focus change.</summary>
    [Theory]
    [InlineData("it", "31/12/2030")]
    [InlineData("en", "12/31/2030")]
    public void RawDateUsesTheSelectedCultureImmediately(string language, string raw)
    {
        RunOnSta(() =>
        {
            LocalizationService service = LocalizationService.Instance;
            string previous = service.CurrentLanguage;
            try
            {
                service.SetLanguage(language);
                StudyDateInput input = new() { Text = raw };
                Assert.True(input.TryGetDate(out DateOnly? value));
                Assert.Equal(new DateOnly(2030, 12, 31), value);
                Assert.Equal(raw, input.Text);
            }
            finally { service.SetLanguage(previous); }
        });
    }

    /// <summary>An impossible date remains intact across a UI language change and cannot become an empty accepted value.</summary>
    [Fact]
    public void InvalidDateRemainsVisibleAndInvalidAcrossLanguages()
    {
        RunOnSta(() =>
        {
            LocalizationService service = LocalizationService.Instance;
            string previous = service.CurrentLanguage;
            try
            {
                service.SetLanguage("it");
                StudyDateInput input = new() { Text = "30/02/2030" };
                Assert.False(input.TryGetDate(out _));
                service.SetLanguage("en");
                input.RefreshCulture();
                Assert.Equal("30/02/2030", input.Text);
                Assert.False(input.TryGetDate(out _));
                input.Text = string.Empty;
                Assert.True(input.TryGetDate(out DateOnly? cleared));
                Assert.Null(cleared);
            }
            finally { service.SetLanguage(previous); }
        });
    }

    /// <summary>Changing language reformats a valid date without changing its calendar meaning.</summary>
    [Fact]
    public void ValidDateKeepsItsMeaningAcrossLanguages()
    {
        RunOnSta(() =>
        {
            LocalizationService service = LocalizationService.Instance;
            string previous = service.CurrentLanguage;
            try
            {
                service.SetLanguage("it");
                StudyDateInput input = new() { Text = "02/01/2030" };
                service.SetLanguage("en");
                input.RefreshCulture();
                Assert.True(input.TryGetDate(out DateOnly? value));
                Assert.Equal(new DateOnly(2030, 1, 2), value);
            }
            finally { service.SetLanguage(previous); }
        });
    }
}

/// <summary>Checks explicit external navigation targets without opening a browser or touching the clipboard.</summary>
public sealed class BibliographyTests
{
    /// <summary>Reference text cannot select a native executable or a credential-bearing address.</summary>
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/example.txt")]
    [InlineData("https://user:password@example.org/")]
    [InlineData(" https://example.org/")]
    public void UnsafeExternalReferenceIsRejected(string url)
    {
        Assert.Null(BibliographyFormatter.GetExternalUri(new PageSourceDto { Url = url }));
    }

    /// <summary>A DOI stays under the fixed HTTPS resolver and private notes are excluded from copyable references.</summary>
    [Fact]
    public void DoiAndBibliographyStayPlainAndSeparateFromPrivateNotes()
    {
        PageSourceDto source = new() { Id = Guid.NewGuid(), Title = "Synthetic title", Authors = "Synthetic author", Doi = "10.1234/example", Notes = "Private source note" };
        Uri? target = BibliographyFormatter.GetExternalUri(source);
        Assert.NotNull(target);
        Assert.Equal("https", target.Scheme);
        Assert.Equal("doi.org", target.Host);
        string text = BibliographyFormatter.Format(source);
        Assert.Contains(source.Title, text);
        Assert.Contains(source.Authors, text);
        Assert.DoesNotContain(source.Notes, text);
    }
}
