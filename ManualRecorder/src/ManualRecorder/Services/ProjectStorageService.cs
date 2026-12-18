using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ManualRecorder.Models;

namespace ManualRecorder.Services;

public sealed class ProjectStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public void Save(ManualProject project, string projectFile)
    {
        if (string.IsNullOrWhiteSpace(project.Title))
        {
            throw new ArgumentException("マニュアル名を入力してください。");
        }
        if (project.Steps.Count > 500)
        {
            throw new InvalidDataException("手順は500件までです。");
        }
        var fullPath = Path.GetFullPath(projectFile);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("保存先フォルダーを取得できません。");
        Directory.CreateDirectory(directory);
        project.ProjectDirectory = directory;
        project.Renumber();
        foreach (var step in project.Steps)
        {
            ValidateImageReference(directory, step.ImageFile, optional: true);
            ValidateImageReference(directory, step.BaseImageFile, optional: true);
            ValidateOverlays(directory, step.ImageOverlays);
            ValidateVideoReference(directory, step.VideoFile);
        }
        project.UpdatedAt = DateTimeOffset.Now;
        var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(project, JsonOptions));
            File.Move(temp, fullPath, true);
            project.SaveDestination = fullPath;
        }
        catch
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw;
        }
    }

    public ManualProject Load(string projectFile)
    {
        var fullPath = Path.GetFullPath(projectFile);
        var info = new FileInfo(fullPath);
        if (info.Length > 256 * 1024 * 1024)
        {
            throw new InvalidDataException("プロジェクトファイルが大きすぎます。");
        }
        var project = JsonSerializer.Deserialize<ManualProject>(File.ReadAllText(fullPath), JsonOptions)
            ?? throw new InvalidDataException("プロジェクトを読み込めませんでした。");
        if (project.Version != 1 || project.Steps.Count > 500)
        {
            throw new InvalidDataException("対応していないまたは不正なプロジェクトです。");
        }
        project.ProjectDirectory = Path.GetDirectoryName(fullPath) ?? "";
        project.SaveDestination = fullPath;
        foreach (var step in project.Steps)
        {
            if (step.Description.Length > 10_000 || step.Note.Length > 10_000 || step.Caution.Length > 10_000)
            {
                throw new InvalidDataException("手順の文字数が上限を超えています。");
            }
            ValidateImageReference(project.ProjectDirectory, step.ImageFile, optional: true);
            ValidateImageReference(project.ProjectDirectory, step.BaseImageFile, optional: true);
            ValidateOverlays(project.ProjectDirectory, step.ImageOverlays);
            ValidateVideoReference(project.ProjectDirectory, step.VideoFile);
        }
        project.Renumber();
        return project;
    }

    public static string ResolveProjectImage(string projectDirectory, string imageFile)
    {
        var full = Path.GetFullPath(Path.Combine(projectDirectory, imageFile));
        var root = Path.GetFullPath(projectDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("プロジェクト外の画像参照は許可されません。");
        }
        return full;
    }

    public static string ResolveProjectVideo(string projectDirectory, string videoFile)
    {
        if (string.IsNullOrWhiteSpace(videoFile) || Path.IsPathRooted(videoFile))
            throw new InvalidDataException("動画参照にはプロジェクト内の相対パスが必要です。");
        var full = Path.GetFullPath(Path.Combine(projectDirectory, videoFile));
        var root = Path.GetFullPath(projectDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("プロジェクト外の動画参照は許可されません。");
        return full;
    }

    private static void ValidateVideoReference(string projectDirectory, string videoFile)
    {
        if (string.IsNullOrWhiteSpace(videoFile))
            return;
        var videoPath = ResolveProjectVideo(projectDirectory, videoFile);
        if (!File.Exists(videoPath))
            throw new InvalidDataException("手順動画が見つかりません。");
        if (new FileInfo(videoPath).Length > 1024L * 1024 * 1024)
            throw new InvalidDataException("手順動画が1GBを超えています。");
    }

    private static void ValidateImageReference(string projectDirectory, string imageFile, bool optional)
    {
        if (string.IsNullOrWhiteSpace(imageFile))
        {
            if (optional)
                return;
            throw new InvalidDataException("画像ファイルが指定されていません。");
        }
        var imagePath = ResolveProjectImage(projectDirectory, imageFile);
        if (!File.Exists(imagePath))
            throw new InvalidDataException("手順画像が見つかりません。");
        if (new FileInfo(imagePath).Length > 20 * 1024 * 1024)
            throw new InvalidDataException("手順画像が大きすぎます。");
    }

    private static void ValidateOverlays(string projectDirectory, IReadOnlyList<ManualImageOverlay>? overlays)
    {
        if (overlays == null || overlays.Count > 10)
            throw new InvalidDataException("挿入画像の数が上限を超えています。");
        var zOrders = new HashSet<int>();
        foreach (var overlay in overlays)
        {
            ValidateImageReference(projectDirectory, overlay.ImageFile, optional: false);
            if (!double.IsFinite(overlay.X) || !double.IsFinite(overlay.Y) ||
                !double.IsFinite(overlay.Width) || !double.IsFinite(overlay.Height) ||
                overlay.X < 0 || overlay.Y < 0 || overlay.Width <= 0 || overlay.Height <= 0 ||
                overlay.ZOrder < 0 || !zOrders.Add(overlay.ZOrder))
            {
                throw new InvalidDataException("挿入画像の配置情報が不正です。");
            }
        }
    }

    public static void DeleteProjectArtifacts(ManualProject project)
    {
        if (string.IsNullOrWhiteSpace(project.ProjectDirectory))
        {
            return;
        }
        var imageFiles = project.Steps
            .SelectMany(step => new[] { step.ImageFile, step.BaseImageFile }
                .Concat(step.ImageOverlays?.Select(overlay => overlay.ImageFile) ?? Array.Empty<string>()))
            .Where(file => !string.IsNullOrWhiteSpace(file))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var imageFile in imageFiles)
        {
            var imagePath = ResolveProjectImage(project.ProjectDirectory, imageFile);
            if (File.Exists(imagePath))
            {
                File.Delete(imagePath);
            }
            var videoFiles = project.Steps
                .Select(step => step.VideoFile)
                .Where(file => !string.IsNullOrWhiteSpace(file))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var videoFile in videoFiles)
            {
                var videoPath = ResolveProjectVideo(project.ProjectDirectory, videoFile);
                if (File.Exists(videoPath))
                    File.Delete(videoPath);
            }
        }
    }
}
