using MagickCrop.Controls;
using MagickCrop.Models.Construction;
using System.Windows;

namespace MagickCrop.Tests;

[TestClass]
public sealed class ConstructionEditingTests
{
    [TestMethod]
    public void KeptLineCrossingTracksItsParentsAndSurvivesTheirRemoval()
    {
        var graph = new ConstructionGeometry();
        Guid a = graph.AddPoint(new(10, 40));
        Guid b = graph.AddPoint(new(50, 40));
        Guid c = graph.AddPoint(new(30, 20));
        Guid d = graph.AddPoint(new(30, 80));
        Guid horizontal = graph.AddLine(a, b);
        Guid vertical = graph.AddLine(c, d);
        DerivedPointCandidate candidate = graph.GetDerivedCandidates(0.1).Single();
        Assert.AreEqual(new Point(30, 40), candidate.Position);
        Guid kept = graph.KeepDerivedPoint(candidate);
        Assert.IsEmpty(graph.GetDerivedCandidates(0.1), "A kept point must not be offered again.");

        graph.MovePoint(c, new(35, 20));
        graph.MovePoint(d, new(35, 80));
        graph.RefreshDerivedPoints();
        Assert.AreEqual(new Point(35, 40), graph.FindPoint(kept)?.Position);

        graph.MovePoint(c, new(10, 80));
        graph.RefreshDerivedPoints();
        Assert.AreEqual(new Point(35, 40), graph.FindPoint(kept)?.Position, "Parallel dragging keeps the last usable fit.");
        Assert.AreEqual(ConstructionPointSource.LineIntersection, graph.FindPoint(kept)?.Source);

        graph.RemoveLine(vertical);
        graph.RefreshDerivedPoints();
        Assert.AreEqual((horizontal, new Point(10, 40), new Point(50, 40)), graph.GetResolvedLines().Single());
        Assert.AreEqual(ConstructionPointSource.Free, graph.FindPoint(kept)?.Source);
        Assert.AreEqual(new Point(35, 40), graph.FindPoint(kept)?.Position);
    }

    [TestMethod]
    public void KeptCircleCenterRefitsAndDoesNotCascadeDeleteWithAnEndpoint()
    {
        var graph = new ConstructionGeometry();
        Guid a = graph.AddPoint(new(20, 40));
        Guid b = graph.AddPoint(new(60, 40));
        Guid c = graph.AddPoint(new(40, 60));
        Guid circle = graph.AddCircle(a, b, c);
        Guid center = graph.KeepDerivedPoint(graph.GetDerivedCandidates(0.1).Single());
        Assert.AreEqual((circle, new Point(40, 40), 20d), graph.GetResolvedCircles().Single());
        graph.MovePoint(c, new(40, 80));
        graph.RefreshDerivedPoints();
        Assert.AreEqual(new Point(40, 55), graph.FindPoint(center)?.Position);

        graph.RemovePoint(c);
        graph.RefreshDerivedPoints();
        Assert.IsEmpty(graph.GetResolvedCircles());
        Assert.AreEqual(ConstructionPointSource.Free, graph.FindPoint(center)?.Source);
        Assert.AreEqual(new Point(40, 55), graph.FindPoint(center)?.Position);
        Assert.HasCount(3, graph.Points);
    }

    [TestMethod]
    public void ConstructionDragPublishesOnlyOneEditAndCancelRestoresWithoutAnEdit()
    {
        WpfTestDispatcher.Run(() =>
        {
            var overlay = new ConstructionOverlayControl { ScaleFactor = 0.5, Units = "mm" };
            Guid start = overlay.AddPoint(new(30, 60));
            Guid end = overlay.AddPoint(new(110, 60));
            Guid line = overlay.AddLine(start, end);
            overlay.SetLineMeasurementVisible(line, true);
            List<ConstructionGeometryEditedEventArgs> edits = [];
            overlay.GeometryEdited += (_, edit) => edits.Add(edit);

            overlay.BeginDrag();
            overlay.MoveConstructionPoint(end, new(120, 63));
            overlay.MoveConstructionPoint(end, new(130, 66));
            Assert.IsEmpty(edits);
            Assert.IsTrue(overlay.CancelDrag());
            Assert.AreEqual(new Point(110, 60), overlay.GetPointPosition(end));
            Assert.IsEmpty(edits);

            overlay.BeginDrag();
            overlay.MoveConstructionPoint(end, new(130, 66));
            overlay.MoveConstructionPoint(end, new(140, 70));
            overlay.EndDrag();
            overlay.EndDrag();
            var edit = edits.Single();
            Assert.AreEqual(new Point(110, 60), edit.Before.Points.Single(p => p.Id == end).Position);
            Assert.AreEqual(new Point(140, 70), edit.After.Points.Single(p => p.Id == end).Position);
            overlay.RestoreGeometry(edit.Before);
            Assert.IsTrue(overlay.IsLineMeasurementVisible(line));
            Assert.AreEqual(0.5, overlay.ScaleFactor);
            Assert.AreEqual("mm", overlay.Units);
            Assert.HasCount(1, edits);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void DeletingTheSelectedCircleLeavesItsDefiningPoints()
    {
        WpfTestDispatcher.Run(() =>
        {
            var overlay = new ConstructionOverlayControl();
            Guid a = overlay.AddPoint(new(40, 60));
            Guid b = overlay.AddPoint(new(90, 60));
            Guid c = overlay.AddPoint(new(140, 60));
            overlay.SelectPoint(a);
            overlay.SelectPoint(b);
            overlay.SelectPoint(c);
            Assert.IsFalse(overlay.TryCircleSelectedPoints(), "Collinear points cannot define a circle.");
            overlay.MoveConstructionPoint(c, new(90, 110));
            Assert.IsTrue(overlay.TryCircleSelectedPoints());
            Assert.AreEqual(1, overlay.CircleCount);
            overlay.SelectPoint(c);
            overlay.SelectPoint(a);
            overlay.SelectPoint(b);
            Assert.IsFalse(overlay.TryCircleSelectedPoints(), "The point order cannot produce a duplicate circle.");
            Assert.IsTrue(overlay.DeleteSelection());
            Assert.AreEqual(0, overlay.CircleCount);
            Assert.AreEqual(3, overlay.PointCount);
            return Task.CompletedTask;
        });
    }
}
