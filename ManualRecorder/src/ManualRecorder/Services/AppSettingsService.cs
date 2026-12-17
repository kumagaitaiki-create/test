using System;
using System.IO;
using System.Text.Json;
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
        var temp = _settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _settingsFile, true);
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
}
