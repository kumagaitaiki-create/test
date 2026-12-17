using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ManualRecorder.Models;
using ManualRecorder.Services;
using ManualRecorder.ViewModels;
using Xunit;

namespace ManualRecorder.Wpf.Tests;

public sealed class TextCorrectionServiceTests
{
    [Fact]
    public async Task CorrectAsync_RejectsImageModelBeforeLoadingIt()
    {
        var directory = CreateModelDirectory("qwen3_vl");
        try
        {
            using var service = new TextCorrectionService(directory);
            var exception = await Assert.ThrowsAsync<NotSupportedException>(
                () => service.CorrectAsync("設定を保存する", TextCorrectionMode.ManualStyle, CancellationToken.None));

            Assert.Contains("model.type", exception.Message);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task CorrectAsync_ReportsMissingModelDirectory()
    {
        using var service = new TextCorrectionService("missing-qwen-model");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => service.CorrectAsync("設定を保存する", TextCorrectionMode.ManualStyle, CancellationToken.None));
    }

    [Fact]
    public async Task CorrectAsync_DoesNotLoadModelWhenAlreadyCancelled()
    {
        using var service = new TextCorrectionService("missing-qwen-model");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.CorrectAsync("設定を保存する", TextCorrectionMode.ManualStyle, cancellation.Token));
    }

    [Fact]
    public void ViewModel_DefaultsToPoliteManualModeAndOffersFiveModes()
    {
        using var service = new TextCorrectionService("unused");
        var viewModel = new TextCorrectionViewModel("設定を保存する", service);

        Assert.Equal(TextCorrectionMode.ManualStyle, viewModel.SelectedMode.Mode);
        Assert.Equal(5, viewModel.ModeOptions.Count);
        Assert.All(viewModel.ModeOptions, option =>
            Assert.False(string.IsNullOrWhiteSpace(TextCorrectionService.GetModeInstruction(option.Mode))));
    }

    private static string CreateModelDirectory(string modelType)
    {
        var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-correction-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        foreach (var fileName in new[] { "model.onnx", "tokenizer.json", "tokenizer_config.json" })
        {
            File.WriteAllBytes(Path.Combine(directory, fileName), Array.Empty<byte>());
        }
        File.WriteAllText(
            Path.Combine(directory, "genai_config.json"),
            "{\"model\":{\"type\":\"" + modelType + "\",\"decoder\":{\"filename\":\"model.onnx\"}}}");
        return directory;
    }
}
