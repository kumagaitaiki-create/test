using System.Windows;

namespace ManualRecorder.Views;

public sealed partial class TextInputWindow : Window
{
    private readonly string _textCorrectionModelDirectory;

    public string InputText => TextBox.Text;

    public TextInputWindow(
        string? initialText = null,
        bool textCorrectionEnabled = false,
        string textCorrectionModelDirectory = "")
    {
        InitializeComponent();
        _textCorrectionModelDirectory = textCorrectionModelDirectory;
        if (initialText != null)
        {
            TextBox.Text = initialText;
        }
        TextCorrectionButton.Visibility = textCorrectionEnabled ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            TextBox.Focus();
            TextBox.SelectAll();
        };
    }

    private void TextCorrectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputText))
        {
            MessageBox.Show(this, "先に操作説明を入力してください。", "AI文章添削",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new TextCorrectionWindow(InputText, _textCorrectionModelDirectory) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            TextBox.Text = dialog.CorrectedText;
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputText))
        {
            MessageBox.Show(this, "文字を入力してください。", "文字の追加",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
