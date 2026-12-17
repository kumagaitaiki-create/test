using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ManualRecorder.Services;
using ManualRecorder.ViewModels;

namespace ManualRecorder.Views;

public sealed partial class TextCorrectionWindow : Window
{
    private readonly TextCorrectionService _service;
    private readonly TextCorrectionViewModel _viewModel;
    private CancellationTokenSource? _activeCancellation;
    private Task? _correctionTask;

    public string CorrectedText { get; private set; } = "";

    public TextCorrectionWindow(string originalText, string modelDirectory)
    {
        InitializeComponent();
        _service = new TextCorrectionService(modelDirectory);
        _viewModel = new TextCorrectionViewModel(originalText, _service);
        DataContext = _viewModel;
    }

    private async void CorrectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_correctionTask != null)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _activeCancellation = cancellation;
        var task = RunCorrectionAsync(cancellation.Token);
        _correctionTask = task;
        try
        {
            await task;
        }
        finally
        {
            _correctionTask = null;
            _activeCancellation = null;
            cancellation.Dispose();
        }
    }

    private async Task RunCorrectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _viewModel.CorrectAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _viewModel.SetCancelled();
        }
        catch (Exception exception)
        {
            _viewModel.SetFailure(exception.Message);
        }
    }

    private void CancelGenerationButton_Click(object sender, RoutedEventArgs e)
    {
        _activeCancellation?.Cancel();
        _viewModel.Status = "添削をキャンセルしています。";
    }

    private async void Window_Closed(object? sender, EventArgs e)
    {
        _activeCancellation?.Cancel();
        if (_correctionTask != null)
        {
            await _correctionTask;
        }
        _service.Dispose();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanApply)
        {
            return;
        }
        CorrectedText = _viewModel.SuggestedText.Trim();
        DialogResult = true;
    }
}
