using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Models;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static MagickCrop.Tests.TestRaster;
using static MagickCrop.Tests.WorkspaceImageWorkflowTests;

namespace MagickCrop.Tests;

/// <summary>
/// Tri-fold and un-warp handles share the transform-handle gesture. These cases drive the fold
/// and midpoint handles through it and check what each mode builds from them: the outline or
/// curves on the canvas, the neighbour-jump buttons, and the corrected pixels.
/// </summary>
public sealed partial class CanvasGestureTests
{
    [TestMethod]
    public void TriFoldHandleDragsReshapeTheOutlineAndApplyStraightensTheBands()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateFoldedBands(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("TriFold");

            // Defaults: corners 20 units inside the image, folds on the thirds between them.
            double width = editor.MainImage.ActualWidth, height = editor.MainImage.ActualHeight;
            double third = (height - 40) / 3;
            AssertPoint(new(20, 20), Center(editor.TopLeft));
            AssertPoint(new(width - 20, height - 20), Center(editor.BottomRight));
            AssertPoint(new(20, 20 + third), Center(editor.UpperFoldLeft));
            AssertPoint(new(width - 20, 20 + (2 * third)), Center(editor.LowerFoldRight));
            AssertTriFoldOutline(editor);

            Ellipse[] handles = [editor.TopLeft, editor.TopRight, editor.UpperFoldLeft, editor.UpperFoldRight,
                editor.LowerFoldLeft, editor.LowerFoldRight, editor.BottomLeft, editor.BottomRight];
            Point[] targets = [gesture.Image(25, 20), gesture.Image(135, 20), gesture.Image(25, 50), gesture.Image(135, 50),
                gesture.Image(25, 80), gesture.Image(135, 80), gesture.Image(25, 110), gesture.Image(135, 110)];
            for (int i = 0; i < handles.Length; i++)
            {
                gesture.DragHandle(handles[i], targets[i], grab: new Vector(-2, 1.5));
                AssertPoint(targets[i], Center(handles[i]), $"Handle {handles[i].Name}.");
                AssertTriFoldOutline(editor);
            }

            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "Placing fold handles is not a document edit.");
            Click(editor.ApplyTriFoldButton);
            await WaitForEditAsync(tab, original);

            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(110d, raster.Width, 2);
            Assert.AreEqual(90d, raster.Height, 2);
            AssertPixel(raster, 55, 15, MagickColors.Red);
            AssertPixel(raster, 55, 45, MagickColors.Lime);
            AssertPixel(raster, 55, 75, MagickColors.Blue);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            Assert.IsTrue(handles.All(handle => handle.Visibility != Visibility.Visible));
            Assert.IsNull(TriFoldOutline(editor), "Apply removes the outline.");

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void UnWarpMidpointDragsBendTheGuideThroughEachHandleAndApplyFlattensIt()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateCurvedBorder(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("UnWarp");
            editor.LocalUnWarpCheckBox.IsChecked = false;
            AssertPoint(GeometryMathHelper.MidPoint(Center(editor.TopLeft), Center(editor.TopRight)),
                Center(editor.UnWarpMidTop), "Midpoints start on straight edges.");
            AssertUnWarpGuide(editor);

            // Corners first, then bow the top edge down onto the red mark.
            (Ellipse Handle, Point Target)[] drags =
            [
                (editor.TopLeft, gesture.Image(20, 20)), (editor.TopRight, gesture.Image(140, 20)),
                (editor.BottomLeft, gesture.Image(20, 100)), (editor.BottomRight, gesture.Image(140, 100)),
                (editor.UnWarpMidTop, gesture.Image(80, 40)), (editor.UnWarpMidRight, gesture.Image(140, 60)),
                (editor.UnWarpMidBottom, gesture.Image(80, 100)), (editor.UnWarpMidLeft, gesture.Image(20, 60)),
            ];
            foreach ((Ellipse handle, Point target) in drags)
            {
                gesture.DragHandle(handle, target, grab: new Vector(1.5, 2));
                AssertPoint(target, Center(handle), $"Handle {handle.Name}.");
                AssertUnWarpGuide(editor);
            }

            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "Bending the guide is not a document edit.");
            Click(editor.ApplyUnWarpButton);
            await WaitForEditAsync(tab, original);

            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(120d, raster.Width, 1);
            Assert.AreEqual(80d, raster.Height, 1);
            AssertPixel(raster, 60, 8, MagickColors.Red);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            Assert.IsNull(UnWarpGuide(editor), "Apply removes the guide.");
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void FoldAndMidpointHandlesClampNudgeAndFollowTheOutsideToggle()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("TriFold");
            await KeepHandlesOnImageAsync(shell, editor);
            double width = editor.MainImage.ActualWidth;
            Point upperRight = Center(editor.UpperFoldRight);
            double y = Center(editor.LowerFoldRight).Y + 5;

            gesture.DragHandle(editor.LowerFoldRight, new(width + 40, y));
            AssertPoint(new(width, y), Center(editor.LowerFoldRight), "Fold handles stay on the image.");
            AssertTriFoldOutline(editor);

