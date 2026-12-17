using System;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ManualRecorder.Models;
using ManualRecorder.Services;
using Xunit;

namespace ManualRecorder.Wpf.Tests;

public sealed class ManualGeneratorServiceTests
{
    [Fact]
    public void Generate_IncludesTextOnlyStepWithoutAddingAnImage()
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var output = Path.Combine(directory, "manual.docx");
        try
        {
            var project = new ManualProject
            {
                Title = "テキストのみ",
                ProjectDirectory = directory
            };
            project.Steps.Add(new ManualStep
            {
                Description = "確認して次へ進む",
                Note = "画像はありません",
                Caution = "注意事項"
            });

            new ManualGeneratorService().Generate(project, output);

            using var document = WordprocessingDocument.Open(output, false);
            var body = document.MainDocumentPart!.Document.Body!;
            var text = string.Concat(body.Descendants<Text>().Select(item => item.Text));
            Assert.Contains("手順1：確認して次へ進む", text);
            Assert.Contains("補足説明：画像はありません", text);
            Assert.Contains("注意事項：注意事項", text);
            Assert.Empty(document.MainDocumentPart.ImageParts);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
