using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ManualRecorder.Services;

namespace ManualRecorder.Views;

public sealed partial class OcrAssistantWindow : Window
{
    public string SuggestedDescription { get; private set; } = "";

    public OcrAssistantWindow(LocalOcrResult result, string currentDescription)
    {
        InitializeComponent();
        StatusText.Text = result.Status;
        RecognizedLinesList.ItemsSource = result.Lines;
        DescriptionBox.Text = currentDescription;
    }

    private void CreateCandidate_Click(object sender, RoutedEventArgs e)
    {
        if (RecognizedLinesList.SelectedItems.Count == 0)
        {
            MessageBox.Show(this, "候補に使う認識結果を選択してください。", "OCR",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (ActionList.SelectedItem is not ComboBoxItem { Tag: string actionName } ||
            !System.Enum.TryParse<OcrAction>(actionName, out var action) ||
            TargetTypeList.SelectedItem is not ComboBoxItem { Tag: string targetTypeName } ||
            !System.Enum.TryParse<OcrTargetType>(targetTypeName, out var targetType))
        {
            MessageBox.Show(this, "操作と対象の種類を選択してください。", "OCR",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var selectedText = RecognizedLinesList.SelectedItems
            .Cast<OcrTextLine>()
            .Select(line => line.Text);
        var candidate = OcrDescriptionComposer.CreateCandidate(
            selectedText, action, targetType, InputValueBox.Text, ConfirmationTextBox.Text);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            MessageBox.Show(this,
                action == OcrAction.Enter
                    ? "認識結果を選択し、入力する値を入力してください。"
                    : "候補に使う認識結果を選択してください。",
                "操作説明", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DescriptionBox.Text = candidate;
    }

    private void DescriptionBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ApplyButton != null)
        {
            ApplyButton.IsEnabled = !string.IsNullOrWhiteSpace(DescriptionBox.Text);
        }
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DescriptionBox.Text))
        {
            MessageBox.Show(this, "反映する操作説明を入力してください。", "OCR",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SuggestedDescription = DescriptionBox.Text.Trim();
        DialogResult = true;
    }
}
