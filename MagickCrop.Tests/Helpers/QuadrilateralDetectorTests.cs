using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Helpers;
using System.IO;
using System.Windows;
using static MagickCrop.Tests.TestRaster;
using DetectedQuadrilateral = MagickCrop.Helpers.QuadrilateralDetector.DetectedQuadrilateral;

namespace MagickCrop.Tests.Helpers;

/// <summary>
/// Photos the single-pass detector gave up on: each draws a page that one edge or threshold setting
/// misses, and expects it ranked first with its corners where its straight sides meet.
/// </summary>
[TestClass]
public class QuadrilateralDetectorTests
{
    private static readonly MagickColor Paper = new("#f2f2ee");
    private static readonly MagickColor Desk = new("#3a2618");
    private static readonly Point[] Sheet = [new(80, 50), new(330, 65), new(350, 255), new(60, 265)];

    [TestMethod]
    public void TheSamplePhotoOffersItsLetterFirst()
    {
        // The photo behind the app's Sample action. Corners were read by eye from the full image,
        // to within about five pixels.
        string path = Path.Combine(AppContext.BaseDirectory, "Images", "LetterPaperTest.jpg");
        Point[] letter = [new(801, 304), new(2406, 238), new(2753, 1409), new(701, 1563)];

        AssertBest(path, letter, tolerance: 14);
    }

    [TestMethod]
    public void ARoundedCornerIsPlacedWhereTheStraightSidesMeet()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("rounded.png");
        WriteRaster(path, 400, 300, new Drawables().Translation(200, 150).Rotation(6).FillColor(Paper)
            .RoundRectangle(-140, -100, 140, 100, 70, 70), Desk);

