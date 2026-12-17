using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ManualRecorder.Views;

public sealed partial class RegionPickerWindow : Window
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private Point? _start;
    private Rectangle? _selection;
    public Int32Rect? SelectedRegion { get; private set; }

    public RegionPickerWindow()
    {
        InitializeComponent();
        var left = GetSystemMetrics(76);
        var top = GetSystemMetrics(77);
        var width = GetSystemMetrics(78);
        var height = GetSystemMetrics(79);
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        CaptureCanvas.Focus();
    }

    private void CaptureCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(CaptureCanvas);
        _selection = new Rectangle
        {
            Stroke = Brushes.Red,
            StrokeThickness = 3,
            Fill = Brushes.Transparent
        };
        Canvas.SetLeft(_selection, _start.Value.X);
        Canvas.SetTop(_selection, _start.Value.Y);
        CaptureCanvas.Children.Add(_selection);
    }

    private void CaptureCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_start == null || _selection == null)
        {
            return;
        }
        var end = e.GetPosition(CaptureCanvas);
        Canvas.SetLeft(_selection, Math.Min(_start.Value.X, end.X));
        Canvas.SetTop(_selection, Math.Min(_start.Value.Y, end.Y));
        _selection.Width = Math.Abs(end.X - _start.Value.X);
        _selection.Height = Math.Abs(end.Y - _start.Value.Y);
    }

    private void CaptureCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_start == null)
        {
            return;
        }
        var end = e.GetPosition(CaptureCanvas);
        var left = (int)Math.Round(Math.Min(_start.Value.X, end.X) + Left);
        var top = (int)Math.Round(Math.Min(_start.Value.Y, end.Y) + Top);
        var width = (int)Math.Round(Math.Abs(end.X - _start.Value.X));
        var height = (int)Math.Round(Math.Abs(end.Y - _start.Value.Y));
        if (width < 4 || height < 4)
        {
            MessageBox.Show(this, "撮影範囲が小さすぎます。", "範囲指定",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            DialogResult = false;
            return;
        }
        SelectedRegion = new Int32Rect(left, top, width, height);
        DialogResult = true;
    }

    private void CaptureCanvas_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
    }
}
