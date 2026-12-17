using System.Text.Json.Serialization;

namespace ManualRecorder.Models;

public sealed class ManualStep : ObservableObject
{
    private int _number;
    private string _description = "";
    private string _note = "";
    private string _caution = "";
    private string _imageFile = "";

    public int Number
    {
        get => _number;
        set => SetProperty(ref _number, value);
    }

    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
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
        set => SetProperty(ref _imageFile, value);
    }

    [JsonIgnore]
    public string DisplayText => $"手順{Number}：{Description}";
}
