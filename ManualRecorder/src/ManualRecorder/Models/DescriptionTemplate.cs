namespace ManualRecorder.Models;

public sealed class DescriptionTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string TemplateText { get; set; } = "";
    public int UsageCount { get; set; }
}
