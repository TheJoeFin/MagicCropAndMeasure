using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Helpers;
using System.Windows.Media;
using static MagickCrop.Tests.TestRaster;

namespace MagickCrop.Tests.Helpers;

[TestClass]
public sealed class WhiteboardInkTests
{
    [TestMethod]
    public async Task CleaningRemovesIsolatedDirtWithoutRemovingTheMarkerStroke()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("whiteboard.png");
        WriteRaster(image, 240, 160, new Drawables().FillColor(MagickColors.Blue)
            .Rectangle(30, 65, 209, 75).FillColor(MagickColors.Black)
            .Rectangle(14, 14, 17, 17), MagickColors.White);

        string? cleaned = await WhiteboardInkConverter.RemoveSpecklesAsync(image, () => scratch.File("cleaned.png"));
        Assert.IsNotNull(cleaned);
        using var raster = new MagickImage(cleaned);
        AssertPixel(raster, 15, 15, MagickColors.White);
        AssertPixel(raster, 100, 70, MagickColors.Blue);
        AssertPixel(raster, 100, 55, MagickColors.White);
        Assert.IsNull(await WhiteboardInkConverter.RemoveSpecklesAsync(cleaned, () => scratch.File("unexpected.png")));
    }

    [TestMethod]
    public async Task RepairingTinyGapsDoesNotFillAClosedOutline()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("outlined.png");
        WriteRaster(image, 180, 130, new Drawables()
            .FillColor(MagickColors.Blue).Rectangle(30, 30, 145, 95)
            .FillColor(MagickColors.White).Rectangle(36, 36, 139, 89), MagickColors.White);

        string? filled = await WhiteboardInkConverter.FillHollowStrokesAsync(
            image, () => scratch.File("filled.png"));
        using (var outline = new MagickImage(filled ?? image))
        {
            AssertPixel(outline, 80, 60, MagickColors.White);
            AssertPixel(outline, 155, 60, MagickColors.White);
        }

        string gapped = scratch.File("gapped.png");
        WriteRaster(gapped, 160, 80, new Drawables()
            .FillColor(MagickColors.Blue).Rectangle(20, 35, 79, 43)
            .Rectangle(82, 35, 140, 43), MagickColors.White);
        string? repaired = await WhiteboardInkConverter.FillHollowStrokesAsync(
            gapped, () => scratch.File("repaired.png"));
        Assert.IsNotNull(repaired);
        using var raster = new MagickImage(repaired);
        AssertPixel(raster, 80, 39, MagickColors.Blue);
        AssertPixel(raster, 80, 60, MagickColors.White);
    }

    [TestMethod]
    public async Task ConversionFollowsTheColoredMarkerCenterlineAtTheDisplayScale()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("marker.png");
        WriteRaster(image, 240, 160, new Drawables().FillColor(new MagickColor("#2040A0"))
            .Rectangle(30, 65, 209, 75), MagickColors.White);

        var strokes = await WhiteboardInkConverter.ConvertToStrokesAsync(image, 120, 80);
        Assert.IsNotEmpty(strokes);
        Assert.IsTrue(strokes.All(stroke => stroke.DrawingAttributes.Color == Color.FromRgb(32, 64, 160)));
        var stroke = strokes.MaxBy(stroke => stroke.GetBounds().Width)!;
        Assert.AreEqual(3.6, stroke.DrawingAttributes.Width, 0.8);
        Assert.AreEqual(35d, stroke.StylusPoints.Average(point => point.Y), 1);
        Assert.AreEqual(18d, stroke.StylusPoints.Min(point => point.X), 3);
        Assert.AreEqual(102d, stroke.StylusPoints.Max(point => point.X), 3);
    }

    [TestMethod]
    public async Task ConversionKeepsMarkerColorsAndRejectsEdgeDebris()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("multicolor.png");
        WriteRaster(image, 320, 220, new Drawables()
            .StrokeColor(MagickColors.Red).StrokeWidth(8)
            .Line(35, 45, 275, 45)
            .StrokeColor(MagickColors.Blue).StrokeWidth(8)
            .Line(155, 25, 155, 185)
            .FillColor(MagickColors.Red).Rectangle(20, 140, 22, 142)
            .FillColor(MagickColors.Black).Rectangle(0, 0, 2, 2), MagickColors.White);

        WhiteboardInkConversion conversion =
            await WhiteboardInkConverter.AnalyzeAsync(image, 320, 220, new()
            {
                Sensitivity = 50,
                MinimumMarkSize = 4,
                GapDistance = 8,
                EdgeExclusion = 0.01
            });

        Assert.IsTrue(conversion.Strokes.Count <= 12, "Junctions and diagonal pixels must not explode into fragments.");
        Assert.IsTrue(conversion.Strokes.Any(stroke => stroke.DrawingAttributes.Color.R > 150
            && stroke.DrawingAttributes.Color.R > stroke.DrawingAttributes.Color.B));
        Assert.IsTrue(conversion.Strokes.Any(stroke => stroke.DrawingAttributes.Color.B > 150
            && stroke.DrawingAttributes.Color.B > stroke.DrawingAttributes.Color.R));
        Assert.IsFalse(conversion.Strokes.Any(stroke =>
            stroke.StylusPoints.Any(point => point.X < 8 && point.Y < 8)),
            "Pixels excluded at the board edge must not become editable ink.");
        Assert.IsTrue(conversion.Strokes.Any(stroke =>
            stroke.GetBounds().IntersectsWith(new System.Windows.Rect(18, 138, 7, 7))
            && stroke.GetBounds().Width < 16
            && stroke.GetBounds().Height < 16),
            "Small punctuation must survive when Keep Small Dots is enabled.");
    }

    [TestMethod]
    public void SmoothingRoundsRasterStairsButRetainsSharpCorners()
    {
        List<System.Drawing.Point> shallowStaircase =
        [
            new(0, 0),
            new(5, 0),
            new(10, 1),
            new(15, 2),
            new(20, 2),
            new(25, 3),
            new(30, 3)
        ];
        List<System.Drawing.Point> sharpCorner =
        [
            new(0, 0),
            new(10, 0),
            new(10, 10),
            new(20, 10)
        ];

        var smoothedStaircase = WhiteboardInkConverter.SmoothPath(shallowStaircase, 80);
        var smoothedCorner = WhiteboardInkConverter.SmoothPath(sharpCorner, 80);

        Assert.IsTrue(smoothedStaircase.Count > shallowStaircase.Count);
        Assert.IsTrue(smoothedStaircase.All(point => point.Y >= 0 && point.Y <= 3));
        Assert.IsTrue(smoothedCorner.Any(point =>
            Math.Abs(point.X - 10) < 0.01 && Math.Abs(point.Y - 10) < 0.01),
            "Smoothing must preserve a sharp square corner.");
    }

    [TestMethod]
    public async Task InkThicknessScalesEachDetectedStroke()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("thickness.png");
        WriteRaster(image, 240, 160, new Drawables()
            .StrokeColor(MagickColors.Blue).StrokeWidth(10)
            .Line(30, 80, 210, 80), MagickColors.White);

        var thin = await WhiteboardInkConverter.ConvertToStrokesAsync(
            image, 240, 160, new WhiteboardInkOptions { InkThickness = 40 });
        var thick = await WhiteboardInkConverter.ConvertToStrokesAsync(
            image, 240, 160, new WhiteboardInkOptions { InkThickness = 100 });

        Assert.IsNotEmpty(thin);
        Assert.IsNotEmpty(thick);
        double thinWidth = thin.MaxBy(stroke => stroke.StylusPoints.Count)!
            .DrawingAttributes.Width;
        double thickWidth = thick.MaxBy(stroke => stroke.StylusPoints.Count)!
            .DrawingAttributes.Width;
        Assert.IsTrue(thickWidth > thinWidth * 2);
    }

    [TestMethod]
    public async Task RemovingAcceptedInkUsesLocalBackgroundWithoutTouchingOtherPixels()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("remove-source.png");
        WriteRaster(image, 240, 140, new Drawables()
            .StrokeColor(MagickColors.Blue).StrokeWidth(10)
            .Line(30, 70, 210, 70), MagickColors.White);
        List<System.Windows.Ink.Stroke> strokes =
            await WhiteboardInkConverter.ConvertToStrokesAsync(image, 240, 140);
        string? cleaned = await WhiteboardInkConverter.RemoveConvertedInkAsync(
            image, strokes, 240, 140, () => scratch.File("removed.png"));

        Assert.IsNotNull(cleaned);
        using var raster = new MagickImage(cleaned);
        AssertPixel(raster, 120, 70, MagickColors.White, 0.12);
        AssertPixel(raster, 120, 45, MagickColors.White);
        AssertPixel(raster, 20, 120, MagickColors.White);
    }
}
