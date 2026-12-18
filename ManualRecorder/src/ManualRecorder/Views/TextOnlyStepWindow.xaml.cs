using System.Windows;

namespace ManualRecorder.Views;

public sealed partial class TextOnlyStepWindow : Window
{
    public string StepDescription => DescriptionBox.Text.Trim();
    public string StepNote => NoteBox.Text.Trim();
    public string StepCaution => CautionBox.Text.Trim();

    public TextOnlyStepWindow(
        string? description = null,
        string? note = null,
        string? caution = null,
        bool isEditing = false)
    {
        InitializeComponent();
        DescriptionBox.Text = description ?? "";
        NoteBox.Text = note ?? "";
        CautionBox.Text = caution ?? "";
        if (isEditing)
        {
            Title = "テキストのみの手順を編集";
            SubmitButton.Content = "変更を保存";
        }
        Loaded += (_, _) => DescriptionBox.Focus();
        TemplateButton.Click += TemplateButton_Click;
    }

    private void TemplateButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new TemplateSelectionWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            DescriptionBox.Text = dialog.SelectedText;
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
