using MagickCrop.Helpers;
using System.Windows;
using System.Windows.Input;

namespace MagickCrop.Tests.Helpers;

[TestClass]
public sealed class CanvasGestureMathTests
{
    [TestMethod]
    [DataRow(5, 5, false)]
    [DataRow(5.01, 0, true)]
    [DataRow(-5.01, 0, true)]
    [DataRow(0, 5.01, true)]
    [DataRow(-4.9, -4.9, false)]
    public void DragThresholdIsExclusiveAndPerAxis(double dx, double dy, bool drag) =>
        Assert.AreEqual(drag, CanvasGestureMath.IsDrag(new(100, 100), new(100 + dx, 100 + dy)));

    [TestMethod]
    public void HandlesClampToTheImageOnlyWhenOutsidePlacementIsOff()
    {
        Size image = new(200, 150);
        Assert.AreEqual(new Point(0, 150), CanvasGestureMath.ConstrainToImage(new(-12, 400), image, allowOutside: false));
        Assert.AreEqual(new Point(200, 0), CanvasGestureMath.ConstrainToImage(new(201, -0.5), image, allowOutside: false));
        Assert.AreEqual(new Point(50, 75), CanvasGestureMath.ConstrainToImage(new(50, 75), image, allowOutside: false));
        Assert.AreEqual(new Point(-12, 400), CanvasGestureMath.ConstrainToImage(new(-12, 400), image, allowOutside: true));
        Assert.AreEqual(new Point(-12, 400), CanvasGestureMath.ConstrainToImage(new(-12, 400), new Size(0, 0), allowOutside: false),
            "An image that has not been laid out must not collapse every handle onto the origin.");
    }

    [TestMethod]
    [DataRow(Key.Right, ModifierKeys.None, 1, 0)]
    [DataRow(Key.Left, ModifierKeys.Shift, -10, 0)]
    [DataRow(Key.Up, ModifierKeys.Control, 0, -0.25)]
    [DataRow(Key.Down, ModifierKeys.Shift | ModifierKeys.Control, 0, 10)]
    [DataRow(Key.Down, ModifierKeys.Alt, 0, 1)]
    [DataRow(Key.A, ModifierKeys.Shift, 0, 0)]
    public void ArrowNudgesUseTheModifierStep(Key key, ModifierKeys modifiers, double x, double y) =>
        Assert.AreEqual(new Vector(x, y), CanvasGestureMath.NudgeOffset(key, modifiers));

    [TestMethod]
    public void ResizeGripKeepsAMinimumExtentOnEachAxis()
    {
        Size start = new(300, 200);
        Assert.AreEqual(new Size(340, 180), CanvasGestureMath.ResizeDragSize(start, new(40, -20)));
        Assert.AreEqual(new Size(50, 260), CanvasGestureMath.ResizeDragSize(start, new(-900, 60)));
        Assert.AreEqual(new Size(50, 50), CanvasGestureMath.ResizeDragSize(start, new(-250, -150)));
    }

    [TestMethod]
    public void ResizeTargetProjectsTheDisplaySizeOntoTheFullResolutionImage()
    {
        Size actual = new(4000, 3000);
        Size start = new(400, 300);
        Assert.AreEqual<(int, int)?>((5000, 2000), CanvasGestureMath.ResizeTarget(actual, new(500, 200), start, pixels: true));
        Assert.AreEqual<(int, int)?>((125, 67), CanvasGestureMath.ResizeTarget(actual, new(500, 200), start, pixels: false));
        Assert.AreEqual<(int, int)?>((3990, 3000), CanvasGestureMath.ResizeTarget(actual, new(399, 300), start, pixels: true));
        Assert.IsNull(CanvasGestureMath.ResizeTarget(actual, new(0, 300), start, pixels: true));
        Assert.IsNull(CanvasGestureMath.ResizeTarget(new(0, 0), new(500, 200), start, pixels: true));
    }

    [TestMethod]
    [DataRow(1.0, 1.1)]
    [DataRow(2.5, 0.4)]
    [DataRow(0.1, 10.0)]
    public void ZoomKeepsTheAnchorAtTheSameViewportPosition(double scale, double target)
    {
        Vector translation = new(-37, 18);
        Point anchor = new(123.5, 47.25);
        Point before = (Point)(((Vector)anchor * scale) + translation);

        Vector zoomed = CanvasGestureMath.ZoomTranslation(scale, translation, target, anchor);
        Point after = (Point)(((Vector)anchor * target) + zoomed);

        Assert.AreEqual(before.X, after.X, 1e-9);
        Assert.AreEqual(before.Y, after.Y, 1e-9);
    }

    [TestMethod]
    public void ViewportPointsMapBackThroughTheOriginOffsetAndView()
    {
        Vector translation = new(30, -20);
        Point canvas = CanvasGestureMath.ViewportToCanvas(new(330, 180), translation, 2, originOffset: 50);
        Assert.AreEqual(new Point(125, 75), canvas);
        Point viewport = (Point)(((Vector)canvas * 2) + translation + new Vector(50, 50));
        Assert.AreEqual(new Point(330, 180), viewport);
    }
}
