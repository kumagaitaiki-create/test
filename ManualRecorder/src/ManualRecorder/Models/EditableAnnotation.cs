using System;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ManualRecorder.Models;

public enum AnnotationKind
{
    Rectangle,
    Arrow,
    Text,
    Image
}

public sealed class EditableAnnotation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AnnotationKind Kind { get; set; }
    public string Text { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double FontSize { get; set; }
    public Point Start { get; set; }
    public Point End { get; set; }
    [JsonIgnore]
    public BitmapSource? ImageSource { get; set; }
    [JsonIgnore]
    public string ImageFile { get; set; } = "";

    public EditableAnnotation Copy() => new()
    {
        Id = Id,
        Kind = Kind,
        Text = Text,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        FontSize = FontSize,
        Start = Start,
        End = End,
        ImageSource = ImageSource,
        ImageFile = ImageFile
    };
}
