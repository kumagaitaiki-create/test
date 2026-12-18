using System.Windows;
using System.Windows.Controls;
using ManualRecorder.Models;
using ManualRecorder.Services;

namespace ManualRecorder.Views;

public sealed partial class TemplateSelectionWindow : Window
{
    private readonly DescriptionTemplateService _service = new();
    private List<DescriptionTemplate> _templates;

    public string SelectedText { get; private set; } = "";

    public TemplateSelectionWindow()
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _templates = _service.Load();
        RefreshTemplateList();
    }

    private void RefreshTemplateList()
    {
        var query = SearchBox.Text.Trim();
        var items = _templates
            .Where(t => string.IsNullOrEmpty(query) ||
                        t.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        t.TemplateText.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.UsageCount)
            .ThenBy(t => t.Name);
        TemplateList.ItemsSource = items.ToList();
        TemplateList.DisplayMemberPath = "Name";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshTemplateList();

    private void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TemplateList.SelectedItem is not DescriptionTemplate template)
            return;
        NameBox.Text = template.Name;
        TextBox.Text = template.TemplateText;
        UpdatePreview();
    }

    private void TargetBox_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        PreviewBox.Text = TemplateList.SelectedItem is DescriptionTemplate template
            ? DescriptionTemplateService.ApplyTarget(template.TemplateText, TargetBox.Text)
            : "";
    }

    private void UseTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (TemplateList.SelectedItem is not DescriptionTemplate template)
            return;
        template.UsageCount++;
        _service.Save(_templates);
        SelectedText = DescriptionTemplateService.ApplyTarget(template.TemplateText, TargetBox.Text);
        DialogResult = true;
    }

    private void AddTemplate_Click(object sender, RoutedEventArgs e) => EditTemplate(null);

    private void EditTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (TemplateList.SelectedItem is DescriptionTemplate template)
            EditTemplate(template);
    }

    private void EditTemplate(DescriptionTemplate? template)
    {
        var name = template?.Name ?? "";
        var text = template?.TemplateText ?? "";
        var dialog = new TemplateEditorWindow(name, text) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;
        if (template == null)
            _templates.Add(new DescriptionTemplate { Name = dialog.TemplateName, TemplateText = dialog.TemplateText });
        else
        {
            template.Name = dialog.TemplateName;
            template.TemplateText = dialog.TemplateText;
        }
        _service.Save(_templates);
        RefreshTemplateList();
    }

    private void DeleteTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (TemplateList.SelectedItem is not DescriptionTemplate template)
            return;
        if (MessageBox.Show(this, "テンプレートを削除しますか？", "テンプレート",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            _templates.Remove(template);
            _service.Save(_templates);
            RefreshTemplateList();
        }
    }
}
