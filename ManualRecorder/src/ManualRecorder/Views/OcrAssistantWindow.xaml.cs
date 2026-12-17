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
        UpdateActionFields();
        StatusText.Text = result.Status;
        RecognizedLinesList.ItemsSource = result.Lines;
        DescriptionBox.Text = currentDescription;
    }

    private void ActionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized)
        {
            UpdateActionFields();
        }
    }

    private void UpdateActionFields()
    {
        var actionName = (ActionList.SelectedItem as ComboBoxItem)?.Tag as string;
        var hasAction = Enum.TryParse(actionName, out OcrAction action);
        var isEnter = hasAction && action == OcrAction.Enter;
        var needsTargetType = !hasAction || action != OcrAction.Verify;
        var supportsConfirmation = !hasAction ||
            action is OcrAction.Click or OcrAction.Enter or OcrAction.Select;

        TargetTypeLabel.Visibility = needsTargetType ? Visibility.Visible : Visibility.Collapsed;
        TargetTypeList.Visibility = needsTargetType ? Visibility.Visible : Visibility.Collapsed;
        InputValueLabel.Visibility = isEnter ? Visibility.Visible : Visibility.Collapsed;
        InputValueBox.Visibility = isEnter ? Visibility.Visible : Visibility.Collapsed;
        ConfirmationTextLabel.Visibility = supportsConfirmation ? Visibility.Visible : Visibility.Collapsed;
        ConfirmationTextBox.Visibility = supportsConfirmation ? Visibility.Visible : Visibility.Collapsed;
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
                    ? "入力する値を入力してください。"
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
