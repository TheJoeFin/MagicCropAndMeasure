using MagickCrop.Helpers;
using MagickCrop.Models;
using System.Windows;

namespace MagickCrop.Tests;

[TestClass]
public sealed class AspectRatioEstimatorTests
{
    internal static readonly Size Frame = new(4000, 3000);

    [TestMethod]
    [DataRow(8.5, 11, 30, 12, 0, 3000)]
    [DataRow(8.5, 11, 25, 20, 10, 3000)]
    [DataRow(11.69, 8.27, -35, 15, -8, 2400)]
    [DataRow(16, 9, 20, -30, 4, 6000)]
    [DataRow(5, 5, 40, 10, 30, 3000)]
    [DataRow(2.61, 6.14, 15, 35, 0, 3000)]
    public void RecoversTheShapeOfARectanglePhotographedAtAnAngle(
        double width, double height, double tiltX, double tiltY, double roll, double focal)
    {
        Point[] corners = Photograph(width, height, tiltX, tiltY, roll, focal);

        double? estimate = AspectRatioEstimator.EstimateHeightOverWidth(corners, Frame);

        Assert.IsNotNull(estimate);
        Assert.AreEqual(height / width, estimate.Value, height / width * 0.01,
            "An exact photograph should give back the real shape, not the shape of the outline.");
    }

    [TestMethod]
    [DataRow(30, 3000, 0.04)]
    [DataRow(-40, 3000, 0.04)]
    // A lens a quarter wider than assumed: the one-way tilt cannot reveal it, so the error is inherent.
    [DataRow(30, 2400, 0.10)]
    public void APageTiltedOnlyTowardTheCameraAssumesAPhoneLens(double tilt, double focal, double tolerance)
    {
        // The top and bottom edges stay parallel, so the photo alone does not fix the focal length.
        Point[] corners = Photograph(8.5, 11, tilt, 0, 0, focal);

        double? estimate = AspectRatioEstimator.EstimateHeightOverWidth(corners, Frame);

        Assert.IsNotNull(estimate);
        Assert.AreEqual(11 / 8.5, estimate.Value, 11 / 8.5 * tolerance);
        double outline = ((corners[3] - corners[0]).Length + (corners[2] - corners[1]).Length)
            / ((corners[1] - corners[0]).Length + (corners[2] - corners[3]).Length);
        Assert.IsTrue(Math.Abs(estimate.Value - (11 / 8.5)) < Math.Abs(outline - (11 / 8.5)),
            "The estimate should undo foreshortening, not repeat the outline's proportions.");
    }

    [TestMethod]
    public void AStraightOnViewWithClickNoiseStaysCloseToTheRealShape()
    {
        var random = new Random(7);
        foreach (double tilt in new[] { 0.0, 1.5, 4 })
        {
            for (int trial = 0; trial < 25; trial++)
            {
                Point[] corners = Photograph(8.5, 11, tilt, tilt / 2, 2, 3000)
                    .Select(point => new Point(point.X + random.NextDouble() * 6 - 3, point.Y + random.NextDouble() * 6 - 3))
                    .ToArray();

                double? estimate = AspectRatioEstimator.EstimateHeightOverWidth(corners, Frame);

                Assert.IsNotNull(estimate);
                Assert.AreEqual(11 / 8.5, estimate.Value, 11 / 8.5 * 0.03, $"tilt {tilt}, trial {trial}");
            }
        }
    }

    [TestMethod]
    public void AnOffCentreCropStillLandsNearTheRealShape()
    {
        // The photo was cropped before correction, so the lens centre is no longer the middle of the image.
        Point[] corners = Photograph(8.5, 11, 25, 10, 5, 3000, shiftX: 3, shiftY: -2);
        var cropOrigin = new Vector(600, 300);
        Point[] cropped = corners.Select(point => point - cropOrigin).ToArray();

        double? estimate = AspectRatioEstimator.EstimateHeightOverWidth(cropped, new Size(2800, 2400));

        Assert.IsNotNull(estimate);
        Assert.AreEqual(11 / 8.5, estimate.Value, 11 / 8.5 * 0.08);
    }

    [TestMethod]
    public void AParallelogramUsesItsSideLengths()
    {
        Point[] corners = [new(100, 100), new(500, 140), new(500, 740), new(100, 700)];

        double? estimate = AspectRatioEstimator.EstimateHeightOverWidth(corners, Frame);

        double top = (corners[1] - corners[0]).Length;
        Assert.AreEqual(600 / top, estimate!.Value, 0.001);
    }

