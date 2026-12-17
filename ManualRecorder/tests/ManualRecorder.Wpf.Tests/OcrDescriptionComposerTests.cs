using ManualRecorder.Services;
using Xunit;

namespace ManualRecorder.Wpf.Tests;

public sealed class OcrDescriptionComposerTests
{
    [Fact]
    public void CreateCandidate_ClickIncludesSelectedJapaneseAndEnglishTextAndTargetType()
    {
        var candidate = OcrDescriptionComposer.CreateCandidate(
            new[] { "Save", "保存" },
            OcrAction.Click,
            OcrTargetType.Button,
            "",
            "");

        Assert.Equal("「Save、保存」ボタンをクリックします。", candidate);
    }

    [Fact]
    public void CreateCandidate_EnterIncludesProvidedValueAndOptionalConfirmation()
    {
        var candidate = OcrDescriptionComposer.CreateCandidate(
            new[] { "ユーザー名" },
            OcrAction.Enter,
            OcrTargetType.InputField,
            "taro",
            "ログインしました");

        Assert.Equal(
            "「ユーザー名」入力欄に「taro」と入力し、「ログインしました」が表示されたことを確認します。",
            candidate);
    }

    [Fact]
    public void CreateCandidate_SelectAndVerifyUseTheChosenAction()
    {
        var selection = OcrDescriptionComposer.CreateCandidate(
            new[] { "設定" }, OcrAction.Select, OcrTargetType.Tab, "", "");
        var verification = OcrDescriptionComposer.CreateCandidate(
            new[] { "完了" }, OcrAction.Verify, OcrTargetType.Other, "", "ignored");

        Assert.Equal("「設定」タブを選択します。", selection);
        Assert.Equal("「完了」が表示されていることを確認します。", verification);
    }

    [Fact]
    public void CreateCandidate_ReturnsNoGuessWhenTargetOrRequiredInputIsMissing()
    {
        Assert.Equal("", OcrDescriptionComposer.CreateCandidate(
            new[] { " ", "" }, OcrAction.Click, OcrTargetType.Button, "", ""));
        Assert.Equal("", OcrDescriptionComposer.CreateCandidate(
            new[] { "検索" }, OcrAction.Enter, OcrTargetType.InputField, " ", ""));
    }
}
