using System.Text.Json.Serialization;
using System.Windows;

namespace ManualRecorder.Models;

public sealed class VideoMask
{
    public Rect Bounds { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public bool WholeVideo { get; set; } = true;

    [JsonIgnore]
    public string DisplayText =>
        WholeVideo
            ? $"全体 {Bounds.Width:0.###}% × {Bounds.Height:0.###}%"
            : $"{TimeSpan.FromSeconds(StartSeconds):hh\\:mm\\:ss}～{TimeSpan.FromSeconds(EndSeconds):hh\\:mm\\:ss}";
}
