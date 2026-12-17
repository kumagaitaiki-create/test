using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ManualRecorder.Models;
using ManualRecorder.Services;

namespace ManualRecorder.ViewModels;

public sealed record TextCorrectionModeOption(TextCorrectionMode Mode, string Label);

public sealed class TextCorrectionViewModel : ObservableObject
{
    private static readonly IReadOnlyList<TextCorrectionModeOption> ModeOptionsInternal =
    [
        new(TextCorrectionMode.Concise, "簡潔にする"),
        new(TextCorrectionMode.ManualStyle, "丁寧なマニュアル調にする"),
        new(TextCorrectionMode.BeginnerFriendly, "初心者向けに分かりやすくする"),
        new(TextCorrectionMode.BulletPoints, "箇条書きにする"),
        new(TextCorrectionMode.Proofread, "誤字脱字を修正する")
    ];

    private TextCorrectionModeOption _selectedMode = ModeOptionsInternal[1];
    private string _suggestedText = "";
    private string _status = "添削モードを選び、「添削を実行」を押してください。";
    private bool _isBusy;
    private bool _canApply;
    private bool _canStart = true;

    private readonly TextCorrectionService _service;

    public TextCorrectionViewModel(string originalText, TextCorrectionService service)
    {
        OriginalText = originalText;
        _service = service;
        UpdateActionAvailability();
    }

    public string OriginalText { get; }
    public IReadOnlyList<TextCorrectionModeOption> ModeOptions => ModeOptionsInternal;

    public TextCorrectionModeOption SelectedMode
    {
        get => _selectedMode;
        set => SetProperty(ref _selectedMode, value);
    }

    public string SuggestedText
    {
        get => _suggestedText;
        set
        {
            if (SetProperty(ref _suggestedText, value))
            {
                UpdateActionAvailability();
            }
        }
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                UpdateActionAvailability();
            }
        }
    }

    public bool CanApply
    {
        get => _canApply;
        private set => SetProperty(ref _canApply, value);
    }

    public bool CanStart
    {
        get => _canStart;
        private set => SetProperty(ref _canStart, value);
    }

    public async Task CorrectAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            throw new InvalidOperationException("添削処理はすでに実行中です。");
        }

        IsBusy = true;
        SuggestedText = "";
        Status = "ローカルAIで添削しています。文章は外部へ送信されません。";
        try
        {
            var result = await _service.CorrectAsync(OriginalText, SelectedMode.Mode, cancellationToken);
            SuggestedText = result.Text;
            var limitMessage = result.GenerationLimitReached
                ? "生成上限に達しました。文末が不完全でないか確認してください。"
                : "結果を確認し、必要なら修正してから適用してください。";
            Status =
                $"添削が完了しました（{result.Elapsed.TotalSeconds:0.0}秒、プロセス最大約{result.PeakWorkingSetBytes / (1024d * 1024d):0}MiB）。{limitMessage}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetCancelled()
    {
        Status = "添削をキャンセルしました。入力文は変更されていません。";
    }

    public void SetFailure(string message)
    {
        Status = $"AI文章添削を利用できません。モデルの設定を確認してください。\n{message}";
    }

    private void UpdateActionAvailability()
    {
        CanApply = !IsBusy && !string.IsNullOrWhiteSpace(SuggestedText);
        CanStart = !IsBusy && !string.IsNullOrWhiteSpace(OriginalText);
    }
}
