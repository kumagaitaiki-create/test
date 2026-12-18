using System.Windows;

namespace ManualRecorder.Views;

public sealed partial class TemplateEditorWindow : Window
{
    public string TemplateName => NameBox.Text.Trim();
    public string TemplateText => TextBox.Text.Trim();

    public TemplateEditorWindow(string name, string text)
    {
        InitializeComponent();
        NameBox.Text = name;
        TextBox.Text = text;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TemplateName) || string.IsNullOrWhiteSpace(TemplateText))
        {
            MessageBox.Show(this, "テンプレート名と本文を入力してください。",
                "テンプレート", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }
}
