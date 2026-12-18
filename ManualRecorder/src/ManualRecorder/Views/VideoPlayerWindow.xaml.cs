using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ManualRecorder.Views;

public sealed partial class VideoPlayerWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _changingSeek;

    public VideoPlayerWindow(string videoPath)
    {
        InitializeComponent();
        Player.Source = new Uri(videoPath);
        _timer.Tick += (_, _) => UpdatePosition();
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Player.Stop();
            Player.Source = null;
        };
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan)
            SeekSlider.Maximum = Math.Max(1, Player.NaturalDuration.TimeSpan.TotalSeconds);
        Player.Play();
        PlayPauseButton.Content = "一時停止";
        UpdatePosition();
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        Player.Pause();
        PlayPauseButton.Content = "再生";
    }

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        MessageBox.Show(this, e.ErrorException.Message, "動画を再生できません",
            MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (PlayPauseButton.Content?.ToString() == "再生")
        {
            Player.Play();
            PlayPauseButton.Content = "一時停止";
        }
        else
        {
            Player.Pause();
            PlayPauseButton.Content = "再生";
        }
    }

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        Player.Position = TimeSpan.Zero;
        Player.Play();
        PlayPauseButton.Content = "一時停止";
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_changingSeek && Player.HasVideo &&
            (SeekSlider.IsMouseCaptureWithin || SeekSlider.IsKeyboardFocusWithin))
            Player.Position = TimeSpan.FromSeconds(SeekSlider.Value);
    }

    private void UpdatePosition()
    {
        if (!Player.HasVideo)
            return;
        _changingSeek = true;
        SeekSlider.Value = Player.Position.TotalSeconds;
        _changingSeek = false;
        var duration = Player.NaturalDuration.HasTimeSpan
            ? Player.NaturalDuration.TimeSpan
            : TimeSpan.Zero;
        TimeText.Text = $"{Player.Position:hh\\:mm\\:ss} / {duration:hh\\:mm\\:ss}";
    }
}