    [TestMethod]
    public void CornersThatDoNotOutlineARegionHaveNoEstimate()
    {
        Point[] crossed = [new(100, 100), new(500, 700), new(500, 100), new(100, 700)];
        Point[] flat = [new(100, 100), new(300, 100), new(500, 100), new(700, 100)];

        Assert.IsNull(AspectRatioEstimator.EstimateHeightOverWidth(crossed, Frame));
        Assert.IsNull(AspectRatioEstimator.EstimateHeightOverWidth(flat, Frame));
        Assert.IsNull(AspectRatioEstimator.EstimateHeightOverWidth([new(0, 0), new(1, 1)], Frame));
        Assert.IsNull(AspectRatioEstimator.EstimateHeightOverWidth(Photograph(8.5, 11, 20, 0, 0, 3000), new Size(0, 10)));
    }

    [TestMethod]
    public void TheRegionsPaperWinsOverASlightlyCloserSize()
    {
        List<AspectRatioItem> standard = AspectRatioItem.GetStandardAspectRatios();

        // Between Letter (1.29) and A4 (1.41), a little closer to A4.
        Assert.AreEqual("letter", Family(AspectRatioEstimator.SuggestMatch(1.36, standard, [], regionUsesLetter: true)));
        Assert.AreEqual("a4", Family(AspectRatioEstimator.SuggestMatch(1.36, standard, [], regionUsesLetter: false)));
    }

    [TestMethod]
    public void ARealA4PageIsStillSuggestedAsA4InALetterRegion()
    {
        List<AspectRatioItem> standard = AspectRatioItem.GetStandardAspectRatios();

        Assert.AreEqual("a4", Family(AspectRatioEstimator.SuggestMatch(297.0 / 210, standard, [], regionUsesLetter: true)));
        Assert.AreEqual("a4", Family(AspectRatioEstimator.SuggestMatch(1.40, standard, [], regionUsesLetter: true)));
    }

    [TestMethod]
    public void RecentChoicesOutweighTheRegion()
    {
        List<AspectRatioItem> standard = AspectRatioItem.GetStandardAspectRatios();

        Assert.AreEqual("letter", Family(AspectRatioEstimator.SuggestMatch(
            1.36, standard, ["letter-landscape"], regionUsesLetter: false)),
            "Someone who works in Letter is offered Letter, whichever orientation they used last.");
        Assert.AreEqual("a4", Family(AspectRatioEstimator.SuggestMatch(
            1.37, standard, ["a4-portrait"], regionUsesLetter: true)));
    }

    [TestMethod]
    public void PrintBoardAndCardSizesAreOfferedOnlyToThoseWhoUseThem()
    {
        // 3:2 is a 35 mm photo, a 4 × 6 print and a 2 × 3 ft board. With cropping on, each sets a different scale.
        List<AspectRatioItem> standard = AspectRatioItem.GetStandardAspectRatios(regionUsesLetter: true);

        Assert.AreEqual("photo-3x2", Family(AspectRatioEstimator.SuggestMatch(1.5, standard, [], true)),
            "Without a history, a plain ratio is the guess that cannot set a wrong scale.");
        Assert.AreEqual("board-4x6", Family(AspectRatioEstimator.SuggestMatch(1.5, standard, ["board-4x6-landscape"], true)));
        Assert.AreEqual("print-4x6", Family(AspectRatioEstimator.SuggestMatch(1.51, standard, ["print-5x7-portrait"], true)),
            "Using one print size makes the other print sizes candidates too.");
        Assert.AreEqual("a4", Family(AspectRatioEstimator.SuggestMatch(297.0 / 210, standard, [], true)),
            "A3 and A5 share A4's shape; the more common A4 comes first.");
        Assert.IsNull(AspectRatioEstimator.SuggestMatch(2.0, standard, [], true), "A 4 × 8 ft board is not guessed unprompted.");
    }

    [TestMethod]
    public void SavedRatiosAreCandidatesAndDistantShapesAreNotForced()
    {
        AspectRatioItem card = AspectRatioItem.CreateCustom("Artifact card", 86, 54, "mm");
        List<AspectRatioItem> candidates = [.. AspectRatioItem.GetStandardAspectRatios(), card];

        Assert.AreEqual(card.Id, AspectRatioEstimator.SuggestMatch(54.0 / 86 * 1.01, candidates, [], true)?.Id);
        Assert.IsNull(AspectRatioEstimator.SuggestMatch(2.0, candidates, [], true), "Nothing listed is within reach of 1:2.");
        Assert.AreNotEqual(AspectRatio.Original,
            AspectRatioEstimator.SuggestMatch(1, [.. candidates.Where(item => item.Id != "square")], [], true)?.AspectRatioEnum,
            "The photo's own frame is not a candidate for the outline's shape.");
    }

