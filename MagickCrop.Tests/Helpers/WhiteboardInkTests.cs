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
    public async Task FillingAClosedMarkerOutlineLeavesTheOutsideUntouched()
    {
        using var scratch = new TestDirectory();
        string image = scratch.File("outlined.png");
        WriteRaster(image, 180, 130, new Drawables()
            .FillColor(MagickColors.Blue).Rectangle(30, 30, 145, 95)
            .FillColor(MagickColors.White).Rectangle(36, 36, 139, 89), MagickColors.White);

        string? filled = await WhiteboardInkConverter.FillHollowStrokesAsync(image, () => scratch.File("filled.png"));
        Assert.IsNotNull(filled);
        using var raster = new MagickImage(filled);
        AssertPixel(raster, 80, 60, MagickColors.Blue);
        AssertPixel(raster, 125, 35, MagickColors.Blue);
        AssertPixel(raster, 155, 60, MagickColors.White);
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
        Assert.AreEqual(5.5, stroke.DrawingAttributes.Width, 0.8);
        Assert.AreEqual(35d, stroke.StylusPoints.Average(point => point.Y), 1);
        Assert.AreEqual(18d, stroke.StylusPoints.Min(point => point.X), 3);
        Assert.AreEqual(102d, stroke.StylusPoints.Max(point => point.X), 3);
    }
}
