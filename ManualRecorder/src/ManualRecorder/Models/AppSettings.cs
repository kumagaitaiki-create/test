namespace ManualRecorder.Models;

public enum CaptureMode
{
    ActiveWindow,
    Region,
    FullScreen
}

public enum RecordingMode
{
    Normal,
    Simple
}

public sealed class AppSettings
{
    public CaptureMode CaptureMode { get; set; } = CaptureMode.ActiveWindow;
    public bool PreviewEnabled { get; set; } = true;
    public bool SensitiveConfirmationEnabled { get; set; } = true;
    public bool FullScreenEnabled { get; set; }
    public string HotKey { get; set; } = "";
    public string ImageSaveDirectory { get; set; } = "";
    public bool RememberSettings { get; set; } = true;
    public RecordingMode RecordingMode { get; set; } = RecordingMode.Normal;
    public bool ShowOcrButton { get; set; }
}
