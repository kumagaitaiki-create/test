using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ManualRecorder.Services;

public sealed record OcrTextLine(string Text, string Language)
{
    public string DisplayText => $"{Language}: {Text}";
}

public sealed record LocalOcrResult(IReadOnlyList<OcrTextLine> Lines, string Status);

public sealed class LocalOcrService
{
    private sealed record Recognizer(string Label, OcrEngine Engine);

    public async Task<LocalOcrResult> RecognizeAsync(BitmapSource image)
    {
        var availableLanguages = OcrEngine.AvailableRecognizerLanguages;
        var recognizers = new List<Recognizer>();
        var missingLanguages = new List<string>();
        AddRecognizer("日本語", "ja", availableLanguages, recognizers, missingLanguages);
        AddRecognizer("英語", "en", availableLanguages, recognizers, missingLanguages);

        if (recognizers.Count == 0)
        {
            throw new InvalidOperationException(
                "利用可能な日本語または英語のWindows OCR言語パックがありません。Windowsの言語設定からOCR機能を追加してください。");
        }

        using var bitmap = await DecodeBitmapAsync(EncodePng(image));
        var lines = new List<OcrTextLine>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recognizer in recognizers)
        {
            var result = await recognizer.Engine.RecognizeAsync(bitmap);
            foreach (var line in result.Lines)
            {
                var text = line.Text.Trim();
                if (text.Length > 0 && seen.Add(text))
                {
                    lines.Add(new OcrTextLine(text, recognizer.Label));
                }
            }
        }

        var usedLanguages = string.Join("・", recognizers.Select(item => item.Label));
        var status = $"ローカルOCRを実行しました（{usedLanguages}）。";
        if (missingLanguages.Count > 0)
        {
            status += $" {string.Join("・", missingLanguages)}のOCR言語パックがないため、その言語では解析していません。";
        }
        if (lines.Count == 0)
        {
            status += "文字を認識できませんでした。";
        }
        return new LocalOcrResult(lines, status);
    }

    private static void AddRecognizer(
        string label,
        string languagePrefix,
        IReadOnlyList<Language> availableLanguages,
        ICollection<Recognizer> recognizers,
        ICollection<string> missingLanguages)
    {
        var language = availableLanguages.FirstOrDefault(candidate =>
            candidate.LanguageTag.StartsWith(languagePrefix, StringComparison.OrdinalIgnoreCase));
        if (language == null)
        {
            missingLanguages.Add(label);
            return;
        }

        var engine = OcrEngine.TryCreateFromLanguage(language);
        if (engine == null)
        {
            missingLanguages.Add(label);
            return;
        }
        recognizers.Add(new Recognizer(label, engine));
    }

    private static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static async Task<SoftwareBitmap> DecodeBitmapAsync(byte[] png)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(png);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        return await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }
}

public enum OcrAction
{
    Click,
    Enter,
    Select,
    Verify
}

public enum OcrTargetType
{
    Button,
    InputField,
    CheckBox,
    Tab,
    MenuItem,
    Other
}

public static class OcrDescriptionComposer
{
    public static string CreateCandidate(
        IEnumerable<string> selectedText,
        OcrAction action,
        OcrTargetType targetType,
        string inputValue,
        string confirmationText)
    {
        var target = string.Join("、", selectedText
            .Select(item => item.Trim())
            .Where(item => item.Length > 0));
        if (target.Length == 0)
        {
            return "";
        }

        var actionText = action switch
        {
            OcrAction.Click => $"「{target}」{TargetTypeName(targetType)}をクリック",
            OcrAction.Enter when !string.IsNullOrWhiteSpace(inputValue) =>
                $"「{target}」{TargetTypeName(targetType)}に「{inputValue.Trim()}」と入力",
            OcrAction.Enter => "",
            OcrAction.Select => $"「{target}」{TargetTypeName(targetType)}を選択",
            OcrAction.Verify => $"「{target}」が表示されていることを確認します。",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        if (actionText.Length == 0)
        {
            return "";
        }
        if (action == OcrAction.Verify)
        {
            return actionText;
        }
        if (string.IsNullOrWhiteSpace(confirmationText))
        {
            return $"{actionText}します。";
        }
        var actionWithConfirmation = $"{actionText}し、「{confirmationText.Trim()}」が表示されたことを確認します。";
        return actionWithConfirmation;
    }

    private static string TargetTypeName(OcrTargetType targetType) => targetType switch
    {
        OcrTargetType.Button => "ボタン",
        OcrTargetType.InputField => "入力欄",
        OcrTargetType.CheckBox => "チェックボックス",
        OcrTargetType.Tab => "タブ",
        OcrTargetType.MenuItem => "メニュー項目",
        OcrTargetType.Other => "",
        _ => throw new ArgumentOutOfRangeException(nameof(targetType))
    };
}
