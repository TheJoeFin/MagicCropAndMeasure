using ImageMagick;
using MagickCrop.Helpers;
using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class V1PackageFixtureTests
{
    private static readonly string FixtureDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
    private const string CalibratedFixture = "calibration-v1.mcm";

    [TestMethod]
    public void CalibratedPackageKeepsBitmapAndGridDimensionsSeparate()
    {
        InScratchDirectory(_ =>
        {
            string path = GetFixture(CalibratedFixture);
            AssertArchiveMembers(path);
            MagickCropMeasurementPackage package = LoadPackage(path);
            Assert.AreEqual(1, package.Metadata.FormatVersion);
            Assert.AreEqual(new Size(320, 240), package.Metadata.OriginalImageSize);
            Assert.AreEqual(new Size(497, 257), package.Metadata.CurrentImageSize);
            Assert.AreEqual(Stretch.Fill, package.Metadata.ImageStretch);
            CollectionAssert.AreEqual(File.ReadAllBytes(GetFixture("calibration-resized.png")), File.ReadAllBytes(package.ImagePath!));

            var source = new MagickImageInfo(GetFixture("calibration-source.png"));
            Assert.AreEqual((320u, 240u), (source.Width, source.Height));
            using var image = new MagickImage(package.ImagePath!);
            Assert.AreEqual(MagickFormat.Png, image.Format);
            Assert.AreEqual((640u, 360u), (image.Width, image.Height));
            using var pixels = image.GetPixels();
            var marker = new MagickColor("#4682B4");
            foreach (var (x, y) in new[] { (80, 60), (240, 60), (400, 60), (480, 180) })
                Assert.AreEqual(marker, pixels.GetPixel(x, y).ToColor(), $"Chart landmark ({x}, {y}).");
        });
    }

    [STATestMethod]
    public void CalibratedPackageRoundTripPreservesConstructionAndBothAnnotationLayers()
    {
        InScratchDirectory(scratch =>
        {
            var source = LoadPackage(GetFixture(CalibratedFixture));
            AssertCalibratedOverlays(source.Measurements);

            string roundTrip = Path.Combine(scratch, "round-trip.mcm");
            Assert.IsTrue(source.SaveToFileAsync(roundTrip));
            AssertArchiveMembers(roundTrip);

            var reloaded = LoadPackage(roundTrip);
            Assert.AreEqual(source.Metadata.CurrentImageSize, reloaded.Metadata.CurrentImageSize);
            Assert.AreEqual(source.Metadata.ImageStretch, reloaded.Metadata.ImageStretch);
            CollectionAssert.AreEqual(File.ReadAllBytes(source.ImagePath!), File.ReadAllBytes(reloaded.ImagePath!));
            AssertCalibratedOverlays(reloaded.Measurements);
        });
    }

    [TestMethod]
    public void SparseLegacyPackageLoadsWithoutLayoutMetadataOrNewerOverlays()
    {
        InScratchDirectory(_ =>
        {
            string path = GetFixture("legacy-defaults.mcm");
            AssertArchiveMembers(path);
            var package = LoadPackage(path);
            var image = new MagickImageInfo(package.ImagePath!);
            Assert.AreEqual(MagickFormat.Jpeg, image.Format);
            Assert.AreEqual((320u, 240u), (image.Width, image.Height));
            Assert.IsNull(package.Metadata.ProjectId);
            Assert.AreEqual(new Size(0, 0), package.Metadata.CurrentImageSize);
            Assert.AreEqual(Stretch.Uniform, package.Metadata.ImageStretch);
            Assert.AreEqual(1.0, package.Measurements.GlobalScaleFactor);
            Assert.AreEqual("pixels", package.Measurements.GlobalUnits);
            var distance = package.Measurements.DistanceMeasurements.Single();
            Assert.AreEqual(new Point(40, 40), distance.StartPosition);
            Assert.AreEqual(new Point(120, 40), distance.EndPosition);
            Assert.AreEqual(80.0, GeometryMathHelper.Distance(distance.StartPosition, distance.EndPosition) * distance.ScaleFactor);
            Assert.AreEqual("pixels", distance.Units);
            Assert.AreEqual("#0066FF", distance.StrokeColor);
            Assert.IsEmpty(package.Measurements.Constructions);
            Assert.IsEmpty(package.Measurements.InkStrokes);
            Assert.IsEmpty(package.Measurements.MarkupShapes);
            Assert.IsEmpty(package.Measurements.MarkupTexts);
            Assert.IsEmpty(package.Measurements.MarkupStrokes);
        });
    }

    private static void AssertCalibratedOverlays(MeasurementCollection overlays)
    {
        Assert.AreEqual(0.25, overlays.GlobalScaleFactor);
        Assert.AreEqual("mm", overlays.GlobalUnits);
        Assert.HasCount(2, overlays.DistanceMeasurements);
        AssertDistance(overlays.DistanceMeasurements[0], new Point(60, 40), new Point(180, 40), 30);
        AssertDistance(overlays.DistanceMeasurements[1], new Point(300, 40), new Point(360, 120), 25);

        var rectangle = overlays.RectangleMeasurements.Single();
        Assert.AreEqual(new Point(60, 80), rectangle.TopLeft);
        Assert.AreEqual(new Point(150, 120), rectangle.BottomRight);
        Assert.AreEqual(0.25, rectangle.ScaleFactor);
        Assert.AreEqual("mm", rectangle.Units);

        var construction = overlays.Constructions.Single();
        var points = construction.Points.ToDictionary(point => point.Id, point => point.Position);
        CollectionAssert.AreEquivalent(new Point[] { new(210, 110), new(270, 110), new(210, 190) }, points.Values.ToArray());
        var lines = construction.Lines.Select(line => (line.Id, points[line.StartPointId], points[line.EndPointId])).ToArray();
        var face = ConstructionFaceSolver.SolveFaces(lines, new Rect(0, 0, 480, 240)).Single();
        Assert.AreEqual(60.0, GeometryMathHelper.PolygonPerimeter(face.Ring, isClosed: true) * construction.ScaleFactor, 1e-8);
        Assert.AreEqual(150.0, GeometryMathHelper.PolygonArea(face.Ring) * Math.Pow(construction.ScaleFactor, 2), 1e-8);

        var ink = StrokeDto.ConvertDtoToStroke(overlays.InkStrokes.Single());
        CollectionAssert.AreEqual(new Point[] { new(60, 170), new(90, 210), new(120, 210) },
            ink.StylusPoints.Select(p => new Point(p.X, p.Y)).ToArray());
        Assert.AreEqual(Color.FromRgb(153, 0, 153), ink.DrawingAttributes.Color);
        var label = overlays.StrokeInfos.Single();
        Assert.AreEqual((80.0, 20.0, "mm", 126.0, 207.0),
            (label.PixelLength, label.ScaledLength, label.Units, label.DisplayPositionX, label.DisplayPositionY));

        var shape = overlays.MarkupShapes.Single();
        Assert.AreEqual(MarkupShapeType.Rectangle, shape.ShapeType);
        Assert.AreEqual(new Point(330, 148), shape.Point1);
        Assert.AreEqual(new Point(435, 201), shape.Point2);
        var text = overlays.MarkupTexts.Single();
        Assert.AreEqual(("Markup V1", 330.0, 126.0), (text.Text, text.PositionX, text.PositionY));
        var highlighter = overlays.MarkupStrokes.Single().ToStroke();
        Assert.IsTrue(highlighter.DrawingAttributes.IsHighlighter);
        Assert.AreEqual(Color.FromRgb(255, 210, 0), highlighter.DrawingAttributes.Color);
        CollectionAssert.AreEqual(new Point[] { new(331, 185), new(378, 173), new(432, 184) },
            highlighter.StylusPoints.Select(p => new Point(p.X, p.Y)).ToArray());
    }

    private static void AssertDistance(DistanceMeasurementControlDto distance, Point start, Point end, double expected)
    {
        Assert.AreEqual(start, distance.StartPosition);
        Assert.AreEqual(end, distance.EndPosition);
        Assert.AreEqual("mm", distance.Units);
        Assert.AreEqual(expected, GeometryMathHelper.Distance(start, end) * distance.ScaleFactor);
    }

    private static string GetFixture(string name) => Path.Combine(FixtureDirectory, name);

    private static void AssertArchiveMembers(string path)
    {
        using ZipArchive archive = ZipFile.OpenRead(path);
        CollectionAssert.AreEquivalent(new[] { "metadata.json", "measurements.json", "image.jpg" },
            archive.Entries.Select(entry => entry.FullName).ToArray());
    }

    private static MagickCropMeasurementPackage LoadPackage(string path)
    {
        var package = MagickCropMeasurementPackage.LoadFromFileAsync(path);
        Assert.IsNotNull(package);
        Assert.IsNotNull(package.ImagePath);
        return package;
    }

    private static void InScratchDirectory(Action<string> test)
    {
        var scratch = Directory.CreateTempSubdirectory("MagickCrop-V1Fixtures-");
        string? previous = Environment.GetEnvironmentVariable("TMP");
        try
        {
            // The v1 loader allocates a scratch image next to its GetTempFileName placeholder.
            Environment.SetEnvironmentVariable("TMP", scratch.FullName);
            Assert.AreEqual(scratch.FullName, Path.TrimEndingDirectorySeparator(Path.GetTempPath()), ignoreCase: true);
            test(scratch.FullName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", previous);
            scratch.Delete(recursive: true);
        }
    }
}
