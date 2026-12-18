using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Collections.ObjectModel;
using ManualRecorder.Models;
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
    private readonly bool _addToManual;
    private readonly ObservableCollection<VideoMask> _masks = new();
    private System.Windows.Point _maskStart;
    private System.Windows.Shapes.Rectangle? _maskPreview;
    private string? _editedVideoPath;

    public string? RegisteredVideoPath { get; private set; }
    public byte[] PosterPng { get; private set; } = Array.Empty<byte>();
    public string StepDescription => StepDescriptionText.Text.Trim();
    public string StepNote => StepNoteText.Text.Trim();
    public string StepCaution => StepCautionText.Text.Trim();

    public ScreenRecordingWindow(bool addToManual = false)
    {
        _addToManual = addToManual;
        InitializeComponent();
        TargetBox.SelectedIndex = 0;
        MaskList.ItemsSource = _masks;
        MaskList.DisplayMemberPath = nameof(VideoMask.DisplayText);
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
                System.Drawing.Rectangle.Empty);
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
                new System.Drawing.Rectangle(region.X, region.Y, region.Width, region.Height));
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
        SaveButton.Visibility = _addToManual ? Visibility.Collapsed : Visibility.Visible;
        RegisterButton.Visibility = _addToManual ? Visibility.Visible : Visibility.Collapsed;
        PosterPng = _recording.PosterPng ?? Array.Empty<byte>();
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

    private void AddMask_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "動画上でマスキング範囲をドラッグしてください。追加後、開始・終了時刻と「動画全体」を設定できます。",
            "マスキング", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RemoveMask_Click(object sender, RoutedEventArgs e)
    {
        if (MaskList.SelectedItem is VideoMask mask)
            _masks.Remove(mask);
    }

    private void MaskCanvas_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _maskStart = e.GetPosition(MaskCanvas);
        _maskPreview = new System.Windows.Shapes.Rectangle
        {
            Fill = System.Windows.Media.Brushes.Black,
            Stroke = System.Windows.Media.Brushes.White,
            StrokeThickness = 1,
            Opacity = 0.75
        };
        Canvas.SetLeft(_maskPreview, _maskStart.X);
        Canvas.SetTop(_maskPreview, _maskStart.Y);
        MaskCanvas.Children.Add(_maskPreview);
        MaskCanvas.CaptureMouse();
    }

    private void MaskCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_maskPreview == null || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
            return;
        var current = e.GetPosition(MaskCanvas);
        var x = Math.Min(_maskStart.X, current.X);
        var y = Math.Min(_maskStart.Y, current.Y);
        var width = Math.Abs(current.X - _maskStart.X);
        var height = Math.Abs(current.Y - _maskStart.Y);
        Canvas.SetLeft(_maskPreview, x);
        Canvas.SetTop(_maskPreview, y);
        _maskPreview.Width = width;
        _maskPreview.Height = height;
    }

    private void MaskCanvas_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_maskPreview == null)
            return;
        MaskCanvas.ReleaseMouseCapture();
        var canvasWidth = Math.Max(1, MaskCanvas.ActualWidth);
        var canvasHeight = Math.Max(1, MaskCanvas.ActualHeight);
        var x = Canvas.GetLeft(_maskPreview);
        var y = Canvas.GetTop(_maskPreview);
        var width = _maskPreview.Width;
        var height = _maskPreview.Height;
        MaskCanvas.Children.Remove(_maskPreview);
        _maskPreview = null;
        if (width < 4 || height < 4)
            return;

        var wholeVideo = WholeVideoMaskCheck.IsChecked == true;
        var start = ParseTime(MaskStartText.Text);
        var end = ParseTime(MaskEndText.Text);
        if (!wholeVideo && end < start)
            (start, end) = (end, start);
        _masks.Add(new VideoMask
        {
            Bounds = new Rect(
                Math.Clamp(x / canvasWidth, 0, 1),
                Math.Clamp(y / canvasHeight, 0, 1),
                Math.Clamp(width / canvasWidth, 0, 1),
                Math.Clamp(height / canvasHeight, 0, 1)),
            WholeVideo = wholeVideo,
            StartSeconds = start,
            EndSeconds = end
        });
    }

    private static double ParseTime(string value)
    {
        if (TimeSpan.TryParse(value, out var result))
            return result.TotalSeconds;
        if (value.Length == 5 && value[2] == ':' &&
            int.TryParse(value[..2], out var minutes) &&
            int.TryParse(value.Substring(3, 2), out var seconds))
            return minutes * 60 + seconds;
        return 0;
    }

    private async void PreviewEdited_Click(object sender, RoutedEventArgs e)
    {
        await ApplyEditedVideoAsync(previewOnly: true);
    }

    private async Task ApplyEditedVideoAsync(bool previewOnly)
    {
        if (_videoPath == null)
            return;
        var destination = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Manual Recorder",
            "RecordingTemp",
            "masked-" + Guid.NewGuid().ToString("N") + ".mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            await Task.Run(() => new VideoMaskingService().ApplyMasks(
                _videoPath, destination, _masks));
            _editedVideoPath = destination;
            VideoPreview.Stop();
            VideoPreview.Source = new Uri(destination);
            VideoPreview.Play();
            if (!previewOnly)
            {
                RegisteredVideoPath = destination;
                _allowClose = true;
                DialogResult = true;
                Close();
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "マスキング済み動画を生成できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(StepDescription))
        {
            MessageBox.Show(this, "操作説明を入力してください。", "手順登録",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await ApplyEditedVideoAsync(previewOnly: false);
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
            DeleteEditedVideo();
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

    private void DeleteEditedVideo()
    {
        if (string.IsNullOrWhiteSpace(_editedVideoPath))
            return;
        try
        {
            if (File.Exists(_editedVideoPath))
                File.Delete(_editedVideoPath);
        }
        catch
        {
            // The temporary masked file remains until the application temp cleanup policy runs.
        }
        finally
        {
            _editedVideoPath = null;
        }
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
