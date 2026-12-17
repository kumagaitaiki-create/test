using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ManualRecorder.Services;

namespace ManualRecorder.Views;

public sealed partial class PreviewWindow : Window
{
    private sealed class FloatingAnnotation
    {
        public required string Text { get; init; }
        public required Point ImagePosition { get; set; }
        public required bool IsArrow { get; init; }
    }

    private readonly ImageEditorService _editor;
    private readonly bool _sensitiveConfirmation;
    private readonly bool _isReplacement;
    private readonly List<FloatingAnnotation> _annotations = new();
    private Point? _dragStart;
    private Rectangle? _selection;
    private FloatingAnnotation? _draggingAnnotation;
    private Border? _draggingBorder;
    private FloatingAnnotation? _selectedAnnotation;
    private Vector _dragOffset;
    private double _scaleX = 1;
    private double _scaleY = 1;
    private double _imageLeft;
    private double _imageTop;
    private double _displayScale = 1;

    public byte[]? AcceptedPng { get; private set; }
    public bool RetakeRequested { get; private set; }
    public string StepDescription => DescriptionBox.Text.Trim();
    public string StepNote => NoteBox.Text.Trim();
    public string StepCaution => CautionBox.Text.Trim();

    public PreviewWindow(BitmapSource image, bool sensitiveConfirmation, bool isReplacement)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _editor = new ImageEditorService(image);
        _sensitiveConfirmation = sensitiveConfirmation;
        _isReplacement = isReplacement;
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
    }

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
        if (_editor.Image.PixelWidth == 0 || _editor.Image.PixelHeight == 0)
        {
            return;
        }
        var availableWidth = Math.Max(100, ImageCanvas.ActualWidth);
        var availableHeight = Math.Max(100, ImageCanvas.ActualHeight);
        var scale = Math.Min(availableWidth / _editor.Image.PixelWidth, availableHeight / _editor.Image.PixelHeight);
        var displayWidth = _editor.Image.PixelWidth * scale;
        var displayHeight = _editor.Image.PixelHeight * scale;
        var left = (availableWidth - displayWidth) / 2;
        var top = (availableHeight - displayHeight) / 2;
        _scaleX = _editor.Image.PixelWidth / displayWidth;
        _scaleY = _editor.Image.PixelHeight / displayHeight;
        var control = new Image
        {
            Source = _editor.Image,
            Width = displayWidth,
            Height = displayHeight
        };
        Canvas.SetLeft(control, left);
        Canvas.SetTop(control, top);
        ImageCanvas.Children.Add(control);
        _imageLeft = left;
        _imageTop = top;
        _displayScale = scale;
        foreach (var annotation in _annotations)
        {
            AddAnnotationVisual(annotation);
        }
        DeleteAnnotationButton.IsEnabled = _selectedAnnotation != null;
    }

    private Int32Rect ToImageRect(Point start, Point end)
    {
        var imageStart = ToImagePoint(start);
        var imageEnd = ToImagePoint(end);
        var x1 = (int)Math.Round(imageStart.X);
        var y1 = (int)Math.Round(imageStart.Y);
        var x2 = (int)Math.Round(imageEnd.X);
        var y2 = (int)Math.Round(imageEnd.Y);
        return new Int32Rect(
            Math.Min(x1, x2), Math.Min(y1, y2),
            Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    private Point ToImagePoint(Point screenPoint)
    {
        return new Point(
            Math.Clamp((screenPoint.X - _imageLeft) * _scaleX, 0, _editor.Image.PixelWidth - 1),
            Math.Clamp((screenPoint.Y - _imageTop) * _scaleY, 0, _editor.Image.PixelHeight - 1));
    }

    private void ImageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ImageCanvas.Children.Count == 0)
        {
            return;
        }
        _dragStart = e.GetPosition(ImageCanvas);
        var mode = SelectedEditMode;
        if (mode is "文字" or "矢印")
        {
            return;
        }
        _selection = new Rectangle
        {
            Stroke = Brushes.Red,
            StrokeThickness = 2,
            Fill = Brushes.Transparent
        };
        Canvas.SetLeft(_selection, _dragStart.Value.X);
        Canvas.SetTop(_selection, _dragStart.Value.Y);
        ImageCanvas.Children.Add(_selection);
    }

    private void ImageCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart == null || _selection == null)
        {
            return;
        }
        var end = e.GetPosition(ImageCanvas);
        var start = _dragStart.Value;
        Canvas.SetLeft(_selection, Math.Min(start.X, end.X));
        Canvas.SetTop(_selection, Math.Min(start.Y, end.Y));
        _selection.Width = Math.Abs(end.X - start.X);
        _selection.Height = Math.Abs(end.Y - start.Y);
    }

    private void ImageCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart == null)
        {
            return;
        }
        var end = e.GetPosition(ImageCanvas);
        var start = _dragStart.Value;
        _dragStart = null;
        if (_selection != null)
        {
            ImageCanvas.Children.Remove(_selection);
            _selection = null;
        }
        try
        {
            var mode = SelectedEditMode;
            if (mode == "マスキング")
            {
                _editor.Mask(ToImageRect(start, end));
            }
            else if (mode == "赤枠")
            {
                _editor.Rectangle(ToImageRect(start, end));
            }
            else if (mode == "切り抜き")
            {
                var cropArea = ToImageRect(start, end);
                _editor.Crop(cropArea);
                for (var index = _annotations.Count - 1; index >= 0; index--)
                {
                    var annotation = _annotations[index];
                    if (annotation.ImagePosition.X < cropArea.X || annotation.ImagePosition.Y < cropArea.Y ||
                        annotation.ImagePosition.X > cropArea.X + cropArea.Width ||
                        annotation.ImagePosition.Y > cropArea.Y + cropArea.Height)
                    {
                        _annotations.RemoveAt(index);
                        if (ReferenceEquals(annotation, _selectedAnnotation))
                        {
                            _selectedAnnotation = null;
                        }
                    }
                    else
                    {
                        annotation.ImagePosition = new Point(
                            annotation.ImagePosition.X - cropArea.X,
                            annotation.ImagePosition.Y - cropArea.Y);
                    }
                }
            }
            else if (mode == "文字")
            {
                var dialog = new TextInputWindow();
                dialog.Owner = this;
                if (dialog.ShowDialog() == true)
                {
                    AddAnnotation(dialog.InputText, ToImagePoint(start), false);
                }
            }
            else if (mode == "矢印")
            {
                AddAnnotation("→", ToImagePoint(end), true);
                _dragStart = null;
                return;
            }
            if (mode == "文字")
            {
                _dragStart = null;
                return;
            }
            Redraw();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "画像編集", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string? SelectedEditMode => (EditMode.SelectedItem as ComboBoxItem)?.Content?.ToString();

    private void AddAnnotation(string text, Point imagePosition, bool isArrow)
    {
        var annotation = new FloatingAnnotation
        {
            Text = text,
            ImagePosition = imagePosition,
            IsArrow = isArrow
        };
        _annotations.Add(annotation);
        _selectedAnnotation = annotation;
        Redraw();
    }

    private void AddAnnotationVisual(FloatingAnnotation annotation)
    {
        var text = new TextBlock
        {
            Text = annotation.Text,
            FontFamily = new FontFamily(annotation.IsArrow ? "Segoe UI Symbol" : "Meiryo"),
            FontSize = Math.Max(
                14,
                Math.Max(18, _editor.Image.PixelWidth / 40.0) * _displayScale *
                (annotation.IsArrow ? 1.5 : 1.0)),
            Foreground = Brushes.Red,
            FontWeight = FontWeights.SemiBold
        };
        var border = new Border
        {
            Child = text,
            Background = annotation.IsArrow ? Brushes.Transparent : Brushes.White,
            BorderBrush = ReferenceEquals(annotation, _selectedAnnotation) ? Brushes.DodgerBlue : Brushes.Red,
            BorderThickness = new Thickness(annotation.IsArrow ? 0 : 1),
            Padding = annotation.IsArrow ? new Thickness(2) : new Thickness(4, 2, 4, 2),
            Cursor = Cursors.SizeAll,
            IsHitTestVisible = SelectedEditMode is "文字" or "矢印",
            Tag = annotation
        };
        Canvas.SetLeft(border, _imageLeft + annotation.ImagePosition.X / _scaleX);
        Canvas.SetTop(border, _imageTop + annotation.ImagePosition.Y / _scaleY);
        border.MouseLeftButtonDown += Annotation_MouseLeftButtonDown;
        border.MouseMove += Annotation_MouseMove;
        border.MouseLeftButtonUp += Annotation_MouseLeftButtonUp;
        ImageCanvas.Children.Add(border);
    }

    private void Annotation_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.Tag is not FloatingAnnotation annotation)
        {
            return;
        }
        _selectedAnnotation = annotation;
        _draggingAnnotation = annotation;
        _draggingBorder = border;
        var pointer = e.GetPosition(ImageCanvas);
        _dragOffset = new Vector(pointer.X - Canvas.GetLeft(border), pointer.Y - Canvas.GetTop(border));
        border.CaptureMouse();
        DeleteAnnotationButton.IsEnabled = true;
        e.Handled = true;
    }

    private void Annotation_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingAnnotation == null || _draggingBorder == null ||
            e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var pointer = e.GetPosition(ImageCanvas);
        var maxLeft = Math.Max(_imageLeft,
            _imageLeft + _editor.Image.PixelWidth / _scaleX - _draggingBorder.ActualWidth);
        var maxTop = Math.Max(_imageTop,
            _imageTop + _editor.Image.PixelHeight / _scaleY - _draggingBorder.ActualHeight);
        var left = Math.Clamp(pointer.X - _dragOffset.X, _imageLeft, maxLeft);
        var top = Math.Clamp(pointer.Y - _dragOffset.Y, _imageTop, maxTop);
        Canvas.SetLeft(_draggingBorder, left);
        Canvas.SetTop(_draggingBorder, top);
        _draggingAnnotation.ImagePosition = new Point(
            (left - _imageLeft) * _scaleX,
            (top - _imageTop) * _scaleY);
        e.Handled = true;
    }

    private void Annotation_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _draggingBorder?.ReleaseMouseCapture();
        _draggingBorder = null;
        _draggingAnnotation = null;
        Redraw();
        e.Handled = true;
    }

    private void DeleteAnnotationButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedAnnotation == null)
        {
            return;
        }
        _annotations.Remove(_selectedAnnotation);
        _selectedAnnotation = null;
        Redraw();
    }

    private void EditMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ImageCanvas is null)
        {
            return;
        }
        var movableMode = SelectedEditMode is "文字" or "矢印";
        foreach (var border in ImageCanvas.Children.OfType<Border>())
        {
            border.IsHitTestVisible = movableMode;
        }
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor.Undo())
        {
            Redraw();
        }
    }

    private void RedoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor.Redo())
        {
            Redraw();
        }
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
        if (string.IsNullOrWhiteSpace(StepDescription))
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
        foreach (var annotation in _annotations)
        {
            _editor.Text(annotation.ImagePosition, annotation.Text, annotation.IsArrow);
        }
        AcceptedPng = _editor.ToPng();
        DialogResult = true;
    }
}
