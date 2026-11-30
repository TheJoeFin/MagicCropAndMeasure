using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Helpers;
using System.IO;
using System.Windows;

namespace MagickCrop.Tests.Helpers;

[TestClass]
public class ConstructionGeometryTests
{
    [TestMethod]
    public void ShuffledShortEdgesFindTrueCornersInsteadOfVanishingPoints()
    {
        Point[] corners = [new(10, 10), new(80, 25), new(95, 70), new(0, 85)];
        (Guid Id, Point Start, Point End)[] edges = [.. new[] { 2, 0, 3, 1 }.Select(index =>
        {
            Point start = corners[index];
            Vector edge = corners[(index + 1) % corners.Length] - start;
            return (Guid.NewGuid(), start + edge / 4, start + edge * 0.75);
        })];
        Point[] placed = [.. edges.SelectMany(edge => new[] { edge.Start, edge.End })];

        ConstructionSolver.SolveResult solved = ConstructionSolver.Solve(edges, placed);

        Assert.IsTrue(solved.IsSolved, solved.Status.ToString());
        Assert.HasCount(4, solved.Ring);
        for (int i = 0; i < corners.Length; i++)
        {
            Assert.AreEqual(corners[i].X, solved.Ring[i].X, 1e-8);
            Assert.AreEqual(corners[i].Y, solved.Ring[i].Y, 1e-8);
        }
        Assert.IsTrue(ConstructionSolver.IsConvexRing(solved.Ring));
    }

    [TestMethod]
    public void NearlyParallelEdgesCannotCreateAnUnstableCorner()
    {
        Assert.IsFalse(ConstructionSolver.TryIntersect(new(10, 0), new(1010, 0), new(0, 20), new(10, 20.2), out _));
        Assert.IsFalse(ConstructionSolver.TryIntersect(new(1, 1), new(1, 1), new(0, 0), new(10, 20), out _));
        Assert.IsTrue(ConstructionSolver.TryIntersect(new(10, 0), new(1010, 0), new(0, 20), new(0, 21), out Point crossing));
        Assert.AreEqual(new Point(0, 0), crossing, "A right-angle intersection can be outside both drawn segments.");
    }

    [TestMethod]
    public void ProbeFindsAColorBoundaryInEitherDragDirectionEvenWithMatchingLuminance()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("edge.png");
        TestRaster.WriteRaster(path, 96, 64, new Drawables()
            .FillColor(new MagickColor("#007A00")).Rectangle(39, 0, 95, 63), new MagickColor("#F00000"));
        var image = ImageSampleBuffer.FromFile(path);
        Assert.IsNotNull(image);

        Assert.IsTrue(BoundaryProbeAnalyzer.TryFindBoundary(image, new(12, 24), new(82, 24), out var forward));
        Assert.IsTrue(BoundaryProbeAnalyzer.TryFindBoundary(image, new(82, 24), new(12, 24), out var reverse));

        Assert.AreEqual(38.5, forward.Position.X, 0.7);
        Assert.AreEqual(forward.Position.X, reverse.Position.X, 0.1);
        Assert.AreEqual(1, forward.T + reverse.T, 0.01);
        Assert.IsFalse(forward.IsWeak);
        Assert.IsFalse(reverse.IsWeak);
    }

    [TestMethod]
    public void ProbeDoesNotInventABorderOrInterpretAClickAsADrag()
    {
        using var scratch = new TestDirectory();
        string path = scratch.File("uniform.png");
        using (var raster = new MagickImage(MagickColors.Gold, 32, 24))
            raster.Write(path);
        var image = ImageSampleBuffer.FromFile(path);
        Assert.IsNotNull(image);

        Assert.IsTrue(BoundaryProbeAnalyzer.TryFindBoundary(image, new(-8, -3), new(12, 6), out var fallback));
        Assert.IsTrue(fallback.IsWeak);
        Assert.AreEqual(new Point(2, 1.5), fallback.Position);
        Assert.IsFalse(BoundaryProbeAnalyzer.TryFindBoundary(image, new(5, 5), new(7, 5), out _));

        string invalid = scratch.File("invalid.png");
        File.WriteAllText(invalid, "truncated");
        Assert.IsNull(ImageSampleBuffer.FromFile(invalid));
        Assert.IsFalse(BoundaryProbeAnalyzer.TryFindBoundary(null, new(8, 8), new(22, 8), out _));
    }
}
