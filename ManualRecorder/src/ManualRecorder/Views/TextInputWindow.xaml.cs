using System.Windows;

namespace ManualRecorder.Views;

public sealed partial class TextInputWindow : Window
{
    public string InputText => TextBox.Text;

    public TextInputWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => TextBox.Focus();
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
