using System;
using System.Globalization;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManualRecorder.Services;
using Windows.Globalization;
using Windows.Media.Ocr;
using Xunit;
using Xunit.Sdk;

namespace ManualRecorder.Wpf.Tests;

public sealed class LocalOcrServiceTests
{
    [Fact]
    public void RecognizesJapaneseTextWhenJapaneseOcrLanguageIsInstalled()
    {
        RunSta(() =>
        {
            RequireLanguage("ja");
            var result = new LocalOcrService()
                .RecognizeAsync(CreateTextImage("保存", "ja-JP", "Meiryo"))
                .GetAwaiter()
                .GetResult();

            Assert.Contains(result.Lines, line => line.Text.Contains("保存", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void RecognizesEnglishTextWhenEnglishOcrLanguageIsInstalled()
    {
        RunSta(() =>
        {
            RequireLanguage("en");
            var result = new LocalOcrService()
                .RecognizeAsync(CreateTextImage("SAVE", "en-US", "Arial"))
                .GetAwaiter()
                .GetResult();

            Assert.Contains(result.Lines, line => line.Text.Contains("SAVE", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public void MaskedTextIsNotReturnedByOcr()
    {
        RunSta(() =>
        {
            RequireLanguage("en");
            var editor = new ImageEditorService(CreateTextImage("SECRET", "en-US", "Arial"));
            editor.Mask(new Int32Rect(0, 0, editor.Image.PixelWidth, editor.Image.PixelHeight));

            var result = new LocalOcrService()
                .RecognizeAsync(editor.Image)
                .GetAwaiter()
                .GetResult();

            Assert.DoesNotContain(result.Lines, line =>
                line.Text.Contains("SECRET", StringComparison.OrdinalIgnoreCase));
        });
    }

    private static void RequireLanguage(string prefix)
    {
        if (!OcrEngine.AvailableRecognizerLanguages.Any(language =>
                language.LanguageTag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            throw SkipException.ForSkip($"The {prefix} OCR language pack is not installed.");
        }
    }

    private static BitmapSource CreateTextImage(string text, string culture, string fontFamily)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1200, 220));
            var formatted = new FormattedText(
                text,
                CultureInfo.GetCultureInfo(culture),
                FlowDirection.LeftToRight,
                new Typeface(fontFamily),
                100,
                Brushes.Black,
                1);
            context.DrawText(formatted, new Point(50, 40));
        }
        var bitmap = new RenderTargetBitmap(1200, 220, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
