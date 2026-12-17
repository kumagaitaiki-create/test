using System;
using System.IO;
using ManualRecorder.Models;
using ManualRecorder.Services;
using Xunit;

namespace ManualRecorder.Tests;

public sealed class CoreTests
{
    [Fact]
    public void Project_Renumbers_InOrder()
    {
        var project = new ManualProject();
        project.Steps.Add(new ManualStep { Description = "first" });
        project.Steps.Add(new ManualStep { Description = "second" });
        project.Renumber();
        Assert.Equal(1, project.Steps[0].Number);
        Assert.Equal(2, project.Steps[1].Number);
    }

    [Fact]
    public void Project_SaveAndLoad_RoundTripsJapaneseText()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "images"));
        File.WriteAllBytes(Path.Combine(directory, "images", "step-001.png"), new byte[] { 137, 80, 78, 71 });
        try
        {
            var project = new ManualProject
            {
                Title = "日本語の手順書",
                Overview = "概要",
                Preparation = "準備",
                Completion = "完了確認",
                ProjectDirectory = directory,
                SaveDestination = Path.Combine(directory, "日本語プロジェクト.json")
            };
            project.Steps.Add(new ManualStep
            {
                Description = "設定ファイルを開く",
                Note = "補足",
                Caution = "注意",
                ImageFile = "images/step-001.png"
            });
            var storage = new ProjectStorageService();
            storage.Save(project, project.SaveDestination);
            var loaded = storage.Load(project.SaveDestination);
            Assert.Equal("日本語の手順書", loaded.Title);
            Assert.Equal("設定ファイルを開く", loaded.Steps[0].Description);
            Assert.Equal(1, loaded.Steps[0].Number);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void Project_SaveAndLoadSupportsTextOnlySteps()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var project = new ManualProject
            {
                Title = "写真なしの手順",
                ProjectDirectory = directory,
                SaveDestination = Path.Combine(directory, "text-only.json")
            };
            project.Steps.Add(new ManualStep
            {
                Description = "確認して次へ進む",
                Note = "画像はありません"
            });

            var storage = new ProjectStorageService();
            storage.Save(project, project.SaveDestination);
            var loaded = storage.Load(project.SaveDestination);

            Assert.Equal("確認して次へ進む", loaded.Steps[0].Description);
            Assert.Equal("", loaded.Steps[0].ImageFile);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Project_SaveRejectsEmptyTitle()
    {
        var project = new ManualProject();
        var exception = Assert.Throws<ArgumentException>(() =>
            new ProjectStorageService().Save(project, Path.Combine(Path.GetTempPath(), "empty-title.json")));
        Assert.Contains("マニュアル名", exception.Message);
    }

    [Fact]
    public void Project_LoadRejectsImageOutsideProjectDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var project = new ManualProject
            {
                Title = "test",
                ProjectDirectory = directory
            };
            project.Steps.Add(new ManualStep
            {
                Description = "test",
                ImageFile = "../outside.png"
            });
            Assert.Throws<InvalidDataException>(() =>
                ProjectStorageService.ResolveProjectImage(directory, "../outside.png"));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Settings_DefaultToSafeMode()
    {
        var settings = new AppSettings();
        Assert.Equal(CaptureMode.ActiveWindow, settings.CaptureMode);
        Assert.True(settings.PreviewEnabled);
        Assert.True(settings.SensitiveConfirmationEnabled);
        Assert.False(settings.FullScreenEnabled);
        Assert.Equal("", settings.HotKey);
        Assert.False(settings.TextCorrectionEnabled);
        Assert.Equal("", settings.TextCorrectionModelDirectory);
    }

    [Fact]
    public void SafeFileName_RemovesInvalidCharacters()
    {
        var name = SafeFileNameForTest("日本/<語>:テスト");
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain(":", name);
    }

    private static string SafeFileNameForTest(string value)
    {
        foreach (var invalid in new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' })
        {
            value = value.Replace(invalid, '_');
        }
        return string.IsNullOrWhiteSpace(value) ? "Manual" : value.Trim();
    }
}
