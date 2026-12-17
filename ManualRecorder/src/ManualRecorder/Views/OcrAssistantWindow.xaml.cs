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

        if (TemplateList.SelectedItem is not ComboBoxItem { Tag: string templateName } ||
            !System.Enum.TryParse<OcrDescriptionTemplate>(templateName, out var template))
        {
            MessageBox.Show(this, "操作説明のテンプレートを選択してください。", "OCR",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var selectedText = RecognizedLinesList.SelectedItems
            .Cast<OcrTextLine>()
            .Select(line => line.Text);
        DescriptionBox.Text = OcrDescriptionComposer.CreateCandidate(selectedText, template);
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