    [TestMethod]
    public void OrientingAStandardSizeKeepsAnIdThatResolves()
    {
        List<AspectRatioItem> standard = AspectRatioItem.GetStandardAspectRatios();
        AspectRatioItem letterPortrait = standard.Single(item => item.Id == "letter-portrait");

        AspectRatioItem landscape = AspectRatioCatalog.Oriented(letterPortrait, portrait: false, standard);
        Assert.AreEqual("letter-landscape", landscape.Id);
        Assert.AreSame(letterPortrait, AspectRatioCatalog.Oriented(letterPortrait, portrait: true, standard));

        AspectRatioItem card = AspectRatioItem.CreateCustom("Card", 86, 54, "mm");
        AspectRatioItem standing = AspectRatioCatalog.Oriented(card, portrait: true, standard);
        Assert.AreEqual(card.Id, standing.Id);
        Assert.AreEqual((54.0, 86.0, 86.0 / 54), (standing.RealWorldWidth!.Value, standing.RealWorldHeight!.Value, standing.RatioValue));
        Assert.AreEqual("54 × 86 mm", AspectRatioCatalog.Dimensions(standing));

        AspectRatioItem plain = AspectRatioItem.CreateCustom("Plain", 4, 3);
        Assert.AreEqual("3:4", AspectRatioCatalog.Dimensions(AspectRatioCatalog.Oriented(plain, portrait: true, standard)));

        AspectRatioItem original = standard.Single(item => item.Id == "original");
        Assert.AreSame(original, AspectRatioCatalog.Oriented(original, portrait: false, standard));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void EveryStandardRatioBelongsToOneListedSize(bool regionUsesLetter)
    {
        List<AspectRatioItem> standard = AspectRatioItem.GetStandardAspectRatios(regionUsesLetter);

        foreach (AspectRatioItem item in standard)
            Assert.IsNotNull(AspectRatioCatalog.FamilyOf(item.Id), item.Id);
        foreach (AspectRatioFamily family in AspectRatioCatalog.Families.Where(family => family.IsListed(regionUsesLetter)))
        {
            AspectRatioItem portrait = standard.Single(item => item.Id == family.PortraitId);
            AspectRatioItem landscape = standard.Single(item => item.Id == family.LandscapeId);
            if (family.HasOrientation)
                Assert.IsTrue(portrait.RatioValue > 1 && landscape.RatioValue < 1, family.Key);
        }

        Assert.IsTrue(AspectRatioCatalog.RegionUsesLetter("us") && AspectRatioCatalog.RegionUsesLetter("CA"));
        Assert.IsFalse(AspectRatioCatalog.RegionUsesLetter("GB") || AspectRatioCatalog.RegionUsesLetter(null));
    }

    private static string? Family(AspectRatioItem? item) => item is null ? null : AspectRatioCatalog.FamilyKey(item.Id);

    /// <summary>
    /// The image corners (top-left, top-right, bottom-right, bottom-left) of a width × height rectangle
    /// rolled, then tilted about the horizontal and vertical axes (degrees), seen by a pinhole camera of the
    /// given focal length (pixels) centred on <see cref="Frame"/>.
    /// </summary>
    internal static Point[] Photograph(double width, double height, double tiltX, double tiltY, double roll,
        double focal, double shiftX = 0, double shiftY = 0)
    {
        double ax = tiltX * Math.PI / 180, ay = tiltY * Math.PI / 180, az = roll * Math.PI / 180;
        double distance = 2.2 * Math.Max(width, height);
        (double X, double Y)[] plane =
            [(-width / 2, -height / 2), (width / 2, -height / 2), (width / 2, height / 2), (-width / 2, height / 2)];

        return plane.Select(corner =>
        {
            double x = (corner.X * Math.Cos(az)) - (corner.Y * Math.Sin(az));
            double y = (corner.X * Math.Sin(az)) + (corner.Y * Math.Cos(az));
            double z = 0;
            (y, z) = ((y * Math.Cos(ax)) - (z * Math.Sin(ax)), (y * Math.Sin(ax)) + (z * Math.Cos(ax)));
            (x, z) = ((x * Math.Cos(ay)) + (z * Math.Sin(ay)), (-x * Math.Sin(ay)) + (z * Math.Cos(ay)));
            x += shiftX * width / 10;
            y += shiftY * height / 10;
            z += distance;
            return new Point((focal * x / z) + (Frame.Width / 2), (focal * y / z) + (Frame.Height / 2));
        }).ToArray();
    }
}
