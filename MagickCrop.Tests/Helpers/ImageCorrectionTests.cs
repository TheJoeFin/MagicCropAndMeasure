using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Helpers;
using System.Windows;
using static MagickCrop.Tests.TestRaster;

namespace MagickCrop.Tests.Helpers;

[TestClass]
public class ImageCorrectionTests
{
    [TestMethod]
    public async Task TriFoldRectifiesAndStitchesThePanelsInOrder()
    {
        using var scratch = new TestDirectory();
        string source = scratch.File("panels.png");
        WriteRaster(source, 144, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(16, 18, 114, 41)
            .FillColor(MagickColors.Lime).Rectangle(16, 42, 114, 69)
            .FillColor(MagickColors.Blue).Rectangle(16, 70, 114, 105));

        using MagickImage? result = await TriFoldCorrector.CorrectTriFoldAsync(source,
            new(10, 9), new(50, 9), new(14, 21), new(50, 21),
            new(12, 35), new(52, 35), new(16, 53), new(54, 53), scaleFactor: 2);

        Assert.IsNotNull(result);
        Assert.AreEqual(80u, result.Width);
        Assert.AreEqual(88u, result.Height);
        AssertPixel(result, 10, 12, MagickColors.Red);
        AssertPixel(result, 40, 38, MagickColors.Lime);
        AssertPixel(result, 70, 70, MagickColors.Blue);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UnWarpStraightensACurvedBoundaryWithoutMovingPixelsOutsideALocalPatch(bool local)
    {
        using var scratch = new TestDirectory();
        string source = scratch.File("curved.png");
        WriteRaster(source, 160, 128, new Drawables()
            .FillColor(MagickColors.Blue).Rectangle(4, 4, 14, 14)
            .FillColor(MagickColors.Red).Rectangle(72, 42, 88, 52));
        Point tl = new(20, 20), tr = new(140, 20), bl = new(20, 100), br = new(140, 100);
        Point top = new(80, 40), right = new(140, 60), bottom = new(80, 100), left = new(20, 60);

        using MagickImage? result = local
            ? await UnWarpCorrector.CorrectUnWarpLocalAsync(source, tl, tr, bl, br, top, right, bottom, left, 1)
            : await UnWarpCorrector.CorrectUnWarpAsync(source, tl, tr, bl, br, top, right, bottom, left, 1);

        Assert.IsNotNull(result);
        Assert.AreEqual(local ? 160u : 120u, result.Width);
        Assert.AreEqual(local ? 128u : 80u, result.Height);
        AssertPixel(result, local ? 80 : 60, local ? 28 : 8, MagickColors.Red);
        if (local)
        {
            AssertPixel(result, 9, 9, MagickColors.Blue);
            AssertPixel(result, 80, 47, MagickColors.Black);
        }
    }

    [TestMethod]
    public async Task UnWarpRejectsCollapsedCornersWithoutDecodingTheImage()
    {
        Point tl = new(10, 10), tr = new(14, 10), bl = new(10, 13), br = new(14, 13);
        Assert.IsNull(await UnWarpCorrector.CorrectUnWarpAsync("", tl, tr, bl, br,
            new(12, 10), new(14, 12), new(12, 13), new(10, 12), 1));
        Assert.IsNull(await UnWarpCorrector.CorrectUnWarpLocalAsync("", tl, tr, bl, br,
            new(12, 10), new(14, 12), new(12, 13), new(10, 12), 1));
    }

    [TestMethod]
    public async Task EdgeCorrectionMovesAnInsetBoundaryToTheImageEdge()
    {
        using var scratch = new TestDirectory();
        string source = scratch.File("edges.png");
        WriteRaster(source, 160, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(65, 13, 95, 30)
            .FillColor(MagickColors.Blue).Rectangle(65, 105, 95, 122));

        using MagickImage? result = await EdgeCorrectionHelper.CorrectEdgesAsync(source,
            [new(80, 20), new(80, 117), new(7, 64), new(151, 64), new(40, 8), new(120, 8)], 160, 128, 1);

        Assert.IsNotNull(result);
        Assert.AreEqual(160u, result.Width);
        Assert.AreEqual(128u, result.Height);
        AssertPixel(result, 80, 4, MagickColors.Red, tolerance: 0.15);
        AssertPixel(result, 80, 126, MagickColors.Blue, tolerance: 0.15);
    }

    [TestMethod]
    public void EdgeExtensionFillsAllSidesAndCornersWithoutChangingTheQ16SourcePixels()
    {
        var background = new MagickColor(12345, 34567, 56789, 23456);
        using var image = new MagickImage(background, 13, 8);
        ushort[] landmark = [54321, 12345, 41837, 0];
        image.ImportPixels(landmark, new PixelImportSettings(6, 4, 1, 1, StorageType.Quantum, PixelMapping.RGBA));
        ushort[] original;
        using (var pixels = image.GetPixelsUnsafe())
            original = pixels.ToShortArray(PixelMapping.RGBA)!;

        EdgeExtensionHelper.Extend(image, new EdgeExtension(4, 3, 6, 5));

        using var persisted = new MagickImage(image.ToByteArray(MagickFormat.Png));
        Assert.AreEqual((23u, 16u), (persisted.Width, persisted.Height));
        using (var pixels = persisted.GetPixelsUnsafe())
            CollectionAssert.AreEqual(original, pixels.ToShortArray(4, 3, 13, 8, PixelMapping.RGBA));
        foreach (var (x, y) in new[] { (0, 0), (22, 0), (0, 15), (22, 15), (0, 7), (22, 7), (10, 0), (10, 15) })
            AssertPixel(persisted, x, y, background, tolerance: 1d / ushort.MaxValue);
    }

    [TestMethod]
    public void EdgeExtensionContinuesASmoothBackgroundGradientInsteadOfRepeatingTheEdge()
    {
        const int width = 24;
        const int height = 72;
        using var image = new MagickImage(MagickColors.Black, width, height);
        var ramp = new ushort[width * height * 3];
        for (int y = 0; y < height; y++)
            Array.Fill(ramp, (ushort)(42000 - y * 500), y * width * 3, width * 3);
        image.ImportPixels(ramp, new PixelImportSettings(width, height, StorageType.Quantum, PixelMapping.RGB));

        EdgeExtensionHelper.Extend(image, new EdgeExtension(0, 16, 0, 0));

        using var pixels = image.GetPixels();
        var edge = pixels.GetPixel(12, 16).ToColor()!;
        var seam = pixels.GetPixel(12, 15).ToColor()!;
        var outer = pixels.GetPixel(12, 0).ToColor()!;
        Assert.AreEqual((24u, 88u), (image.Width, image.Height));
        Assert.AreEqual(edge.R, seam.R);
        Assert.IsGreaterThan(edge.R, outer.R, "The new background should keep getting lighter past the top edge.");
        Assert.AreEqual(ushort.MaxValue, edge.A);
        Assert.AreEqual(ushort.MaxValue, outer.A);
    }

    [TestMethod]
    [DataRow(40, 4, "Top", 40, 0)]
    [DataRow(96, 35, "Right", 100, 35)]
    [DataRow(65, 76, "Bottom", 65, 80)]
    [DataRow(5, 35, "Left", 0, 35)]
    public void EdgeFeedbackProjectsPerpendicularlyOntoTheNearestEdge(
        int x, int y, string expectedEdge, int expectedX, int expectedY)
    {
        var (edge, snapped) = EdgeCorrectionHelper.GetEdgeSnapInfo(new(x, y), 100, 80);

        Assert.AreEqual(expectedEdge, edge);
        Assert.AreEqual(new Point(expectedX, expectedY), snapped);
    }

    [TestMethod]
    public async Task GridStraightenRemovesAShearAtHalfScale()
    {
        using var scratch = new TestDirectory();
        string source = scratch.File("sheared.png");
        WriteRaster(source, 160, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(62, 59, 70, 69)
            .FillColor(MagickColors.Blue).Rectangle(91, 91, 101, 101));
        List<Point> displaced = [.. GridStraightenHelper.GenerateRegularGrid(80, 64, 4, 4)
            .Select(point => new Point(point.X + point.Y / 4, point.Y))];

        using MagickImage? result = await GridStraightenHelper.StraightenAsync(source, displaced, 4, 4, 80, 64, 2);

        Assert.IsNotNull(result);
        Assert.AreEqual(160u, result.Width);
        Assert.AreEqual(128u, result.Height);
        AssertPixel(result, 50, 64, MagickColors.Red);
        AssertPixel(result, 72, 96, MagickColors.Blue);
        AssertPixel(result, 66, 64, MagickColors.Black);
    }

    [TestMethod]
    public async Task IncompleteStraighteningInputsDoNotApplyAChange()
    {
        Assert.IsNull(await EdgeCorrectionHelper.CorrectEdgesAsync("", [], 160, 128, 1));
        Assert.IsNull(await GridStraightenHelper.StraightenAsync("", [new(0, 0)], 4, 4, 160, 128, 1));
    }

    [TestMethod]
    public void ShapeDetectionFindsAndRanksTheLargerDocumentOutline()
    {
        using var scratch = new TestDirectory();
        string source = scratch.File("documents.png");
        WriteRaster(source, 240, 160, new Drawables()
            .FillColor(MagickColors.White).Rectangle(18, 25, 126, 138).Rectangle(170, 55, 224, 105),
            new MagickColor("#102018"));

        var found = QuadrilateralDetector.DetectQuadrilateralsWithDimensions(source, minArea: 0.025, maxResults: 1);

        Assert.AreEqual(240d, found.ImageWidth);
        Assert.AreEqual(160d, found.ImageHeight);
        Assert.HasCount(1, found.Quadrilaterals);
        var paper = found.Quadrilaterals.Single();
        AssertCorner(new(18, 25), paper.TopLeft);
        AssertCorner(new(126, 25), paper.TopRight);
        AssertCorner(new(126, 138), paper.BottomRight);
        AssertCorner(new(18, 138), paper.BottomLeft);
        Assert.IsGreaterThan(0, paper.Confidence);
    }

    private static void AssertCorner(Point expected, Point actual)
    {
        Assert.AreEqual(expected.X, actual.X, 4, "Corner X");
        Assert.AreEqual(expected.Y, actual.Y, 4, "Corner Y");
    }

}
