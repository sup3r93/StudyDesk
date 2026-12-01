using Xunit;

namespace StudyDesk.Desktop.Ui.Tests;

/// <summary>Prevents passive snapshots from rewriting legacy document JSON.</summary>
public sealed class SnapshotContentTests
{
    /// <summary>Only the four legal JSON whitespace characters outside the object may be ignored.</summary>
    [Fact]
    public void ExteriorJsonWhitespaceDoesNotCreateAnEdit()
    {
        const string original = "{\n  \"type\": \"doc\", \"content\": []\n}";
        Assert.True(MainWindow.SnapshotContentUnchanged(original, " \r\n\t" + original + "\r\n"));
        Assert.True(MainWindow.SnapshotContentUnchanged(original, original));
    }

    /// <summary>Interior formatting, attributes and actual text remain significant.</summary>
    [Theory]
    [InlineData("{\"type\":\"doc\"}", "{ \"type\":\"doc\"}")]
    [InlineData("{\"type\":\"doc\",\"attrs\":{}}", "{\"type\":\"doc\"}")]
    [InlineData("{\"text\":\"a b\"}", "{\"text\":\"ab\"}")]
    [InlineData("{}", "\u00a0{}\u00a0")]
    public void MeaningfulOrInteriorChangesAreNotSilentlyNormalized(string snapshot, string stored)
    {
        Assert.False(MainWindow.SnapshotContentUnchanged(snapshot, stored));
    }
}
