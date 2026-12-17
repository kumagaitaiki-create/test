using System.Collections.Generic;
using System.Windows;
using ManualRecorder.Services;

namespace ManualRecorder.Views;

public sealed partial class WindowPickerWindow : Window
{
    public WindowCandidate? SelectedWindow { get; private set; }
    private readonly IReadOnlyList<WindowCandidate> _windows;

    public WindowPickerWindow(IReadOnlyList<WindowCandidate> windows)
    {
        InitializeComponent();
        _windows = windows;
        foreach (var window in windows)
        {
            WindowList.Items.Add(window.Title);
        }
        if (windows.Count > 0)
        {
            WindowList.SelectedIndex = 0;
        }
    }

    private void Select_Click(object sender, RoutedEventArgs e)
    {
        if (WindowList.SelectedIndex < 0)
        {
            MessageBox.Show(this, "ウィンドウを選択してください。", "撮影対象",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SelectedWindow = _windows[WindowList.SelectedIndex];
        Hide();
        DialogResult = true;
    }
}
