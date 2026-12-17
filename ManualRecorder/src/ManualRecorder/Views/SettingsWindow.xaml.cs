using System;
using System.Windows;
using System.Windows.Controls;
using ManualRecorder.Models;

namespace ManualRecorder.Views;

public sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _settings = settings;
        CaptureModeBox.SelectedIndex = (int)settings.CaptureMode;
        SensitiveCheck.IsChecked = settings.SensitiveConfirmationEnabled;
        FullScreenCheck.IsChecked = settings.FullScreenEnabled;
        RememberCheck.IsChecked = settings.RememberSettings;
        HotKeyBox.SelectedIndex = settings.HotKey == "Ctrl+Shift+F9" ? 1 : 0;
        ImageDirectoryBox.Text = settings.ImageSaveDirectory;
        TextCorrectionEnabledCheck.IsChecked = settings.TextCorrectionEnabled;
        TextCorrectionModelDirectoryBox.Text = settings.TextCorrectionModelDirectory;
    }

    private void FullScreenCheck_Checked(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "画面全体の内容が撮影対象になります。有効にしますか？",
            "画面全体撮影", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            FullScreenCheck.IsChecked = false;
        }
    }

    private void DirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "画像保存先を選択"
        };
        if (dialog.ShowDialog() == true)
        {
            ImageDirectoryBox.Text = dialog.FolderName;
        }
    }

    private void TextCorrectionDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Qwen3-0.6B ONNXモデルのフォルダーを選択"
        };
        if (dialog.ShowDialog() == true)
        {
            TextCorrectionModelDirectoryBox.Text = dialog.FolderName;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (CaptureModeBox.SelectedIndex == 2 && FullScreenCheck.IsChecked != true)
        {
            MessageBox.Show(this, "画面全体撮影を選ぶ場合は、設定画面で有効化してください。",
                "撮影設定", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _settings.CaptureMode = (CaptureMode)CaptureModeBox.SelectedIndex;
        _settings.PreviewEnabled = true;
        _settings.SensitiveConfirmationEnabled = SensitiveCheck.IsChecked == true;
        _settings.FullScreenEnabled = FullScreenCheck.IsChecked == true;
        _settings.RememberSettings = RememberCheck.IsChecked == true;
        _settings.HotKey = HotKeyBox.SelectedIndex == 1 ? "Ctrl+Shift+F9" : "";
        _settings.ImageSaveDirectory = ImageDirectoryBox.Text.Trim();
        _settings.TextCorrectionEnabled = TextCorrectionEnabledCheck.IsChecked == true;
        _settings.TextCorrectionModelDirectory = TextCorrectionModelDirectoryBox.Text.Trim();
        DialogResult = true;
    }
}
