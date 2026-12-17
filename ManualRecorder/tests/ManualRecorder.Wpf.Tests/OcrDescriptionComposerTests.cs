using ManualRecorder.Services;
using Xunit;

namespace ManualRecorder.Wpf.Tests;

public sealed class OcrDescriptionComposerTests
{
    [Fact]
    public void CreateCandidate_UsesOnlySelectedJapaneseAndEnglishText()
    {
        var candidate = OcrDescriptionComposer.CreateCandidate(
            new[] { "Save", "保存" },
            OcrDescriptionTemplate.Click);

        Assert.Equal("「Save、保存」をクリックします。", candidate);
    }

    [Fact]
    public void CreateCandidate_ReturnsNoGuessWhenNothingIsSelected()
    {
        Assert.Equal("", OcrDescriptionComposer.CreateCandidate(
            new[] { " ", "" }, OcrDescriptionTemplate.Verify));
    }
}
