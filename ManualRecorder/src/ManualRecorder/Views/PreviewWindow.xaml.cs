using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ManualRecorder.Models;
using ManualRecorder.Services;
using Path = System.Windows.Shapes.Path;

namespace ManualRecorder.Views;

public sealed partial class PreviewWindow : Window
{
    private enum HandlePosition
    {
        TopLeft,
        TopCenter,
        TopRight,
        RightCenter,
        BottomLeft,
        BottomCenter,
        BottomRight,
        LeftCenter,
        ArrowStart,
        ArrowEnd
    }

    private sealed record HandleTag(Guid AnnotationId, HandlePosition Position);

    private readonly ImageEditorService _editor;
    private readonly bool _sensitiveConfirmation;
    private readonly Dictionary<Guid, FrameworkElement> _annotationVisuals = new();
    private readonly List<Thumb> _selectionHandles = new();
    private Guid? _selectedId;
    private Guid? _draggingAnnotationId;
    private FrameworkElement? _draggingVisual;
    private EditorSnapshot? _moveSnapshot;
    private Point _lastImagePointer;
    private bool _moveChanged;
    private Guid? _resizingAnnotationId;
    private EditorSnapshot? _resizeSnapshot;
    private EditableAnnotation? _resizeOriginal;
    private HandlePosition _resizeHandle;
    private Vector _resizeDelta;
    private Point? _drawingStartCanvas;
    private Rectangle? _shapePreview;
    private Path? _arrowPreview;
    private Point? _arrowStartImage;
    private double _scaleX = 1;
    private double _scaleY = 1;
    private double _imageLeft;
    private double _imageTop;
    private double _displayScale = 1;

    public byte[]? AcceptedPng { get; private set; }
    public byte[]? AcceptedBasePng { get; private set; }
    public bool AcceptedBaseImageIsEmptyCanvas { get; private set; }
    public IReadOnlyList<ImageOverlayPayload> AcceptedImageOverlays { get; private set; } =
        Array.Empty<ImageOverlayPayload>();
    public bool RetakeRequested { get; private set; }
    public string StepDescription => DescriptionBox.Text.Trim();
    public string StepNote => NoteBox.Text.Trim();
    public string StepCaution => CautionBox.Text.Trim();

