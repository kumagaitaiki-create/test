using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ManualRecorder.Services;

public sealed record WindowCandidate(nint Handle, string Title, uint ProcessId);

public sealed class ScreenshotService
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hWnd);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hWnd, nint hdcBlt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint hWnd, out uint affinity);
    [DllImport("user32.dll")] private static extern nint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(nint hWnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hWnd, int attribute, out RECT rect, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);
    private const uint PrintWindowRenderFullContent = 2;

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
                result.Add(new WindowCandidate(hWnd, text.ToString(), processId));
            }
            return true;
        }, 0);
        return result;
    }

    public nint GetForegroundWindowHandle() => GetForegroundWindow();

    public void WaitForDesktopComposition()
    {
        Marshal.ThrowExceptionForHR(DwmFlush());
    }

    public BitmapSource CaptureWindow(nint handle, uint expectedProcessId) =>
        CaptureTargetWindow(handle, expectedProcessId);

    public BitmapSource CaptureActiveWindow(nint? handle = null)
    {
        var target = handle ?? GetForegroundWindow();
        return CaptureTargetWindow(target, null);
    }

    private static BitmapSource CaptureTargetWindow(nint handle, uint? expectedProcessId)
    {
        using var bitmap = CaptureTargetWindowBitmap(handle, expectedProcessId);
        return ToBitmapSource(bitmap);
    }

    public Bitmap CaptureRecordingWindowFrame(nint handle, uint expectedProcessId)
        => CaptureTargetWindowBitmap(handle, expectedProcessId);

    public bool IsRecordingWindowAvailable(nint handle, uint expectedProcessId)
    {
        if (handle == 0 || !IsWindow(handle) || !IsWindowVisible(handle) || IsIconic(handle))
            return false;
        GetWindowThreadProcessId(handle, out var processId);
        return processId == expectedProcessId;
    }

    public static System.Drawing.Rectangle GetRecordingVirtualScreenBounds()
    {
        var left = GetSystemMetrics(76);
        var top = GetSystemMetrics(77);
        var width = GetSystemMetrics(78);
        var height = GetSystemMetrics(79);
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("画面範囲を取得できませんでした。");
        return new System.Drawing.Rectangle(left, top, width, height);
    }

    public Bitmap CaptureRecordingScreenRectangle(System.Drawing.Rectangle rectangle)
    {
        if (rectangle.Width < 2 || rectangle.Height < 2)
            throw new InvalidOperationException("録画範囲が小さすぎます。");
        return CaptureRectangleBitmap(rectangle.Left, rectangle.Top, rectangle.Width, rectangle.Height);
    }

    private static Bitmap CaptureTargetWindowBitmap(nint handle, uint? expectedProcessId)
    {
        if (handle == 0 || !IsWindow(handle))
        {
            throw new InvalidOperationException("撮影対象のウィンドウが存在しません。");
        }
        GetWindowThreadProcessId(handle, out var processId);
        if (expectedProcessId.HasValue && processId != expectedProcessId.Value)
        {
            throw new InvalidOperationException("選択したウィンドウが変更されたため、撮影を中止しました。");
        }
        if (processId == Environment.ProcessId)
        {
            throw new InvalidOperationException("Manual Recorder自身は撮影対象にできません。");
        }
        if (!IsWindowVisible(handle))
        {
            throw new InvalidOperationException("撮影対象のウィンドウが表示されていません。");
        }
        if (IsIconic(handle))
        {
            throw new InvalidOperationException("撮影対象が最小化されています。ウィンドウを元に戻してから撮影してください。");
        }
        if (GetWindowDisplayAffinity(handle, out var affinity) && affinity != 0)
        {
            throw new InvalidOperationException("撮影対象は画面キャプチャから保護されています。");
        }

        var boundsResult = DwmGetWindowAttribute(handle, 9, out var rect, Marshal.SizeOf<RECT>());
        if (boundsResult != 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            if (!GetWindowRect(handle, out rect))
            {
                throw new InvalidOperationException("ウィンドウ範囲を取得できませんでした。");
            }
        }
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            throw new InvalidOperationException("ウィンドウ範囲を取得できませんでした。");
        }

        var bitmap = new Bitmap(rect.Width, rect.Height,
            System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            using (var graphics = Graphics.FromImage(bitmap))
            {
                var deviceContext = graphics.GetHdc();
                bool captured;
                try
                {
                    captured = PrintWindow(handle, deviceContext, PrintWindowRenderFullContent);
                }
                finally
                {
                    graphics.ReleaseHdc(deviceContext);
                }
                if (!captured)
                {
                    throw new InvalidOperationException(
                        "ウィンドウ内容を取得できませんでした。保護された画面、またはキャプチャに対応しないアプリの可能性があります。");
                }
            }

            if (!IsWindow(handle))
            {
                throw new InvalidOperationException("撮影中に対象ウィンドウが閉じられたため、撮影を中止しました。");
            }
            GetWindowThreadProcessId(handle, out var currentProcessId);
            if (currentProcessId != processId ||
                (expectedProcessId.HasValue && currentProcessId != expectedProcessId.Value))
            {
                throw new InvalidOperationException("撮影中に対象ウィンドウが変更されたため、撮影を中止しました。");
            }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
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
        using var bitmap = CaptureRectangleBitmap(left, top, width, height);
        return ToBitmapSource(bitmap);
    }

    private static Bitmap CaptureRectangleBitmap(int left, int top, int width, int height)
    {
        try
        {
            using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(left, top, 0, 0, new System.Drawing.Size(width, height), CopyPixelOperation.SourceCopy);
            return (Bitmap)bitmap.Clone();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("スクリーンショットを取得できませんでした。", ex);
        }
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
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
}
