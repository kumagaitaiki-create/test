using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ManualRecorder.Services;

namespace ManualRecorder.Views;

public sealed partial class ScreenRecordingWindow : Window
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    private const uint WdaNone = 0;
    private const uint WdaExcludeFromCapture = 0x11;
    private readonly ScreenshotService _screenshot = new();
    private readonly ScreenRecordingService _recording = new();
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private CancellationTokenSource? _countdownCancellation;
    private ScreenRecordingTarget? _target;
    private string? _selectedTargetKind;
    private string? _videoPath;
    private TimeSpan _duration;
    private bool _changingSeek;
    private bool _allowClose;
    private bool _previewShown;
    private bool _discarding;

    public ScreenRecordingWindow()
    {
        InitializeComponent();
        TargetBox.SelectedIndex = 0;
        _previewTimer.Tick += PreviewTimer_Tick;
        Closed += (_, _) => _ = _recording.DisposeAsync();
    }

    private void TargetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectTargetButton == null || TargetBox.SelectedItem is not ComboBoxItem item)
            return;
        var targetKind = item.Tag?.ToString();
        if (!string.Equals(_selectedTargetKind, targetKind, StringComparison.Ordinal))
        {
            _target = null;
            SelectTargetButton.Content = "対象を選択";
            _selectedTargetKind = targetKind;
        }
        SelectTargetButton.IsEnabled = targetKind != "FullScreen";
    }

    private void EnableFullScreenCheck_Checked(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                "録画範囲に表示されている全画面の内容が録画されます。機密情報が映る可能性があります。有効にしますか？",
                "画面全体録画", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            EnableFullScreenCheck.IsChecked = false;
        }
    }

    private void EnableFullScreenCheck_Unchecked(object sender, RoutedEventArgs e)
    {
        if (TargetBox?.SelectedItem is ComboBoxItem { Tag: "FullScreen" })
            TargetBox.SelectedIndex = 0;
    }

    private void SelectTarget_Click(object sender, RoutedEventArgs e)
    {
        if (TargetBox.SelectedItem is not ComboBoxItem item)
            return;
        if (item.Tag?.ToString() == "ActiveWindow")
        {
            var picker = new WindowPickerWindow(_screenshot.GetWindowCandidates()) { Owner = this };
            if (picker.ShowDialog() != true || picker.SelectedWindow == null)
                return;
            _target = new ScreenRecordingTarget(
                ScreenRecordingTargetKind.ActiveWindow,
                picker.SelectedWindow.Handle,
                picker.SelectedWindow.ProcessId,
                Rectangle.Empty);
            SelectTargetButton.Content = picker.SelectedWindow.Title;
        }
        else if (item.Tag?.ToString() == "Region")
        {
            var picker = new RegionPickerWindow { Owner = this };
            if (picker.ShowDialog() != true || picker.SelectedRegion == null)
                return;
            var region = picker.SelectedRegion.Value;
            _target = new ScreenRecordingTarget(
                ScreenRecordingTargetKind.Region, 0, 0,
                new Rectangle(region.X, region.Y, region.Width, region.Height));
            SelectTargetButton.Content = $"{region.Width} × {region.Height} の範囲";
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (TargetBox.SelectedItem is not ComboBoxItem item)
                return;
            if (item.Tag?.ToString() == "FullScreen")
            {
                if (EnableFullScreenCheck.IsChecked != true)
                {
                    MessageBox.Show(this, "画面全体録画を有効にしてください。", "録画",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var bounds = ScreenshotService.GetRecordingVirtualScreenBounds();
                _target = new ScreenRecordingTarget(ScreenRecordingTargetKind.FullScreen, 0, 0, bounds);
            }
            if (_target == null)
            {
                MessageBox.Show(this, "録画対象を選択してください。", "録画",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_target.Kind == ScreenRecordingTargetKind.ActiveWindow &&
                !_screenshot.IsRecordingWindowAvailable(_target.WindowHandle, _target.ProcessId))
            {
                _target = null;
                SelectTargetButton.Content = "対象を選択";
                MessageBox.Show(this, "選択したウィンドウが利用できません。対象を選び直してください。",
                    "録画", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (MessageBox.Show(this,
                    "録画を開始します。画面に個人情報・顧客情報・認証情報が表示されていないことを確認してください。\n\n録画は3秒後に始まり、映像のみをローカルに一時保存します。",
                    "録画前の確認", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;

            SetupPanel.Visibility = Visibility.Collapsed;
            CountdownPanel.Visibility = Visibility.Visible;
            _countdownCancellation = new CancellationTokenSource();
            for (var seconds = 3; seconds > 0; seconds--)
            {
                CountdownText.Text = seconds.ToString();
                await Task.Delay(1000, _countdownCancellation.Token);
            }
            CountdownPanel.Visibility = Visibility.Collapsed;
            RecordingPanel.Visibility = Visibility.Visible;
            RecordingTargetText.Text = _target.Kind == ScreenRecordingTargetKind.ActiveWindow ||
                                       _target.Kind == ScreenRecordingTargetKind.Region
                ? SelectTargetButton.Content?.ToString() ?? ""
                : item.Content?.ToString() ?? "";
            Width = 600;
            Height = 230;
            Left = Math.Max(0, (SystemParameters.WorkArea.Width - Width) / 2);
            Top = 20;

            var windowHandle = new WindowInteropHelper(this).Handle;
            if (!SetWindowDisplayAffinity(windowHandle, WdaExcludeFromCapture))
            {
                throw new InvalidOperationException(
                    "録画コントロールを画面キャプチャから除外できません。録画を開始せずに中止しました。");
            }

            var fps = FrameRateBox.SelectedIndex == 1 ? 30 : 15;
            var quality = (ScreenRecordingQuality)Math.Clamp(QualityBox.SelectedIndex, 0, 2);
            var task = _recording.StartAsync(_target, fps, quality, elapsed =>
                Dispatcher.BeginInvoke(() => UpdateRecordingDuration(elapsed)));
            _ = ObserveRecordingAsync(task);
        }
        catch (OperationCanceledException)
        {
            _countdownCancellation?.Dispose();
            _countdownCancellation = null;
            CountdownPanel.Visibility = Visibility.Collapsed;
            SetupPanel.Visibility = Visibility.Visible;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "録画を開始できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
            RecordingPanel.Visibility = Visibility.Collapsed;
            SetupPanel.Visibility = Visibility.Visible;
            SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WdaNone);
        }
    }

    private async Task ObserveRecordingAsync(Task<string> recordingTask)
    {
        try
        {
            _videoPath = await recordingTask;
            if (_discarding)
                return;
            if (_recording.TargetWindowClosed)
            {
                await Dispatcher.InvokeAsync(() => MessageBox.Show(this,
                    "録画対象のウィンドウが閉じられたため、録画を停止しました。動画を確認してください。",
                    "録画停止", MessageBoxButton.OK, MessageBoxImage.Information));
            }
            await Dispatcher.InvokeAsync(ShowPreview);
        }
        catch (Exception exception)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_discarding)
                    return;
                SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WdaNone);
                RecordingPanel.Visibility = Visibility.Collapsed;
                SetupPanel.Visibility = Visibility.Visible;
                PauseButton.IsEnabled = true;
                MessageBox.Show(this, exception.Message, "録画を停止しました",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            });
        }
    }

    private void UpdateRecordingDuration(TimeSpan duration)
    {
        _duration = duration;
        RecordingStatusText.Text = $"● {(_recording.IsPaused ? "一時停止中" : "録画中")} {duration:hh\\:mm\\:ss}";
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_recording.IsPaused)
        {
            _recording.Resume();
            PauseButton.Content = "一時停止";
        }
        else
        {
            _recording.Pause();
            PauseButton.Content = "録画再開";
        }
        UpdateRecordingDuration(_duration);
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        PauseButton.IsEnabled = false;
        try
        {
            _recording.RequestStop();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "録画を保存できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void CancelRecording_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "録画をキャンセルして一時ファイルを削除しますか？",
                "録画キャンセル", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        _discarding = true;
        try
        {
            await _recording.CancelAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "録画キャンセル時のエラー",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        _allowClose = true;
        DialogResult = false;
        Close();
    }

    private void CancelCountdown_Click(object sender, RoutedEventArgs e)
    {
        _countdownCancellation?.Cancel();
    }

    private void ShowPreview()
    {
        if (_previewShown)
            return;
        _previewShown = true;
        SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WdaNone);
        Width = 760;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RecordingPanel.Visibility = Visibility.Collapsed;
        PreviewPanel.Visibility = Visibility.Visible;
        if (_videoPath == null)
            return;
        VideoPreview.Source = new Uri(_videoPath);
        VideoPreview.Play();
        PlayPauseButton.Content = "一時停止";
        _previewTimer.Start();
    }

    private void VideoPreview_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (VideoPreview.NaturalDuration.HasTimeSpan)
        {
            SeekSlider.Maximum = Math.Max(1, VideoPreview.NaturalDuration.TimeSpan.TotalSeconds);
            UpdatePreviewTime();
        }
    }

    private void VideoPreview_MediaEnded(object sender, RoutedEventArgs e)
    {
        VideoPreview.Pause();
        PlayPauseButton.Content = "再生";
    }

    private void VideoPreview_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        MessageBox.Show(this,
            $"録画をプレビューできませんでした。WindowsのH.264再生機能を確認してください。\n{e.ErrorException.Message}",
            "動画プレビュー", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (PlayPauseButton.Content?.ToString() == "再生")
        {
            VideoPreview.Play();
            PlayPauseButton.Content = "一時停止";
        }
        else
        {
            VideoPreview.Pause();
            PlayPauseButton.Content = "再生";
        }
    }

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        VideoPreview.Position = TimeSpan.Zero;
        VideoPreview.Play();
        PlayPauseButton.Content = "一時停止";
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_changingSeek && VideoPreview.HasVideo &&
            (SeekSlider.IsMouseCaptureWithin || SeekSlider.IsKeyboardFocusWithin))
            VideoPreview.Position = TimeSpan.FromSeconds(SeekSlider.Value);
    }

    private void PreviewTimer_Tick(object? sender, EventArgs e)
    {
        _changingSeek = true;
        SeekSlider.Value = VideoPreview.Position.TotalSeconds;
        _changingSeek = false;
        UpdatePreviewTime();
    }

    private void UpdatePreviewTime()
    {
        var total = VideoPreview.NaturalDuration.HasTimeSpan
            ? VideoPreview.NaturalDuration.TimeSpan
            : TimeSpan.Zero;
        PreviewTimeText.Text = $"{VideoPreview.Position:hh\\:mm\\:ss} / {total:hh\\:mm\\:ss}";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_videoPath == null)
            return;
        if (MessageBox.Show(this, "保存前に動画全体を再生して内容を確認しましたか？",
                "保存前の確認", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "録画を保存",
            Filter = "MP4動画 (*.mp4)|*.mp4",
            DefaultExt = "mp4",
            FileName = $"ManualRecorder_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"
        };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            VideoPreview.Stop();
            _previewTimer.Stop();
            var temp = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(_videoPath, temp, false);
                File.Move(temp, dialog.FileName, true);
            }
            catch
            {
                if (File.Exists(temp))
                    File.Delete(temp);
                throw;
            }
            MessageBox.Show(this, $"動画を保存しました。\n{dialog.FileName}",
                "保存完了", MessageBoxButton.OK, MessageBoxImage.Information);
            if (MessageBox.Show(this, "保存先フォルダーを開きますか？", "保存完了",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{Path.GetDirectoryName(dialog.FileName)}\"",
                    UseShellExecute = true
                });
            }
            VideoPreview.Source = null;
            _allowClose = true;
            DialogResult = true;
            Close();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "保存できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "録画を破棄して一時ファイルを削除しますか？",
                "録画の破棄", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        VideoPreview.Stop();
        VideoPreview.Source = null;
        _previewTimer.Stop();
        _discarding = true;
        try
        {
            await _recording.CancelAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "一時ファイルを削除できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        _allowClose = true;
        DialogResult = false;
        Close();
    }

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
            return;
        if (CountdownPanel.Visibility == Visibility.Visible)
        {
            _countdownCancellation?.Cancel();
            return;
        }
        if (_recording.IsRecording)
        {
            e.Cancel = true;
            if (MessageBox.Show(this, "録画中です。録画をキャンセルして閉じますか？",
                    "画面録画", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                _discarding = true;
                try
                {
                    await _recording.CancelAsync();
                }
                catch (Exception exception)
                {
                    MessageBox.Show(this, exception.Message, "録画キャンセル時のエラー",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                _allowClose = true;
                Close();
            }
            return;
        }
        if (_videoPath != null && PreviewPanel.Visibility == Visibility.Visible)
        {
            e.Cancel = true;
            Discard_Click(sender ?? this, new RoutedEventArgs());
        }
    }
}
