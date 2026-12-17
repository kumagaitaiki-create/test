using System.Windows;

namespace ManualRecorder.Views;

public sealed partial class TextInputWindow : Window
{
    public string InputText => TextBox.Text;

    public TextInputWindow(string? initialText = null)
    {
        InitializeComponent();
        if (initialText != null)
        {
            TextBox.Text = initialText;
        }
        Loaded += (_, _) =>
        {
            TextBox.Focus();
            TextBox.SelectAll();
        };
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
