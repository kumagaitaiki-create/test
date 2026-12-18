using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManualRecorder.Helpers;
using ManualRecorder.Models;
using ManualRecorder.Services;

namespace ManualRecorder.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly ProjectStorageService _storage = new();
    private readonly AppSettingsService _settingsStorage = new();
    private ManualStep? _selectedStep;
    private BitmapSource? _selectedPreview;
    private string _status = "新しいマニュアルを作成してください。";
    private readonly DispatcherTimer _autoSaveTimer = new();
    private readonly RecoveryStorageService _recoveryStorage = new();
    private readonly object _saveGate = new();
    private bool _saveInProgress;
    private bool _renumbering;

    public MainViewModel()
    {
        Project = new ManualProject();
        Settings = _settingsStorage.Load();
        Project.PropertyChanged += Project_PropertyChanged;
        Project.Steps.CollectionChanged += (_, _) =>
        {
            SubscribeToSteps();
            if (!_renumbering)
            {
                _renumbering = true;
                try
                {
                    Project.Renumber();
                }
                finally
                {
                    _renumbering = false;
                }
            }
            ScheduleAutoSave();
        };
        SubscribeToSteps();
        _autoSaveTimer.Interval = TimeSpan.FromSeconds(5);
        _autoSaveTimer.Tick += AutoSaveTimer_Tick;
        NewCommand = new RelayCommand(_ => NewProject());
        OpenCommand = new RelayCommand(_ => OpenProject());
        SaveCommand = new RelayCommand(_ => SaveProject());
        SaveAsCommand = new RelayCommand(_ => SaveProjectAs());
        GenerateCommand = new RelayCommand(_ => GenerateWord(), _ => Project.Steps.Count > 0);
        DeleteCommand = new RelayCommand(_ => DeleteSelected(), _ => SelectedStep != null);
        MoveUpCommand = new RelayCommand(_ => MoveSelected(-1), _ => CanMove(-1));
        MoveDownCommand = new RelayCommand(_ => MoveSelected(1), _ => CanMove(1));
        DuplicateCommand = new RelayCommand(_ => DuplicateSelected(), _ => SelectedStep != null);
    }

    private void SubscribeToSteps()
    {
        foreach (var step in Project.Steps)
            step.PropertyChanged -= Step_PropertyChanged;
        foreach (var step in Project.Steps)
            step.PropertyChanged += Step_PropertyChanged;
    }

    private void Project_PropertyChanged(object? sender, PropertyChangedEventArgs e) => ScheduleAutoSave();

    private void Step_PropertyChanged(object? sender, PropertyChangedEventArgs e) => ScheduleAutoSave();

    public void ScheduleAutoSave()
    {
        _autoSaveTimer.Stop();
        _autoSaveTimer.Start();
    }

    private void AutoSaveTimer_Tick(object? sender, EventArgs e)
    {
        _autoSaveTimer.Stop();
        lock (_saveGate)
        {
            if (_saveInProgress)
                return;
            _saveInProgress = true;
        }
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(Project.SaveDestination) &&
                    !string.IsNullOrWhiteSpace(Project.ProjectDirectory))
                {
                    _storage.Save(Project, Project.SaveDestination);
                }
                else
                {
                    _recoveryStorage.Save(Project);
                }
            }
            catch (Exception ex)
            {
                Application.Current.Dispatcher.BeginInvoke(() =>
                    MessageBox.Show(ex.Message, "自動保存に失敗しました",
                        MessageBoxButton.OK, MessageBoxImage.Error));
            }
            finally
            {
                lock (_saveGate)
                    _saveInProgress = false;
            }
        });
    }

    public IReadOnlyList<RecoveryCandidate> GetRecoveryCandidates()
        => _recoveryStorage.FindCandidates();

    public void RestoreRecovery(RecoveryCandidate candidate)
    {
        var restored = _recoveryStorage.Load(candidate.FilePath);
        Project.Title = restored.Title;
        Project.Overview = restored.Overview;
        Project.Preparation = restored.Preparation;
        Project.Completion = restored.Completion;
        Project.ProjectDirectory = "";
        Project.SaveDestination = "";
        Project.CreatedAt = restored.CreatedAt;
        Project.UpdatedAt = restored.UpdatedAt;
        Project.Steps.Clear();
        foreach (var step in restored.Steps)
            Project.Steps.Add(step);
        SelectedStep = Project.Steps.FirstOrDefault();
        Status = $"復旧しました: {candidate.Title}";
        ProjectChanged?.Invoke();
    }

    public void DeleteRecovery(RecoveryCandidate candidate)
        => _recoveryStorage.Delete(candidate.FilePath);

    public ManualProject Project { get; }
    public AppSettings Settings { get; }
    public ObservableCollection<ManualStep> Steps => Project.Steps;

    public ManualStep? SelectedStep
    {
        get => _selectedStep;
        set
        {
            if (SetProperty(ref _selectedStep, value))
            {
                LoadPreview();
            }
        }
    }

    public BitmapSource? SelectedPreview
    {
        get => _selectedPreview;
        set => SetProperty(ref _selectedPreview, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public ICommand NewCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand GenerateCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand DuplicateCommand { get; }

    public event Action? ProjectChanged;
    public event Action<BitmapSource>? PreviewRequested;

    public void AcceptCapturedImage(BitmapSource source)
    {
        PreviewRequested?.Invoke(source);
    }

    public void RegisterApprovedStep(
        string description,
        string note,
        string caution,
        byte[] basePng,
        byte[] png,
        IReadOnlyList<ImageOverlayPayload> imageOverlays,
        bool baseImageIsEmptyCanvas)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new ArgumentException("操作説明を入力してください。");
        }
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory) && !EnsureProjectDirectory(true))
        {
            throw new OperationCanceledException("プロジェクトの保存先がキャンセルされました。");
        }
        var imageFile = CreateStepImageFile(Project.Steps.Count + 1);
        var baseImageFile = CreateStepBaseImageFile(imageFile);
        WriteImageAsset(imageFile, png);
        WriteImageAsset(baseImageFile, basePng);
        var savedOverlays = SaveImageOverlays(imageOverlays, Project.Steps.Count + 1);
        var step = new ManualStep
        {
            Description = description,
            Note = note,
            Caution = caution,
            ImageFile = imageFile,
            BaseImageFile = baseImageFile,
            ImageOverlays = savedOverlays,
            BaseImageIsEmptyCanvas = baseImageIsEmptyCanvas
        };
        AddStep(step, "承認された画像を手順に登録しました。");
    }

    public void RegisterTextOnlyStep(string description, string note, string caution)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new ArgumentException("操作説明を入力してください。");
        }
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory) && !EnsureProjectDirectory(true))
        {
            throw new OperationCanceledException("プロジェクトの保存先がキャンセルされました。");
        }
        AddStep(new ManualStep
        {
            Description = description,
            Note = note,
            Caution = caution
        }, "テキストのみの手順を登録しました。");
    }

    public void RegisterVideoStep(
        string description,
        string note,
        string caution,
        string sourceVideo,
        byte[] posterPng)
    {
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("操作説明を入力してください。");
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory) && !EnsureProjectDirectory(true))
            throw new OperationCanceledException("プロジェクトの保存先がキャンセルされました。");

        var source = Path.GetFullPath(sourceVideo);
        var info = new FileInfo(source);
        if (!info.Exists || info.Length is <= 0 or > 1024L * 1024 * 1024)
            throw new InvalidDataException("録画ファイルが見つからないか、1GBを超えています。");

        var imageFile = CreateStepImageFile(Project.Steps.Count + 1);
        var videoFile = Path.Combine("videos",
            $"step-{Project.Steps.Count + 1:000}-{Guid.NewGuid():N}.mp4").Replace('\\', '/');
        var destination = ProjectStorageService.ResolveProjectVideo(Project.ProjectDirectory, videoFile);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new InvalidOperationException("動画の保存先フォルダーを取得できません。");
        Directory.CreateDirectory(directory);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteImageAsset(imageFile, posterPng);
            File.Copy(source, temporary, false);
            File.Move(temporary, destination, false);
        }
        catch
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
            var posterPath = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, imageFile);
            if (File.Exists(posterPath))
                File.Delete(posterPath);
            throw;
        }

        AddStep(new ManualStep
        {
            Description = description,
            Note = note,
            Caution = caution,
            ImageFile = imageFile,
            VideoFile = videoFile
        }, "動画付き手順を登録しました。");
    }

    public void ReplaceVideo(ManualStep step, string sourceVideo)
    {
        if (step == null)
            throw new ArgumentNullException(nameof(step));
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory) && !EnsureProjectDirectory(true))
            throw new OperationCanceledException("プロジェクトの保存先がキャンセルされました。");

        var source = Path.GetFullPath(sourceVideo);
        var info = new FileInfo(source);
        if (!info.Exists || info.Length is <= 0 or > 1024L * 1024 * 1024)
            throw new InvalidDataException("録画ファイルが見つからないか、1GBを超えています。");

        var videoFile = string.IsNullOrWhiteSpace(step.VideoFile)
            ? Path.Combine("videos", $"step-{step.Number:000}-{Guid.NewGuid():N}.mp4").Replace('\\', '/')
            : step.VideoFile;
        var destination = ProjectStorageService.ResolveProjectVideo(Project.ProjectDirectory, videoFile);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new InvalidOperationException("動画の保存先フォルダーを取得できません。");
        Directory.CreateDirectory(directory);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temporary, false);
            File.Move(temporary, destination, true);
            step.VideoFile = videoFile;
            Status = "動画を差し替えました。";
            ScheduleAutoSave();
        }
        catch
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
            throw;
        }
    }

    private void AddStep(ManualStep step, string status)
    {
        Project.Steps.Add(step);
        Project.Renumber();
        SelectedStep = step;
        Status = status;
        ProjectChanged?.Invoke();
        ScheduleAutoSave();
    }

    public void ReplaceApprovedImage(
        ManualStep step,
        byte[] basePng,
        byte[] png,
        IReadOnlyList<ImageOverlayPayload> imageOverlays,
        bool baseImageIsEmptyCanvas)
    {
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory) && !EnsureProjectDirectory(true))
        {
            throw new OperationCanceledException("プロジェクトの保存先がキャンセルされました。");
        }
        var imageFile = string.IsNullOrWhiteSpace(step.ImageFile) ||
                        IsReferencedByOtherStep(step.ImageFile, step)
            ? CreateStepImageFile(step.Number)
            : step.ImageFile;
        var baseImageFile = string.IsNullOrWhiteSpace(step.BaseImageFile) ||
                            IsReferencedByOtherStep(step.BaseImageFile, step)
            ? CreateUniqueStepBaseImageFile(imageFile, step)
            : step.BaseImageFile;
        var savedOverlays = SaveImageOverlays(imageOverlays, step.Number);
        WriteImageAsset(baseImageFile, basePng);
        WriteImageAsset(imageFile, png);
        var removedOverlays = step.ImageOverlays
            .Select(item => item.ImageFile)
            .Except(savedOverlays.Select(item => item.ImageFile), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        step.ImageFile = imageFile;
        step.BaseImageFile = baseImageFile;
        step.ImageOverlays = savedOverlays;
        step.BaseImageIsEmptyCanvas = baseImageIsEmptyCanvas;
        foreach (var removedFile in removedOverlays)
        {
            if (IsReferencedByOtherStep(removedFile, step))
                continue;
            var oldPath = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, removedFile);
            if (File.Exists(oldPath))
                File.Delete(oldPath);
        }
        SelectedPreview = null;
        LoadPreview();
        Status = "承認済みの画像に差し替えました。";
        ScheduleAutoSave();
    }

    private List<ManualImageOverlay> SaveImageOverlays(
        IReadOnlyList<ImageOverlayPayload> overlays,
        int stepNumber)
    {
        var saved = new List<ManualImageOverlay>(overlays.Count);
        foreach (var overlay in overlays)
        {
            var imageFile = overlay.ExistingFile;
            if (string.IsNullOrWhiteSpace(imageFile))
            {
                imageFile = Path.Combine("images", "layers",
                    $"step-{stepNumber:000}-{Guid.NewGuid():N}.png").Replace('\\', '/');
                WriteImageAsset(imageFile, overlay.Png);
            }
            else
            {
                var existingPath = ProjectStorageService.ResolveProjectImage(
                    Project.ProjectDirectory, imageFile);
                if (!File.Exists(existingPath))
                    throw new InvalidDataException("挿入画像の元ファイルが見つかりません。");
            }
            saved.Add(new ManualImageOverlay
            {
                ImageFile = imageFile,
                X = overlay.X,
                Y = overlay.Y,
                Width = overlay.Width,
                Height = overlay.Height,
                ZOrder = overlay.ZOrder
            });
        }
        return saved;
    }

    private string CreateStepImageFile(int stepNumber)
    {
        var stem = $"step-{stepNumber:000}";
        var relative = Path.Combine("images", stem + ".png").Replace('\\', '/');
        var suffix = 1;
        while (File.Exists(ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, relative)) ||
               File.Exists(ProjectStorageService.ResolveProjectImage(
                   Project.ProjectDirectory, CreateStepBaseImageFile(relative))))
        {
            relative = Path.Combine("images", $"{stem}-{suffix++}.png").Replace('\\', '/');
        }
        return relative;
    }

    private static string CreateStepBaseImageFile(string imageFile)
    {
        var extension = Path.GetExtension(imageFile);
        var stem = Path.GetFileNameWithoutExtension(imageFile);
        var directory = Path.GetDirectoryName(imageFile) ?? "images";
        return Path.Combine(directory, stem + "-base" + (extension.Length == 0 ? ".png" : extension))
            .Replace('\\', '/');
    }

    private string CreateUniqueStepBaseImageFile(string imageFile, ManualStep currentStep)
    {
        var candidate = CreateStepBaseImageFile(imageFile);
        var stem = Path.GetFileNameWithoutExtension(candidate);
        var directory = Path.GetDirectoryName(candidate) ?? "images";
        var suffix = 1;
        while (File.Exists(ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, candidate)) ||
               IsReferencedByOtherStep(candidate, currentStep))
        {
            candidate = Path.Combine(directory, $"{stem}-{suffix++}.png").Replace('\\', '/');
        }
        return candidate;
    }

    private void WriteImageAsset(string relativeFile, byte[] png)
    {
        if (png.Length is <= 0 or > 20 * 1024 * 1024)
            throw new InvalidDataException("画像は20MB以下で保存してください。");
        var fullPath = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, relativeFile);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("画像の保存先フォルダーを取得できません。");
        Directory.CreateDirectory(directory);
        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, png);
            File.Move(temp, fullPath, true);
        }
        catch
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw;
        }
    }

    private bool IsReferencedByOtherStep(string imageFile, ManualStep currentStep) =>
        Project.Steps
            .Where(step => !ReferenceEquals(step, currentStep))
            .Any(step =>
                string.Equals(step.ImageFile, imageFile, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(step.BaseImageFile, imageFile, StringComparison.OrdinalIgnoreCase) ||
                step.ImageOverlays.Any(overlay =>
                    string.Equals(overlay.ImageFile, imageFile, StringComparison.OrdinalIgnoreCase)));

    private void NewProject()
    {
        if (Project.Steps.Count > 0 &&
            MessageBox.Show("現在の手順を閉じて新規作成しますか？未保存の変更は失われます。",
                "新規作成", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        Project.Title = "";
        Project.Overview = "";
        Project.Preparation = "";
        Project.Completion = "";
        Project.ProjectDirectory = "";
        Project.SaveDestination = "";
        Project.Steps.Clear();
        SelectedStep = null;
        Status = "新しいマニュアルを作成中です。";
    }

    private void OpenProject()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "プロジェクトを開く",
            Filter = "Manual Recorder プロジェクト (*.json)|*.json"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        try
        {
            var loaded = _storage.Load(dialog.FileName);
            Project.Title = loaded.Title;
            Project.Overview = loaded.Overview;
            Project.Preparation = loaded.Preparation;
            Project.Completion = loaded.Completion;
            Project.ProjectDirectory = loaded.ProjectDirectory;
            Project.SaveDestination = loaded.SaveDestination;
            Project.CreatedAt = loaded.CreatedAt;
            Project.UpdatedAt = loaded.UpdatedAt;
            Project.Steps.Clear();
            foreach (var step in loaded.Steps)
            {
                Project.Steps.Add(step);
            }
            Project.Renumber();
            SelectedStep = Project.Steps.FirstOrDefault();
            Status = $"読み込みました: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "プロジェクトを開けません", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool EnsureProjectDirectory(bool askPath)
    {
        if (!string.IsNullOrWhiteSpace(Project.ProjectDirectory))
        {
            return true;
        }
        if (!askPath)
        {
            return false;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "プロジェクトを保存",
            Filter = "Manual Recorder プロジェクト (*.json)|*.json",
            DefaultExt = "json",
            FileName = SafeFileName(Project.Title) + ".json"
        };
        if (dialog.ShowDialog() != true)
        {
            return false;
        }
        Project.ProjectDirectory = Path.GetDirectoryName(dialog.FileName) ?? "";
        Project.SaveDestination = dialog.FileName;
        return true;
    }

    private void SaveProject()
    {
        try
        {
            if (!EnsureProjectDirectory(string.IsNullOrWhiteSpace(Project.SaveDestination)))
            {
                return;
            }
            var path = Project.SaveDestination;
            if (string.IsNullOrWhiteSpace(path))
            {
                path = Path.Combine(Project.ProjectDirectory, SafeFileName(Project.Title) + ".json");
            }
            _storage.Save(Project, path);
            Status = $"保存しました: {path}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "保存できません", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveProjectAs()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "プロジェクトを保存",
            Filter = "Manual Recorder プロジェクト (*.json)|*.json",
            DefaultExt = "json",
            FileName = SafeFileName(Project.Title) + ".json"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        Project.ProjectDirectory = Path.GetDirectoryName(dialog.FileName) ?? "";
        Project.SaveDestination = dialog.FileName;
        SaveProject();
    }

    private void GenerateWord()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Wordマニュアルを保存",
            Filter = "Word文書 (*.docx)|*.docx",
            DefaultExt = "docx",
            FileName = SafeFileName(Project.Title) + ".docx"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        try
        {
            new ManualGeneratorService().Generate(Project, dialog.FileName);
            Status = $"Wordマニュアルを生成しました: {dialog.FileName}";
            if (MessageBox.Show($"保存しました。\n{dialog.FileName}\n\n保存先を開きますか？",
                "生成完了", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                OpenFolder(Path.GetDirectoryName(dialog.FileName) ?? "");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Wordを生成できません", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true
        });
    }

    private void LoadPreview()
    {
        if (SelectedStep == null || string.IsNullOrWhiteSpace(Project.ProjectDirectory) ||
            string.IsNullOrWhiteSpace(SelectedStep.ImageFile))
        {
            SelectedPreview = null;
            return;
        }
        try
        {
            var path = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, SelectedStep.ImageFile);
            SelectedPreview = BitmapImageFileLoader.LoadFromFile(path);
        }
        catch
        {
            SelectedPreview = null;
        }
    }

    private void DeleteSelected()
    {
        var stepToDelete = SelectedStep;
        if (stepToDelete == null)
        {
            return;
        }
        if (MessageBox.Show("選択した手順を削除しますか？", "手順削除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var index = Project.Steps.IndexOf(stepToDelete);
        var referencedElsewhere = Project.Steps
            .Where(step => !ReferenceEquals(step, stepToDelete))
            .SelectMany(step => new[] { step.ImageFile, step.BaseImageFile, step.VideoFile }
                .Concat(step.ImageOverlays.Select(overlay => overlay.ImageFile)))
            .Where(file => !string.IsNullOrWhiteSpace(file))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filesToDelete = new[] { stepToDelete.ImageFile, stepToDelete.BaseImageFile }
            .Concat(stepToDelete.ImageOverlays.Select(overlay => overlay.ImageFile))
            .Where(file => !string.IsNullOrWhiteSpace(file))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(file => !referencedElsewhere.Contains(file));
        foreach (var imageFile in filesToDelete)
        {
            try
            {
                var path = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, imageFile);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Keep deletion confirmation independent from an already missing image.
            }
        }
        if (!string.IsNullOrWhiteSpace(stepToDelete.VideoFile) &&
            !referencedElsewhere.Contains(stepToDelete.VideoFile))
        {
            try
            {
                var videoPath = ProjectStorageService.ResolveProjectVideo(
                    Project.ProjectDirectory, stepToDelete.VideoFile);
                if (File.Exists(videoPath))
                    File.Delete(videoPath);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(exception.Message, "動画ファイルを削除できません",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        Project.Steps.RemoveAt(index);
        Project.Renumber();
        SelectedStep = Project.Steps.FirstOrDefault();
        Status = "手順を削除しました。";
        ScheduleAutoSave();
    }

    private bool CanMove(int direction)
    {
        if (SelectedStep == null)
        {
            return false;
        }
        var index = Project.Steps.IndexOf(SelectedStep);
        var target = index + direction;
        return target >= 0 && target < Project.Steps.Count;
    }

    private void MoveSelected(int direction)
    {
        if (SelectedStep == null)
        {
            return;
        }
        var index = Project.Steps.IndexOf(SelectedStep);
        var target = index + direction;
        if (target < 0 || target >= Project.Steps.Count)
        {
            return;
        }
        var step = SelectedStep;
        Project.Steps.Move(index, target);
        Project.Renumber();
        SelectedStep = step;
        Status = "手順の順番を変更しました。";
        ProjectChanged?.Invoke();
        ScheduleAutoSave();
    }

    private void DuplicateSelected()
    {
        if (SelectedStep == null)
            return;
        var index = Project.Steps.IndexOf(SelectedStep);
        if (index < 0)
            return;
        var copy = new ManualStep
        {
            Description = SelectedStep.Description,
            Note = SelectedStep.Note,
            Caution = SelectedStep.Caution,
            ImageFile = SelectedStep.ImageFile,
            VideoFile = SelectedStep.VideoFile,
            BaseImageFile = SelectedStep.BaseImageFile,
            BaseImageIsEmptyCanvas = SelectedStep.BaseImageIsEmptyCanvas,
            ImageOverlays = SelectedStep.ImageOverlays
                .Select(overlay => new ManualImageOverlay
                {
                    ImageFile = overlay.ImageFile,
                    X = overlay.X,
                    Y = overlay.Y,
                    Width = overlay.Width,
                    Height = overlay.Height,
                    ZOrder = overlay.ZOrder
                })
                .ToList()
        };
        Project.Steps.Insert(index + 1, copy);
        Project.Renumber();
        SubscribeToSteps();
        SelectedStep = copy;
        Status = "手順を複製しました。";
        ProjectChanged?.Invoke();
        ScheduleAutoSave();
    }

    public void ReorderStep(ManualStep step, int targetIndex)
    {
        var currentIndex = Project.Steps.IndexOf(step);
        if (currentIndex < 0)
        {
            return;
        }
        if (targetIndex < 0)
            targetIndex = 0;
        if (targetIndex > Project.Steps.Count)
            targetIndex = Project.Steps.Count;

        var insertionIndex = targetIndex;
        if (insertionIndex > currentIndex)
            insertionIndex--;
        if (insertionIndex < 0)
            insertionIndex = 0;
        if (insertionIndex > Project.Steps.Count - 1)
            insertionIndex = Project.Steps.Count - 1;
        if (currentIndex == insertionIndex)
            return;

        Project.Steps.Move(currentIndex, insertionIndex);
        Project.Renumber();
        SelectedStep = step;
        Status = "手順の順番を変更しました。";
        ProjectChanged?.Invoke();
        ScheduleAutoSave();
    }

    public static string SafeFileName(string value)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(invalid, '_');
        }
        return string.IsNullOrWhiteSpace(value) ? "Manual" : value.Trim();
    }
}
