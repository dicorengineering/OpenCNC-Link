using OpenCnc.Core;

namespace OpenCnc.Tests;

public sealed class EditorColorSettingsTests
{
    [Theory]
    [InlineData(EditorColorMatch.Address, "f, S, f", "F,S")]
    [InlineData(EditorColorMatch.Word, "g000, M08 G54.00 begin X-0.50", "G0,M8,G54,BEGIN,X-0.5")]
    [InlineData(EditorColorMatch.Range, "g054 .. G59", "G54..G59")]
    [InlineData(EditorColorMatch.Range, "X-5..x0", "X-5..X0")]
    [InlineData(EditorColorMatch.LinePrefix, "  [  setup", "[  SETUP")]
    public void RulesNormalizeSupportedMatches(EditorColorMatch kind, string input, string expected)
    {
        Assert.True(EditorColorSettings.TryNormalizeRule(kind, input, EditorColorPart.Whole, out var match, out _));
        Assert.Equal(expected, match);
    }

    [Theory]
    [InlineData("G59..G54")]
    [InlineData("G54..M59")]
    [InlineData("G54..G")]
    public void RangeRejectsMismatchedOrReversedAddresses(string input) =>
        Assert.False(EditorColorSettings.TryNormalizeRule(EditorColorMatch.Range, input, EditorColorPart.Whole, out _, out _));

    [Fact]
    public void ExportPreservesRulePriorityBackgroundAndPreviousOverrides()
    {
        var settings = EditorColorSettings.ReadStored("""{"NotepadBackground":"#171717","G0":"#00BF00","G":"#FF0000"}""");
        settings.Styles["ActiveLine"] = new(Background: "#334760");
        settings.Rules.Add(new(EditorColorMatch.LinePrefix, "[", EditorColorPart.Whole, new("#D84EBC", Bold: true)));
        settings.Rules.Add(new(EditorColorMatch.Address, "O", EditorColorPart.Letter, new("#8638D8", Background: "#000000")));

        var imported = EditorColorSettings.Parse(settings.Serialize());

        Assert.Equal("#171717", imported.Styles["NotepadBackground"].Background);
        Assert.Equal("#334760", imported.Styles["ActiveLine"].Background);
        Assert.Equal("#00BF00", imported.LegacyWordColors["G0"]);
        Assert.Equal("#FF0000", imported.Styles["G"].Foreground);
        Assert.Equal(settings.Rules, imported.Rules);
    }

    [Fact]
    public void ImportRejectsUnknownFormatAndMalformedColors()
    {
        Assert.Throws<InvalidDataException>(() => EditorColorSettings.Parse("""{"format":"machine-profile","version":1}"""));
        Assert.Throws<InvalidDataException>(() => EditorColorSettings.Parse("""
            {"format":"OpenCNCLink.EditorColors","version":1,"styles":{"Text":{"foreground":"red"}}}
            """));
    }
}
