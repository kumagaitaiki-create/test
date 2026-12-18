using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManualRecorder.Models;
using ManualRecorder.Services;
using ManualRecorder.ViewModels;
using ManualRecorder.Views;

namespace ManualRecorder;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private readonly ScreenshotService _screenshot = new();
    private HwndSource? _source;
    private const int HotKeyId = 7301;
    private bool _captureInProgress;
    private ManualStep? _draggedStep;
    private Point _dragStartPoint;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        UpdateHotKeyStatus();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source?.AddHook(HwndHook);
        RegisterHotKey();
        var candidates = _viewModel.GetRecoveryCandidates();
        if (candidates.Count > 0)
        {
            var recovery = new RecoveryWindow(candidates) { Owner = this };
            if (recovery.ShowDialog() == true)
            {
                if (recovery.DiscardSelected && recovery.SelectedCandidate != null)
                    _viewModel.DeleteRecovery(recovery.SelectedCandidate);
                else if (recovery.SelectedCandidate != null)
                    _viewModel.RestoreRecovery(recovery.SelectedCandidate);
            }
        }
    }

    private nint HwndHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam == new nint(HotKeyId))
        {
            handled = true;
            CaptureFromHotKey();
        }
        return 0;
    }

    private void RegisterHotKey()
    {
        UnregisterHotKey();
        if (!_viewModel.Settings.HotKey.Equals("Ctrl+Shift+F9", StringComparison.OrdinalIgnoreCase))
        {
            UpdateHotKeyStatus();
            return;
        }
        var handle = new WindowInteropHelper(this).Handle;
        if (!NativeMethods.RegisterHotKey(handle, HotKeyId, 0x0002 | 0x0004, 0x78))
        {
            MessageBox.Show("Ctrl+Shift+F9を登録できませんでした。他のアプリとの競合を確認してください。",
                "ショートカット", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        UpdateHotKeyStatus();
    }

    private void UnregisterHotKey()
    {
        if (_source != null)
        {
            var handle = new WindowInteropHelper(this).Handle;
            NativeMethods.UnregisterHotKey(handle, HotKeyId);
        }
    }

    private void UpdateHotKeyStatus()
    {
        if (HotKeyStatus == null)
        {
            return;
        }
        HotKeyStatus.Text = _viewModel.Settings.HotKey.Length == 0
            ? "無効"
            : $"{_viewModel.Settings.HotKey} 有効";
    }

    private void StepsListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        _draggedStep = null;
        if (sender is not ListBox listBox)
            return;
        var hit = e.OriginalSource as DependencyObject;
        var container = hit == null ? null : ItemsControl.ContainerFromElement(listBox, hit) as ListBoxItem;
        if (container?.Content is ManualStep step)
            _draggedStep = step;
    }

    private void StepsListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedStep == null)
            return;
        var position = e.GetPosition(null);
        if (Math.Abs(position.X - _dragStartPoint.X) < 5 &&
            Math.Abs(position.Y - _dragStartPoint.Y) < 5)
            return;
        DragDrop.DoDragDrop(StepsListBox, _draggedStep, DragDropEffects.Move);
    }

    private void StepsListBox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ManualStep))
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void StepsListBox_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(ManualStep)) ||
            e.Data.GetData(typeof(ManualStep)) is not ManualStep step)
            return;
        var position = e.GetPosition(StepsListBox);
        var targetIndex = 0;
        var found = false;
        for (var i = 0; i < _viewModel.Steps.Count; i++)
        {
            if (StepsListBox.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container)
                continue;
            var bounds = VisualTreeHelper.GetDescendantBounds(container);
            var topLeft = container.TranslatePoint(new Point(0, 0), StepsListBox);
            var itemBounds = new Rect(topLeft, new Size(bounds.Width, bounds.Height));
            if (position.Y < itemBounds.Top + itemBounds.Height / 2)
            {
                targetIndex = i;
                found = true;
                break;
            }
        }
        if (!found)
            targetIndex = _viewModel.Steps.Count;
        _viewModel.ReorderStep(step, targetIndex);
        e.Handled = true;
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        UnregisterHotKey();
        _source?.RemoveHook(HwndHook);
    }

    private async void CaptureButton_Click(object sender, RoutedEventArgs e)
    {
        await CaptureAsync(false);
    }

    private void ScreenRecordingButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ScreenRecordingWindow(addToManual: true) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.RegisteredVideoPath != null)
        {
            try
            {
                _viewModel.RegisterVideoStep(
                    dialog.StepDescription,
                    dialog.StepNote,
                    dialog.StepCaution,
                    dialog.RegisteredVideoPath,
                    dialog.PosterPng);
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "動画付き手順を登録できません",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                try
                {
                    if (File.Exists(dialog.RegisteredVideoPath))
                        File.Delete(dialog.RegisteredVideoPath);
                }
                catch
                {
                    // The project copy is authoritative; temporary cleanup failure is non-fatal.
                }
            }
        }
    }

    private void ScreenRecordingSaveButton_Click(object sender, RoutedEventArgs e)
    {
        new ScreenRecordingWindow { Owner = this }.ShowDialog();
    }

    private void InsertImageButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "手順に追加する画像を選択",
            Filter = "画像ファイル (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var image = BitmapImageFileLoader.LoadFromFile(dialog.FileName);
            var preview = new PreviewWindow(image, _viewModel.Settings.SensitiveConfirmationEnabled, false,
                _viewModel.Settings.RecordingMode == RecordingMode.Simple,
                showOcrButton: _viewModel.Settings.ShowOcrButton) { Owner = this };
            if (preview.ShowDialog() == true && preview.AcceptedPng != null &&
                preview.AcceptedBasePng != null)
            {
                _viewModel.RegisterApprovedStep(preview.StepDescription, preview.StepNote,
                    preview.StepCaution, preview.AcceptedBasePng, preview.AcceptedPng,
                    preview.AcceptedImageOverlays, preview.AcceptedBaseImageIsEmptyCanvas);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "画像を追加できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PlayVideoButton_Click(object sender, RoutedEventArgs e)
    {
        var step = _viewModel.SelectedStep;
        if (step == null || string.IsNullOrWhiteSpace(step.VideoFile))
        {
            MessageBox.Show(this, "動画付き手順を選択してください。", "動画再生",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var path = ProjectStorageService.ResolveProjectVideo(
                _viewModel.Project.ProjectDirectory, step.VideoFile);
            if (!File.Exists(path))
                throw new FileNotFoundException("手順動画が見つかりません。");
            new VideoPlayerWindow(path) { Owner = this }.ShowDialog();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "動画を再生できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ReplaceVideoButton_Click(object sender, RoutedEventArgs e)
    {
        var step = _viewModel.SelectedStep;
        if (step == null || string.IsNullOrWhiteSpace(step.VideoFile))
        {
            MessageBox.Show(this, "動画付き手順を選択してください。", "動画差し替え",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "差し替えるMP4を選択",
            Filter = "MP4動画 (*.mp4)|*.mp4",
            DefaultExt = "mp4"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            _viewModel.ReplaceVideo(step, dialog.FileName);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "動画を差し替えできません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddTextOnlyStepButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new TextOnlyStepWindow()
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        try
        {
            _viewModel.RegisterTextOnlyStep(dialog.StepDescription, dialog.StepNote, dialog.StepCaution);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "手順登録", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void CaptureFromHotKey()
    {
        await CaptureAsync(true);
    }

    private async Task CaptureAsync(bool fromHotKey)
    {
        if (_captureInProgress)
        {
            return;
        }
        _captureInProgress = true;
        try
        {
            BitmapSource image;
            if (_viewModel.Settings.CaptureMode == Models.CaptureMode.FullScreen)
            {
                if (!_viewModel.Settings.FullScreenEnabled)
                {
                    MessageBox.Show("画面全体撮影を設定画面で有効にしてください。",
                        "撮影", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (MessageBox.Show("全ての画面に表示された内容が撮影されます。続行しますか？",
                    "画面全体の撮影", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }
                await WaitForDesktopCompositionAsync();
                image = await Task.Run(_screenshot.CaptureFullScreen);
            }
            else if (_viewModel.Settings.CaptureMode == Models.CaptureMode.Region)
            {
                var region = ShowRegionPicker();
                if (region == null)
                {
                    return;
                }
                await WaitForDesktopCompositionAsync();
                image = await Task.Run(() => _screenshot.CaptureRegion(region.Value.X, region.Value.Y,
                    region.Value.Width, region.Value.Height));
            }
            else if (fromHotKey)
            {
                var handle = _screenshot.GetForegroundWindowHandle();
                image = await Task.Run(() => _screenshot.CaptureActiveWindow(handle));
            }
            else
            {
                var picker = new WindowPickerWindow(_screenshot.GetWindowCandidates())
                {
                    Owner = this
                };
                if (picker.ShowDialog() != true || picker.SelectedWindow == null)
                {
                    return;
                }
                var target = picker.SelectedWindow;
                await WaitForDesktopCompositionAsync();
                image = await Task.Run(() =>
                    _screenshot.CaptureWindow(target.Handle, target.ProcessId));
            }
            ShowPreview(image);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "撮影できません",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _captureInProgress = false;
        }
    }

    private async Task WaitForDesktopCompositionAsync()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Run(_screenshot.WaitForDesktopComposition);
    }

    private Int32Rect? ShowRegionPicker()
    {
        var overlay = new RegionPickerWindow();
        overlay.Owner = this;
        if (overlay.ShowDialog() == true)
        {
            return overlay.SelectedRegion;
        }
        return null;
    }

    private void ShowPreview(BitmapSource image)
    {
        var preview = new PreviewWindow(image, _viewModel.Settings.SensitiveConfirmationEnabled, false,
            _viewModel.Settings.RecordingMode == RecordingMode.Simple,
            showOcrButton: _viewModel.Settings.ShowOcrButton);
        preview.Owner = this;
        if (preview.ShowDialog() != true)
        {
            return;
        }
        if (preview.AcceptedPng != null)
        {
            try
            {
                if (preview.AcceptedBasePng != null)
                {
                    _viewModel.RegisterApprovedStep(preview.StepDescription, preview.StepNote,
                        preview.StepCaution, preview.AcceptedBasePng, preview.AcceptedPng,
                        preview.AcceptedImageOverlays, preview.AcceptedBaseImageIsEmptyCanvas);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "手順登録", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var showOcrButtonBefore = _viewModel.Settings.ShowOcrButton;
        var window = new SettingsWindow(_viewModel.Settings);
        window.Owner = this;
        if (window.ShowDialog() == true)
        {
            if (_viewModel.Settings.RememberSettings)
            {
                new AppSettingsService().Save(_viewModel.Settings);
            }
            else if (showOcrButtonBefore != _viewModel.Settings.ShowOcrButton)
            {
                new AppSettingsService().SaveOcrButton(_viewModel.Settings.ShowOcrButton);
            }
            UnregisterHotKey();
            RegisterHotKey();
            UpdateHotKeyStatus();
        }
    }

    private void EditStepButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedStep == null)
        {
            MessageBox.Show("編集する手順を選択してください。");
            return;
        }
        if (string.IsNullOrWhiteSpace(_viewModel.SelectedStep.ImageFile) ||
            !string.IsNullOrWhiteSpace(_viewModel.SelectedStep.VideoFile))
        {
            var textOnlyDialog = new TextOnlyStepWindow(
                _viewModel.SelectedStep.Description,
                _viewModel.SelectedStep.Note,
                _viewModel.SelectedStep.Caution,
                isEditing: true)
            {
                Owner = this
            };
            if (textOnlyDialog.ShowDialog() == true)
            {
                _viewModel.SelectedStep.Description = textOnlyDialog.StepDescription;
                _viewModel.SelectedStep.Note = textOnlyDialog.StepNote;
                _viewModel.SelectedStep.Caution = textOnlyDialog.StepCaution;
            }
            return;
        }
        var dialog = new TextInputWindow(_viewModel.SelectedStep.Description);
        dialog.Owner = this;
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        _viewModel.SelectedStep.Description = dialog.InputText;
    }

    private void EditImageButton_Click(object sender, RoutedEventArgs e)
    {
        var step = _viewModel.SelectedStep;
        if (step == null)
        {
            MessageBox.Show("編集する手順を選択してください。");
            return;
        }
        try
        {
            BitmapSource? source = null;
            var imageOverlays = new List<EditableAnnotation>();
            if (!string.IsNullOrWhiteSpace(step.ImageFile))
            {
                var sourceFile = string.IsNullOrWhiteSpace(step.BaseImageFile)
                    ? step.ImageFile
                    : step.BaseImageFile;
                var path = ProjectStorageService.ResolveProjectImage(
                    _viewModel.Project.ProjectDirectory, sourceFile);
                source = BitmapImageFileLoader.LoadFromFile(path);
                long overlayPixels = 0;
                foreach (var overlay in step.ImageOverlays.OrderBy(item => item.ZOrder))
                {
                    var overlayPath = ProjectStorageService.ResolveProjectImage(
                        _viewModel.Project.ProjectDirectory, overlay.ImageFile);
                    var overlayImage = BitmapImageFileLoader.LoadFromFile(overlayPath);
                    overlayPixels += (long)overlayImage.PixelWidth * overlayImage.PixelHeight;
                    if (overlayPixels > 32_000_000)
                        throw new InvalidDataException("挿入画像の合計サイズが上限を超えています。");
                    imageOverlays.Add(new EditableAnnotation
                    {
                        Kind = AnnotationKind.Image,
                        ImageFile = overlay.ImageFile,
                        ImageSource = overlayImage,
                        X = overlay.X,
                        Y = overlay.Y,
                        Width = overlay.Width,
                        Height = overlay.Height
                    });
                }
            }
            var preview = new PreviewWindow(source, _viewModel.Settings.SensitiveConfirmationEnabled, true,
                _viewModel.Settings.RecordingMode == RecordingMode.Simple, imageOverlays,
                step.BaseImageIsEmptyCanvas, _viewModel.Settings.ShowOcrButton);
            preview.SetExistingText(step.Description, step.Note, step.Caution);
            preview.Owner = this;
            if (preview.ShowDialog() == true && preview.AcceptedPng != null)
            {
                if (preview.AcceptedBasePng == null)
                    throw new InvalidOperationException("編集画像を作成できませんでした。");
                _viewModel.ReplaceApprovedImage(step, preview.AcceptedBasePng, preview.AcceptedPng,
                    preview.AcceptedImageOverlays, preview.AcceptedBaseImageIsEmptyCanvas);
                step.Description = preview.StepDescription;
                step.Note = preview.StepNote;
                step.Caution = preview.StepCaution;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "画像の再編集", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(nint hWnd, int id);
    }
}
