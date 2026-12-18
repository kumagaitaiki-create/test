using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using MediaFoundation;
using MediaFoundation.Misc;
using MediaFoundation.ReadWrite;
using ManualRecorder.Models;

namespace ManualRecorder.Services;

public sealed class VideoMaskingService
{
    public void ApplyMasks(
        string sourceVideo,
        string destinationVideo,
        IReadOnlyCollection<VideoMask> masks,
        Action<int, int>? progressChanged = null)
    {
        if (string.IsNullOrWhiteSpace(sourceVideo) || !File.Exists(sourceVideo))
            throw new FileNotFoundException("編集元の動画が見つかりません。", sourceVideo);
        if (masks.Count == 0)
        {
            File.Copy(sourceVideo, destinationVideo, true);
            progressChanged?.Invoke(1, 1);
            return;
        }

        IMFSourceReader? reader = null;
        MediaFoundationEncoder? encoder = null;
        var mfStarted = false;
        try
        {
            Check(MFExtern.MFStartup(0x00020070, MFStartup.Full));
            mfStarted = true;
            Check(MFExtern.MFCreateSourceReaderFromURL(sourceVideo, null, out reader));

            const int firstVideoStream = -4;
            reader.SetStreamSelection(-1, false);
            Check(reader.SetStreamSelection(firstVideoStream, true));

            IMFMediaType? outputType = null;
            try
            {
                Check(MFExtern.MFCreateMediaType(out outputType));
                Check(outputType.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video));
                Check(outputType.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.RGB32));
                Check(outputType.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2));
                Check(reader.SetCurrentMediaType(firstVideoStream, new MFInt(0), outputType));
            }
            finally
            {
                ReleaseCom(outputType);
            }

            IMFMediaType? currentType = null;
            reader.GetCurrentMediaType(firstVideoStream, out currentType);
            if (currentType == null)
                throw new InvalidOperationException("動画の映像形式を取得できませんでした。");
            try
            {
                var width = 0;
                var height = 0;
                var frameRate = 30;
                Check(MFExtern.MFGetAttributeSize(
                    currentType, MFAttributesClsid.MF_MT_FRAME_SIZE, out width, out height));
                var fpsNumerator = 30;
                var fpsDenominator = 1;
                _ = MFExtern.MFGetAttributeRatio(
                    currentType,
                    MFAttributesClsid.MF_MT_FRAME_RATE,
                    out fpsNumerator,
                    out fpsDenominator);
                if (fpsNumerator > 0 && fpsDenominator > 0)
                    frameRate = Math.Clamp((fpsNumerator + fpsDenominator / 2) / fpsDenominator, 1, 60);
                if (width <= 0 || height <= 0)
                {
                    width = 0;
                    height = 0;
                    _ = width;
                    throw new InvalidOperationException("動画の解像度を取得できませんでした。");
                }

                width &= ~1;
                height &= ~1;
                if (width < 2 || height < 2)
                    throw new InvalidOperationException("動画の解像度が小さすぎます。");

                encoder = new MediaFoundationEncoder(destinationVideo, width, height, frameRate);
                var frameCount = 0;
                while (true)
                {
                    var streamIndex = 0;
                    var flags = MF_SOURCE_READER_FLAG.None;
                    var timestamp = 0L;
                    IMFSample? sample = null;
                    Check(reader.ReadSample(
                        firstVideoStream,
                        MF_SOURCE_READER_CONTROL_FLAG.None,
                        out streamIndex,
                        out flags,
                        out timestamp,
                        out sample));
                    if (flags.HasFlag(MF_SOURCE_READER_FLAG.EndOfStream))
                        break;
                    if (sample == null)
                        continue;
                    try
                    {
                        IMFMediaBuffer? buffer = null;
                        try
                        {
                            Check(sample.ConvertToContiguousBuffer(out buffer));
                            if (buffer == null)
                                continue;
                            Check(buffer.Lock(out var bits, out _, out var length));
                            try
                            {
                                using var frame = CreateBitmap(width, height, bits, length);
                                ApplyMaskFrames(frame, timestamp, width, height, masks);
                                sample.GetSampleDuration(out var duration);
                                encoder.WriteFrame(frame, frameCount * 10_000_000L / frameRate,
                                    duration > 0 ? duration : 10_000_000L / frameRate);
                                frameCount++;
                                progressChanged?.Invoke(frameCount, Math.Max(frameCount, frameCount));
                            }
                            finally
                            {
                                Check(buffer.Unlock());
                            }
                        }
                        finally
                        {
                            ReleaseCom(buffer);
                        }
                    }
                    finally
                    {
                        ReleaseCom(sample);
                    }
                }

                if (frameCount == 0)
                    throw new InvalidOperationException("編集可能な動画フレームがありませんでした。");
                encoder.FinalizeFile();
            }
            finally
            {
                ReleaseCom(currentType);
            }
        }
        finally
        {
            encoder?.Dispose();
            ReleaseCom(reader);
            if (mfStarted)
                _ = MFExtern.MFShutdown();
        }
    }

    private static Bitmap CreateBitmap(int width, int height, IntPtr bits, int length)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var target = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var rowSize = width * 4;
            var copyLength = Math.Min(length, height * rowSize);
            unsafe
            {
                Buffer.MemoryCopy((void*)bits, (void*)target.Scan0, copyLength, copyLength);
            }
        }
        finally
        {
            bitmap.UnlockBits(target);
        }
        return bitmap;
    }

    public static void ApplyMaskFrames(
        Bitmap frame,
        long timestamp100Ns,
        int width,
        int height,
        IReadOnlyCollection<VideoMask> masks)
    {
        var seconds = timestamp100Ns / 10_000_000d;
        using var graphics = Graphics.FromImage(frame);
        using var brush = new SolidBrush(Color.Black);
        foreach (var mask in masks)
        {
            if (!mask.WholeVideo &&
                (seconds < mask.StartSeconds || seconds > mask.EndSeconds))
                continue;
            var x = (int)Math.Clamp(mask.Bounds.X * width, 0, width);
            var y = (int)Math.Clamp(mask.Bounds.Y * height, 0, height);
            var right = (int)Math.Clamp((mask.Bounds.X + mask.Bounds.Width) * width, 0, width);
            var bottom = (int)Math.Clamp((mask.Bounds.Y + mask.Bounds.Height) * height, 0, height);
            if (right > x && bottom > y)
                graphics.FillRectangle(brush, x, y, right - x, bottom - y);
        }
    }

    private static void Check(HResult result)
    {
        MFError checkedResult = result;
        _ = checkedResult;
    }

    private static void ReleaseCom(object? value)
    {
        if (value != null)
            Marshal.ReleaseComObject(value);
    }

    private sealed class MediaFoundationEncoder : IDisposable
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int _fps;
        private IMFSinkWriter? _sinkWriter;
        private int _streamIndex;
        private bool _finalized;

        public MediaFoundationEncoder(string path, int width, int height, int fps)
        {
            _width = width;
            _height = height;
            _fps = fps;
            ConfigureSink(path);
        }

        private void ConfigureSink(string path)
        {
            IMFMediaType? outputType = null;
            IMFMediaType? inputType = null;
            try
            {
                Check(MFExtern.MFCreateMediaType(out outputType));
                Check(outputType.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video));
                Check(outputType.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.H264));
                Check(outputType.SetUINT32(MFAttributesClsid.MF_MT_AVG_BITRATE, 3_000_000));
                Check(outputType.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2));
                Check(MFExtern.MFSetAttributeSize(outputType, MFAttributesClsid.MF_MT_FRAME_SIZE, _width, _height));
                Check(MFExtern.MFSetAttributeRatio(outputType, MFAttributesClsid.MF_MT_FRAME_RATE, _fps, 1));
                Check(MFExtern.MFCreateSinkWriterFromURL(path, null, null, out _sinkWriter));
                Check(_sinkWriter.AddStream(outputType, out _streamIndex));

                Check(MFExtern.MFCreateMediaType(out inputType));
                Check(inputType.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video));
                Check(inputType.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.RGB32));
                Check(inputType.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2));
                Check(inputType.SetUINT32(MFAttributesClsid.MF_MT_DEFAULT_STRIDE, _width * 4));
                Check(MFExtern.MFSetAttributeSize(inputType, MFAttributesClsid.MF_MT_FRAME_SIZE, _width, _height));
                Check(MFExtern.MFSetAttributeRatio(inputType, MFAttributesClsid.MF_MT_FRAME_RATE, _fps, 1));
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
                    var rect = new Rectangle(0, 0, _width, _height);
                    var locked = frame.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        for (var y = 0; y < _height; y++)
                        {
                            var sourceRow = _height - 1 - y;
                            var source = IntPtr.Add(locked.Scan0, sourceRow * locked.Stride);
                            var target = IntPtr.Add(destination, y * _width * 4);
                            unsafe
                            {
                                Buffer.MemoryCopy((void*)source, (void*)target, _width * 4, _width * 4);
                            }
                        }
                    }
                    finally
                    {
                        frame.UnlockBits(locked);
                    }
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
            if (_finalized)
                return;
            Check(_sinkWriter!.Finalize_());
            _finalized = true;
        }

        public void Dispose()
        {
            ReleaseCom(_sinkWriter);
            _sinkWriter = null;
        }
    }
}
