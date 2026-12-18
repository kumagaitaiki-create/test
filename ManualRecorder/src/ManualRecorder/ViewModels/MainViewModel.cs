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
        OpenDestinationCommand = new RelayCommand(_ => OpenDestination());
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
    public ICommand OpenDestinationCommand { get; }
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

    public void RegisterApprovedStep(string description, string note, string caution, byte[] png)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new ArgumentException("操作説明を入力してください。");
        }
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory) && !EnsureProjectDirectory(true))
        {
            throw new OperationCanceledException("プロジェクトの保存先がキャンセルされました。");
        }
        var imageDirectory = Path.Combine(Project.ProjectDirectory, "images");
        Directory.CreateDirectory(imageDirectory);
        var fileName = $"step-{Project.Steps.Count + 1:000}.png";
        var fullPath = Path.Combine(imageDirectory, fileName);
        var suffix = 1;
        while (File.Exists(fullPath))
        {
            fileName = $"step-{Project.Steps.Count + 1:000}-{suffix++}.png";
            fullPath = Path.Combine(imageDirectory, fileName);
        }
        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, png);
            File.Move(temp, fullPath);
        }
        catch
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw;
        }
        var step = new ManualStep
        {
            Description = description,
            Note = note,
            Caution = caution,
            ImageFile = Path.Combine("images", fileName).Replace('\\', '/')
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

    private void AddStep(ManualStep step, string status)
    {
        Project.Steps.Add(step);
        Project.Renumber();
        SelectedStep = step;
        Status = status;
        ProjectChanged?.Invoke();
        ScheduleAutoSave();
    }

    public void ReplaceApprovedImage(ManualStep step, byte[] png)
    {
        if (string.IsNullOrWhiteSpace(Project.ProjectDirectory))
        {
            throw new InvalidOperationException("先にプロジェクトを保存してください。");
        }
        if (string.IsNullOrWhiteSpace(step.ImageFile))
        {
            throw new InvalidOperationException("画像のない手順には画像を上書きできません。");
        }
        var fullPath = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, step.ImageFile);
        var imageDirectory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("画像の保存先フォルダーを取得できません。");
        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(imageDirectory);
            File.WriteAllBytes(temp, png);
            File.Move(temp, fullPath, true);
        }
        catch (UnauthorizedAccessException ex)
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw new UnauthorizedAccessException(
                $"画像を保存できません。保存先フォルダーへの書き込み権限と、ファイルが読み取り専用でないことを確認してください。\n{fullPath}",
                ex);
        }
        catch (IOException ex)
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw new IOException(
                $"画像を置き換えられません。ファイルが他のアプリで使用中でないか、保存先に空き容量があるか確認してください。\n{fullPath}",
                ex);
        }
        catch
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw;
        }
        SelectedPreview = null;
        LoadPreview();
        Status = "承認済みの画像に差し替えました。";
        ScheduleAutoSave();
    }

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

    private void OpenDestination()
    {
        var path = !string.IsNullOrWhiteSpace(Project.ProjectDirectory)
            ? Project.ProjectDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        OpenFolder(path);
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
        if (SelectedStep == null)
        {
            return;
        }
        if (MessageBox.Show("選択した手順を削除しますか？", "手順削除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }
        var index = Project.Steps.IndexOf(SelectedStep);
        if (!string.IsNullOrWhiteSpace(SelectedStep.ImageFile))
        {
            try
            {
                var path = ProjectStorageService.ResolveProjectImage(Project.ProjectDirectory, SelectedStep.ImageFile);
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
            ImageFile = SelectedStep.ImageFile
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
