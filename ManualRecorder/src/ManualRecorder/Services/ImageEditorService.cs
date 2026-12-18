using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManualRecorder.Models;

namespace ManualRecorder.Services;

public sealed class EditorSnapshot
{
    internal BitmapSource Image { get; }
    internal bool IsEmptyCanvas { get; }
    internal List<EditableAnnotation> Annotations { get; }

    internal EditorSnapshot(
        BitmapSource image,
        bool isEmptyCanvas,
        IEnumerable<EditableAnnotation> annotations)
    {
        Image = image;
        IsEmptyCanvas = isEmptyCanvas;
        Annotations = annotations.Select(item => item.Copy()).ToList();
    }
}

public sealed record ImageOverlayPayload(
    byte[] Png,
    string ExistingFile,
    double X,
    double Y,
    double Width,
    double Height,
    int ZOrder);

public sealed class ImageEditorService
{
    private sealed class BitmapSourceComparer : IEqualityComparer<BitmapSource>
    {
        public bool Equals(BitmapSource? left, BitmapSource? right) => ReferenceEquals(left, right);
        public int GetHashCode(BitmapSource source) => RuntimeHelpers.GetHashCode(source);
    }

    private const int MaximumHistoryEntries = 50;
    private const long MaximumHistoryImageBytes = 256L * 1024 * 1024;
    private const long MaximumOverlayPixelCount = 32_000_000;
    private const double MinimumFontSize = 14;
    private sealed record HistoryEntry(EditorSnapshot State, string Description);
    private readonly LinkedList<HistoryEntry> _undo = new();
    private readonly LinkedList<HistoryEntry> _redo = new();
    private BitmapSource _image;
    private readonly bool _hasOriginalImage;
    private bool _emptyCanvas;

    public BitmapSource Image => _image;
    public List<EditableAnnotation> Annotations { get; private set; } = new();
    public bool HasImageContent => _hasOriginalImage || Annotations.Any(item => item.Kind == AnnotationKind.Image);
    public bool BaseImageIsEmptyCanvas => !_hasOriginalImage;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? NextUndoDescription { get; private set; }
    public string? NextRedoDescription { get; private set; }

    public event EventHandler? HistoryChanged;

    public ImageEditorService(
        BitmapSource? image,
        IEnumerable<EditableAnnotation>? imageOverlays = null,
        bool baseImageIsEmptyCanvas = false)
    {
        _hasOriginalImage = image != null && !baseImageIsEmptyCanvas;
        _emptyCanvas = image == null;
        _image = ConvertToPbgra32(image ?? CreateTransparentImage(1, 1));
        if (imageOverlays != null)
        {
            Annotations.AddRange(imageOverlays
                .Where(item => item.Kind == AnnotationKind.Image && item.ImageSource != null)
                .Select(item => item.Copy()));
        }
    }

