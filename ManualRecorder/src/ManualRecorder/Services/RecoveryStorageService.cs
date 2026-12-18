using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ManualRecorder.Models;

namespace ManualRecorder.Services;

public sealed record RecoveryCandidate(
    string FilePath,
    string Title,
    DateTimeOffset UpdatedAt,
    int StepCount)
{
    public string DisplayText =>
        $"{Title}　最終保存: {UpdatedAt:yyyy/MM/dd HH:mm:ss}　手順数: {StepCount}";
}

public sealed class RecoveryStorageService
{
    private readonly string _directory;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public RecoveryStorageService()
    {
        _directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Manual Recorder",
            "Recovery");
        Directory.CreateDirectory(_directory);
    }

    public void Save(ManualProject project)
    {
        var fullPath = Path.GetFullPath(_directory);
        var fileName = "recovery.json";
        var path = Path.Combine(fullPath, fileName);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            project.Renumber();
            project.UpdatedAt = DateTimeOffset.Now;
            File.WriteAllText(temp, JsonSerializer.Serialize(project, Options));
            File.Move(temp, path, true);
        }
        catch
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw;
        }
    }

    public IReadOnlyList<RecoveryCandidate> FindCandidates()
    {
        var result = new List<RecoveryCandidate>();
        foreach (var file in Directory.EnumerateFiles(_directory, "recovery*.json"))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 256 * 1024 * 1024)
                    continue;
                var project = JsonSerializer.Deserialize<ManualProject>(File.ReadAllText(file), Options);
                if (project == null)
                    continue;
                result.Add(new RecoveryCandidate(
                    file,
                    string.IsNullOrWhiteSpace(project.Title) ? "名称未設定" : project.Title,
                    project.UpdatedAt,
                    project.Steps.Count));
            }
            catch
            {
                // Invalid recovery files are ignored.
            }
        }
        return result.OrderByDescending(x => x.UpdatedAt).ToList();
    }

    public ManualProject Load(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var root = Path.GetFullPath(_directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("復旧データの保存先が不正です。");
        var project = JsonSerializer.Deserialize<ManualProject>(File.ReadAllText(fullPath), Options)
            ?? throw new InvalidDataException("復旧データを読み込めませんでした。");
        project.ProjectDirectory = "";
        project.SaveDestination = "";
        project.Renumber();
        return project;
    }

    public void Delete(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var root = Path.GetFullPath(_directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
            File.Delete(fullPath);
    }
}
