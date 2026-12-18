using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ManualRecorder.Models;

namespace ManualRecorder.Services;

public sealed class AppSettingsService
{
    private readonly string _settingsFile;

    public AppSettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var directory = Path.Combine(appData, "Manual Recorder");
        Directory.CreateDirectory(directory);
        _settingsFile = Path.Combine(directory, "settings.json");
    }

    public AppSettings Load()
    {
        if (!File.Exists(_settingsFile))
        {
            return new AppSettings();
        }
        var info = new FileInfo(_settingsFile);
        if (info.Length > 64 * 1024)
        {
            throw new InvalidDataException("設定ファイルが大きすぎます。");
        }
        var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsFile));
        return settings ?? new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        WriteAtomically(JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void SaveOcrButton(bool showOcrButton)
    {
        JsonObject settings;
        if (File.Exists(_settingsFile))
        {
            var info = new FileInfo(_settingsFile);
            if (info.Length > 64 * 1024)
                throw new InvalidDataException("設定ファイルが大きすぎます。");
            settings = JsonNode.Parse(File.ReadAllText(_settingsFile)) as JsonObject
                ?? throw new InvalidDataException("設定ファイルの形式が不正です。");
        }
        else
        {
            settings = new JsonObject();
        }
        settings["ShowOcrButton"] = showOcrButton;
        WriteAtomically(settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private void WriteAtomically(string content)
    {
        var temp = _settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, _settingsFile, true);
        }
        catch
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw;
        }
    }
}
