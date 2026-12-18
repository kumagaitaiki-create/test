using System.Text.Json.Serialization;

namespace ManualRecorder.Models;

public sealed class ManualStep : ObservableObject
{
    private int _number;
    private string _description = "";
    private string _note = "";
    private string _caution = "";
    private string _imageFile = "";
    private string _videoFile = "";
    private string _baseImageFile = "";
    private bool _baseImageIsEmptyCanvas;
    private List<ManualImageOverlay> _imageOverlays = new();

    public int Number
    {
        get => _number;
        set
        {
            if (SetProperty(ref _number, value))
            {
                OnPropertyChanged(nameof(DisplayText));
            }
        }
    }

    public string Description
    {
        get => _description;
        set
        {
            if (SetProperty(ref _description, value))
            {
                OnPropertyChanged(nameof(DisplayText));
            }
        }
    }

    public string Note
    {
        get => _note;
        set => SetProperty(ref _note, value);
    }

    public string Caution
    {
        get => _caution;
        set => SetProperty(ref _caution, value);
    }

    public string ImageFile
    {
        get => _imageFile;
        set
        {
            if (SetProperty(ref _imageFile, value))
                OnPropertyChanged(nameof(DisplayText));
        }
    }

    public string VideoFile
    {
        get => _videoFile;
        set
        {
            if (SetProperty(ref _videoFile, value))
                OnPropertyChanged(nameof(DisplayText));
        }
    }

    public string BaseImageFile
    {
        get => _baseImageFile;
        set => SetProperty(ref _baseImageFile, value);
    }

    public bool BaseImageIsEmptyCanvas
    {
        get => _baseImageIsEmptyCanvas;
        set => SetProperty(ref _baseImageIsEmptyCanvas, value);
    }

    public List<ManualImageOverlay> ImageOverlays
    {
        get => _imageOverlays;
        set => SetProperty(ref _imageOverlays, value);
    }

    [JsonIgnore]
    public string DisplayText => $"手順{Number}：{Description} " +
        $"[{(!string.IsNullOrWhiteSpace(VideoFile) ? "▶ 動画" : !string.IsNullOrWhiteSpace(ImageFile) ? "画像" : "テキスト")}]";
}
