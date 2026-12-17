using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ManualRecorder.Services;

public sealed class ImageEditorService
{
    private readonly Stack<BitmapSource> _undo = new();
    private readonly Stack<BitmapSource> _redo = new();

    public BitmapSource Image { get; private set; }

    public ImageEditorService(BitmapSource image)
    {
        Image = Clone(image);
    }

    public void Mask(Int32Rect area)
    {
        Apply(drawable =>
        {
            var writeable = EnsureWriteable(drawable);
            var rect = Normalize(area, writeable.PixelWidth, writeable.PixelHeight);
            var pixels = new byte[rect.Width * 4];
            writeable.WritePixels(rect, pixels, rect.Width * 4, 0);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                pixels[i + 3] = 255;
            }
            writeable.WritePixels(rect, pixels, rect.Width * 4, 0);
            writeable.Freeze();
            return writeable;
        });
    }

    public void Rectangle(Int32Rect area)
    {
        var rect = Normalize(area, Image.PixelWidth, Image.PixelHeight);
        Apply(source => Draw(source, context =>
        {
            context.DrawRectangle(null, new Pen(Brushes.Red, Math.Max(3, Image.PixelWidth / 500.0)),
                new Rect(rect.X, rect.Y, rect.Width, rect.Height));
        }));
    }

    public void Arrow(Point start, Point end)
    {
        Apply(source => Draw(source, context =>
        {
            var pen = new Pen(Brushes.Red, Math.Max(3, Image.PixelWidth / 300.0))
            {
                EndLineCap = PenLineCap.Triangle
            };
            context.DrawLine(pen, start, end);
        }));
    }

    public void Text(Point point, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 500)
        {
            throw new ArgumentException("文字列を入力してください（500文字以内）。");
        }
        Apply(source => Draw(source, context =>
        {
            var typeface = new Typeface("Meiryo");
            var formatted = new FormattedText(
                text,
                CultureInfo.GetCultureInfo("ja-JP"),
                FlowDirection.LeftToRight,
                typeface,
                Math.Max(18, Image.PixelWidth / 40.0),
                Brushes.Red,
                1.0);
            context.DrawRectangle(Brushes.White, new Pen(Brushes.Red, 2),
                new Rect(point, new Size(formatted.Width + 8, formatted.Height + 6)));
            context.DrawText(formatted, point);
        }));
    }

    public void Crop(Int32Rect area)
    {
        var rect = Normalize(area, Image.PixelWidth, Image.PixelHeight);
        Apply(source =>
        {
            var cropped = new CroppedBitmap(source, rect);
            var result = new WriteableBitmap(cropped);
            result.Freeze();
            return result;
        });
    }

    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }
        _redo.Push(Clone(Image));
        Image = _undo.Pop();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }
        _undo.Push(Clone(Image));
        Image = _redo.Pop();
        return true;
    }

    public byte[] ToPng()
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        var result = stream.ToArray();
        Array.Clear(stream.GetBuffer(), 0, (int)stream.Length);
        return result;
    }

    private void Apply(Func<BitmapSource, BitmapSource> operation)
    {
        _undo.Push(Clone(Image));
        if (_undo.Count > 30)
        {
            var items = _undo.ToArray();
            _undo.Clear();
            for (var i = items.Length - 2; i >= 0 && i >= items.Length - 30; i--)
            {
                _undo.Push(items[i]);
            }
        }
        _redo.Clear();
        Image = operation(Clone(Image));
        Image.Freeze();
    }

    private BitmapSource Draw(BitmapSource source, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
            draw(context);
        }
        var result = new RenderTargetBitmap(
            source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    private static WriteableBitmap EnsureWriteable(BitmapSource source)
    {
        if (source is WriteableBitmap writable)
        {
            return new WriteableBitmap(writable);
        }
        var result = new WriteableBitmap(source);
        result.Freeze();
        return result;
    }

    private static Int32Rect Normalize(Int32Rect area, int width, int height)
    {
        var x1 = Math.Clamp(Math.Min(area.X, area.X + area.Width), 0, width - 1);
        var x2 = Math.Clamp(Math.Max(area.X, area.X + area.Width), 0, width);
        var y1 = Math.Clamp(Math.Min(area.Y, area.Y + area.Height), 0, height - 1);
        var y2 = Math.Clamp(Math.Max(area.Y, area.Y + area.Height), 0, height);
        if (x2 <= x1 || y2 <= y1)
        {
            throw new ArgumentException("画像上で範囲をドラッグして指定してください。");
        }
        return new Int32Rect(x1, y1, x2 - x1, y2 - y1);
    }

    public static BitmapSource Clone(BitmapSource source)
    {
        var clone = source.Clone();
        clone.Freeze();
        return clone;
    }

    public static BitmapSource FromPng(byte[] png)
    {
        using var stream = new MemoryStream(png, false);
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("画像を読み込めませんでした。");
        }
        var result = (BitmapSource)decoder.Frames[0];
        result.Freeze();
        return result;
    }
}
