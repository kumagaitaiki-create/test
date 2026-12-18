using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ManualRecorder.Models;

namespace ManualRecorder.Services;

public sealed class DescriptionTemplateService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _filePath;

    public DescriptionTemplateService()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Manual Recorder");
        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, "description_templates.json");
    }

    public List<DescriptionTemplate> Load()
    {
        if (!File.Exists(_filePath))
        {
            var defaults = GetDefaults();
            Save(defaults);
            return defaults;
        }
        try
        {
            var templates = JsonSerializer.Deserialize<List<DescriptionTemplate>>(File.ReadAllText(_filePath), Options);
            return templates ?? GetDefaults();
        }
        catch
        {
            return GetDefaults();
        }
    }

    public void Save(IEnumerable<DescriptionTemplate> templates)
    {
        var fullPath = Path.GetFullPath(_filePath);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(templates.ToList(), Options));
            File.Move(temp, fullPath, true);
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

    public static string ApplyTarget(string template, string target)
    {
        target = target.Trim();
        return string.IsNullOrEmpty(target)
            ? template
            : template.Replace("〇〇", target, StringComparison.Ordinal);
    }

    private static List<DescriptionTemplate> GetDefaults() => new()
    {
        New("画面を開く", "「〇〇」画面を開いてください。"),
        New("ボタンをクリック", "「〇〇」ボタンをクリックしてください。"),
        New("選択", "「〇〇」を選択してください。"),
        New("値を入力", "「〇〇」に値を入力してください。"),
        New("設定内容を確認", "「〇〇」の設定内容を確認してください。"),
        New("変更を保存", "変更内容を保存してください。"),
        New("対象プログラムを確認", "対象プログラムを確認してください。"),
        New("コンパイル", "コンパイルを実施してください。"),
        New("テスト結果を確認", "テスト結果を確認してください。")
    };

    private static DescriptionTemplate New(string name, string text) => new()
    {
        Name = name,
        TemplateText = text
    };
}