    public PreviewWindow(
        BitmapSource? image,
        bool sensitiveConfirmation,
        bool isReplacement,
        bool simpleMode = false,
        IEnumerable<EditableAnnotation>? imageOverlays = null,
        bool baseImageIsEmptyCanvas = false)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _editor = new ImageEditorService(image, imageOverlays, baseImageIsEmptyCanvas);
        _sensitiveConfirmation = sensitiveConfirmation;
        EditToolsExpander.IsExpanded = !simpleMode;
        if (simpleMode)
        {
            NoteLabel.Visibility = Visibility.Collapsed;
            NoteBox.Visibility = Visibility.Collapsed;
            CautionLabel.Visibility = Visibility.Collapsed;
            CautionBox.Visibility = Visibility.Collapsed;
        }
        _editor.HistoryChanged += Editor_HistoryChanged;
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
        Closed += PreviewWindow_Closed;
        TemplateButton.Click += TemplateButton_Click;
        UpdateHistoryButtons();
        UpdateEditModeHint();
    }

    private void PreviewWindow_Closed(object? sender, EventArgs e) => _editor.ClearHistory();

    public void SetExistingText(string description, string note, string caution)
    {
        DescriptionBox.Text = description;
        DescriptionBox.Foreground = Brushes.Black;
        NoteBox.Text = note;
        CautionBox.Text = caution;
    }

    private void Redraw()
    {
        ImageCanvas.Children.Clear();
        _annotationVisuals.Clear();
        _selectionHandles.Clear();
        if (_editor.Image.PixelWidth == 0 || _editor.Image.PixelHeight == 0)
        {
            return;
        }

        var availableWidth = Math.Max(100, ImageCanvas.ActualWidth);
        var availableHeight = Math.Max(100, ImageCanvas.ActualHeight);
        _displayScale = Math.Min(availableWidth / _editor.Image.PixelWidth,
            availableHeight / _editor.Image.PixelHeight);
        var displayWidth = _editor.Image.PixelWidth * _displayScale;
        var displayHeight = _editor.Image.PixelHeight * _displayScale;
        _imageLeft = (availableWidth - displayWidth) / 2;
        _imageTop = (availableHeight - displayHeight) / 2;
        _scaleX = _editor.Image.PixelWidth / displayWidth;
        _scaleY = _editor.Image.PixelHeight / displayHeight;

        var imageControl = new Image
        {
            Source = _editor.Image,
            Width = displayWidth,
            Height = displayHeight
        };
        Canvas.SetLeft(imageControl, _imageLeft);
        Canvas.SetTop(imageControl, _imageTop);
        ImageCanvas.Children.Add(imageControl);

        foreach (var annotation in _editor.Annotations)
        {
            AddAnnotationVisual(annotation);
        }
        UpdateSelectionOverlay();
        UpdateHistoryButtons();
    }

    private void AddAnnotationVisual(EditableAnnotation annotation)
    {
        FrameworkElement visual;
        switch (annotation.Kind)
        {
            case AnnotationKind.Text:
                visual = new Border
                {
                    Child = new TextBlock
                    {
                        Text = annotation.Text,
                        FontFamily = new FontFamily("Meiryo"),
                        FontSize = annotation.FontSize * _displayScale,
                        Foreground = Brushes.Red,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    },
                    Width = annotation.Width / _scaleX,
                    Height = annotation.Height / _scaleY,
                    Background = Brushes.White,
                    BorderBrush = _selectedId == annotation.Id ? Brushes.DodgerBlue : Brushes.Red,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(5, 3, 5, 3),
                    Cursor = Cursors.SizeAll,
                    Tag = annotation.Id,
                    IsHitTestVisible = IsObjectSelectionMode
                };
                Canvas.SetLeft(visual, _imageLeft + annotation.X / _scaleX);
                Canvas.SetTop(visual, _imageTop + annotation.Y / _scaleY);
                break;
            case AnnotationKind.Image when annotation.ImageSource != null:
                visual = new Border
                {
                    Child = new Image
                    {
                        Source = annotation.ImageSource,
                        Stretch = Stretch.Fill
                    },
                    Width = annotation.Width / _scaleX,
                    Height = annotation.Height / _scaleY,
                    BorderBrush = _selectedId == annotation.Id ? Brushes.DodgerBlue : Brushes.Transparent,
                    BorderThickness = _selectedId == annotation.Id ? new Thickness(2) : new Thickness(0),
                    Cursor = Cursors.SizeAll,
                    Tag = annotation.Id,
                    IsHitTestVisible = IsObjectSelectionMode
                };
                Canvas.SetLeft(visual, _imageLeft + annotation.X / _scaleX);
                Canvas.SetTop(visual, _imageTop + annotation.Y / _scaleY);
                break;
            case AnnotationKind.Rectangle:
                visual = new Rectangle
                {
                    Width = annotation.Width / _scaleX,
                    Height = annotation.Height / _scaleY,
                    Stroke = _selectedId == annotation.Id ? Brushes.DodgerBlue : Brushes.Red,
                    StrokeThickness = 3,
                    Fill = Brushes.Transparent,
                    Cursor = Cursors.SizeAll,
                    Tag = annotation.Id,
                    IsHitTestVisible = IsObjectSelectionMode
                };
                Canvas.SetLeft(visual, _imageLeft + annotation.X / _scaleX);
                Canvas.SetTop(visual, _imageTop + annotation.Y / _scaleY);
                break;
            case AnnotationKind.Arrow:
                var path = new Path
                {
                    Data = BuildCanvasArrow(annotation.Start, annotation.End),
                    Stroke = _selectedId == annotation.Id ? Brushes.DodgerBlue : Brushes.Red,
                    StrokeThickness = 4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Fill = Brushes.Transparent,
                    Cursor = Cursors.SizeAll,
                    Tag = annotation.Id,
                    IsHitTestVisible = IsObjectSelectionMode
                };
                visual = path;
                break;
            default:
                return;
        }

        visual.MouseLeftButtonDown += Annotation_MouseLeftButtonDown;
        visual.MouseMove += Annotation_MouseMove;
        visual.MouseLeftButtonUp += Annotation_MouseLeftButtonUp;
        ImageCanvas.Children.Add(visual);
        _annotationVisuals[annotation.Id] = visual;
    }

    private void UpdateAnnotationVisual(EditableAnnotation annotation)
    {
        if (!_annotationVisuals.TryGetValue(annotation.Id, out var visual))
        {
            return;
        }
        switch (annotation.Kind)
        {
            case AnnotationKind.Text when visual is Border border && border.Child is TextBlock text:
                Canvas.SetLeft(border, _imageLeft + annotation.X / _scaleX);
                Canvas.SetTop(border, _imageTop + annotation.Y / _scaleY);
                border.Width = annotation.Width / _scaleX;
                border.Height = annotation.Height / _scaleY;
                text.Text = annotation.Text;
                text.FontSize = annotation.FontSize * _displayScale;
                break;
            case AnnotationKind.Image when visual is Border layer:
                Canvas.SetLeft(layer, _imageLeft + annotation.X / _scaleX);
                Canvas.SetTop(layer, _imageTop + annotation.Y / _scaleY);
                layer.Width = annotation.Width / _scaleX;
                layer.Height = annotation.Height / _scaleY;
                layer.BorderBrush = _selectedId == annotation.Id ? Brushes.DodgerBlue : Brushes.Transparent;
                layer.BorderThickness = _selectedId == annotation.Id ? new Thickness(2) : new Thickness(0);
                break;
            case AnnotationKind.Rectangle when visual is Rectangle rectangle:
                Canvas.SetLeft(rectangle, _imageLeft + annotation.X / _scaleX);
                Canvas.SetTop(rectangle, _imageTop + annotation.Y / _scaleY);
                rectangle.Width = annotation.Width / _scaleX;
                rectangle.Height = annotation.Height / _scaleY;
                break;
            case AnnotationKind.Arrow when visual is Path path:
                path.Data = BuildCanvasArrow(annotation.Start, annotation.End);
                break;
        }
        PositionSelectionHandles();
    }

    private Geometry BuildCanvasArrow(Point start, Point end)
    {
        return ImageEditorService.CreateArrowGeometry(
            ToCanvasPoint(start), ToCanvasPoint(end), 14 * _displayScale);
    }

    private bool IsObjectSelectionMode => SelectedEditMode is "選択" or "文字" or "矢印";
    private string? SelectedEditMode => (EditMode.SelectedItem as ComboBoxItem)?.Content?.ToString();

    private Point ToCanvasPoint(Point imagePoint) => new(
        _imageLeft + imagePoint.X / _scaleX,
        _imageTop + imagePoint.Y / _scaleY);

    private Point ToImagePoint(Point canvasPoint) => new(
        Math.Clamp((canvasPoint.X - _imageLeft) * _scaleX, 0, _editor.Image.PixelWidth - 1),
        Math.Clamp((canvasPoint.Y - _imageTop) * _scaleY, 0, _editor.Image.PixelHeight - 1));

    private Int32Rect ToImageRect(Point start, Point end)
    {
        var imageStart = ToImagePoint(start);
        var imageEnd = ToImagePoint(end);
        var x1 = (int)Math.Round(Math.Min(imageStart.X, imageEnd.X));
        var y1 = (int)Math.Round(Math.Min(imageStart.Y, imageEnd.Y));
        var x2 = (int)Math.Round(Math.Max(imageStart.X, imageEnd.X));
        var y2 = (int)Math.Round(Math.Max(imageStart.Y, imageEnd.Y));
        return new Int32Rect(x1, y1, x2 - x1, y2 - y1);
    }

    private void ImageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ImageCanvas.Focus();
        if (ImageCanvas.Children.Count == 0)
        {
            return;
        }

        var mode = SelectedEditMode;
        var position = e.GetPosition(ImageCanvas);
        if (mode == "選択")
        {
            SelectAnnotation(null);
            return;
        }
        if (mode == "文字")
        {
            _drawingStartCanvas = position;
            return;
        }
        if (mode == "矢印")
        {
            SelectAnnotation(null);
            _arrowStartImage = ToImagePoint(position);
            _arrowPreview = new Path
            {
                Stroke = Brushes.Red,
                StrokeThickness = 4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Opacity = 0.45,
                IsHitTestVisible = false
            };
            _arrowPreview.Data = BuildCanvasArrow(_arrowStartImage.Value, _arrowStartImage.Value);
            ImageCanvas.Children.Add(_arrowPreview);
            ImageCanvas.CaptureMouse();
            return;
        }

        SelectAnnotation(null);
        _drawingStartCanvas = position;
        _shapePreview = new Rectangle
        {
            Stroke = Brushes.Red,
            StrokeThickness = 2,
            Fill = Brushes.Transparent,
            Opacity = 0.65,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(_shapePreview, position.X);
        Canvas.SetTop(_shapePreview, position.Y);
        ImageCanvas.Children.Add(_shapePreview);
        ImageCanvas.CaptureMouse();
    }

    private void ImageCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(ImageCanvas);
        if (_arrowPreview != null && _arrowStartImage != null &&
            e.LeftButton == MouseButtonState.Pressed)
        {
            _arrowPreview.Data = BuildCanvasArrow(_arrowStartImage.Value, ToImagePoint(position));
        }
        else if (_shapePreview != null && _drawingStartCanvas != null &&
                 e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateRectanglePreview(_shapePreview, _drawingStartCanvas.Value, position);
        }
    }

    private void ImageCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_arrowPreview != null && _arrowStartImage != null)
        {
            var start = _arrowStartImage.Value;
            var end = ToImagePoint(e.GetPosition(ImageCanvas));
            CancelArrowPreview();
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            if (Math.Sqrt(dx * dx + dy * dy) >= 10)
            {
                var annotation = _editor.AddArrow(start, end);
                SelectAnnotation(annotation.Id);
                Redraw();
            }
            ImageCanvas.ReleaseMouseCapture();
            return;
        }

        if (_drawingStartCanvas == null)
        {
            return;
        }
        var startCanvas = _drawingStartCanvas.Value;
        var endCanvas = e.GetPosition(ImageCanvas);
        _drawingStartCanvas = null;
        if (_shapePreview != null)
        {
            ImageCanvas.Children.Remove(_shapePreview);
            _shapePreview = null;
        }
        try
        {
            switch (SelectedEditMode)
            {
                case "文字":
                    AddTextAt(ToImagePoint(startCanvas));
                    break;
                case "マスキング":
                    _editor.Mask(ToImageRect(startCanvas, endCanvas));
                    Redraw();
                    break;
                case "赤枠":
                    var box = _editor.AddRectangle(ToImageRect(startCanvas, endCanvas));
                    SelectAnnotation(box.Id);
                    Redraw();
                    break;
                case "切り抜き":
                    _editor.Crop(ToImageRect(startCanvas, endCanvas));
                    SelectAnnotation(null);
                    Redraw();
                    break;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "画像編集", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            ImageCanvas.ReleaseMouseCapture();
        }
    }

    private void AddTextAt(Point point)
    {
        var dialog = new TextInputWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            var annotation = _editor.AddText(point, dialog.InputText);
            SelectAnnotation(annotation.Id);
            Redraw();
        }
    }

    private void Annotation_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not Guid id ||
            !IsObjectSelectionMode)
        {
            return;
        }
        var annotation = FindAnnotation(id);
        SelectAnnotation(id);
        if (e.ClickCount == 2 && annotation.Kind == AnnotationKind.Text)
        {
            EditTextAnnotation(annotation);
            e.Handled = true;
            return;
        }

        _draggingAnnotationId = id;
        _draggingVisual = element;
        _moveSnapshot = _editor.CaptureSnapshot();
        _lastImagePointer = ToImagePoint(e.GetPosition(ImageCanvas));
        _moveChanged = false;
        element.CaptureMouse();
        e.Handled = true;
    }

    private void Annotation_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingAnnotationId == null || _draggingVisual == null ||
            e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var current = ToImagePoint(e.GetPosition(ImageCanvas));
        var delta = current - _lastImagePointer;
        if (Math.Abs(delta.X) > 0.01 || Math.Abs(delta.Y) > 0.01)
        {
            _editor.MoveAnnotation(_draggingAnnotationId.Value, delta);
            _lastImagePointer = current;
            _moveChanged = true;
            UpdateAnnotationVisual(FindAnnotation(_draggingAnnotationId.Value));
        }
        e.Handled = true;
    }

    private void Annotation_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingAnnotationId == null)
        {
            return;
        }
        _draggingVisual?.ReleaseMouseCapture();
        if (_moveChanged && _moveSnapshot != null)
        {
            _editor.CommitChange(_moveSnapshot, "図形を移動");
        }
        _draggingAnnotationId = null;
        _draggingVisual = null;
        _moveSnapshot = null;
        Redraw();
        e.Handled = true;
    }

    private void EditTextAnnotation(EditableAnnotation annotation)
    {
        var dialog = new TextInputWindow(annotation.Text) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.InputText != annotation.Text)
        {
            _editor.EditText(annotation.Id, dialog.InputText);
            Redraw();
        }
    }

    private void SelectAnnotation(Guid? id)
    {
        _selectedId = id;
        UpdateSelectionOverlay();
        DeleteAnnotationButton.IsEnabled = id.HasValue;
        var imageSelected = id.HasValue &&
            _editor.Annotations.Any(item => item.Id == id.Value && item.Kind == AnnotationKind.Image);
        BringForwardButton.IsEnabled = imageSelected;
        SendBackwardButton.IsEnabled = imageSelected;
    }

    private void UpdateSelectionOverlay()
    {
        foreach (var handle in _selectionHandles)
        {
            ImageCanvas.Children.Remove(handle);
        }
        _selectionHandles.Clear();
        foreach (var pair in _annotationVisuals)
        {
            if (pair.Value is Border border)
            {
                border.BorderBrush = _selectedId == pair.Key ? Brushes.DodgerBlue : Brushes.Red;
                if (_editor.Annotations.FirstOrDefault(item => item.Id == pair.Key)?.Kind == AnnotationKind.Image)
                {
                    border.BorderThickness = _selectedId == pair.Key
                        ? new Thickness(2)
                        : new Thickness(0);
                }
            }
            else if (pair.Value is Rectangle rectangle)
            {
                rectangle.Stroke = _selectedId == pair.Key ? Brushes.DodgerBlue : Brushes.Red;
            }
            else if (pair.Value is Path path)
            {
                path.Stroke = _selectedId == pair.Key ? Brushes.DodgerBlue : Brushes.Red;
            }
        }
        if (_selectedId == null)
        {
            return;
        }
        var annotation = _editor.Annotations.FirstOrDefault(item => item.Id == _selectedId.Value);
        if (annotation == null)
        {
            _selectedId = null;
            return;
        }
        if (annotation.Kind is AnnotationKind.Text or AnnotationKind.Rectangle or AnnotationKind.Image)
        {
            AddResizeHandle(annotation.Id, HandlePosition.TopLeft);
            AddResizeHandle(annotation.Id, HandlePosition.TopRight);
            AddResizeHandle(annotation.Id, HandlePosition.BottomLeft);
            AddResizeHandle(annotation.Id, HandlePosition.BottomRight);
            if (annotation.Kind == AnnotationKind.Text)
            {
                AddResizeHandle(annotation.Id, HandlePosition.TopCenter);
                AddResizeHandle(annotation.Id, HandlePosition.BottomCenter);
                AddResizeHandle(annotation.Id, HandlePosition.LeftCenter);
                AddResizeHandle(annotation.Id, HandlePosition.RightCenter);
            }
        }
        else if (annotation.Kind == AnnotationKind.Arrow)
        {
            AddResizeHandle(annotation.Id, HandlePosition.ArrowStart);
            AddResizeHandle(annotation.Id, HandlePosition.ArrowEnd);
        }
        PositionSelectionHandles();
    }

    private void AddResizeHandle(Guid id, HandlePosition position)
    {
        var thumb = new Thumb
        {
            Width = 11,
            Height = 11,
            Background = Brushes.White,
            BorderBrush = Brushes.DodgerBlue,
            BorderThickness = new Thickness(1.5),
            Cursor = position switch
            {
                HandlePosition.TopLeft or HandlePosition.BottomRight => Cursors.SizeNWSE,
                HandlePosition.TopRight or HandlePosition.BottomLeft => Cursors.SizeNESW,
                HandlePosition.TopCenter or HandlePosition.BottomCenter => Cursors.SizeNS,
                HandlePosition.LeftCenter or HandlePosition.RightCenter => Cursors.SizeWE,
                _ => Cursors.SizeAll
            },
            Tag = new HandleTag(id, position),
            IsHitTestVisible = IsObjectSelectionMode
        };
        thumb.DragStarted += ResizeHandle_DragStarted;
        thumb.DragDelta += ResizeHandle_DragDelta;
        thumb.DragCompleted += ResizeHandle_DragCompleted;
        ImageCanvas.Children.Add(thumb);
        _selectionHandles.Add(thumb);
    }

    private void PositionSelectionHandles()
    {
        if (_selectedId == null)
        {
            return;
        }
        var annotation = _editor.Annotations.FirstOrDefault(item => item.Id == _selectedId.Value);
        if (annotation == null)
        {
            return;
        }
        foreach (var thumb in _selectionHandles)
        {
            if (thumb.Tag is not HandleTag tag)
            {
                continue;
            }
            Point point;
            if (annotation.Kind == AnnotationKind.Arrow)
            {
                point = ToCanvasPoint(tag.Position == HandlePosition.ArrowStart
                    ? annotation.Start
                    : annotation.End);
            }
            else
            {
                point = tag.Position switch
                {
                    HandlePosition.TopLeft => ToCanvasPoint(new Point(annotation.X, annotation.Y)),
                    HandlePosition.TopCenter => ToCanvasPoint(new Point(annotation.X + annotation.Width / 2, annotation.Y)),
                    HandlePosition.TopRight => ToCanvasPoint(new Point(annotation.X + annotation.Width, annotation.Y)),
                    HandlePosition.RightCenter => ToCanvasPoint(new Point(annotation.X + annotation.Width, annotation.Y + annotation.Height / 2)),
                    HandlePosition.BottomLeft => ToCanvasPoint(new Point(annotation.X, annotation.Y + annotation.Height)),
                    HandlePosition.BottomCenter => ToCanvasPoint(new Point(annotation.X + annotation.Width / 2, annotation.Y + annotation.Height)),
                    HandlePosition.LeftCenter => ToCanvasPoint(new Point(annotation.X, annotation.Y + annotation.Height / 2)),
                    _ => ToCanvasPoint(new Point(annotation.X + annotation.Width, annotation.Y + annotation.Height))
                };
            }
            Canvas.SetLeft(thumb, point.X - thumb.Width / 2);
            Canvas.SetTop(thumb, point.Y - thumb.Height / 2);
        }
    }

    private void ResizeHandle_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is not Thumb { Tag: HandleTag tag })
        {
            return;
        }
        _selectedId = tag.AnnotationId;
        _resizingAnnotationId = tag.AnnotationId;
        _resizeHandle = tag.Position;
        _resizeSnapshot = _editor.CaptureSnapshot();
        _resizeOriginal = FindAnnotation(tag.AnnotationId).Copy();
        _resizeDelta = new Vector();
    }

    private void ResizeHandle_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_resizingAnnotationId == null || _resizeOriginal == null ||
            sender is not Thumb { Tag: HandleTag tag })
        {
            return;
        }
        _resizeDelta += new Vector(e.HorizontalChange, e.VerticalChange);
        var dx = _resizeDelta.X * _scaleX;
        var dy = _resizeDelta.Y * _scaleY;
        if (_resizeOriginal.Kind == AnnotationKind.Arrow)
        {
            var originalPoint = _resizeHandle == HandlePosition.ArrowStart
                ? _resizeOriginal.Start
                : _resizeOriginal.End;
            var updated = new Point(originalPoint.X + dx, originalPoint.Y + dy);
            _editor.SetArrowEndpoint(tag.AnnotationId, _resizeHandle == HandlePosition.ArrowStart, updated);
        }
        else if (_resizeOriginal.Kind == AnnotationKind.Text)
        {
            if (_resizeHandle is HandlePosition.TopCenter or HandlePosition.BottomCenter)
            {
                ResizeTextHeightFromEdge(_resizeOriginal, _resizeHandle, dy);
            }
            else if (_resizeHandle is HandlePosition.LeftCenter or HandlePosition.RightCenter)
            {
                _editor.ResizeTextWidthFromEdge(tag.AnnotationId, _resizeOriginal,
                    _resizeHandle == HandlePosition.LeftCenter, dx);
            }
            else
            {
                ResizeTextFromCorner(_resizeOriginal, _resizeHandle, dx, dy);
            }
        }
        else
        {
            ResizeRectangleFromCorner(_resizeOriginal, _resizeHandle, dx, dy);
        }
        UpdateAnnotationVisual(FindAnnotation(tag.AnnotationId));
        PositionSelectionHandles();
    }

    private void ResizeHandle_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_resizingAnnotationId != null && _resizeSnapshot != null &&
            (_resizeDelta.Length > 0.5))
        {
            var resized = FindAnnotation(_resizingAnnotationId.Value);
            var description = resized.Kind switch
            {
                AnnotationKind.Image => "挿入画像のサイズを変更",
                AnnotationKind.Text when _resizeHandle is HandlePosition.TopCenter or HandlePosition.BottomCenter =>
                    "文字ボックスの高さを変更",
                AnnotationKind.Text when _resizeHandle is HandlePosition.LeftCenter or HandlePosition.RightCenter =>
                    "文字ボックスの幅を変更",
                AnnotationKind.Text => "文字サイズを変更",
                _ => "図形サイズを変更"
            };
            _editor.CommitChange(_resizeSnapshot, description);
        }
        _resizingAnnotationId = null;
        _resizeSnapshot = null;
        _resizeOriginal = null;
        _resizeDelta = new Vector();
        Redraw();
    }

    private void ResizeTextFromCorner(EditableAnnotation original, HandlePosition handle, double dx, double dy)
    {
        var horizontalFactor = 1 + ((handle is HandlePosition.TopLeft or HandlePosition.BottomLeft) ? -dx : dx)
            / Math.Max(1, original.Width);
        var verticalFactor = 1 + ((handle is HandlePosition.TopLeft or HandlePosition.TopRight) ? -dy : dy)
            / Math.Max(1, original.Height);
        var factor = Math.Abs(horizontalFactor - 1) >= Math.Abs(verticalFactor - 1)
            ? horizontalFactor
            : verticalFactor;
        factor = Math.Clamp(factor, 14 / Math.Max(14, original.FontSize), 20);
        var width = original.Width * factor;
        var height = original.Height * factor;
        var x = handle is HandlePosition.TopLeft or HandlePosition.BottomLeft
            ? original.X + original.Width - width
            : original.X;
        var y = handle is HandlePosition.TopLeft or HandlePosition.TopRight
            ? original.Y + original.Height - height
            : original.Y;
        _editor.ResizeText(original.Id, new Rect(x, y, width, height), original.FontSize * factor);
    }

    private void ResizeTextHeightFromEdge(EditableAnnotation original, HandlePosition handle, double dy)
    {
        var topEdge = handle == HandlePosition.TopCenter;
        var maxHeight = topEdge
            ? original.Y + original.Height
            : _editor.Image.PixelHeight - original.Y;
        var minHeight = Math.Min(16, maxHeight);
        var height = Math.Clamp(original.Height + (topEdge ? -dy : dy), minHeight, maxHeight);
        var y = topEdge ? original.Y + original.Height - height : original.Y;
        _editor.ResizeText(original.Id, new Rect(original.X, y, original.Width, height), original.FontSize);
    }

    private void ResizeRectangleFromCorner(EditableAnnotation original, HandlePosition handle, double dx, double dy)
    {
        var left = handle is HandlePosition.TopLeft or HandlePosition.BottomLeft;
        var top = handle is HandlePosition.TopLeft or HandlePosition.TopRight;
        var width = Math.Max(2, original.Width + (left ? -dx : dx));
        var height = Math.Max(2, original.Height + (top ? -dy : dy));
        var x = left ? original.X + original.Width - width : original.X;
        var y = top ? original.Y + original.Height - height : original.Y;
        _editor.ResizeRectangle(original.Id, new Rect(x, y, width, height));
    }

    private void DeleteAnnotationButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedId == null)
        {
            return;
        }
        _editor.DeleteAnnotation(_selectedId.Value);
        SelectAnnotation(null);
        Redraw();
    }

    private void InsertImageButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "挿入する画像を選択",
            Filter = "画像ファイル (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var file = new FileInfo(dialog.FileName);
            if (file.Length is <= 0 or > 20 * 1024 * 1024)
                throw new InvalidDataException("挿入画像は20MB以下のファイルを選択してください。");
            var source = BitmapImageFileLoader.LoadFromFile(dialog.FileName);
            var overlay = _editor.AddImageOverlay(source, dialog.FileName);
            SelectAnnotation(overlay.Id);
            Redraw();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "画像を挿入できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BringForwardButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedId == null)
            return;
        _editor.ReorderImageOverlay(_selectedId.Value, bringForward: true);
        Redraw();
    }

    private void SendBackwardButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedId == null)
            return;
        _editor.ReorderImageOverlay(_selectedId.Value, bringForward: false);
        Redraw();
    }

    private async void OcrButton_Click(object sender, RoutedEventArgs e)
    {
        OcrButton.IsEnabled = false;
        try
        {
            var result = await new LocalOcrService().RecognizeAsync(_editor.Image);
            var currentDescription = DescriptionBox.Text == "この画面で行う操作を入力してください"
                ? ""
                : StepDescription;
            var dialog = new OcrAssistantWindow(result, currentDescription) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                DescriptionBox.Text = dialog.SuggestedDescription;
                DescriptionBox.Foreground = Brushes.Black;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "OCR", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            OcrButton.IsEnabled = true;
        }
    }

    private void TemplateButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new TemplateSelectionWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            DescriptionBox.Text = dialog.SelectedText;
            DescriptionBox.Foreground = Brushes.Black;
        }
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e) => UndoEdit();
    private void RedoButton_Click(object sender, RoutedEventArgs e) => RedoEdit();

    private void UndoEdit()
    {
        if (_editor.Undo())
        {
            KeepSelectionIfPresent();
            Redraw();
        }
    }

    private void RedoEdit()
    {
        if (_editor.Redo())
        {
            KeepSelectionIfPresent();
            Redraw();
        }
    }

    private void KeepSelectionIfPresent()
    {
        if (_selectedId != null && _editor.Annotations.All(item => item.Id != _selectedId.Value))
        {
            SelectAnnotation(null);
        }
    }

    private void Editor_HistoryChanged(object? sender, EventArgs e) => UpdateHistoryButtons();

    private void UpdateHistoryButtons()
    {
        if (!IsInitialized)
        {
            return;
        }
        UndoButton.IsEnabled = _editor.CanUndo;
        RedoButton.IsEnabled = _editor.CanRedo;
        UndoButton.ToolTip = _editor.NextUndoDescription == null
            ? "元に戻す（Ctrl + Z）"
            : $"元に戻す: {_editor.NextUndoDescription}（Ctrl + Z）";
        RedoButton.ToolTip = _editor.NextRedoDescription == null
            ? "やり直す（Ctrl + Y / Ctrl + Shift + Z）"
            : $"やり直す: {_editor.NextRedoDescription}（Ctrl + Y）";
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_arrowPreview != null)
            {
                CancelArrowPreview();
                ImageCanvas.ReleaseMouseCapture();
                e.Handled = true;
            }
            else if (_shapePreview != null)
            {
                CancelShapePreview();
                ImageCanvas.ReleaseMouseCapture();
                e.Handled = true;
            }
            return;
        }

        if (Keyboard.FocusedElement is TextBoxBase)
        {
            return;
        }
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }
        if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            UndoEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Y ||
                 (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            RedoEdit();
            e.Handled = true;
        }
    }

    private void CancelArrowPreview()
    {
        if (_arrowPreview != null)
        {
            ImageCanvas.Children.Remove(_arrowPreview);
        }
        _arrowPreview = null;
        _arrowStartImage = null;
    }

    private void CancelShapePreview()
    {
        if (_shapePreview != null)
        {
            ImageCanvas.Children.Remove(_shapePreview);
        }
        _shapePreview = null;
        _drawingStartCanvas = null;
    }

    private static void UpdateRectanglePreview(Rectangle rectangle, Point start, Point end)
    {
        Canvas.SetLeft(rectangle, Math.Min(start.X, end.X));
        Canvas.SetTop(rectangle, Math.Min(start.Y, end.Y));
        rectangle.Width = Math.Abs(end.X - start.X);
        rectangle.Height = Math.Abs(end.Y - start.Y);
    }

    private EditableAnnotation FindAnnotation(Guid id) =>
        _editor.Annotations.First(item => item.Id == id);

    private void EditMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }
        UpdateEditModeHint();
        foreach (var visual in _annotationVisuals.Values)
        {
            visual.IsHitTestVisible = IsObjectSelectionMode;
        }
        foreach (var handle in _selectionHandles)
        {
            handle.IsHitTestVisible = IsObjectSelectionMode;
        }
        if (!IsObjectSelectionMode)
        {
            SelectAnnotation(null);
        }
    }

    private void UpdateEditModeHint()
    {
        if (EditModeHint == null)
        {
            return;
        }
        EditModeHint.Text = SelectedEditMode switch
        {
            "選択" => "選択：画像をクリックして移動、サイズ変更、重なり順の変更、削除ができます。",
            "マスキング" => "マスキング：隠したい情報をドラッグして黒く塗ります。",
            "赤枠" => "赤枠：強調したい範囲をドラッグします。",
            "矢印" => "矢印：始点から終点へドラッグして描きます。",
            "切り抜き" => "切り抜き：残したい範囲をドラッグします。",
            "文字" => "文字：画像をクリックして追加。選択後、枠のハンドルでサイズ変更できます。",
            _ => "編集モードを選んで画像を操作します。"
        };
    }

    private void DescriptionBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (DescriptionBox.Text == "この画面で行う操作を入力してください")
        {
            DescriptionBox.Text = "";
            DescriptionBox.Foreground = Brushes.Black;
        }
    }

    private void RetakeButton_Click(object sender, RoutedEventArgs e)
    {
        RetakeRequested = true;
        DialogResult = false;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        AcceptedPng = null;
        DialogResult = false;
    }

    private void AcceptButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_editor.HasImageContent)
        {
            MessageBox.Show(this, "この手順には画像がありません。画像を挿入してください。",
                "画像の確認", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(StepDescription) ||
            StepDescription == "この画面で行う操作を入力してください")
        {
            MessageBox.Show(this, "操作説明を入力してください。", "手順登録",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_sensitiveConfirmation &&
            MessageBox.Show(this,
                "画像に機密情報が残っていないことを確認しましたか？",
                "機密情報の確認", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        AcceptedPng = _editor.ToPng();
        AcceptedBasePng = _editor.ToBasePng();
        AcceptedBaseImageIsEmptyCanvas = _editor.BaseImageIsEmptyCanvas;
        AcceptedImageOverlays = _editor.ExportImageOverlays();
        DialogResult = true;
    }
}
