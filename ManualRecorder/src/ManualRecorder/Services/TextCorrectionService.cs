using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ManualRecorder.Models;
using Microsoft.ML.OnnxRuntimeGenAI;

namespace ManualRecorder.Services;

public sealed record TextCorrectionResult(
    string Text,
    TimeSpan Elapsed,
    long PeakWorkingSetBytes,
    bool GenerationLimitReached);

public sealed class TextCorrectionService : IDisposable
{
    private const int MaximumInputCharacters = 4000;
    private const int MaximumSequenceLength = 8192;
    private const int MaximumGeneratedTokens = 512;
    private const string SupportedModelType = "qwen3";

    private readonly string _modelDirectory;
    private readonly SemaphoreSlim _generationGate = new(1, 1);
    private OgaHandle? _ogaHandle;
    private Model? _model;
    private Tokenizer? _tokenizer;
    private bool _disposed;

    public TextCorrectionService(string modelDirectory)
    {
        _modelDirectory = modelDirectory;
    }

    public async Task<TextCorrectionResult> CorrectAsync(
        string inputText,
        TextCorrectionMode mode,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inputText);
        if (string.IsNullOrWhiteSpace(inputText))
        {
            throw new ArgumentException("添削する操作説明を入力してください。", nameof(inputText));
        }
        if (inputText.Length > MaximumInputCharacters)
        {
            throw new ArgumentException(
                $"添削できる文章は{MaximumInputCharacters}文字以内です。", nameof(inputText));
        }

        await _generationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () => CorrectCore(inputText, mode, cancellationToken),
                CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _generationGate.Release();
        }
    }

    private TextCorrectionResult CorrectCore(
        string inputText,
        TextCorrectionMode mode,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            using var process = Process.GetCurrentProcess();
            var peakWorkingSet = process.PeakWorkingSet64;

            ValidateModelDirectory(_modelDirectory);
            EnsureModelLoaded();
            cancellationToken.ThrowIfCancellationRequested();
            process.Refresh();
            peakWorkingSet = Math.Max(peakWorkingSet, process.PeakWorkingSet64);

            using var sequences = _tokenizer!.Encode(CreatePrompt(inputText, mode));
            using var parameters = new GeneratorParams(_model!);
            parameters.SetSearchOption("max_length", MaximumSequenceLength);
            parameters.SetSearchOption("do_sample", true);
            parameters.SetSearchOption("temperature", 0.6);
            parameters.SetSearchOption("top_k", 20);
            parameters.SetSearchOption("top_p", 0.95);

            using var generator = new Generator(_model!, parameters);
            generator.AppendTokenSequences(sequences);
            using var tokenizerStream = _tokenizer.CreateStream();
            var correctedText = new StringBuilder();
            var generatedTokens = 0;

            while (!generator.IsDone() && generatedTokens < MaximumGeneratedTokens)
            {
                cancellationToken.ThrowIfCancellationRequested();
                generator.GenerateNextToken();
                generatedTokens++;
                if (!generator.IsDone())
                {
                    var sequence = generator.GetSequence(0);
                    if (sequence.Length > 0)
                    {
                        correctedText.Append(tokenizerStream.Decode(sequence[^1]));
                    }
                }

                process.Refresh();
                peakWorkingSet = Math.Max(peakWorkingSet, process.PeakWorkingSet64);
            }

            watch.Stop();
            var resultText = correctedText.ToString().Trim();
            if (resultText.Length == 0)
            {
                throw new InvalidOperationException("添削結果を生成できませんでした。");
            }

            return new TextCorrectionResult(
                resultText,
                watch.Elapsed,
                peakWorkingSet,
                GenerationLimitReached: !generator.IsDone());
        }
        catch (OutOfMemoryException exception)
        {
            throw new InvalidOperationException(
                "AI文章添削に必要なメモリが不足しています。他のアプリを閉じるか、利用可能メモリを確認してください。",
                exception);
        }
    }

    private void EnsureModelLoaded()
    {
        if (_model != null)
        {
            return;
        }

        _ogaHandle = new OgaHandle();
        Model? model = null;
        try
        {
            model = new Model(_modelDirectory);
            var tokenizer = new Tokenizer(model);
            _model = model;
            _tokenizer = tokenizer;
        }
        catch
        {
            model?.Dispose();
            _ogaHandle.Dispose();
            _ogaHandle = null;
            throw;
        }
    }

    private static void ValidateModelDirectory(string modelDirectory)
    {
        if (string.IsNullOrWhiteSpace(modelDirectory) || !Directory.Exists(modelDirectory))
        {
            throw new DirectoryNotFoundException(
                "AIモデルのフォルダーが設定されていません。設定からQwen3-0.6B CPU INT4モデルのフォルダーを指定してください。");
        }

        foreach (var fileName in new[] { "genai_config.json", "model.onnx", "tokenizer.json", "tokenizer_config.json" })
        {
            var filePath = Path.Combine(modelDirectory, fileName);
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    $"Qwen3-0.6Bモデルに必要なファイルがありません: {fileName}", filePath);
            }
        }

        using var configuration = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(modelDirectory, "genai_config.json")));
        var root = configuration.RootElement;
        if (!root.TryGetProperty("model", out var model) ||
            !model.TryGetProperty("type", out var modelType) ||
            !string.Equals(modelType.GetString(), SupportedModelType, StringComparison.Ordinal) ||
            !model.TryGetProperty("decoder", out var decoder) ||
            !decoder.TryGetProperty("filename", out var modelFile) ||
            !string.Equals(modelFile.GetString(), "model.onnx", StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                $"未対応のONNX Runtime GenAIモデルです。この機能は model.type が '{SupportedModelType}' のテキストモデルのみ利用できます。");
        }
    }

    private static string CreatePrompt(string inputText, TextCorrectionMode mode)
    {
        var safeInput = inputText.Replace("<|", "＜|", StringComparison.Ordinal);
        return "<|im_start|>system\n" +
               "業務マニュアルの日本語文章を添削してください。操作内容と順序を保ち、原文にない情報は追加せず、添削後の文章だけを出力してください。" +
               "<|im_end|>\n" +
               "<|im_start|>user\n" +
               $"添削モード: {GetModeInstruction(mode)}\n原文:\n{safeInput}" +
               "<|im_end|>\n" +
               "<|im_start|>assistant\n<think>\n\n</think>\n\n";
    }

    public static string GetModeInstruction(TextCorrectionMode mode) => mode switch
    {
        TextCorrectionMode.Concise => "簡潔にする",
        TextCorrectionMode.ManualStyle => "丁寧なマニュアル調にする",
        TextCorrectionMode.BeginnerFriendly => "初心者向けに分かりやすくする",
        TextCorrectionMode.BulletPoints => "箇条書きにする",
        TextCorrectionMode.Proofread => "誤字脱字を修正する",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "未対応の添削モードです。")
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _tokenizer?.Dispose();
        _tokenizer = null;
        _model?.Dispose();
        _model = null;
        _ogaHandle?.Dispose();
        _ogaHandle = null;
        _generationGate.Dispose();
    }
}
