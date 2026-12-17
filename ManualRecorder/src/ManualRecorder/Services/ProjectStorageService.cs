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
            if (!string.IsNullOrWhiteSpace(step.ImageFile))
            {
                var imagePath = ResolveProjectImage(project.ProjectDirectory, step.ImageFile);
                if (!File.Exists(imagePath))
                {
                    throw new InvalidDataException("手順画像が見つかりません。");
                }
                var imageInfo = new FileInfo(imagePath);
                if (imageInfo.Length > 20 * 1024 * 1024)
                {
                    throw new InvalidDataException("手順画像が大きすぎます。");
                }
            }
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

    public static void DeleteProjectArtifacts(ManualProject project)
    {
        if (string.IsNullOrWhiteSpace(project.ProjectDirectory))
        {
            return;
        }
        foreach (var step in project.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.ImageFile))
            {
                continue;
            }
            var imagePath = ResolveProjectImage(project.ProjectDirectory, step.ImageFile);
            if (File.Exists(imagePath))
            {
                File.Delete(imagePath);
            }
        }
    }
}
