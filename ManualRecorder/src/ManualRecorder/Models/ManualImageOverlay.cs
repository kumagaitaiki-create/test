namespace ManualRecorder.Models;

public sealed class ManualImageOverlay
{
    public string ImageFile { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public int ZOrder { get; set; }
}
