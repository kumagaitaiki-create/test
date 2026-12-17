using System;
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
    private readonly ImageEditorService _editor;
    private readonly bool _sensitiveConfirmation;
    private readonly bool _isReplacement;
    private Point? _dragStart;
    private Rectangle? _selection;
    private double _scaleX = 1;
    private double _scaleY = 1;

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
    }

    private Int32Rect ToImageRect(Point start, Point end)
    {
        var left = (Canvas.GetLeft(ImageCanvas.Children[0]) + 0);
        var top = (Canvas.GetTop(ImageCanvas.Children[0]) + 0);
        var x1 = (int)Math.Round((start.X - left) * _scaleX);
        var y1 = (int)Math.Round((start.Y - top) * _scaleY);
        var x2 = (int)Math.Round((end.X - left) * _scaleX);
        var y2 = (int)Math.Round((end.Y - top) * _scaleY);
        return new Int32Rect(
            Math.Min(x1, x2), Math.Min(y1, y2),
            Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    private Point ToImagePoint(Point screenPoint)
    {
        var left = Canvas.GetLeft(ImageCanvas.Children[0]);
        var top = Canvas.GetTop(ImageCanvas.Children[0]);
        return new Point(
            (screenPoint.X - left) * _scaleX,
            (screenPoint.Y - top) * _scaleY);
    }

    private void ImageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ImageCanvas.Children.Count == 0)
        {
            return;
        }
        _dragStart = e.GetPosition(ImageCanvas);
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
            var mode = ((ComboBoxItem)EditMode.SelectedItem).Content?.ToString();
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
                _editor.Crop(ToImageRect(start, end));
            }
            else if (mode == "矢印")
            {
                _editor.Arrow(ToImagePoint(start), ToImagePoint(end));
            }
            else if (mode == "文字")
            {
                var dialog = new TextInputWindow();
                dialog.Owner = this;
                if (dialog.ShowDialog() == true)
                {
                    _editor.Text(ToImagePoint(start), dialog.InputText);
                }
            }
            Redraw();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "画像編集", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        AcceptedPng = _editor.ToPng();
        DialogResult = true;
    }
}
