using System.Windows;

namespace ManualRecorder.Views;

public sealed partial class TextOnlyStepWindow : Window
{
    private readonly string _textCorrectionModelDirectory;

    public string StepDescription => DescriptionBox.Text.Trim();
    public string StepNote => NoteBox.Text.Trim();
    public string StepCaution => CautionBox.Text.Trim();

    public TextOnlyStepWindow(
        string? description = null,
        string? note = null,
        string? caution = null,
        bool isEditing = false,
        bool textCorrectionEnabled = false,
        string textCorrectionModelDirectory = "")
    {
        InitializeComponent();
        _textCorrectionModelDirectory = textCorrectionModelDirectory;
        DescriptionBox.Text = description ?? "";
        NoteBox.Text = note ?? "";
        CautionBox.Text = caution ?? "";
        if (isEditing)
        {
            Title = "テキストのみの手順を編集";
            SubmitButton.Content = "変更を保存";
        }
        TextCorrectionButton.Visibility = textCorrectionEnabled ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => DescriptionBox.Focus();
    }

    private void TextCorrectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(StepDescription))
        {
            MessageBox.Show(this, "先に操作説明を入力してください。", "AI文章添削",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new TextCorrectionWindow(StepDescription, _textCorrectionModelDirectory) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            DescriptionBox.Text = dialog.CorrectedText;
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(StepDescription))
        {
            MessageBox.Show(this, "操作説明を入力してください。", "手順登録",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
