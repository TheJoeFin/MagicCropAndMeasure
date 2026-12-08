using ImageMagick;
using MagickCrop.Behaviors;
using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using static MagickCrop.Tests.TestRaster;
using static MagickCrop.Tests.WorkspaceImageWorkflowTests;

namespace MagickCrop.Tests;

/// <summary>
/// Drives the editor's canvas gestures through <see cref="CanvasPointerEvent"/> with explicit
/// positions and button state, then checks what the gesture produced: handle and overlay
/// geometry, the document history, and the pixels an Apply writes. Real WPF routing, hit
/// testing and OS capture stay with the desktop suites.
/// </summary>
[TestClass]
public sealed partial class CanvasGestureTests
{
    private const double SourceWidth = 160;

    [TestMethod]
    public void EdgeExtensionGizmosMoveEachSideAndApplyThePreviewedCanvas()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("EdgeExtension");
            editor.UpdateLayout();

            Point origin = editor.MainImage.TranslatePoint(new Point(), editor.ShapeCanvas);
            double unitsX = editor.MainImage.ActualWidth / 160;
            double unitsY = editor.MainImage.ActualHeight / 128;
            Point initialLeft = HandleCenter(editor.EdgeExtensionLeftHandle);
            Assert.AreEqual(Visibility.Visible, editor.EdgeExtensionOverlay.Visibility);
            var viewportPoint = editor.ShapeCanvas.TranslatePoint(initialLeft, editor.MainGrid);
            Assert.AreSame(editor.EdgeExtensionLeftHandle, editor.MainGrid.InputHitTest(viewportPoint),
                "The handle on the image boundary must really hit-test.");
            editor.OnCanvasWheel(gesture.At(initialLeft), 120);

            Drag(editor.EdgeExtensionLeftHandle, new Vector(-17 * unitsX, 45));
            Drag(editor.EdgeExtensionTopHandle, new Vector(33, -13 * unitsY));
            Drag(editor.EdgeExtensionRightHandle, new Vector(23 * unitsX, -25));
            Drag(editor.EdgeExtensionRightHandle, new Vector(-50 * unitsX, 28));
            Drag(editor.EdgeExtensionBottomHandle, new Vector(19, 9 * unitsY));

