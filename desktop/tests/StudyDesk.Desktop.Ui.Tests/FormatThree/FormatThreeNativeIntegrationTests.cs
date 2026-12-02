using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Export;
using StudyDesk.Desktop.Editor;
using StudyDesk.Desktop.Export;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Synchronization;
using Xunit;
using Xunit.Abstractions;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Qualifies the copied full Host assembly without constructing an application, window or browser.</summary>
public sealed class FormatThreeNativeIntegrationTests
{
    private const string Layout = "{\"widthUm\":210000,\"heightUm\":297000,\"marginTopUm\":20000,\"marginRightUm\":20000,\"marginBottomUm\":20000,\"marginLeftUm\":20000}";
    private static readonly string[] NewWarningCodes = ["equation_layout_simplified", "drawing_layout_simplified", "text_box_layout_simplified"];
    private readonly ITestOutputHelper output;

    /// <summary>Uses the test runner's result sink instead of a private absolute report directory.</summary>
    /// <param name="output">The runner-owned safe evidence output.</param>
    public FormatThreeNativeIntegrationTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>The actual Host policy/client run the complete memory-transport qualification with no shim or cloned client definition.</summary>
    [Fact]
    public async Task ActualCopiedHostPassesTransportAndNativeQualification()
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "StudyDesk.dll")), Path.GetFullPath(typeof(DataServerClient).Assembly.Location), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(typeof(DataServerClient).Assembly, typeof(DocumentPolicy).Assembly);
        await FormatThreeTransportQualification.RunAsync();
        using JsonDocument result = JsonDocument.Parse(FormatThreeTransportQualification.ResultJson);
        Assert.Equal(143, result.RootElement.GetProperty("passed").GetInt32());
        Assert.Equal(0, result.RootElement.GetProperty("failed").GetInt32());
        Assert.Equal(57, result.RootElement.GetProperty("baselineAssertions").GetInt32());
        Assert.Equal(86, result.RootElement.GetProperty("newObjectAssertions").GetInt32());
        output.WriteLine(FormatThreeTransportQualification.ResultJson);
    }

    /// <summary>The native catalog exposes renderer labels with the explicit literal-safe hint override, without relying on a fallback bundle.</summary>
    [Theory]
    [InlineData("it")]
    [InlineData("en")]
    public void EmbeddedNativeCatalogContainsRendererLabelsWithApprovedLiteralSafeHint(string language)
    {
        using JsonDocument requested = ReadRendererReference("requested-resources.json");
        using JsonDocument editor = ReadRendererReference(language + ".json");
        using JsonDocument overrides = ReadRendererReference("native-resource-overrides.json");
        LocalizationService text = new(language);
        Assert.Equal(57, requested.RootElement.EnumerateObject().Count());
        Assert.Equal(943, text.Translations.Count);
        foreach (JsonProperty property in requested.RootElement.EnumerateObject())
        {
            string original = property.Value.GetProperty(language).GetString()!;
            Assert.Equal(original, editor.RootElement.GetProperty(property.Name).GetString());
            string expected = property.Name == "editor.richObject.equationHint"
                ? overrides.RootElement.GetProperty(property.Name).GetProperty(language).GetString()!
                : original;
            Assert.Equal(expected, text[property.Name]);
        }
        Assert.Single(overrides.RootElement.EnumerateObject());
        foreach (string template in text.Translations.Values)
        {
            _ = CompositeFormat.Parse(template);
        }
    }

    /// <summary>Every object warning reaches a real embedded localized resource through the actual native worker adapter.</summary>
    [Theory]
    [InlineData("it", 0)]
    [InlineData("en", 0)]
    [InlineData("it", 1)]
    [InlineData("en", 1)]
    [InlineData("it", 2)]
    [InlineData("en", 2)]
    public async Task NewObjectWarningsAreLocalizedAndRawInputUnchanged(string language, int formatValue)
    {
        string equation = EquationDataContract.Serialize(EquationDataContract.Parse(" \\frac{x_1^2}{\\sqrt{a}}+sin(α)\r\n"));
        string drawing = DrawingDataContract.Serialize(new DrawingData(DrawingKind.Arrow, DrawingAlignment.Center, 40000, 30000, new DrawingPaint(1001, "#AbCdEf", null), "literal Ω é 🩺 <text>"));
        string frame = DrawingDataContract.SerializeTextBoxLayout(new TextBoxLayout(DrawingAlignment.Right, 60000, 30000, new DrawingPaint(1001, "#123456", null), 1234));
        string body = " \r\n{\"type\":\"doc\",\"attrs\":{\"documentFormatVersion\":3,\"layout\":" + Layout + "},\"content\":[{\"type\":\"equation\",\"attrs\":{\"equation\":" + equation + "}},{\"type\":\"drawing\",\"attrs\":{\"drawing\":" + drawing + "}},{\"type\":\"textBox\",\"attrs\":{\"layout\":" + frame + "},\"content\":[{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"kept Ω é 🩺\"}]}]}]}\t ";
        DocumentPolicy.Validate(body);
        PageDto page = new(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic document three", body, 1, false, DateTimeOffset.UtcNow);
        PreparedDocumentExport prepared = await Task.Run(() => DocumentExportPolicy.Prepare(page, (NativeDocumentExportFormat)formatValue, DocumentExportPolicy.Options(language)));
        Assert.All(NewWarningCodes, warning => Assert.Contains(warning, prepared.WarningCodes));
        LocalizationService text = new(language);
        IReadOnlyList<string> keys = DocumentExportPolicy.WarningKeys(prepared.WarningCodes, false);
        Assert.All(keys, key => Assert.False(text[key].StartsWith('[')));
        Assert.False(text["status.documentObjectsServerUpgrade"].StartsWith('['));
        Assert.Equal(body, page.ContentJson);
        byte[] owned = prepared.GetBytes(); byte original = owned[0]; owned[0] ^= 0xff;
        Assert.Equal(original, prepared.GetBytes()[0]);
    }
    private static JsonDocument ReadRendererReference(string name)
    {
        using Stream stream = typeof(FormatThreeNativeIntegrationTests).Assembly.GetManifestResourceStream("FormatThree.RendererReference." + name)
            ?? throw new InvalidDataException("A renderer test reference resource is missing.");
        return JsonDocument.Parse(stream);
    }
}