        AssertBest(path, RotatedRect(200, 150, 140, 100, 6));
    }

    [TestMethod]
    public void AFoldedCornerIsRestoredFromItsSides()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("dog-ear.png");
        Point tr = Sheet[1];
        Point[] folded = [Sheet[0], tr + (Sheet[0] - tr) * 0.2, tr + (Sheet[2] - tr) * 0.25, Sheet[2], Sheet[3]];
        WriteRaster(path, 400, 300, Polygon(folded, Paper), Desk);

        AssertBest(path, Sheet);
    }

    [TestMethod]
    public void AThumbOverAnEdgeDoesNotHideThePage()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("thumb.png");
        var skin = new MagickColor("#b07a5a");
        WriteRaster(path, 400, 300, Polygon(Sheet, Paper)
            .FillColor(skin).Ellipse(200, 262, 25, 45, 0, 360)
            .FillColor(skin).Ellipse(342, 160, 40, 20, 0, 360), Desk);

        AssertBest(path, Sheet);
    }

    [TestMethod]
    public void AFaintPageOnAPaleDeskIsFound()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("faint.png");
        WriteRaster(path, 400, 300, Polygon(Sheet, new MagickColor("#dadada")), new MagickColor("#cdcdcd"));

        AssertBest(path, Sheet);
    }

    [TestMethod]
    public void APageThatDiffersOnlyInColourIsFound()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("colour.png");
        // Both are about 178 in brightness; only the desk's colour sets the page apart.
        WriteRaster(path, 400, 300, Polygon(Sheet, new MagickColor("#b4b4b4")), new MagickColor("#c8b07c"));

        AssertBest(path, Sheet, tolerance: 4);
    }

    [TestMethod]
    public void AGrayscaleScanIsDetected()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("gray.png");
        using (var image = new MagickImage(Desk, 400, 300))
        {
            Polygon(Sheet, Paper).Draw(image);
            image.ColorType = ColorType.Grayscale;
            image.Depth = 8;
            image.Write(path, MagickFormat.Png);
        }

        AssertBest(path, Sheet);
    }

    [TestMethod]
    public void APageCutOffByTheFrameKeepsItsCornerOutsideThePhoto()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("cut-off.png");
        Point[] page = [new(80, 50), new(330, 40), new(414, 262), new(60, 270)];
        WriteRaster(path, 400, 300, Polygon(page, Paper), Desk);

        DetectedQuadrilateral best = AssertBest(path, page, tolerance: 4);
        Assert.IsGreaterThan(399d, best.BottomRight.X, "The corner beyond the right edge stays where the sides meet.");
    }

    [TestMethod]
    public void ATurnedPageIsLabelledClockwiseFromTheTopLeft()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("turned.png");
        WriteRaster(path, 400, 300, new Drawables().Translation(200, 150).Rotation(40).FillColor(Paper)
            .Rectangle(-110, -80, 110, 80), Desk);

        DetectedQuadrilateral best = AssertBest(path, RotatedRect(200, 150, 110, 80, 40));
        Assert.IsGreaterThan(0, SignedArea(best), "Corners run clockwise on screen.");
    }

    [TestMethod]
    public void CornersTiedForTopLeftStillMakeAnOutlineNotABowTie()
    {
        // A square turned 45° has two corners with the same x+y and two with the same x−y. Labelling
        // by those sums alone put two neighbouring corners at opposite ends of the outline.
        var diamond = new DetectedQuadrilateral([new(10, 0), new(0, 10), new(-10, 0), new(0, -10)], 200, 1);

        Assert.AreEqual(new Point(0, -10), diamond.TopLeft);
        Assert.AreEqual(new Point(10, 0), diamond.TopRight);
        Assert.AreEqual(new Point(0, 10), diamond.BottomRight);
        Assert.AreEqual(new Point(-10, 0), diamond.BottomLeft);
    }

    [TestMethod]
    public void EveryCardOnATableIsOfferedWithoutRepeats()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("cards.png");
        Rect[] cards = [new(30, 30, 120, 80), new(200, 40, 90, 120), new(350, 30, 200, 110),
            new(40, 200, 150, 150), new(250, 230, 100, 70), new(420, 220, 140, 150)];
        var drawing = new Drawables();
        foreach (Rect card in cards)
            drawing.FillColor(Paper).Rectangle(card.Left, card.Top, card.Right, card.Bottom);
        WriteRaster(path, 600, 400, drawing, Desk);

        var all = QuadrilateralDetector.DetectQuadrilateralsWithDimensions(path, minArea: 0.01, maxResults: 10).Quadrilaterals;
        foreach (Rect card in cards)
        {
            Point[] expected = [card.TopLeft, card.TopRight, card.BottomRight, card.BottomLeft];
            Assert.IsTrue(all.Any(q => CornerError(q, expected) <= 3), $"The card at {card} should be offered.");
        }
        for (int i = 0; i < all.Count; i++)
        {
            for (int j = i + 1; j < all.Count; j++)
                Assert.IsGreaterThan(8d, CornerError(all[i], Corners(all[j])), $"Candidates {i} and {j} are the same shape.");
        }

        Assert.HasCount(3, QuadrilateralDetector.DetectQuadrilateralsWithDimensions(path, minArea: 0.01, maxResults: 3).Quadrilaterals);
    }

    [TestMethod]
    public void AnImageWithNoShapeOffersNothing()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("blank.png");
        WriteRaster(path, 300, 200, new Drawables(), new MagickColor("#808080"));

        Assert.IsEmpty(QuadrilateralDetector.DetectQuadrilateralsWithDimensions(path, minArea: 0.01, maxResults: 10).Quadrilaterals);
    }

    [TestMethod]
    public void AnImageInAFolderWithANonAsciiNameIsRead()
    {
        using var scratch = new TestDirectory();
        string folder = Directory.CreateDirectory(scratch.File("Fotos ü 写真")).FullName;
        string path = Path.Combine(folder, "página.png");
        WriteRaster(path, 400, 300, Polygon(Sheet, Paper), Desk);

        AssertBest(path, Sheet);
    }

    private static DetectedQuadrilateral AssertBest(string path, Point[] expected, double tolerance = 2.5)
    {
        var found = QuadrilateralDetector.DetectQuadrilateralsWithDimensions(path, minArea: 0.01, maxResults: 10);
        Assert.IsNotEmpty(found.Quadrilaterals, "Nothing was detected.");
        DetectedQuadrilateral best = found.Quadrilaterals[0];
        Point[] actual = Corners(best);
        string[] names = ["TopLeft", "TopRight", "BottomRight", "BottomLeft"];
        for (int i = 0; i < 4; i++)
        {
            Assert.AreEqual(expected[i].X, actual[i].X, tolerance, $"{names[i]} X; found {string.Join(" ", actual)}");
            Assert.AreEqual(expected[i].Y, actual[i].Y, tolerance, $"{names[i]} Y; found {string.Join(" ", actual)}");
        }
        return best;
    }

    private static Point[] Corners(DetectedQuadrilateral q) => [q.TopLeft, q.TopRight, q.BottomRight, q.BottomLeft];

    private static double CornerError(DetectedQuadrilateral q, Point[] expected) =>
        Corners(q).Zip(expected, (a, b) => (a - b).Length).Max();

    private static double SignedArea(DetectedQuadrilateral q)
    {
        Point[] p = Corners(q);
        double twice = 0;
        for (int i = 0; i < 4; i++)
            twice += (p[i].X * p[(i + 1) % 4].Y) - (p[(i + 1) % 4].X * p[i].Y);
        return twice / 2;
    }

    private static IDrawables<ushort> Polygon(Point[] corners, MagickColor fill) =>
        new Drawables().FillColor(fill).Polygon(corners.Select(p => new PointD(p.X, p.Y)));

    /// <summary>Corners of a rectangle turned clockwise on screen, starting from its top-left.</summary>
    private static Point[] RotatedRect(double cx, double cy, double halfWidth, double halfHeight, double degrees)
    {
        double a = degrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        return [.. new[] { (-halfWidth, -halfHeight), (halfWidth, -halfHeight), (halfWidth, halfHeight), (-halfWidth, halfHeight) }
            .Select(p => new Point(cx + (p.Item1 * cos) - (p.Item2 * sin), cy + (p.Item1 * sin) + (p.Item2 * cos)))];
    }
}