            Assert.AreEqual(("17", "13", "0", "9"), (editor.EdgeExtensionLeftBox.Text, editor.EdgeExtensionTopBox.Text,
                editor.EdgeExtensionRightBox.Text, editor.EdgeExtensionBottomBox.Text));
            editor.EdgeExtensionRightBox.Text = "11";
            var outline = editor.EdgeExtensionOutline;
            AssertPoint(origin - new Vector(17 * unitsX, 13 * unitsY), new Point(Canvas.GetLeft(outline), Canvas.GetTop(outline)));
            Assert.AreEqual((160 + 17 + 11) * unitsX, outline.Width, 0.01);
            Assert.AreEqual((128 + 13 + 9) * unitsY, outline.Height, 0.01);
            Assert.AreEqual(origin.X + (160 + 11) * unitsX, HandleCenter(editor.EdgeExtensionRightHandle).X, 0.01);
            await shell.Run.ExecuteAsync("FitTransform");
            editor.UpdateLayout();
            var topHandle = editor.EdgeExtensionTopHandle;
            viewportPoint = editor.ShapeCanvas.TranslatePoint(HandleCenter(topHandle), editor.MainGrid);
            Assert.AreSame(topHandle, editor.MainGrid.InputHitTest(viewportPoint),
                "The fitted handle remains usable outside the original image.");
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "Dragging is a preview until Apply.");

            await shell.Run.ExecuteAsync("ApplyTool");
            await WaitForEditAsync(tab, original);
            Assert.AreEqual(Visibility.Collapsed, editor.EdgeExtensionOverlay.Visibility);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual((188u, 150u), (raster.Width, raster.Height));
            AssertPixel(raster, 40 + 17, 36 + 13, MagickColors.Red);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);

            void Drag(FrameworkElement handle, Vector delta)
            {
                Point start = HandleCenter(handle) + new Vector(2, -3);
                var press = gesture.At(start, left: true, changed: MouseButton.Left, source: handle);
                editor.OnViewportPointerDown(press);
                Assert.IsTrue(press.Handled);
                gesture.Drag(start + delta * 0.5);
                editor.OnViewportPointerUp(gesture.At(start + delta, changed: MouseButton.Left));
            }
        });
    }

    [TestMethod]
    public void EdgeExtensionPansAtTheViewportEdgeAndStopsWhenCaptureIsLost()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("EdgeExtension");

            var handle = editor.EdgeExtensionRightHandle;
            Point start = HandleCenter(handle);
            var press = gesture.At(start, left: true, changed: MouseButton.Left, source: handle);
            editor.PointerCapture = _ => false;
            editor.OnViewportPointerDown(press);
            gesture.Drag(start + new Vector(12, 0));
            Assert.AreEqual("0", editor.EdgeExtensionRightBox.Text);

            editor.PointerCapture = _ => true;
            editor.OnViewportPointerDown(press);
            Point nearEdge = new(editor.MainGrid.ActualWidth - 5, editor.MainGrid.ActualHeight / 2);
            Point atEdge = editor.MainGrid.TranslatePoint(nearEdge, editor.ShapeCanvas);
            gesture.Drag(atEdge);
            int pixelsBeforePan = int.Parse(editor.EdgeExtensionRightBox.Text);
            Assert.IsGreaterThan(0, pixelsBeforePan);
            Assert.IsTrue(editor.AdvanceEdgeExtensionPan(nearEdge));
            Assert.IsGreaterThan(pixelsBeforePan, int.Parse(editor.EdgeExtensionRightBox.Text));

            gesture.Drag(atEdge + new Vector(1_000_000, 0));
            Assert.AreEqual("32608", editor.EdgeExtensionRightBox.Text, "Dragging clamps to the supported canvas size.");
            editor.MainGrid.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
            Assert.IsFalse(editor.AdvanceEdgeExtensionPan(nearEdge));
            gesture.Drag(start);
            Assert.AreEqual("32608", editor.EdgeExtensionRightBox.Text, "A lost capture ends the drag.");
            Assert.IsTrue(editor.CancelWorkspaceToolOnEscape());
            Assert.AreEqual(Visibility.Collapsed, editor.EdgeExtensionOverlay.Visibility);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    private static Point HandleCenter(FrameworkElement handle) =>
        new(Canvas.GetLeft(handle) + handle.Width / 2, Canvas.GetTop(handle) + handle.Height / 2);

    [TestMethod]
    public void PerspectiveCornerDragsSetTheQuadThatApplyCorrects()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Perspective");
            SelectFirstPerspectiveCandidate(editor);
            var outline = editor.ShapeCanvas.Children.OfType<Polygon>().Single();

            // Pull the detected sheet outline in onto the red patch, grabbing each handle off-centre.
            Ellipse[] handles = [editor.TopLeft, editor.TopRight, editor.BottomRight, editor.BottomLeft];
            Point[] targets = [gesture.Image(68, 46), gesture.Image(88, 46), gesture.Image(88, 75), gesture.Image(68, 75)];
            Vector grab = new(2.5, -1.5);
            for (int i = 0; i < handles.Length; i++)
            {
                Point start = GeometryMathHelper.GetEllipseCenter(handles[i]);
                editor.OnTransformHandlePointerDown(handles[i], gesture.At(start + grab, left: true, changed: MouseButton.Left));
                Assert.IsNull(handles[i].Fill, "A grabbed handle is hollow so the pixel under it stays visible.");

                gesture.Drag(start + ((targets[i] - start) / 2) + grab);
                gesture.Drag(targets[i] + grab);
                AssertPoint(targets[i], GeometryMathHelper.GetEllipseCenter(handles[i]), "The grab offset is kept.");
                AssertPoint(targets[i], outline.Points[i], "The outline follows the handle.");

                // Real input ends a handle drag on the first move after release, not on a canvas mouse-up.
                gesture.Hover(targets[i] + new Vector(30, 30));
                Assert.IsNotNull(handles[i].Fill);
                gesture.Drag(targets[i] + new Vector(-25, 12));
                AssertPoint(targets[i], GeometryMathHelper.GetEllipseCenter(handles[i]), "A released handle must not follow the pointer.");
            }

            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "Placing transform handles is not a document edit.");
            editor.AlsoCropAndScaleCheckBox.IsChecked = true;
            Click(editor.ApplyTransformButton);
            await WaitForEditAsync(tab, original);

            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(20d, raster.Width, 1.5);
            Assert.AreEqual(raster.Width, raster.Height, "The square ratio sets the output height.");
            int last = (int)raster.Width - 3;
            foreach ((int x, int y) in new[] { (2, 2), (last, 2), (last, last), (2, last), (last / 2, last / 2) })
                AssertPixel(raster, x, y, MagickColors.Red);

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void HandleDragsStayOnTheImageUntilOutsidePlacementIsAllowed()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("Perspective");
            SelectFirstPerspectiveCandidate(editor);
            Size image = new(editor.MainImage.ActualWidth, editor.MainImage.ActualHeight);
            await KeepHandlesOnImageAsync(shell, editor);

            gesture.DragHandle(editor.TopLeft, new(-40, -30));
            AssertPoint(new(0, 0), GeometryMathHelper.GetEllipseCenter(editor.TopLeft));
            gesture.DragHandle(editor.BottomRight, new(image.Width + 25, image.Height + 60));
            AssertPoint(new(image.Width, image.Height), GeometryMathHelper.GetEllipseCenter(editor.BottomRight));

            await shell.Run.ExecuteAsync("ToggleAllowOutside");
            Assert.IsTrue(editor.WorkspaceAllowsOutsideHandles);
            gesture.DragHandle(editor.TopLeft, new(-40, -30));
            AssertPoint(new(-40, -30), GeometryMathHelper.GetEllipseCenter(editor.TopLeft));

            await shell.Run.ExecuteAsync("ToggleAllowOutside");
            AssertPoint(new(0, 0), GeometryMathHelper.GetEllipseCenter(editor.TopLeft),
                "Turning the bounds back on pulls an outside handle onto the image.");
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void ArrowKeysNudgeTheLastGrabbedHandleWithinTheImage()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("Perspective");
            SelectFirstPerspectiveCandidate(editor);
            await KeepHandlesOnImageAsync(shell, editor);
            Assert.IsFalse(editor.TryNudgeTransformHandle(Key.Right, ModifierKeys.None), "Nothing has been grabbed yet.");

            gesture.DragHandle(editor.TopRight, new(50, 30));
            gesture.DragHandle(editor.TopLeft, new(20, 10));
            Assert.IsTrue(editor.TryNudgeTransformHandle(Key.Right, ModifierKeys.None));
            Assert.IsTrue(editor.TryNudgeTransformHandle(Key.Down, ModifierKeys.Shift));
            Assert.IsTrue(editor.TryNudgeTransformHandle(Key.Left, ModifierKeys.Control));
            AssertPoint(new(20.75, 20), GeometryMathHelper.GetEllipseCenter(editor.TopLeft));
            AssertPoint(new(50, 30), GeometryMathHelper.GetEllipseCenter(editor.TopRight), "Only the last grabbed handle moves.");
            Assert.IsFalse(editor.TryNudgeTransformHandle(Key.PageUp, ModifierKeys.None));

            for (int i = 0; i < 4; i++)
                editor.TryNudgeTransformHandle(Key.Up, ModifierKeys.Shift);
            AssertPoint(new(20.75, 0), GeometryMathHelper.GetEllipseCenter(editor.TopLeft), "Nudges respect the image bounds.");

            Click(editor.CancelTransformButton);
            Assert.IsFalse(editor.TryNudgeTransformHandle(Key.Right, ModifierKeys.None), "A hidden handle cannot be nudged.");
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    [TestMethod]
    public void LeftAndMiddleDragsPanAndEndOnReleaseOrLostCapture()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), (_, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            Point screen = editor.ShapeCanvas.TranslatePoint(gesture.Image(80, 64), editor);
            Vector start = Translation(editor);

            editor.OnCanvasPointerDown(gesture.AtSurface(screen, left: true, changed: MouseButton.Left));
            editor.OnPointerMove(gesture.AtSurface(screen + new Vector(30, 20), left: true));
            editor.OnPointerMove(gesture.AtSurface(screen + new Vector(10, 50), left: true));
            AssertVector(start + new Vector(10, 50), Translation(editor));
            editor.OnCanvasPointerUp(gesture.AtSurface(screen + new Vector(10, 50), changed: MouseButton.Left));
            editor.OnPointerMove(gesture.AtSurface(screen + new Vector(90, 90), left: true));
            AssertVector(start + new Vector(10, 50), Translation(editor), "Panning stops on release.");

            start = Translation(editor);
            var press = gesture.AtSurface(screen, middle: true, changed: MouseButton.Middle);
            editor.OnViewportPointerDown(press);
            Assert.IsTrue(press.Handled);
            Assert.AreSame(CursorHelper.Grabbing, editor.Cursor);
            editor.OnPointerMove(gesture.AtSurface(screen + new Vector(-15, 8), middle: true));
            AssertVector(start + new Vector(-15, 8), Translation(editor));
            editor.OnViewportPointerUp(gesture.AtSurface(screen + new Vector(-15, 8), changed: MouseButton.Middle));
            Assert.IsNull(editor.Cursor);

            start = Translation(editor);
            editor.OnViewportPointerDown(gesture.AtSurface(screen, middle: true, changed: MouseButton.Middle));
            editor.MainGrid.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
            editor.OnPointerMove(gesture.AtSurface(screen + new Vector(40, 40), middle: true));
            AssertVector(start, Translation(editor), "Losing capture ends the pan.");
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void RoutedPointerEventsReachTheGestureLogicAndReportHandled()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), (_, tab) =>
        {
            var editor = tab.Surface;
            new Gesture(editor); // injects capture and settles layout

            // A middle-button press decides from the event alone, so it can travel the real
            // XAML handler and the forwarder without live device state.
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            };
            editor.MainImage.RaiseEvent(press);
            Assert.IsTrue(press.Handled);
            Assert.AreSame(CursorHelper.Grabbing, editor.Cursor);

            var release = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle)
            {
                RoutedEvent = Mouse.PreviewMouseUpEvent
            };
            editor.MainImage.RaiseEvent(release);
            Assert.IsTrue(release.Handled);
            Assert.IsNull(editor.Cursor);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    [DataRow("MarkupPen")]
    [DataRow("MeasureInk")]
    public void FingerPanAndPinchNavigateWithoutChangingTheActiveInkTool(string tool)
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync(tool);
            editor.UpdateLayout();
            var snapshot = tab.Session.Snapshot;
            var ink = tool == "MarkupPen" ? editor.MarkupCanvas : editor.DrawingCanvas;
            Assert.IsTrue(ink.IsHitTestVisible);
            Assert.IsTrue(editor.IsCanvasNavigationTouch(TabletDeviceType.Touch, ink));
            Assert.IsFalse(editor.IsCanvasNavigationTouch(TabletDeviceType.Stylus, ink));
            Assert.IsFalse(editor.IsCanvasNavigationTouch(null, ink));
            Assert.IsFalse(editor.IsCanvasNavigationTouch(TabletDeviceType.Touch, editor.CanvasMiniMap));

            Point anchor = gesture.Image(80, 64);
            Point center = editor.ShapeCanvas.TranslatePoint(anchor, editor.MainGrid);
            Vector origin = Translation(editor);
            double scale = editor.canvasScale.ScaleX;

            Vector pan = new(30, 20);
            PinchZoomBehavior.ApplyDelta(editor.MainGrid, center + pan, pan, deltaScale: 1);
            AssertVector(origin + pan, Translation(editor));
            Assert.AreEqual(scale, editor.canvasScale.ScaleX, 1e-9);

            PinchZoomBehavior.ApplyDelta(editor.MainGrid, center + pan, default, deltaScale: 1.25);
            Assert.AreEqual(scale * 1.25, editor.canvasScale.ScaleX, 1e-9);
            AssertPoint(center + pan, editor.ShapeCanvas.TranslatePoint(anchor, editor.MainGrid), "The image under the pinch center stays put.");

            for (int i = 0; i < 60; i++)
                editor.OnCanvasWheel(gesture.At(anchor), 120);
            Assert.AreEqual(10, editor.canvasScale.ScaleX, 1e-9);
            PinchZoomBehavior.ApplyDelta(editor.MainGrid, center + pan, pan, deltaScale: 1);
            Assert.AreEqual(10, editor.canvasScale.ScaleX, 1e-9, "Panning must not clamp the zoom set by the mouse wheel.");

            editor.FlushDocumentEdits();
            Assert.IsEmpty(ink.Strokes);
            Assert.AreSame(snapshot, tab.Session.Snapshot, "Touch navigation must not add an undo entry.");
            Assert.IsTrue(ink.IsHitTestVisible && ink.IsEnabled);
        });
    }

    [TestMethod]
    public void WheelZoomKeepsThePointUnderTheCursorAndIgnoresTheMiniMap()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), (_, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            Point anchor = gesture.Image(106, 92);
            Point screen = editor.ShapeCanvas.TranslatePoint(anchor, editor);
            double scale = editor.canvasScale.ScaleX;

            var wheel = gesture.AtSurface(screen);
            editor.OnCanvasWheel(wheel, 120);
            Assert.IsTrue(wheel.Handled);
            Assert.AreEqual(scale * 1.1, editor.canvasScale.ScaleX, 1e-9);
            AssertPoint(screen, editor.ShapeCanvas.TranslatePoint(anchor, editor), "The anchor stays under the cursor.");
            editor.OnCanvasWheel(gesture.AtSurface(screen), -120);
            Assert.AreEqual(scale * 1.1 * 0.9, editor.canvasScale.ScaleX, 1e-9);
            AssertPoint(screen, editor.ShapeCanvas.TranslatePoint(anchor, editor));

            double before = editor.canvasScale.ScaleX;
            var overMap = gesture.AtSurface(screen, source: editor.CanvasMiniMap);
            editor.OnCanvasWheel(overMap, 120);
            Assert.IsFalse(overMap.Handled);
            Assert.AreEqual(before, editor.canvasScale.ScaleX, "The mini map keeps its own wheel input.");

            for (int i = 0; i < 60; i++)
                editor.OnCanvasWheel(gesture.AtSurface(screen), 120);
            Assert.AreEqual(10, editor.canvasScale.ScaleX, 1e-9);
            for (int i = 0; i < 120; i++)
                editor.OnCanvasWheel(gesture.AtSurface(screen), -120);
            Assert.AreEqual(0.1, editor.canvasScale.ScaleX, 1e-9);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void ResizeGripDragSetsTheSizeThatApplyWrites()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Resize");
            editor.UpdateLayout();
            Assert.AreEqual(Visibility.Visible, editor.ImageResizeGrip.Visibility);
            editor.AspectRatioLockToggle.IsChecked = true;
            Size grid = new(editor.ImageGrid.ActualWidth, editor.ImageGrid.ActualHeight);
            Size image = new(editor.MainImage.ActualWidth, editor.MainImage.ActualHeight);
            Point grip = editor.ImageResizeGrip.TranslatePoint(new(2, 2), editor.ShapeCanvas);

            editor.OnResizeGripPointerDown(gesture.At(grip, left: true, changed: MouseButton.Left));
            Assert.IsFalse(editor.AspectRatioLockToggle.IsChecked == true, "Dragging the grip unlocks the aspect ratio.");
            gesture.Drag(grip + new Vector(-5000, 30));
            Assert.AreEqual(CanvasGestureMath.MinimumResizeExtent, editor.ImageGrid.Width);
            Assert.AreEqual(grid.Height + 30, editor.ImageGrid.Height, 1e-9);

            gesture.Drag(grip + new Vector(48, 20));
            Assert.AreEqual(grid.Width + 48, editor.ImageGrid.Width, 1e-9);
            int width = (int)Math.Round(SourceWidth * (image.Width + 48) / image.Width);
            int height = (int)Math.Round(128 * (image.Height + 20) / image.Height);
            Assert.AreEqual(width.ToString(), editor.WidthTextBox.Text);
            Assert.AreEqual(height.ToString(), editor.HeightTextBox.Text);

            gesture.Hover(grip + new Vector(48, 20));
            gesture.Drag(grip + new Vector(200, 200));
            Assert.AreEqual(grid.Width + 48, editor.ImageGrid.Width, 1e-9, "The grip stops following after release.");
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "An unapplied resize is not an edit.");

            Click(editor.ApplyResizeButton);
            await WaitForEditAsync(tab, original);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual((uint)width, raster.Width);
            Assert.AreEqual((uint)height, raster.Height);
            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    [DataRow("Rectangle")]
    [DataRow("Circle")]
    public void DragShapesCommitOnlyPastTheDragThreshold(string tool)
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync(tool);
            Point a = gesture.Image(20, 20), b = gesture.Image(60, 50);
            gesture.Press(a);
            gesture.Drag(a + new Vector(12, 4));
            gesture.Drag(b);
            gesture.Release(b);

            // Inside the 5-unit threshold on both axes: a click, not a drag.
            Point click = gesture.Image(100, 90);
            gesture.Press(click);
            gesture.Drag(click + new Vector(4, -4.5));
            gesture.Release(click + new Vector(4, -4.5));
            editor.FlushDocumentEdits();

            var measurements = tab.Session.Snapshot.CreatePackage().Measurements;
            int drawn = editor.ShapeCanvas.Children.OfType<RectangleMeasurementControl>().Count()
                + editor.ShapeCanvas.Children.OfType<CircleMeasurementControl>().Count();
            int saved = tool == "Rectangle" ? measurements.RectangleMeasurements.Count : measurements.CircleMeasurements.Count;
            Assert.AreEqual(1, saved, $"Saved shapes; {drawn} shape controls are on the canvas.");
            if (tool == "Rectangle")
            {
                var rectangle = measurements.RectangleMeasurements.Single();
                AssertPoint(a, rectangle.TopLeft);
                AssertPoint(b, rectangle.BottomRight);
                Assert.AreEqual(1, editor.ShapeCanvas.Children.OfType<RectangleMeasurementControl>().Count());
            }
            else
            {
                var circle = measurements.CircleMeasurements.Single();
                AssertPoint(a, circle.Center);
                AssertPoint(b, circle.EdgePoint);
                Assert.AreEqual(1, editor.ShapeCanvas.Children.OfType<CircleMeasurementControl>().Count());
            }

            await shell.Run.ExecuteAsync("Undo");
            measurements = tab.Session.Snapshot.CreatePackage().Measurements;
            Assert.IsEmpty(measurements.RectangleMeasurements);
            Assert.IsEmpty(measurements.CircleMeasurements);
        });
    }

    [TestMethod]
    public void AngleIsAPressDragAndAThirdClick()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Angle");
            Point leg = gesture.Image(20, 100), vertex = gesture.Image(70, 100), third = gesture.Image(70, 40);

            gesture.Press(leg);
            gesture.Drag(vertex);
            gesture.Release(vertex);
            gesture.Hover(third + new Vector(9, 9));
            gesture.Hover(third);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "An angle being placed is not an edit yet.");

            gesture.Press(third);
            gesture.Release(third);
            editor.FlushDocumentEdits();
            var angle = tab.Session.Snapshot.CreatePackage().Measurements.AngleMeasurements.Single();
            AssertPoint(leg, angle.Point1Position);
            AssertPoint(vertex, angle.VertexPosition);
            AssertPoint(third, angle.Point3Position);

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
        });
    }

    [TestMethod]
    public void PolygonClosesOnItsFirstVertexAsOneMeasurement()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Polygon");
            Point[] vertices = [gesture.Image(20, 20), gesture.Image(90, 24), gesture.Image(84, 80), gesture.Image(26, 70)];
            foreach (Point vertex in vertices)
            {
                gesture.Press(vertex);
                gesture.Release(vertex);
                gesture.Hover(vertex + new Vector(15, 15));
            }

            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "An open polygon is still being placed.");
            gesture.Press(vertices[0] + new Vector(1, 1));
            gesture.Release(vertices[0] + new Vector(1, 1));
            editor.FlushDocumentEdits();

            var polygon = tab.Session.Snapshot.CreatePackage().Measurements.PolygonMeasurements.Single();
            Assert.IsTrue(polygon.IsClosed);
            Assert.HasCount(vertices.Length, polygon.Vertices);
            for (int i = 0; i < vertices.Length; i++)
                AssertPoint(vertices[i], polygon.Vertices[i]);
        });
    }

    [TestMethod]
    public void DistanceDraftsCommitOnReleaseAndCancelWhenCaptureIsLostOrRefused()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("Distance");
            Point a = gesture.Image(30, 30), b = gesture.Image(110, 90);
            gesture.Press(a);
            gesture.Drag(b);
            gesture.Release(b);

            gesture.Press(gesture.Image(10, 100));
            gesture.Drag(gesture.Image(60, 110));
            Assert.AreEqual(2, Distances(editor));
            editor.ShapeCanvas.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
            Assert.AreEqual(1, Distances(editor), "Losing capture removes the draft.");
            gesture.Release(gesture.Image(60, 110));

            editor.PointerCapture = _ => false;
            gesture.Press(gesture.Image(10, 100));
            Assert.AreEqual(1, Distances(editor), "A refused capture never starts a draft.");
            gesture.Drag(gesture.Image(60, 110));
            gesture.Release(gesture.Image(60, 110));
            editor.FlushDocumentEdits();

            var distance = tab.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements.Single();
            AssertPoint(a, distance.StartPosition);
            AssertPoint(b, distance.EndPosition);
        });
    }

    [TestMethod]
    public void DraggingAMeasurementPointIsOneUndoableEdit()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("Distance");
            Point a = gesture.Image(30, 30), b = gesture.Image(110, 90), moved = gesture.Image(120, 40);
            gesture.Press(a);
            gesture.Drag(b);
            gesture.Release(b);
            editor.FlushDocumentEdits();
            var placed = tab.Session.Snapshot;

            var control = editor.ShapeCanvas.Children.OfType<DistanceMeasurementControl>().Single();
            control.StartDraggingPoint(1);
            gesture.Drag(b + new Vector(5, -20));
            gesture.Drag(moved);
            gesture.Hover(moved);
            gesture.Drag(gesture.Image(10, 120));
            editor.FlushDocumentEdits();

            var distance = tab.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements.Single();
            AssertPoint(a, distance.StartPosition);
            AssertPoint(moved, distance.EndPosition, "Moves after release must not drag the point.");
            Assert.AreNotSame(placed, tab.Session.Snapshot);

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(placed, tab.Session.Snapshot, "One undo restores the point.");
            AssertPoint(b, tab.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements.Single().EndPosition);
            await shell.Run.ExecuteAsync("Redo");
            AssertPoint(moved, tab.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements.Single().EndPosition);
        });
    }

    [TestMethod]
    public void SwitchingToolsMidDragDiscardsTheDraft()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("Rectangle");
            gesture.Press(gesture.Image(20, 20));
            gesture.Drag(gesture.Image(70, 60));
            Assert.AreEqual(1, editor.ShapeCanvas.Children.OfType<RectangleMeasurementControl>().Count());

            await shell.Run.ExecuteAsync("Circle");
            Assert.IsEmpty(editor.ShapeCanvas.Children.OfType<RectangleMeasurementControl>());
            gesture.Release(gesture.Image(70, 60));
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot);

            gesture.Press(gesture.Image(80, 64));
            gesture.Drag(gesture.Image(100, 64));
            gesture.Release(gesture.Image(100, 64));
            editor.FlushDocumentEdits();
            var measurements = tab.Session.Snapshot.CreatePackage().Measurements;
            Assert.IsEmpty(measurements.RectangleMeasurements);
            Assert.HasCount(1, measurements.CircleMeasurements);
        });
    }

    [TestMethod]
    public void MarkupShapeDragIsOneEditOnlyAfterRelease()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateLandmarks(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            var original = tab.Session.Snapshot;
            await shell.Run.ExecuteAsync("MarkupRectangle");
            Point a = gesture.Image(24, 30), b = gesture.Image(96, 84);
            gesture.Press(a);
            gesture.Drag(a + new Vector(20, 10));
            gesture.Drag(b);
            editor.FlushDocumentEdits();
            Assert.AreSame(original, tab.Session.Snapshot, "A shape still being dragged out is not an edit.");

            gesture.Release(b);
            gesture.Hover(b);
            editor.FlushDocumentEdits();
            var shape = tab.Session.Snapshot.CreatePackage().Measurements.MarkupShapes.Single();
            AssertPoint(a, shape.Point1);
            AssertPoint(b, shape.Point2);

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(original, tab.Session.Snapshot);
            Assert.IsEmpty(editor.ShapeCanvas.Children.OfType<MarkupShapeControl>());
            await shell.Run.ExecuteAsync("Redo");
            Assert.HasCount(1, tab.Session.Snapshot.CreatePackage().Measurements.MarkupShapes);
        });
    }

    [TestMethod]
    public void ConstructedEdgesBecomeThePerspectiveQuad()
    {
        using var scratch = new TestDirectory();
        WithEditor(scratch, CreateDocumentPhoto(scratch), async (shell, tab) =>
        {
            var editor = tab.Surface;
            var gesture = new Gesture(editor);
            await shell.Run.ExecuteAsync("ConstructionEdge");
            Assert.IsFalse(editor.ApplyConstructionToTransformButton.IsEnabled);

            // Trace the red patch with four edges; each edge starts on the previous one's end.
            Point[] corners = [gesture.Image(66, 44), gesture.Image(90, 44), gesture.Image(90, 77), gesture.Image(66, 77)];
            for (int i = 0; i < corners.Length; i++)
            {
                Point end = corners[(i + 1) % corners.Length];
                gesture.Press(corners[i]);
                gesture.Drag(corners[i] + ((end - corners[i]) / 2) + new Vector(0, 3));
                gesture.Drag(end);
                gesture.Release(end);
            }

            Assert.IsTrue(editor.ApplyConstructionToTransformButton.IsEnabled);
            editor.FlushDocumentEdits();
            var constructed = tab.Session.Snapshot;
            Assert.HasCount(1, constructed.CreatePackage().Measurements.Constructions);

            Click(editor.ApplyConstructionToTransformButton);
            Assert.IsTrue(editor.HasWorkspaceTransform());
            Ellipse[] handles = [editor.TopLeft, editor.TopRight, editor.BottomRight, editor.BottomLeft];
            for (int i = 0; i < handles.Length; i++)
                AssertPoint(corners[i], GeometryMathHelper.GetEllipseCenter(handles[i]));

            editor.AlsoCropAndScaleCheckBox.IsChecked = true;
            Click(editor.ApplyTransformButton);
            await WaitForEditAsync(tab, constructed);
            using var raster = new MagickImage(tab.Session.Snapshot.ImagePath);
            Assert.AreEqual(24d, raster.Width, 1.5);
            Assert.AreEqual(raster.Width, raster.Height);
            AssertPixel(raster, (int)raster.Width / 2, (int)raster.Height / 2, MagickColors.Red);
            AssertPixel(raster, 3, 3, MagickColors.Red);

            await shell.Run.ExecuteAsync("Undo");
            Assert.AreSame(constructed, tab.Session.Snapshot);
        }, AspectRatioItem.CreateCustom("Square", 1, 1));
    }

    /// <summary>Turns the image bounds on whatever the saved default is.</summary>
    private static async Task KeepHandlesOnImageAsync(WorkspaceShell shell, EditorSurface editor)
    {
        if (editor.WorkspaceAllowsOutsideHandles)
            await shell.Run.ExecuteAsync("ToggleAllowOutside");
        Assert.IsFalse(editor.WorkspaceAllowsOutsideHandles);
    }

    private static int Distances(EditorSurface editor) =>
        editor.ShapeCanvas.Children.OfType<DistanceMeasurementControl>().Count();

    private static Vector Translation(EditorSurface editor) => new(editor.canvasTranslate.X, editor.canvasTranslate.Y);

    private static void AssertPoint(Point expected, Point actual, string? message = null)
    {
        Assert.AreEqual(expected.X, actual.X, 0.01, $"X. {message}");
        Assert.AreEqual(expected.Y, actual.Y, 0.01, $"Y. {message}");
    }

    private static void AssertVector(Vector expected, Vector actual, string? message = null) =>
        AssertPoint((Point)expected, (Point)actual, message);

    /// <summary>
    /// Builds pointer events for a cursor held at a fixed place on screen, so positions relative
    /// to the canvas, image and editor change with the view exactly as WPF reports them.
    /// </summary>
    private sealed class Gesture
    {
        private readonly EditorSurface editor;

        public Gesture(EditorSurface editor)
        {
            this.editor = editor;
            editor.PointerCapture = _ => true;
            editor.UpdateLayout();
        }

        /// <summary>Canvas coordinates of a source pixel in the displayed image.</summary>
        public Point Image(double x, double y)
        {
            double scale = editor.MainImage.ActualWidth / SourceWidth;
            return editor.MainImage.TranslatePoint(new Point(x * scale, y * scale), editor.ShapeCanvas);
        }

        public CanvasPointerEvent At(Point canvas, bool left = false, bool middle = false, MouseButton? changed = null,
            ModifierKeys modifiers = ModifierKeys.None, object? source = null) =>
            AtSurface(editor.ShapeCanvas.TranslatePoint(canvas, editor), left, middle, changed, modifiers, source);

        public CanvasPointerEvent AtSurface(Point surface, bool left = false, bool middle = false, MouseButton? changed = null,
            ModifierKeys modifiers = ModifierKeys.None, object? source = null) => new(
            target => editor.TranslatePoint(surface, (UIElement)target),
            left ? MouseButtonState.Pressed : MouseButtonState.Released,
            middle ? MouseButtonState.Pressed : MouseButtonState.Released,
            changed, modifiers, source ?? editor.MainImage);

        public void Press(Point canvas) => editor.OnCanvasPointerDown(At(canvas, left: true, changed: MouseButton.Left));

        public void Drag(Point canvas) => editor.OnPointerMove(At(canvas, left: true));

        /// <summary>A move with every button up, which is how a capture owner learns a drag ended.</summary>
        public void Hover(Point canvas) => editor.OnPointerMove(At(canvas));

        public void Release(Point canvas) => editor.OnCanvasPointerUp(At(canvas, changed: MouseButton.Left));

        /// <summary>
        /// Presses a transform handle at <paramref name="grab"/> from its centre, drags it so the
        /// centre should land on <paramref name="target"/>, then moves with the buttons released.
        /// </summary>
        public void DragHandle(Ellipse handle, Point target, Vector grab = default)
        {
            Point center = GeometryMathHelper.GetEllipseCenter(handle);
            editor.OnTransformHandlePointerDown(handle, At(center + grab, left: true, changed: MouseButton.Left));
            Drag(center + ((target - center) / 2) + grab);
            Drag(target + grab);
            Hover(target + grab);
        }
    }
}