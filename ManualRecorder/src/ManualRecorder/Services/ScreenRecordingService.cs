using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using MediaFoundation;
using MediaFoundation.Misc;
using MediaFoundation.ReadWrite;

namespace ManualRecorder.Services;

public enum ScreenRecordingTargetKind
{
    ActiveWindow,
    Region,
    FullScreen
}

public enum ScreenRecordingQuality
{
    Low,
    Standard,
    High
}

public sealed record ScreenRecordingTarget(
    ScreenRecordingTargetKind Kind,
    nint WindowHandle,
    uint ProcessId,
    Rectangle Bounds);

public sealed class ScreenRecordingService : IAsyncDisposable
{
    private readonly ScreenshotService _screenshot = new();
    private readonly ManualResetEventSlim _resumeEvent = new(true);
    private CancellationTokenSource? _stopSource;
    private Task<string>? _recordingTask;
    private string? _temporaryFile;
    private bool _disposed;
    private volatile bool _targetWindowClosed;

    public bool IsRecording => _recordingTask is { IsCompleted: false };
    public bool IsPaused => !_resumeEvent.IsSet;
    public bool TargetWindowClosed => _targetWindowClosed;
    public byte[]? PosterPng { get; private set; }

    public string DetachTemporaryFile()
    {
        var path = _temporaryFile
            ?? throw new InvalidOperationException("録画ファイルがありません。");
        _temporaryFile = null;
        return path;
    }

