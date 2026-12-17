using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ManualRecorder.Services;

public sealed record WindowCandidate(nint Handle, string Title);

public sealed class ScreenshotService
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hWnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern nint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, System.Text.StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(nint hWnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hWnd, int attribute, out RECT rect, int size);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    public IReadOnlyList<WindowCandidate> GetWindowCandidates()
    {
        var currentProcessId = Environment.ProcessId;
        var result = new List<WindowCandidate>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
            {
                return true;
            }
            GetWindowThreadProcessId(hWnd, out var processId);
            if (processId == currentProcessId)
            {
                return true;
            }
            var length = GetWindowTextLength(hWnd);
            if (length == 0)
            {
                return true;
            }
            var text = new System.Text.StringBuilder(length + 1);
            GetWindowText(hWnd, text, text.Capacity);
            if (text.Length > 0)
            {
                result.Add(new WindowCandidate(hWnd, text.ToString()));
            }
            return true;
        }, 0);
        return result;
    }

    public nint GetForegroundWindowHandle() => GetForegroundWindow();

    public void ActivateWindow(nint handle)
    {
        if (!IsWindow(handle))
        {
            throw new InvalidOperationException("撮影対象のウィンドウを特定できません。");
        }
        GetWindowThreadProcessId(handle, out var processId);
        if (processId == Environment.ProcessId)
        {
            throw new InvalidOperationException("Manual Recorder自身は撮影対象にできません。");
        }
        if (!SetForegroundWindow(handle))
        {
            throw new InvalidOperationException("選択したウィンドウを前面にできませんでした。");
        }
    }

    public BitmapSource CaptureActiveWindow(nint? handle = null)
    {
        var hWnd = handle ?? GetForegroundWindow();
        if (hWnd == 0)
        {
            throw new InvalidOperationException("フォーカス中のウィンドウを取得できませんでした。");
        }
        GetWindowThreadProcessId(hWnd, out var processId);
        if (processId == Environment.ProcessId)
        {
            throw new InvalidOperationException("Manual Recorder自身がアクティブです。撮影対象を選択してください。");
        }
        RECT rect;
        var result = DwmGetWindowAttribute(hWnd, 9, out rect, Marshal.SizeOf<RECT>());
        if (result != 0 && !GetWindowRect(hWnd, out rect))
        {
            throw new InvalidOperationException("ウィンドウ範囲を取得できませんでした。");
        }
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            throw new InvalidOperationException("ウィンドウ範囲が不正です。");
        }
        return CaptureRectangle(rect.Left, rect.Top, rect.Width, rect.Height);
    }

    public BitmapSource CaptureRegion(int left, int top, int width, int height)
    {
        if (width < 2 || height < 2)
        {
            throw new InvalidOperationException("撮影範囲が小さすぎます。");
        }
        return CaptureRectangle(left, top, width, height);
    }

    public BitmapSource CaptureFullScreen()
    {
        var left = GetSystemMetrics(76);
        var top = GetSystemMetrics(77);
        var width = GetSystemMetrics(78);
        var height = GetSystemMetrics(79);
        return CaptureRectangle(left, top, width, height);
    }

    private static BitmapSource CaptureRectangle(int left, int top, int width, int height)
    {
        try
        {
            using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(width, height), CopyPixelOperation.SourceCopy);
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.StreamSource = stream;
            source.EndInit();
            source.Freeze();
            return source;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("スクリーンショットを取得できませんでした。", ex);
        }
    }
}
