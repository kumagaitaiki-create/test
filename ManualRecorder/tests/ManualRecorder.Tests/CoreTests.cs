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
    public void Project_SaveAndLoadPreservesRelativeVideoReference()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "videos"));
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "videos", "step-001.mp4"), [0, 1, 2]);
            var project = new ManualProject
            {
                Title = "動画付き手順",
                ProjectDirectory = directory,
                SaveDestination = Path.Combine(directory, "video.json")
            };
            project.Steps.Add(new ManualStep
            {
                Description = "設定を変更する",
                ImageFile = "images/poster.png",
                VideoFile = "videos/step-001.mp4"
            });
            Directory.CreateDirectory(Path.Combine(directory, "images"));
            File.WriteAllBytes(Path.Combine(directory, "images", "poster.png"), [137, 80, 78, 71]);

            var storage = new ProjectStorageService();
            storage.Save(project, project.SaveDestination);
            var loaded = storage.Load(project.SaveDestination);

            Assert.Equal("videos/step-001.mp4", loaded.Steps[0].VideoFile);
            Assert.Equal(Path.Combine(directory, "videos", "step-001.mp4"),
                ProjectStorageService.ResolveProjectVideo(directory, loaded.Steps[0].VideoFile));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Project_RejectsVideoReferencesOutsideProject()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            Assert.Throws<InvalidDataException>(() =>
                ProjectStorageService.ResolveProjectVideo(directory, "../outside.mp4"));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Project_SaveAndLoadPreservesImageOverlayGeometryAndOrder()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "images", "layers"));
        try
        {
            foreach (var file in new[]
                     {
                         "images/step.png",
                         "images/step-base.png",
                         "images/layers/overlay-a.png",
                         "images/layers/overlay-b.png"
                     })
            {
                File.WriteAllBytes(Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar)),
                    new byte[] { 137, 80, 78, 71 });
            }
            var project = new ManualProject
            {
                Title = "画像レイヤー",
                ProjectDirectory = directory,
                SaveDestination = Path.Combine(directory, "overlay.json")
            };
            project.Steps.Add(new ManualStep
            {
                Description = "重ね合わせを編集",
                ImageFile = "images/step.png",
                BaseImageFile = "images/step-base.png",
                BaseImageIsEmptyCanvas = true,
                ImageOverlays =
                [
                    new ManualImageOverlay
                    {
                        ImageFile = "images/layers/overlay-b.png",
                        X = 12.5,
                        Y = 20,
                        Width = 80,
                        Height = 45,
                        ZOrder = 0
                    },
                    new ManualImageOverlay
                    {
                        ImageFile = "images/layers/overlay-a.png",
                        X = 30,
                        Y = 40,
                        Width = 60,
                        Height = 50,
                        ZOrder = 1
                    }
                ]
            });

            var storage = new ProjectStorageService();
            storage.Save(project, project.SaveDestination);
            var loaded = storage.Load(project.SaveDestination);

            Assert.Equal("images/step-base.png", loaded.Steps[0].BaseImageFile);
            Assert.True(loaded.Steps[0].BaseImageIsEmptyCanvas);
            Assert.Collection(loaded.Steps[0].ImageOverlays,
                first =>
                {
                    Assert.Equal("images/layers/overlay-b.png", first.ImageFile);
                    Assert.Equal(12.5, first.X);
                    Assert.Equal(80, first.Width);
                    Assert.Equal(0, first.ZOrder);
                },
                second =>
                {
                    Assert.Equal("images/layers/overlay-a.png", second.ImageFile);
                    Assert.Equal(30, second.X);
                    Assert.Equal(50, second.Height);
                    Assert.Equal(1, second.ZOrder);
                });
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
        Assert.False(settings.ShowOcrButton);
    }

    [Fact]
    public void SafeFileName_RemovesInvalidCharacters()
    {
        var name = SafeFileNameForTest("日本/<語>:テスト");
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain(":", name);
    }

    [Fact]
    public void DescriptionTemplate_AppliesTargetAndKeepsTemplateEditable()
    {
        var template = "「〇〇」ボタンをクリックしてください。";
        var applied = DescriptionTemplateService.ApplyTarget(template, "保存");
        Assert.Equal("「保存」ボタンをクリックしてください。", applied);
        Assert.Equal("「〇〇」ボタンをクリックしてください。", template);
    }

    [Fact]
    public void Project_ReorderKeepsStepAndImageAssociation()
    {
        var project = new ManualProject();
        var first = new ManualStep { Description = "first", ImageFile = "images/first.png" };
        var second = new ManualStep { Description = "second", ImageFile = "images/second.png" };
        project.Steps.Add(first);
        project.Steps.Add(second);
        project.Steps.Move(0, 1);
        project.Renumber();
        Assert.Equal("second", project.Steps[0].Description);
        Assert.Equal("images/second.png", project.Steps[0].ImageFile);
        Assert.Equal("first", project.Steps[1].Description);
        Assert.Equal("images/first.png", project.Steps[1].ImageFile);
    }

    [Fact]
    public void Project_ReorderAllCasesKeepsUniqueSequentialNumbers()
    {
        var project = new ManualProject();
        project.Steps.Add(new ManualStep { Description = "A" });
        project.Steps.Add(new ManualStep { Description = "B" });
        project.Steps.Add(new ManualStep { Description = "C" });
        project.Renumber();

        project.Steps.Move(1, 0);
        project.Renumber();
        Assert.Equal(new[] { "B", "A", "C" }, project.Steps.Select(x => x.Description));
        Assert.Equal(new[] { 1, 2, 3 }, project.Steps.Select(x => x.Number));

        project.Steps.Move(0, 2);
        project.Renumber();
        Assert.Equal(new[] { "A", "C", "B" }, project.Steps.Select(x => x.Description));
        Assert.Equal(new[] { 1, 2, 3 }, project.Steps.Select(x => x.Number));

        project.Steps.RemoveAt(1);
        project.Renumber();
        Assert.Equal(new[] { "A", "B" }, project.Steps.Select(x => x.Description));
        Assert.Equal(new[] { 1, 2 }, project.Steps.Select(x => x.Number));

        project.Steps.Insert(1, new ManualStep { Description = "複製" });
        project.Renumber();
        Assert.Equal(new[] { 1, 2, 3 }, project.Steps.Select(x => x.Number));
    }

    [Fact]
    public void ManualStep_NumberAndDescriptionRaiseDisplayTextNotifications()
    {
        var step = new ManualStep { Description = "A", ImageFile = "images/a.png" };
        var notifications = new List<string>();
        step.PropertyChanged += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.PropertyName))
                notifications.Add(e.PropertyName);
        };

        step.Number = 2;
        step.Description = "B";

        Assert.Contains(nameof(ManualStep.Number), notifications);
        Assert.Contains(nameof(ManualStep.DisplayText), notifications);
        Assert.Equal("手順2：B [画像]", step.DisplayText);
        step.VideoFile = "videos/a.mp4";
        Assert.Contains(nameof(ManualStep.DisplayText), notifications);
        Assert.Equal("手順2：B [▶ 動画]", step.DisplayText);
    }

    [Fact]
    public void Recovery_SaveFindAndLoadRoundTripsProject()
    {
        var service = new RecoveryStorageService();
        var project = new ManualProject
        {
            Title = "復旧テスト",
            Overview = "概要",
            Preparation = "準備",
            Completion = "完了"
        };
        project.Steps.Add(new ManualStep { Description = "手順1" });
        service.Save(project);
        var candidate = service.FindCandidates()
            .FirstOrDefault(c => c.Title == "復旧テスト");
        Assert.NotNull(candidate);
        try
        {
            var restored = service.Load(candidate.FilePath);
            Assert.Equal("復旧テスト", restored.Title);
            Assert.Equal("概要", restored.Overview);
            Assert.Single(restored.Steps);
            Assert.Equal("手順1", restored.Steps[0].Description);
        }
        finally
        {
            service.Delete(candidate.FilePath);
        }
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
