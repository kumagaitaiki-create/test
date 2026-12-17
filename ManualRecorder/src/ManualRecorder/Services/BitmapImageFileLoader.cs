using System;
using System.Windows.Media.Imaging;

namespace ManualRecorder.Services;

public static class BitmapImageFileLoader
{
    public static BitmapImage LoadFromFile(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
