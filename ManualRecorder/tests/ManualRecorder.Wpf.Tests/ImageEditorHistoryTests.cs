using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManualRecorder.Models;
using ManualRecorder.Services;
using Xunit;

namespace ManualRecorder.Wpf.Tests;

public sealed class ImageEditorHistoryTests
{
    [Fact]
    public void ArrowGeometry_UsesShorterArrowHead()
    {
        RunSta(() =>
        {
            var shortHead = ImageEditorService.CreateArrowGeometry(
                new Point(0, 0), new Point(100, 0), 14);
            var longHead = ImageEditorService.CreateArrowGeometry(
                new Point(0, 0), new Point(100, 0), 18);

            Assert.True(shortHead.Bounds.Height < longHead.Bounds.Height);
            Assert.Equal(100, shortHead.Bounds.Right);
        });
    }

    [Fact]
    public void UndoRedo_TracksAnnotationsInOperationOrder_AndClearsRedoOnNewEdit()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateImage());
            editor.AddRectangle(new Int32Rect(5, 5, 20, 20));
            editor.AddArrow(new Point(10, 10), new Point(40, 40));
            editor.AddText(new Point(20, 20), "文字");

            Assert.Equal(3, editor.Annotations.Count);
            Assert.True(editor.Undo());
            Assert.Equal(2, editor.Annotations.Count);
            Assert.True(editor.Undo());
            Assert.Single(editor.Annotations);
            Assert.True(editor.Redo());
            Assert.Equal(2, editor.Annotations.Count);
            Assert.True(editor.Redo());
            Assert.Equal(3, editor.Annotations.Count);

            Assert.True(editor.Undo());
            editor.AddText(new Point(30, 30), "新しい操作");
            Assert.False(editor.CanRedo);
        });
    }

    [Fact]
    public void Masking_UndoRedoRestoresPixels()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateImage());
            editor.Mask(new Int32Rect(2, 2, 10, 10));
            Assert.Equal(0, GetPixel(editor.Image, 5, 5).R);
            Assert.True(editor.Undo());
            Assert.Equal(255, GetPixel(editor.Image, 5, 5).R);
            Assert.True(editor.Redo());
            Assert.Equal(0, GetPixel(editor.Image, 5, 5).R);
        });
    }

    [Fact]
    public void VideoMask_WholeVideoAndTimeRangeApplyBlackPixels()
    {
        RunSta(() =>
        {
            using var frame = new System.Drawing.Bitmap(100, 100, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = System.Drawing.Graphics.FromImage(frame);
            graphics.Clear(System.Drawing.Color.White);
            var masks = new List<VideoMask>
            {
                new()
                {
                    Bounds = new Rect(0.1, 0.2, 0.2, 0.3),
                    WholeVideo = true
                },
                new()
                {
                    Bounds = new Rect(0.6, 0.6, 0.2, 0.2),
                    WholeVideo = false,
                    StartSeconds = 10,
                    EndSeconds = 25
                }
            };

            VideoMaskingService.ApplyMaskFrames(frame, 150_000_000, 100, 100, masks);
            Assert.Equal(System.Drawing.Color.Black.ToArgb(), frame.GetPixel(15, 25).ToArgb());
            Assert.Equal(System.Drawing.Color.Black.ToArgb(), frame.GetPixel(65, 65).ToArgb());

            using var outsideRangeFrame = new System.Drawing.Bitmap(100, 100, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var outsideGraphics = System.Drawing.Graphics.FromImage(outsideRangeFrame))
                outsideGraphics.Clear(System.Drawing.Color.White);
            VideoMaskingService.ApplyMaskFrames(outsideRangeFrame, 300_000_000, 100, 100, masks);
            Assert.Equal(System.Drawing.Color.Black.ToArgb(), outsideRangeFrame.GetPixel(15, 25).ToArgb());
            Assert.Equal(System.Drawing.Color.White.ToArgb(), outsideRangeFrame.GetPixel(65, 65).ToArgb());
        });
    }

    [Fact]
    public void ImageOverlay_MoveResizeDeleteAndCompositePreserveBaseImage()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateSolidImage(Colors.White));
            var layer = editor.AddImageOverlay(CreateSolidImage(Colors.Red, 20, 20));
            editor.MoveAnnotation(layer.Id, new Vector(5, 6));
            editor.ResizeRectangle(layer.Id, new Rect(10, 12, 30, 25));

            var composed = ImageEditorService.FromPng(editor.ToPng());
            var baseImage = ImageEditorService.FromPng(editor.ToBasePng());
            Assert.Equal(Colors.Red.R, GetPixel(composed, 15, 15).R);
            Assert.Equal(Colors.White.R, GetPixel(baseImage, 15, 15).R);

            var exported = Assert.Single(editor.ExportImageOverlays());
            Assert.Equal(10, exported.X);
            Assert.Equal(12, exported.Y);
            Assert.Equal(30, exported.Width);
            Assert.Equal(25, exported.Height);

            editor.DeleteAnnotation(layer.Id);
            Assert.Equal(Colors.White.R,
                GetPixel(ImageEditorService.FromPng(editor.ToPng()), 15, 15).R);
        });
    }

    [Fact]
    public void ImageOverlays_ReorderAndExportZOrder()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateSolidImage(Colors.White));
            var red = editor.AddImageOverlay(CreateSolidImage(Colors.Red, 20, 20));
            editor.AddImageOverlay(CreateSolidImage(Colors.Blue, 20, 20));
            Assert.Equal(Colors.Blue.B,
                GetPixel(ImageEditorService.FromPng(editor.ToPng()), 45, 45).B);

            editor.ReorderImageOverlay(red.Id, bringForward: true);

            Assert.Equal(Colors.Red.R,
                GetPixel(ImageEditorService.FromPng(editor.ToPng()), 45, 45).R);
            var layers = editor.ExportImageOverlays();
            Assert.Equal(0, layers[0].ZOrder);
            Assert.Equal(1, layers[1].ZOrder);
        });
    }

    [Fact]
    public void ImageOverlay_OnEmptyStepCreatesImageCanvasAndCanBeUndone()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(null);
            Assert.False(editor.HasImageContent);
            var layer = editor.AddImageOverlay(CreateSolidImage(Colors.Green, 20, 12));

            Assert.True(editor.HasImageContent);
            Assert.Equal(20, editor.Image.PixelWidth);
            Assert.Equal(12, editor.Image.PixelHeight);
            Assert.Equal(Colors.Green.G,
                GetPixel(ImageEditorService.FromPng(editor.ToPng()), 10, 6).G);
            Assert.True(editor.Undo());
            Assert.False(editor.HasImageContent);
            Assert.True(editor.Redo());
            Assert.True(editor.HasImageContent);
            Assert.Single(editor.GetImageOverlays());
            Assert.NotEqual(Guid.Empty, layer.Id);
        });
    }

    [Fact]
    public void WordOutput_EmbedsFlattenedImageWithOverlay()
    {
        RunSta(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(directory, "images", "layers"));
            try
            {
                var editor = new ImageEditorService(CreateSolidImage(Colors.White));
                editor.AddImageOverlay(CreateSolidImage(Colors.Red, 20, 20));
                var composite = editor.ToPng();
                var imagePath = Path.Combine(directory, "images", "composite.png");
                var basePath = Path.Combine(directory, "images", "base.png");
                File.WriteAllBytes(imagePath, composite);
                File.WriteAllBytes(basePath, editor.ToBasePng());
                var project = new ManualProject
                {
                    Title = "画像重ね合わせ",
                    ProjectDirectory = directory
                };
                project.Steps.Add(new ManualStep
                {
                    Description = "重ね合わせを出力",
                    ImageFile = "images/composite.png",
                    BaseImageFile = "images/base.png"
                });
                var output = Path.Combine(directory, "manual.docx");

                new ManualGeneratorService().Generate(project, output);

                using var archive = ZipFile.OpenRead(output);
                var imageEntry = Assert.Single(archive.Entries, entry =>
                    entry.FullName.StartsWith("word/media/", StringComparison.Ordinal));
                using var stream = imageEntry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                Assert.Equal(composite, memory.ToArray());
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
    }

    [Fact]
    public void BitmapImageFileLoader_ReloadsChangedImageAndReleasesFileForReplacement()
    {
        RunSta(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "manual-recorder-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var imagePath = Path.Combine(directory, "step.png");
            var replacementPath = Path.Combine(directory, "replacement.png");
            try
            {
                SavePng(imagePath, CreateSolidImage(Colors.Red));
                SavePng(replacementPath, CreateSolidImage(Colors.Blue));
                var loaded = BitmapImageFileLoader.LoadFromFile(imagePath);

                Assert.True(loaded.IsFrozen);
                Assert.Equal(Colors.Red.R, GetPixel(loaded, 0, 0).R);
                File.Move(replacementPath, imagePath, true);
                var reloaded = BitmapImageFileLoader.LoadFromFile(imagePath);
                Assert.Equal(Colors.Blue.B, GetPixel(reloaded, 0, 0).B);
                GC.KeepAlive(loaded);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
    }

    [Fact]
    public void TextResizeAndArrowEndpointChangesAreUndoableAsSingleOperations()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateImage());
            var text = editor.AddText(new Point(15, 15), "resize me");
            var beforeResize = editor.CaptureSnapshot();
            var originalFont = text.FontSize;
            editor.ResizeText(text.Id, new Rect(text.X, text.Y, text.Width * 2, text.Height * 2),
                originalFont * 2);
            editor.CommitChange(beforeResize, "文字サイズを変更");
            Assert.True(editor.FindAnnotationForTest(text.Id).FontSize > originalFont);
            Assert.True(editor.Undo());
            Assert.Equal(originalFont, editor.FindAnnotationForTest(text.Id).FontSize);
            editor.ResizeText(text.Id, new Rect(text.X, text.Y, 1, 1), 1);
            Assert.Equal(20, editor.FindAnnotationForTest(text.Id).Width);
            Assert.Equal(16, editor.FindAnnotationForTest(text.Id).Height);
            Assert.Equal(14, editor.FindAnnotationForTest(text.Id).FontSize);
            var resizedText = editor.FindAnnotationForTest(text.Id);
            var originalWidth = resizedText.Width;
            var originalHeight = resizedText.Height;
            var beforeHeightResize = editor.CaptureSnapshot();
            editor.ResizeText(text.Id,
                new Rect(resizedText.X, resizedText.Y, originalWidth, originalHeight + 12),
                resizedText.FontSize);
            editor.CommitChange(beforeHeightResize, "文字ボックスの高さを変更");
            Assert.Equal(originalWidth, editor.FindAnnotationForTest(text.Id).Width);
            Assert.Equal(originalHeight + 12, editor.FindAnnotationForTest(text.Id).Height);
            Assert.Equal(14, editor.FindAnnotationForTest(text.Id).FontSize);
            Assert.True(editor.Undo());
            Assert.Equal(originalHeight, editor.FindAnnotationForTest(text.Id).Height);

            var arrow = editor.AddArrow(new Point(10, 10), new Point(30, 30));
            var beforeArrow = editor.CaptureSnapshot();
            editor.SetArrowEndpoint(arrow.Id, false, new Point(60, 45));
            editor.CommitChange(beforeArrow, "矢印の方向を変更");
            Assert.Equal(new Point(60, 45), editor.FindAnnotationForTest(arrow.Id).End);
            Assert.True(editor.Undo());
            Assert.Equal(new Point(30, 30), editor.FindAnnotationForTest(arrow.Id).End);
        });
    }

    [Fact]
    public void TextWidthEdgeResizeKeepsOppositeEdgeAndFontSize_AndStaysWithinImage()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateImage());
            var text = editor.AddText(new Point(20, 20), "resize me");
            var original = text.Copy();

            editor.ResizeTextWidthFromEdge(text.Id, original, true, 10);
            var resizedFromLeft = editor.FindAnnotationForTest(text.Id);
            Assert.Equal(original.X + 10, resizedFromLeft.X);
            Assert.Equal(original.X + original.Width, resizedFromLeft.X + resizedFromLeft.Width);
            Assert.Equal(original.FontSize, resizedFromLeft.FontSize);

            original = resizedFromLeft.Copy();
            editor.ResizeTextWidthFromEdge(text.Id, original, false, 15);
            var resizedFromRight = editor.FindAnnotationForTest(text.Id);
            Assert.Equal(original.X, resizedFromRight.X);
            Assert.Equal(original.Width + 15, resizedFromRight.Width);
            Assert.Equal(original.FontSize, resizedFromRight.FontSize);

            editor.ResizeTextWidthFromEdge(text.Id, resizedFromRight.Copy(), false, 1000);
            var clampedFromRight = editor.FindAnnotationForTest(text.Id);
            Assert.Equal(100, clampedFromRight.X + clampedFromRight.Width);
            editor.ResizeTextWidthFromEdge(text.Id, clampedFromRight.Copy(), true, 1000);
            var clampedFromLeft = editor.FindAnnotationForTest(text.Id);
            Assert.Equal(20, clampedFromLeft.Width);
            Assert.Equal(100, clampedFromLeft.X + clampedFromLeft.Width);
        });
    }

    [Fact]
    public void HistoryKeepsAtLeastFiftyRecentOperations()
    {
        RunSta(() =>
        {
            var editor = new ImageEditorService(CreateImage());
            for (var index = 0; index < 60; index++)
            {
                editor.AddArrow(new Point(index, 0), new Point(index, 20));
            }
            var undoCount = 0;
            while (editor.Undo())
            {
                undoCount++;
            }
            Assert.Equal(50, undoCount);
            Assert.Equal(10, editor.Annotations.Count);
        });
    }

    private static BitmapSource CreateImage() => CreateSolidImage(Colors.White);

    private static BitmapSource CreateSolidImage(System.Windows.Media.Color color, int width = 100, int height = 100)
    {
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = color.B;
            pixels[index + 1] = color.G;
            pixels[index + 2] = color.R;
            pixels[index + 3] = color.A;
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null,
            pixels, width * 4);
        image.Freeze();
        return image;
    }

    private static System.Windows.Media.Color GetPixel(BitmapSource image, int x, int y)
    {
        var pixels = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), pixels, 4, 0);
        return System.Windows.Media.Color.FromArgb(pixels[3], pixels[2], pixels[1], pixels[0]);
    }

    private static void SavePng(string path, BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}

internal static class ImageEditorTestExtensions
{
    internal static EditableAnnotation FindAnnotationForTest(this ImageEditorService editor, Guid id) =>
        editor.Annotations.Find(item => item.Id == id)
        ?? throw new InvalidOperationException("Annotation missing.");
}