    public EditableAnnotation AddImageOverlay(BitmapSource source, string imageFile = "")
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.PixelWidth is < 1 or > 12_000 ||
            source.PixelHeight is < 1 or > 12_000 ||
            (long)source.PixelWidth * source.PixelHeight > 16_000_000)
        {
            throw new InvalidDataException("挿入画像のサイズが上限を超えています。");
        }
        var existingOverlayPixels = Annotations
            .Where(item => item.Kind == AnnotationKind.Image && item.ImageSource != null)
            .Sum(item => (long)item.ImageSource!.PixelWidth * item.ImageSource.PixelHeight);
        if (existingOverlayPixels + (long)source.PixelWidth * source.PixelHeight > MaximumOverlayPixelCount)
            throw new InvalidDataException("挿入画像の合計サイズが上限を超えています。");
        var image = ConvertToPbgra32(source);
        var before = CaptureSnapshot();
        var fillsCanvas = _emptyCanvas ||
                          (!_hasOriginalImage && Annotations.All(item => item.Kind != AnnotationKind.Image));
        if (fillsCanvas)
        {
            _image = CreateTransparentImage(image.PixelWidth, image.PixelHeight);
            _emptyCanvas = false;
        }
        var scale = fillsCanvas
            ? 1
            : Math.Min(1, Math.Min(
                Image.PixelWidth * 0.5 / image.PixelWidth,
                Image.PixelHeight * 0.5 / image.PixelHeight));
        var width = Math.Max(1, image.PixelWidth * scale);
        var height = Math.Max(1, image.PixelHeight * scale);
        var annotation = new EditableAnnotation
        {
            Kind = AnnotationKind.Image,
            ImageSource = image,
            ImageFile = imageFile,
            X = fillsCanvas ? 0 : (Image.PixelWidth - width) / 2,
            Y = fillsCanvas ? 0 : (Image.PixelHeight - height) / 2,
            Width = fillsCanvas ? Image.PixelWidth : width,
            Height = fillsCanvas ? Image.PixelHeight : height
        };
        Annotations.Add(annotation);
        CommitChange(before, "画像を挿入");
        return annotation;
    }

    public void ReorderImageOverlay(Guid id, bool bringForward)
    {
        var item = GetAnnotation(id);
        if (item.Kind != AnnotationKind.Image)
            throw new InvalidOperationException("画像レイヤーではありません。");
        var currentIndex = Annotations.IndexOf(item);
        var imageIndices = Annotations
            .Select((annotation, index) => (annotation, index))
            .Where(pair => pair.annotation.Kind == AnnotationKind.Image)
            .Select(pair => pair.index)
            .ToArray();
        var layerIndex = Array.IndexOf(imageIndices, currentIndex);
        var targetLayerIndex = layerIndex + (bringForward ? 1 : -1);
        if (targetLayerIndex < 0 || targetLayerIndex >= imageIndices.Length)
            return;
        var before = CaptureSnapshot();
        var otherIndex = imageIndices[targetLayerIndex];
        Annotations.RemoveAt(currentIndex);
        Annotations.Insert(otherIndex, item);
        CommitChange(before, bringForward ? "画像を前面へ移動" : "画像を背面へ移動");
    }

    public EditableAnnotation AddRectangle(Int32Rect area)
    {
        var rect = Normalize(area, Image.PixelWidth, Image.PixelHeight);
        var before = CaptureSnapshot();
        var annotation = new EditableAnnotation
        {
            Kind = AnnotationKind.Rectangle,
            X = rect.X,
            Y = rect.Y,
            Width = rect.Width,
            Height = rect.Height
        };
        Annotations.Add(annotation);
        CommitChange(before, "赤枠を追加");
        return annotation;
    }

    public EditableAnnotation AddArrow(Point start, Point end)
    {
        var before = CaptureSnapshot();
        var annotation = new EditableAnnotation
        {
            Kind = AnnotationKind.Arrow,
            Start = ClampPoint(start),
            End = ClampPoint(end)
        };
        Annotations.Add(annotation);
        CommitChange(before, "矢印を追加");
        return annotation;
    }

    public EditableAnnotation AddText(Point position, string text)
    {
        ValidateText(text);
        var fontSize = Math.Max(18, Image.PixelWidth / 40.0);
        var bounds = MeasureText(text, fontSize);
        var before = CaptureSnapshot();
        var annotation = new EditableAnnotation
        {
            Kind = AnnotationKind.Text,
            Text = text,
            X = Math.Clamp(position.X, 0, Math.Max(0, Image.PixelWidth - 1)),
            Y = Math.Clamp(position.Y, 0, Math.Max(0, Image.PixelHeight - 1)),
            Width = Math.Min(Image.PixelWidth, Math.Max(50, bounds.Width + 12)),
            Height = Math.Min(Image.PixelHeight, Math.Max(28, bounds.Height + 8)),
            FontSize = fontSize
        };
        Annotations.Add(annotation);
        CommitChange(before, "文字を追加");
        return annotation;
    }

    public void Mask(Int32Rect area)
    {
        var rect = Normalize(area, Image.PixelWidth, Image.PixelHeight);
        var before = CaptureSnapshot();
        var writable = new WriteableBitmap(Image);
        var pixels = new byte[rect.Width * rect.Height * 4];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = 0;
            pixels[index + 1] = 0;
            pixels[index + 2] = 0;
            pixels[index + 3] = 255;
        }
        writable.WritePixels(rect, pixels, rect.Width * 4, 0);
        writable.Freeze();
        _image = writable;
        foreach (var overlay in Annotations.Where(item => item.Kind == AnnotationKind.Image))
            MaskOverlay(overlay, rect);
        CommitChange(before, "機密情報をマスキング");
    }

    public void Crop(Int32Rect area)
    {
        var rect = Normalize(area, Image.PixelWidth, Image.PixelHeight);
        var before = CaptureSnapshot();
        var cropped = new CroppedBitmap(Image, rect);
        _image = ConvertToPbgra32(cropped);
        for (var index = Annotations.Count - 1; index >= 0; index--)
        {
            var item = Annotations[index];
            switch (item.Kind)
            {
                case AnnotationKind.Text:
                    if (item.X + item.Width < rect.X || item.Y + item.Height < rect.Y ||
                        item.X > rect.X + rect.Width || item.Y > rect.Y + rect.Height)
                    {
                        Annotations.RemoveAt(index);
                        continue;
                    }
                    item.X = Math.Clamp(item.X - rect.X, 0, Image.PixelWidth - 1);
                    item.Y = Math.Clamp(item.Y - rect.Y, 0, Image.PixelHeight - 1);
                    item.Width = Math.Min(item.Width, Image.PixelWidth - item.X);
                    item.Height = Math.Min(item.Height, Image.PixelHeight - item.Y);
                    break;
                case AnnotationKind.Image:
                    var imageLeft = Math.Max(item.X, rect.X);
                    var imageTop = Math.Max(item.Y, rect.Y);
                    var imageRight = Math.Min(item.X + item.Width, rect.X + rect.Width);
                    var imageBottom = Math.Min(item.Y + item.Height, rect.Y + rect.Height);
                    if (imageRight <= imageLeft || imageBottom <= imageTop ||
                        item.ImageSource == null)
                    {
                        Annotations.RemoveAt(index);
                        continue;
                    }
                    var sourceRect = new Int32Rect(
                        (int)Math.Floor((imageLeft - item.X) / item.Width * item.ImageSource.PixelWidth),
                        (int)Math.Floor((imageTop - item.Y) / item.Height * item.ImageSource.PixelHeight),
                        1,
                        1);
                    var sourceRight = (int)Math.Ceiling(
                        (imageRight - item.X) / item.Width * item.ImageSource.PixelWidth);
                    var sourceBottom = (int)Math.Ceiling(
                        (imageBottom - item.Y) / item.Height * item.ImageSource.PixelHeight);
                    sourceRect.Width = Math.Clamp(sourceRight - sourceRect.X, 1,
                        item.ImageSource.PixelWidth - sourceRect.X);
                    sourceRect.Height = Math.Clamp(sourceBottom - sourceRect.Y, 1,
                        item.ImageSource.PixelHeight - sourceRect.Y);
                    item.ImageSource = ConvertToPbgra32(new CroppedBitmap(item.ImageSource, sourceRect));
                    item.ImageFile = "";
                    item.X = imageLeft - rect.X;
                    item.Y = imageTop - rect.Y;
                    item.Width = imageRight - imageLeft;
                    item.Height = imageBottom - imageTop;
                    break;
                case AnnotationKind.Rectangle:
                    var left = Math.Max(item.X, rect.X);
                    var top = Math.Max(item.Y, rect.Y);
                    var right = Math.Min(item.X + item.Width, rect.X + rect.Width);
                    var bottom = Math.Min(item.Y + item.Height, rect.Y + rect.Height);
                    if (right <= left || bottom <= top)
                    {
                        Annotations.RemoveAt(index);
                        continue;
                    }
                    item.X = left - rect.X;
                    item.Y = top - rect.Y;
                    item.Width = right - left;
                    item.Height = bottom - top;
                    break;
                case AnnotationKind.Arrow:
                    item.Start = new Point(
                        Math.Clamp(item.Start.X - rect.X, 0, Image.PixelWidth - 1),
                        Math.Clamp(item.Start.Y - rect.Y, 0, Image.PixelHeight - 1));
                    item.End = new Point(
                        Math.Clamp(item.End.X - rect.X, 0, Image.PixelWidth - 1),
                        Math.Clamp(item.End.Y - rect.Y, 0, Image.PixelHeight - 1));
                    break;
            }
        }
        CommitChange(before, "画像を切り抜き");
    }

    public void MoveAnnotation(Guid id, Vector delta)
    {
        var item = GetAnnotation(id);
        switch (item.Kind)
        {
            case AnnotationKind.Text:
            case AnnotationKind.Rectangle:
            case AnnotationKind.Image:
                item.X = Math.Clamp(item.X + delta.X, 0, Math.Max(0, Image.PixelWidth - item.Width));
                item.Y = Math.Clamp(item.Y + delta.Y, 0, Math.Max(0, Image.PixelHeight - item.Height));
                break;
            case AnnotationKind.Arrow:
                var dx = delta.X;
                var dy = delta.Y;
                var minX = Math.Min(item.Start.X, item.End.X);
                var maxX = Math.Max(item.Start.X, item.End.X);
                var minY = Math.Min(item.Start.Y, item.End.Y);
                var maxY = Math.Max(item.Start.Y, item.End.Y);
                dx = Math.Clamp(dx, -minX, Image.PixelWidth - 1 - maxX);
                dy = Math.Clamp(dy, -minY, Image.PixelHeight - 1 - maxY);
                item.Start = new Point(item.Start.X + dx, item.Start.Y + dy);
                item.End = new Point(item.End.X + dx, item.End.Y + dy);
                break;
        }
    }

    public void ResizeText(Guid id, Rect bounds, double fontSize)
    {
        var item = GetAnnotation(id);
        if (item.Kind != AnnotationKind.Text)
        {
            throw new InvalidOperationException("文字注釈ではありません。");
        }
        item.X = Math.Clamp(bounds.X, 0, Math.Max(0, Image.PixelWidth - 1));
        item.Y = Math.Clamp(bounds.Y, 0, Math.Max(0, Image.PixelHeight - 1));
        var maxWidth = Math.Max(1, Image.PixelWidth - item.X);
        var maxHeight = Math.Max(1, Image.PixelHeight - item.Y);
        item.Width = Math.Clamp(bounds.Width, Math.Min(20, maxWidth), maxWidth);
        item.Height = Math.Clamp(bounds.Height, Math.Min(16, maxHeight), maxHeight);
        item.FontSize = Math.Clamp(fontSize, MinimumFontSize, 512);
    }

    public void ResizeTextWidthFromEdge(Guid id, EditableAnnotation original, bool leftEdge, double deltaX)
    {
        if (original.Kind != AnnotationKind.Text)
        {
            throw new InvalidOperationException("文字注釈ではありません。");
        }
        var maximumWidth = leftEdge
            ? Math.Clamp(original.X + original.Width, 1, Image.PixelWidth)
            : Math.Max(1, Image.PixelWidth - original.X);
        var minimumWidth = Math.Min(20, maximumWidth);
        var width = Math.Clamp(original.Width + (leftEdge ? -deltaX : deltaX),
            minimumWidth, maximumWidth);
        var x = leftEdge ? original.X + original.Width - width : original.X;
        ResizeText(id, new Rect(x, original.Y, width, original.Height), original.FontSize);
    }

    public void ResizeRectangle(Guid id, Rect bounds)
    {
        var item = GetAnnotation(id);
        if (item.Kind is not (AnnotationKind.Rectangle or AnnotationKind.Image))
        {
            throw new InvalidOperationException("サイズ変更できる画像または赤枠ではありません。");
        }
        item.X = Math.Clamp(bounds.X, 0, Math.Max(0, Image.PixelWidth - 1));
        item.Y = Math.Clamp(bounds.Y, 0, Math.Max(0, Image.PixelHeight - 1));
        item.Width = Math.Clamp(bounds.Width, 1, Math.Max(1, Image.PixelWidth - item.X));
        item.Height = Math.Clamp(bounds.Height, 1, Math.Max(1, Image.PixelHeight - item.Y));
    }

    public void SetArrowEndpoint(Guid id, bool isStart, Point point)
    {
        var item = GetAnnotation(id);
        if (item.Kind != AnnotationKind.Arrow)
        {
            throw new InvalidOperationException("矢印注釈ではありません。");
        }
        if (isStart)
        {
            item.Start = ClampPoint(point);
        }
        else
        {
            item.End = ClampPoint(point);
        }
    }

    public void EditText(Guid id, string text)
    {
        ValidateText(text);
        var item = GetAnnotation(id);
        if (item.Kind != AnnotationKind.Text)
        {
            throw new InvalidOperationException("文字注釈ではありません。");
        }
        var before = CaptureSnapshot();
        item.Text = text;
        var measured = MeasureText(text, item.FontSize);
        item.Width = Math.Max(item.Width, measured.Width + 12);
        item.Height = Math.Max(item.Height, measured.Height + 8);
        item.Width = Math.Min(item.Width, Image.PixelWidth - item.X);
        item.Height = Math.Min(item.Height, Image.PixelHeight - item.Y);
        CommitChange(before, "文字を編集");
    }

    public void DeleteAnnotation(Guid id)
    {
        var item = GetAnnotation(id);
        var before = CaptureSnapshot();
        Annotations.Remove(item);
        CommitChange(before, item.Kind switch
        {
            AnnotationKind.Text => "文字を削除",
            AnnotationKind.Arrow => "矢印を削除",
            AnnotationKind.Image => "挿入画像を削除",
            _ => "赤枠を削除"
        });
    }

    public EditorSnapshot CaptureSnapshot() => new(_image, _emptyCanvas, Annotations);

    public void CommitChange(EditorSnapshot before, string description)
    {
        _undo.AddLast(new HistoryEntry(before, description));
        _redo.Clear();
        UpdateHistoryDescriptions();
        TrimHistory();
        RaiseHistoryChanged();
    }

    public bool Undo()
    {
        if (_undo.Last == null)
        {
            return false;
        }
        var entry = _undo.Last.Value;
        _redo.AddLast(new HistoryEntry(CaptureSnapshot(), entry.Description));
        _undo.RemoveLast();
        Restore(entry.State);
        UpdateHistoryDescriptions();
        TrimHistory();
        RaiseHistoryChanged();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Last == null)
        {
            return false;
        }
        var entry = _redo.Last.Value;
        _undo.AddLast(new HistoryEntry(CaptureSnapshot(), entry.Description));
        _redo.RemoveLast();
        Restore(entry.State);
        UpdateHistoryDescriptions();
        TrimHistory();
        RaiseHistoryChanged();
        return true;
    }

    public void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        UpdateHistoryDescriptions();
        RaiseHistoryChanged();
    }

    public byte[] ToPng() => RenderToPng(includeImageOverlays: true);

    public byte[] ToBasePng() => RenderToPng(includeImageOverlays: false);

    public IReadOnlyList<EditableAnnotation> GetImageOverlays() =>
        Annotations.Where(item => item.Kind == AnnotationKind.Image)
            .Select(item => item.Copy())
            .ToArray();

    public IReadOnlyList<ImageOverlayPayload> ExportImageOverlays()
    {
        return Annotations
            .Where(item => item.Kind == AnnotationKind.Image && item.ImageSource != null)
            .Select((item, index) => new ImageOverlayPayload(
                EncodePng(item.ImageSource!),
                Path.IsPathRooted(item.ImageFile) ? "" : item.ImageFile,
                item.X,
                item.Y,
                item.Width,
                item.Height,
                index))
            .ToArray();
    }

    private byte[] RenderToPng(bool includeImageOverlays)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(Image, new Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
            foreach (var annotation in Annotations)
            {
                if (!includeImageOverlays && annotation.Kind == AnnotationKind.Image)
                    continue;
                DrawAnnotation(context, annotation);
            }
        }
        var flattened = new RenderTargetBitmap(
            Image.PixelWidth, Image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        flattened.Render(visual);
        flattened.Freeze();
        return EncodePng(flattened);
    }

    private static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static Geometry CreateArrowGeometry(Point start, Point end, double headLength)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.01)
        {
            return Geometry.Empty;
        }
        var ux = dx / length;
        var uy = dy / length;
        var wing = Math.Min(headLength, length * 0.55);
        var left = new Point(end.X - wing * ux - wing * 0.45 * uy,
            end.Y - wing * uy + wing * 0.45 * ux);
        var right = new Point(end.X - wing * ux + wing * 0.45 * uy,
            end.Y - wing * uy - wing * 0.45 * ux);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.LineTo(end, true, false);
            context.BeginFigure(left, false, false);
            context.LineTo(end, true, false);
            context.LineTo(right, true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static void DrawAnnotation(DrawingContext context, EditableAnnotation annotation)
    {
        switch (annotation.Kind)
        {
            case AnnotationKind.Rectangle:
                context.DrawRectangle(null, new Pen(Brushes.Red, 3),
                    new Rect(annotation.X, annotation.Y, annotation.Width, annotation.Height));
                break;
            case AnnotationKind.Arrow:
                context.DrawGeometry(null, new Pen(Brushes.Red, 4),
                    CreateArrowGeometry(annotation.Start, annotation.End, 14));
                break;
            case AnnotationKind.Text:
                var formatted = new FormattedText(
                    annotation.Text,
                    CultureInfo.GetCultureInfo("ja-JP"),
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Meiryo"), FontStyles.Normal,
                        FontWeights.SemiBold, FontStretches.Normal),
                    annotation.FontSize,
                    Brushes.Red,
                    1.0)
                {
                    MaxTextWidth = Math.Max(1, annotation.Width - 12),
                    MaxTextHeight = Math.Max(1, annotation.Height - 8),
                    Trimming = TextTrimming.CharacterEllipsis
                };
                context.DrawRectangle(Brushes.White, new Pen(Brushes.Red, 1),
                    new Rect(annotation.X, annotation.Y, annotation.Width, annotation.Height));
                context.DrawText(formatted, new Point(annotation.X + 5, annotation.Y + 3));
                break;
            case AnnotationKind.Image when annotation.ImageSource != null:
                context.DrawImage(annotation.ImageSource,
                    new Rect(annotation.X, annotation.Y, annotation.Width, annotation.Height));
                break;
        }
    }

    private EditableAnnotation GetAnnotation(Guid id) =>
        Annotations.FirstOrDefault(item => item.Id == id)
        ?? throw new InvalidOperationException("注釈が見つかりません。");

    private void Restore(EditorSnapshot state)
    {
        _image = state.Image;
        _emptyCanvas = state.IsEmptyCanvas;
        Annotations = state.Annotations.Select(item => item.Copy()).ToList();
    }

    private void TrimHistory()
    {
        while (_undo.Count > MaximumHistoryEntries)
        {
            _undo.RemoveFirst();
        }
        while (_redo.Count > MaximumHistoryEntries)
        {
            _redo.RemoveFirst();
        }
        while (EstimatedHistoryImageBytes() > MaximumHistoryImageBytes &&
               (_undo.Count > 1 || _redo.Count > 0))
        {
            if (_undo.Count > 1)
            {
                _undo.RemoveFirst();
            }
            else
            {
                _redo.RemoveFirst();
            }
        }
        UpdateHistoryDescriptions();
    }

    private long EstimatedHistoryImageBytes()
    {
        var images = _undo.Concat(_redo)
            .Select(entry => entry.State.Image)
            .Append(_image)
            .Distinct(new BitmapSourceComparer());
        return images.Sum(image => (long)image.PixelWidth * image.PixelHeight * 4);
    }

    private void UpdateHistoryDescriptions()
    {
        NextUndoDescription = _undo.Last?.Value.Description;
        NextRedoDescription = _redo.Last?.Value.Description;
    }

    private void RaiseHistoryChanged() => HistoryChanged?.Invoke(this, EventArgs.Empty);

    private Point ClampPoint(Point point) => new(
        Math.Clamp(point.X, 0, Math.Max(0, Image.PixelWidth - 1)),
        Math.Clamp(point.Y, 0, Math.Max(0, Image.PixelHeight - 1)));

    private static void ValidateText(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 500)
        {
            throw new ArgumentException("文字列を入力してください（500文字以内）。");
        }
    }

    private static Size MeasureText(string text, double fontSize)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.GetCultureInfo("ja-JP"),
            FlowDirection.LeftToRight,
            new Typeface("Meiryo"),
            fontSize,
            Brushes.Red,
            1.0);
        return new Size(Math.Max(1, formatted.Width), Math.Max(1, formatted.Height));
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

    private static BitmapSource ConvertToPbgra32(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        converted.Freeze();
        return converted;
    }

    private static void MaskOverlay(EditableAnnotation overlay, Int32Rect area)
    {
        if (overlay.ImageSource == null)
            return;
        var left = Math.Max(overlay.X, area.X);
        var top = Math.Max(overlay.Y, area.Y);
        var right = Math.Min(overlay.X + overlay.Width, area.X + area.Width);
        var bottom = Math.Min(overlay.Y + overlay.Height, area.Y + area.Height);
        if (right <= left || bottom <= top)
            return;
        var imageLeft = Math.Clamp((int)Math.Floor(
            (left - overlay.X) / overlay.Width * overlay.ImageSource.PixelWidth),
            0, overlay.ImageSource.PixelWidth - 1);
        var imageTop = Math.Clamp((int)Math.Floor(
            (top - overlay.Y) / overlay.Height * overlay.ImageSource.PixelHeight),
            0, overlay.ImageSource.PixelHeight - 1);
        var imageRight = Math.Clamp((int)Math.Ceiling(
            (right - overlay.X) / overlay.Width * overlay.ImageSource.PixelWidth),
            imageLeft + 1, overlay.ImageSource.PixelWidth);
        var imageBottom = Math.Clamp((int)Math.Ceiling(
            (bottom - overlay.Y) / overlay.Height * overlay.ImageSource.PixelHeight),
            imageTop + 1, overlay.ImageSource.PixelHeight);
        var mask = new Int32Rect(imageLeft, imageTop, imageRight - imageLeft, imageBottom - imageTop);
        var pixels = new byte[checked(mask.Width * mask.Height * 4)];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index + 3] = 255;
        }
        var writable = new WriteableBitmap(overlay.ImageSource);
        writable.WritePixels(mask, pixels, mask.Width * 4, 0);
        writable.Freeze();
        overlay.ImageSource = writable;
        overlay.ImageFile = "";
    }

    private static BitmapSource CreateTransparentImage(int width, int height)
    {
        var pixels = new byte[checked(width * height * 4)];
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null,
            pixels, width * 4);
        image.Freeze();
        return image;
    }

    public static BitmapSource FromPng(byte[] png)
    {
        using var stream = new MemoryStream(png, false);
        var decoder = new PngBitmapDecoder(
            stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("画像を読み込めませんでした。");
        }
        return ConvertToPbgra32(decoder.Frames[0]);
    }
}
