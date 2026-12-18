using System;
using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ManualRecorder.Models;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace ManualRecorder.Services;

public sealed class ManualGeneratorService
{
    public void Generate(ManualProject project, string outputFile)
    {
        if (project.Steps.Count == 0)
        {
            throw new InvalidOperationException("手順を1件以上登録してください。");
        }
        var destination = Path.GetFullPath(outputFile);
        Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? ".");
        var temp = Path.Combine(Path.GetDirectoryName(destination) ?? ".", "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var document = WordprocessingDocument.Create(temp, WordprocessingDocumentType.Document))
            {
                var main = document.AddMainDocumentPart();
                main.Document = new Document(new Body());
                var body = main.Document.Body!;
                body.Append(CreateParagraph(project.Title, 28, true, true));
                body.Append(CreateParagraph("操作マニュアル", 16, false, true));
                body.Append(new Paragraph(new Run(new Break { Type = BreakValues.Page })));

                body.Append(CreateHeading("作業概要"));
                body.Append(CreateParagraph(project.Overview.Length == 0 ? "（未記入）" : project.Overview));
                body.Append(CreateHeading("事前準備"));
                body.Append(CreateParagraph(project.Preparation.Length == 0 ? "（未記入）" : project.Preparation));
                body.Append(CreateHeading("操作手順"));

                project.Renumber();
                foreach (var step in project.Steps)
                {
                    body.Append(CreateHeading($"手順{step.Number}：{step.Description}", 2));
                    if (!string.IsNullOrWhiteSpace(step.ImageFile))
                    {
                        var imagePath = ProjectStorageService.ResolveProjectImage(
                            project.ProjectDirectory, step.ImageFile);
                        if (!File.Exists(imagePath))
                        {
                            throw new InvalidDataException($"手順{step.Number}の画像が見つかりません。");
                        }
                        body.Append(CreateImageParagraph(main, imagePath));
                    }
                    if (!string.IsNullOrWhiteSpace(step.VideoFile))
                    {
                        var videoPath = ProjectStorageService.ResolveProjectVideo(
                            project.ProjectDirectory, step.VideoFile);
                        if (!File.Exists(videoPath))
                            throw new InvalidDataException($"手順{step.Number}の動画が見つかりません。");
                        body.Append(CreateParagraph($"動画：{Path.GetFileName(videoPath)}"));
                        var relativeVideoPath = Path.GetRelativePath(
                            Path.GetDirectoryName(destination) ?? ".", videoPath).Replace('\\', '/');
                        body.Append(CreateParagraph($"動画参照先：{relativeVideoPath}"));
                    }
                    if (!string.IsNullOrWhiteSpace(step.Note))
                    {
                        body.Append(CreateParagraph("補足説明：" + step.Note));
                    }
                    if (!string.IsNullOrWhiteSpace(step.Caution))
                    {
                        body.Append(CreateParagraph("注意事項：" + step.Caution, 10, true, false, "B40000"));
                    }
                }
                body.Append(CreateHeading("注意事項"));
                body.Append(CreateParagraph("手順の注意事項を確認してから作業してください。"));
                body.Append(CreateHeading("作業完了の確認方法"));
                body.Append(CreateParagraph(project.Completion.Length == 0 ? "（未記入）" : project.Completion));
                var footerPart = main.AddNewPart<FooterPart>();
                footerPart.Footer = CreateFooter();
                footerPart.Footer.Save();
                body.Append(CreateSectionProperties(main.GetIdOfPart(footerPart)));
                main.Document.Save();
            }
            File.Move(temp, destination, true);
        }
        catch
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
            throw;
        }
    }

    private static Paragraph CreateHeading(string text, int level = 1)
    {
        var run = new Run(new RunProperties(new RunFonts { Ascii = "Meiryo", EastAsia = "Meiryo" }),
            new Text(text));
        return new Paragraph(new ParagraphProperties(
            new ParagraphStyleId { Val = level == 1 ? "Heading1" : "Heading2" },
            new KeepNext()), run);
    }

    private static Paragraph CreateParagraph(
        string text, int size = 10, bool bold = false, bool centered = false, string? color = null)
    {
        var properties = new RunProperties(
            new RunFonts { Ascii = "Meiryo", EastAsia = "Meiryo" },
            new FontSize { Val = (size * 2).ToString() });
        if (bold)
        {
            properties.Append(new Bold());
        }
        if (color != null)
        {
            properties.Append(new Color { Val = color });
        }
        var paragraphProperties = new ParagraphProperties();
        if (centered)
        {
            paragraphProperties.Append(new Justification { Val = JustificationValues.Center });
        }
        return new Paragraph(paragraphProperties, new Run(properties, new Text(text)));
    }

    private static Paragraph CreateImageParagraph(MainDocumentPart main, string imagePath)
    {
        var imagePart = main.AddImagePart(ImagePartType.Png);
        using (var stream = File.OpenRead(imagePath))
        {
            imagePart.FeedData(stream);
        }
        var relationshipId = main.GetIdOfPart(imagePart);
        var element = new Drawing(
            new DW.Inline(
                new DW.Extent { Cx = 5486400L, Cy = 4114800L },
                new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
                new DW.DocProperties { Id = 1U, Name = "スクリーンショット" },
                new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                new A.Graphic(
                    new A.GraphicData(
                        new PIC.Picture(
                            new PIC.NonVisualPictureProperties(
                                new PIC.NonVisualDrawingProperties { Id = 0U, Name = "Screenshot.png" },
                                new PIC.NonVisualPictureDrawingProperties()),
                            new PIC.BlipFill(
                                new A.Blip { Embed = relationshipId },
                                new A.Stretch(new A.FillRectangle())),
                            new PIC.ShapeProperties(
                                new A.Transform2D(
                                    new A.Offset { X = 0L, Y = 0L },
                                    new A.Extents { Cx = 5486400L, Cy = 4114800L }),
                                new A.PresetGeometry(new A.AdjustValueList())
                                { Preset = A.ShapeTypeValues.Rectangle })))
                    { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
            {
                DistanceFromTop = 0U,
                DistanceFromBottom = 0U,
                DistanceFromLeft = 0U,
                DistanceFromRight = 0U
            });
        var paragraph = new Paragraph(
            new ParagraphProperties(new Justification { Val = JustificationValues.Center }),
            new Run(element));
        return paragraph;
    }

    private static Footer CreateFooter()
    {
        var paragraph = new Paragraph(
            new ParagraphProperties(new Justification { Val = JustificationValues.Center }),
            new Run(
                new FieldChar { FieldCharType = FieldCharValues.Begin },
                new Text(" PAGE "),
                new FieldChar { FieldCharType = FieldCharValues.End }));
        return new Footer(paragraph);
    }

    private static SectionProperties CreateSectionProperties(string footerRelationshipId)
    {
        var section = new SectionProperties(
            new PageSize { Width = 11906, Height = 16838 },
            new PageMargin { Top = 900, Right = 900, Bottom = 900, Left = 900, Header = 300, Footer = 300, Gutter = 0 });
        var footer = new FooterReference { Type = HeaderFooterValues.Default, Id = footerRelationshipId };
        section.Append(footer);
        return section;
    }
}
