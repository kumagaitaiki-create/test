using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace ManualRecorder.Models;

public sealed class ManualProject : ObservableObject
{
    private string _title = "";
    private string _overview = "";
    private string _preparation = "";
    private string _completion = "";
    private string _projectDirectory = "";

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }
    public string Overview
    {
        get => _overview;
        set => SetProperty(ref _overview, value);
    }
    public string Preparation
    {
        get => _preparation;
        set => SetProperty(ref _preparation, value);
    }
    public string Completion
    {
        get => _completion;
        set => SetProperty(ref _completion, value);
    }
    public string ProjectDirectory
    {
        get => _projectDirectory;
        set => SetProperty(ref _projectDirectory, value);
    }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public int Version { get; set; } = 1;
    public ObservableCollection<ManualStep> Steps { get; set; } = new();

    [JsonIgnore]
    public string SaveDestination { get; set; } = "";

    public void Renumber()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Number = i + 1;
        }
        OnPropertyChanged(nameof(Steps));
    }
}