    public Task<string> StartAsync(
        ScreenRecordingTarget target,
        int framesPerSecond,
        ScreenRecordingQuality quality,
        Action<TimeSpan> durationChanged)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(durationChanged);
        if (_recordingTask is { IsCompleted: false })
            throw new InvalidOperationException("録画はすでに実行中です。");
        if (framesPerSecond is not (15 or 30))
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));

        _resumeEvent.Set();
        _targetWindowClosed = false;
        PosterPng = null;
        _stopSource?.Dispose();
        var stopSource = new CancellationTokenSource();
        _stopSource = stopSource;
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Manual Recorder",
            "RecordingTemp");
        Directory.CreateDirectory(directory);
        _temporaryFile = Path.Combine(directory, "recording-" + Guid.NewGuid().ToString("N") + ".mp4");
        _recordingTask = Task.Run(() =>
            RecordCore(target, framesPerSecond, quality, durationChanged, stopSource.Token));
        return _recordingTask;
    }

    public void Pause()
    {
        if (IsRecording)
            _resumeEvent.Reset();
    }

    public void Resume()
    {
        _resumeEvent.Set();
    }

    public async Task<string> StopAsync()
    {
        RequestStop();
        return await _recordingTask!.ConfigureAwait(false);
    }

    public void RequestStop()
    {
        if (_recordingTask == null)
            throw new InvalidOperationException("録画は開始されていません。");
        _resumeEvent.Set();
        _stopSource!.Cancel();
    }

    public async Task CancelAsync()
    {
        try
        {
            if (_recordingTask != null)
            {
                _resumeEvent.Set();
                _stopSource!.Cancel();
                try
                {
                    await _recordingTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
        finally
        {
            DeleteTemporaryFile();
        }
    }

    private string RecordCore(
        ScreenRecordingTarget target,
        int framesPerSecond,
        ScreenRecordingQuality quality,
        Action<TimeSpan> durationChanged,
        CancellationToken cancellationToken)
    {
        if (_temporaryFile == null)
            throw new InvalidOperationException("録画ファイルの準備に失敗しました。");

        MediaFoundationEncoder? encoder = null;
        Bitmap? firstFrame = null;
        var frameCount = 0L;
        var frameIntervalTicks = Stopwatch.Frequency / (double)framesPerSecond;
        var frameTime100Ns = 10_000_000L / framesPerSecond;
        try
        {
            firstFrame = CaptureFrame(target);
            using (var poster = new MemoryStream())
            {
                firstFrame.Save(poster, ImageFormat.Png);
                PosterPng = poster.ToArray();
            }
            var width = firstFrame.Width & ~1;
            var height = firstFrame.Height & ~1;
            if (width < 2 || height < 2)
                throw new InvalidOperationException("録画対象のサイズが小さすぎます。");

            encoder = new MediaFoundationEncoder(_temporaryFile, width, height, framesPerSecond, quality);
            var nextFrameTimestamp = Stopwatch.GetTimestamp();
            while (!cancellationToken.IsCancellationRequested)
            {
                while (!_resumeEvent.Wait(100))
                {
                    nextFrameTimestamp = Stopwatch.GetTimestamp();
                    if (cancellationToken.IsCancellationRequested)
                        break;
                    if (target.Kind == ScreenRecordingTargetKind.ActiveWindow &&
                        !_screenshot.IsRecordingWindowAvailable(target.WindowHandle, target.ProcessId))
                    {
                        _targetWindowClosed = true;
                        break;
                    }
                }
                if (cancellationToken.IsCancellationRequested || _targetWindowClosed)
                    break;

                if (target.Kind == ScreenRecordingTargetKind.ActiveWindow &&
                    !_screenshot.IsRecordingWindowAvailable(target.WindowHandle, target.ProcessId))
                {
                    _targetWindowClosed = true;
                    break;
                }

                Bitmap nextFrame;
                if (firstFrame != null)
                {
                    nextFrame = firstFrame;
                    firstFrame = null;
                }
                else
                {
                    try
                    {
                        nextFrame = CaptureFrame(target);
                    }
                    catch (InvalidOperationException) when (
                        target.Kind == ScreenRecordingTargetKind.ActiveWindow &&
                        !_screenshot.IsRecordingWindowAvailable(target.WindowHandle, target.ProcessId))
                    {
                        _targetWindowClosed = true;
                        break;
                    }
                }
                using var frame = nextFrame;
                var sampleTime = checked(frameCount * frameTime100Ns);
                if (frame.Width == width && frame.Height == height)
                {
                    encoder.WriteFrame(frame, sampleTime, frameTime100Ns);
                }
                else
                {
                    using var normalized = NormalizeFrame(frame, width, height);
                    encoder.WriteFrame(normalized, sampleTime, frameTime100Ns);
                }
                frameCount++;
                durationChanged(TimeSpan.FromSeconds((double)frameCount / framesPerSecond));

                nextFrameTimestamp += (long)frameIntervalTicks;
                var remainingTicks = nextFrameTimestamp - Stopwatch.GetTimestamp();
                if (remainingTicks > 0)
                    cancellationToken.WaitHandle.WaitOne(
                        TimeSpan.FromSeconds(remainingTicks / (double)Stopwatch.Frequency));
                else
                    nextFrameTimestamp = Stopwatch.GetTimestamp();
            }

            if (frameCount == 0)
                throw new InvalidOperationException("録画フレームがありません。");

            encoder.FinalizeFile();
            encoder.Dispose();
            encoder = null;
            return _temporaryFile;
        }
        catch
        {
            encoder?.Dispose();
            DeleteTemporaryFile();
            throw;
        }
        finally
        {
            firstFrame?.Dispose();
        }
    }

    private Bitmap CaptureFrame(ScreenRecordingTarget target)
    {
        if (target.Kind == ScreenRecordingTargetKind.ActiveWindow)
        {
            if (!_screenshot.IsRecordingWindowAvailable(target.WindowHandle, target.ProcessId))
                throw new InvalidOperationException("録画対象のウィンドウが閉じられたか、最小化されました。");
            return _screenshot.CaptureRecordingWindowFrame(target.WindowHandle, target.ProcessId);
        }
        return _screenshot.CaptureRecordingScreenRectangle(target.Bounds);
    }

    private static Bitmap NormalizeFrame(Bitmap source, int width, int height)
    {
        var normalized = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(normalized);
        graphics.DrawImage(source, new Rectangle(0, 0, width, height));
        return normalized;
    }

    private void DeleteTemporaryFile()
    {
        if (_temporaryFile != null && File.Exists(_temporaryFile))
            File.Delete(_temporaryFile);
        _temporaryFile = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (IsRecording)
            await CancelAsync().ConfigureAwait(false);
        else
            DeleteTemporaryFile();
        _stopSource?.Dispose();
        _resumeEvent.Dispose();
    }

    private sealed class MediaFoundationEncoder : IDisposable
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private IMFSinkWriter? _sinkWriter;
        private int _streamIndex;
        private bool _finalized;
        private bool _mfStarted;

        public MediaFoundationEncoder(
            string path, int width, int height, int fps, ScreenRecordingQuality quality)
        {
            _width = width;
            _height = height;
            _fps = fps;

            Check(MFExtern.MFStartup(0x00020070, MFStartup.Full));
            _mfStarted = true;
            try
            {
                ConfigureSink(path, quality);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void ConfigureSink(string path, ScreenRecordingQuality quality)
        {
            IMFMediaType? outputType = null;
            IMFMediaType? inputType = null;
            try
            {
                Check(MFExtern.MFCreateMediaType(out outputType));
                Check(outputType.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video));
                Check(outputType.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.H264));
                Check(outputType.SetUINT32(MFAttributesClsid.MF_MT_AVG_BITRATE, GetBitrate(quality)));
                Check(outputType.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2));
                Check(MFExtern.MFSetAttributeSize(outputType, MFAttributesClsid.MF_MT_FRAME_SIZE, _width, _height));
                Check(MFExtern.MFSetAttributeRatio(outputType, MFAttributesClsid.MF_MT_FRAME_RATE, _fps, 1));
                Check(MFExtern.MFSetAttributeRatio(outputType, MFAttributesClsid.MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
                Check(MFExtern.MFCreateSinkWriterFromURL(path, null, null, out _sinkWriter));
                Check(_sinkWriter.AddStream(outputType, out _streamIndex));

                Check(MFExtern.MFCreateMediaType(out inputType));
                Check(inputType.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video));
                Check(inputType.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.RGB32));
                Check(inputType.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2));
                Check(inputType.SetUINT32(MFAttributesClsid.MF_MT_DEFAULT_STRIDE, _width * 4));
                Check(MFExtern.MFSetAttributeSize(inputType, MFAttributesClsid.MF_MT_FRAME_SIZE, _width, _height));
                Check(MFExtern.MFSetAttributeRatio(inputType, MFAttributesClsid.MF_MT_FRAME_RATE, _fps, 1));
                Check(MFExtern.MFSetAttributeRatio(inputType, MFAttributesClsid.MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
                Check(_sinkWriter.SetInputMediaType(_streamIndex, inputType, null));
                Check(_sinkWriter.BeginWriting());
            }
            finally
            {
                ReleaseCom(inputType);
                ReleaseCom(outputType);
            }
        }

        public void WriteFrame(Bitmap frame, long timestamp, long duration)
        {
            IMFMediaBuffer? buffer = null;
            IMFSample? sample = null;
            try
            {
                var byteCount = checked(_width * _height * 4);
                Check(MFExtern.MFCreateMemoryBuffer(byteCount, out buffer));
                Check(buffer.Lock(out var destination, out _, out _));
                try
                {
                    CopyBottomUpBgra(frame, destination);
                    Check(buffer.SetCurrentLength(byteCount));
                }
                finally
                {
                    Check(buffer.Unlock());
                }
                Check(MFExtern.MFCreateSample(out sample));
                Check(sample.AddBuffer(buffer));
                Check(sample.SetSampleTime(timestamp));
                Check(sample.SetSampleDuration(duration));
                Check(_sinkWriter!.WriteSample(_streamIndex, sample));
            }
            finally
            {
                ReleaseCom(sample);
                ReleaseCom(buffer);
            }
        }

        public void FinalizeFile()
        {
            if (_sinkWriter == null || _finalized)
                return;
            Check(_sinkWriter.Finalize_());
            _finalized = true;
        }

        private unsafe void CopyBottomUpBgra(Bitmap bitmap, IntPtr destination)
        {
            var rect = new Rectangle(0, 0, _width, _height);
            var locked = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                var rowSize = _width * 4;
                for (var y = 0; y < _height; y++)
                {
                    var sourceRow = locked.Stride >= 0
                        ? _height - 1 - y
                        : y;
                    var source = IntPtr.Add(locked.Scan0, sourceRow * Math.Abs(locked.Stride));
                    var target = IntPtr.Add(destination, y * rowSize);
                    Buffer.MemoryCopy((void*)source, (void*)target, rowSize, rowSize);
                }
            }
            finally
            {
                bitmap.UnlockBits(locked);
            }
        }

        private static int GetBitrate(ScreenRecordingQuality quality) => quality switch
        {
            ScreenRecordingQuality.Low => 1_000_000,
            ScreenRecordingQuality.High => 6_000_000,
            _ => 3_000_000
        };

        private static void Check(HResult result)
        {
            MFError checkedResult = result;
            _ = checkedResult;
        }

        private static void ReleaseCom(object? value)
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.ReleaseComObject(value);
        }

        public void Dispose()
        {
            if (_sinkWriter != null)
            {
                ReleaseCom(_sinkWriter);
                _sinkWriter = null;
            }
            if (_mfStarted)
            {
                MFExtern.MFShutdown();
                _mfStarted = false;
            }
        }
    }
}