            Assert.IsTrue(editor.TryNudgeTransformHandle(Key.Up, ModifierKeys.Shift));
            Assert.IsTrue(editor.TryNudgeTransformHandle(Key.Right, ModifierKeys.None));
            AssertPoint(new(width, y - 10), Center(editor.LowerFoldRight), "The nudge is clamped too.");
            AssertPoint(upperRight, Center(editor.UpperFoldRight), "Only the last grabbed handle moves.");
            AssertTriFoldOutline(editor);

            await shell.Run.ExecuteAsync("ToggleAllowOutside");
            gesture.DragHandle(editor.LowerFoldRight, new(width + 40, y));
            AssertPoint(new(width + 40, y), Center(editor.LowerFoldRight));
            await shell.Run.ExecuteAsync("ToggleAllowOutside");
            AssertPoint(new(width, y), Center(editor.LowerFoldRight), "Turning the bounds on pulls a fold handle back.");
            AssertTriFoldOutline(editor);

            await shell.Run.ExecuteAsync("UnWarp");
            Point top = Center(editor.UnWarpMidTop);
            gesture.DragHandle(editor.UnWarpMidTop, new(top.X, -30));
            AssertPoint(new(top.X, 0), Center(editor.UnWarpMidTop), "Midpoint handles stay on the image.");
            Assert.IsTrue(editor.TryNudgeTransformHandle(Key.Down, ModifierKeys.Shift));
            AssertPoint(new(top.X, 10), Center(editor.UnWarpMidTop));
            AssertUnWarpGuide(editor);
        });
    }

    [TestMethod]
    public void SwitchingFromTriFoldToUnWarpMidDragDropsTheFoldHandle()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("TriFold");
            Ellipse fold = editor.UpperFoldLeft;
            Point start = Center(fold);
            editor.OnTransformHandlePointerDown(fold, gesture.At(start, left: true, changed: MouseButton.Left));
            Point held = start + new Vector(30, 12);
            gesture.Drag(held);
            Assert.IsNull(fold.Fill);

            await shell.Run.ExecuteAsync("UnWarp");
            Assert.IsNotNull(fold.Fill, "The interrupted handle gets its normal look back.");
            Assert.AreNotEqual(Visibility.Visible, fold.Visibility);
            gesture.Drag(held + new Vector(40, 40));
            AssertPoint(held, Center(fold), "The interrupted drag must not continue.");
            Assert.IsNull(TriFoldOutline(editor));
            Assert.IsFalse(editor.TryNudgeTransformHandle(Key.Right, ModifierKeys.None), "A hidden fold handle cannot be nudged.");

            AssertPoint(GeometryMathHelper.MidPoint(Center(editor.BottomLeft), Center(editor.BottomRight)),
                Center(editor.UnWarpMidBottom), "Un-warp starts from its own layout.");
            AssertUnWarpGuide(editor);

            Click(editor.CancelUnWarpButton);
            Assert.IsFalse(editor.HasWorkspaceTransform());
            Assert.IsNull(UnWarpGuide(editor));
            Assert.IsEmpty(editor.ShapeCanvas.Children.OfType<CornerNavButton>());
        });
    }

    [TestMethod]
    public void NeighbourJumpButtonsFollowEachModesHandleRing()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("TriFold");
            AssertJumpButtons(editor, [editor.TopLeft, editor.TopRight, editor.UpperFoldRight, editor.LowerFoldRight,
                editor.BottomRight, editor.BottomLeft, editor.LowerFoldLeft, editor.UpperFoldLeft]);

            // Dragging a handle next to its neighbour hides the jumps between them, and only those.
            gesture.DragHandle(editor.UpperFoldRight, Center(editor.TopRight) + new Vector(0, 8));
            var jumps = editor.ShapeCanvas.Children.OfType<CornerNavButton>().ToList();
            Assert.IsTrue(jumps.Where(button => IsPair(button, editor.TopRight, editor.UpperFoldRight))
                .All(button => button.Visibility != Visibility.Visible));
            AssertJumpButtons(editor, [editor.TopLeft, editor.TopRight, editor.UpperFoldRight, editor.LowerFoldRight,
                editor.BottomRight, editor.BottomLeft, editor.LowerFoldLeft, editor.UpperFoldLeft]);

            await shell.Run.ExecuteAsync("UnWarp");
            AssertJumpButtons(editor, [editor.TopLeft, editor.UnWarpMidTop, editor.TopRight, editor.UnWarpMidRight,
                editor.BottomRight, editor.UnWarpMidBottom, editor.BottomLeft, editor.UnWarpMidLeft]);

            await shell.Run.ExecuteAsync("Perspective");
            SelectFirstPerspectiveCandidate(editor);
            AssertJumpButtons(editor, [editor.TopLeft, editor.TopRight, editor.BottomRight, editor.BottomLeft]);
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    private static Point Center(Ellipse handle) => GeometryMathHelper.GetEllipseCenter(handle);

    private static Polygon? TriFoldOutline(EditorSurface editor) =>
        editor.ShapeCanvas.Children.OfType<Polygon>().SingleOrDefault(polygon => polygon.Points.Count == 12);

    /// <summary>The outline traces the outer edge and crosses both folds, in one closed stroke.</summary>
    private static void AssertTriFoldOutline(EditorSurface editor)
    {
        Polygon outline = TriFoldOutline(editor) ?? throw new AssertFailedException("No tri-fold outline is drawn.");
        Point tl = Center(editor.TopLeft), tr = Center(editor.TopRight);
        Point ufl = Center(editor.UpperFoldLeft), ufr = Center(editor.UpperFoldRight);
        Point lfl = Center(editor.LowerFoldLeft), lfr = Center(editor.LowerFoldRight);
        Point bl = Center(editor.BottomLeft), br = Center(editor.BottomRight);
        Point[] trace = [tl, tr, ufr, ufl, lfl, lfr, br, bl, lfl, lfr, ufr, ufl];
        for (int i = 0; i < trace.Length; i++)
            AssertPoint(trace[i], outline.Points[i], $"Outline point {i}.");
    }

    private static PathGeometry? UnWarpGuide(EditorSurface editor) => editor.ShapeCanvas.Children.OfType<Path>()
        .Select(path => path.Data).OfType<PathGeometry>()
        .SingleOrDefault(geometry => geometry.Figures.Count == 1 && geometry.Figures[0].Segments.Count == 4
            && geometry.Figures[0].Segments.All(segment => segment is QuadraticBezierSegment));

    /// <summary>Each guide edge runs corner to corner and passes through its midpoint handle.</summary>
    private static void AssertUnWarpGuide(EditorSurface editor)
    {
        PathFigure figure = (UnWarpGuide(editor) ?? throw new AssertFailedException("No un-warp guide is drawn.")).Figures[0];
        Ellipse[] corners = [editor.TopLeft, editor.TopRight, editor.BottomRight, editor.BottomLeft];
        Ellipse[] midpoints = [editor.UnWarpMidTop, editor.UnWarpMidRight, editor.UnWarpMidBottom, editor.UnWarpMidLeft];
        Point start = figure.StartPoint;
        AssertPoint(Center(editor.TopLeft), start, "Guide start.");
        Assert.IsTrue(figure.IsClosed);
        for (int i = 0; i < corners.Length; i++)
        {
            var edge = (QuadraticBezierSegment)figure.Segments[i];
            AssertPoint(Center(corners[(i + 1) % corners.Length]), edge.Point2, $"Edge {i} end.");
            Point halfway = (Point)((0.25 * (Vector)start) + (0.5 * (Vector)edge.Point1) + (0.25 * (Vector)edge.Point2));
            AssertPoint(Center(midpoints[i]), halfway, $"Edge {i} passes through {midpoints[i].Name}.");
            start = edge.Point2;
        }
    }

    /// <summary>
    /// Each handle in the ring gets a jump to its next and previous neighbour, shown only when that
    /// neighbour is at least 140 screen pixels away.
    /// </summary>
    private static void AssertJumpButtons(EditorSurface editor, Ellipse[] ring)
    {
        var buttons = editor.ShapeCanvas.Children.OfType<CornerNavButton>().ToList();
        Assert.HasCount(ring.Length * 2, buttons);
        double scale = Math.Max(0.1, editor.canvasScale.ScaleX);
        for (int i = 0; i < ring.Length; i++)
        {
            foreach (Ellipse neighbour in new[] { ring[(i + 1) % ring.Length], ring[(i + ring.Length - 1) % ring.Length] })
            {
                CornerNavButton jump = buttons.Single(button => button.Anchor == ring[i] && button.Target == neighbour);
                bool far = (Center(neighbour) - Center(ring[i])).Length * scale >= 140;
                Assert.AreEqual(far ? Visibility.Visible : Visibility.Collapsed, jump.Visibility,
                    $"Jump from {ring[i].Name} to {neighbour.Name}.");
            }
        }
    }

    private static bool IsPair(CornerNavButton button, Ellipse a, Ellipse b) =>
        (button.Anchor == a && button.Target == b) || (button.Anchor == b && button.Target == a);

    private static string CreateFoldedBands(TestDirectory scratch)
    {
        string path = scratch.File("folds.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Red).Rectangle(20, 20, 140, 49)
            .FillColor(MagickColors.Lime).Rectangle(20, 50, 140, 79)
            .FillColor(MagickColors.Blue).Rectangle(20, 80, 140, 110));
        return path;
    }

    private static string CreateCurvedBorder(TestDirectory scratch)
    {
        string path = scratch.File("curved-border.png");
        WriteRaster(path, 160, 128, new Drawables()
            .FillColor(MagickColors.Blue).Rectangle(4, 4, 14, 14)
            .FillColor(MagickColors.Red).Rectangle(72, 42, 88, 52));
        return path;
    }
}
