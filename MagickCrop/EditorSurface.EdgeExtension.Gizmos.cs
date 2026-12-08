using MagickCrop.Helpers;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MagickCrop;

public partial class EditorSurface
{
    private EdgeExtension edgeExtensionPreview;
    private Rect edgeExtensionPreviewBounds = Rect.Empty;
    private EdgeExtensionDrag? edgeExtensionDrag;
    private DispatcherTimer? edgeExtensionPanTimer;

    private readonly record struct EdgeExtensionDrag(EdgeExtensionSide Side, Point Origin, int InitialPixels, double UnitsPerPixel)
    {
        internal bool Horizontal => Side is EdgeExtensionSide.Left or EdgeExtensionSide.Right;
        internal int Direction => Side is EdgeExtensionSide.Left or EdgeExtensionSide.Top ? -1 : 1;
        internal double OutwardPixels(Point point) =>
            InitialPixels + Direction * (Horizontal ? point.X - Origin.X : point.Y - Origin.Y) / UnitsPerPixel;
    }

    private void EdgeExtensionInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (geometryTool != CanvasTool.EdgeExtension || MainImage.Source is not BitmapSource source)
            return;

        if (TryReadEdgeExtension(out var extension) && extension != edgeExtensionPreview &&
            extension.Fits(source.PixelWidth, source.PixelHeight))
        {
            edgeExtensionPreview = extension;
            UpdateEdgeExtensionPreview();
        }
    }

    private void UpdateEdgeExtensionPreview()
    {
        if (geometryTool != CanvasTool.EdgeExtension || ViewModel.IsBusy ||
            MainImage.Source is not BitmapSource source || MainImage.ActualWidth <= 0 || MainImage.ActualHeight <= 0)
            return;

        Point origin = MainImage.TranslatePoint(new Point(), ShapeCanvas);
        var image = new Rect(origin, MainImage.RenderSize);
        var extension = edgeExtensionPreview;
        double unitsX = image.Width / source.PixelWidth;
        double unitsY = image.Height / source.PixelHeight;
        var bounds = new Rect(new Point(image.Left - extension.Left * unitsX, image.Top - extension.Top * unitsY),
            new Point(image.Right + extension.Right * unitsX, image.Bottom + extension.Bottom * unitsY));
        edgeExtensionPreviewBounds = bounds;
        EdgeExtensionShading.Data = new GeometryGroup
        {
            FillRule = FillRule.EvenOdd,
            Children = { new RectangleGeometry(bounds), new RectangleGeometry(image) }
        };
        Canvas.SetLeft(EdgeExtensionOutline, bounds.Left);
        Canvas.SetTop(EdgeExtensionOutline, bounds.Top);
        EdgeExtensionOutline.Width = bounds.Width;
        EdgeExtensionOutline.Height = bounds.Height;
        double centerX = bounds.Left + bounds.Width / 2;
        double centerY = bounds.Top + bounds.Height / 2;
        PlaceHandle(EdgeExtensionLeftHandle, bounds.Left, centerY);
        PlaceHandle(EdgeExtensionTopHandle, centerX, bounds.Top);
        PlaceHandle(EdgeExtensionRightHandle, bounds.Right, centerY);
        PlaceHandle(EdgeExtensionBottomHandle, centerX, bounds.Bottom);
        EdgeExtensionOverlay.Visibility = Visibility.Visible;

        static void PlaceHandle(FrameworkElement handle, double x, double y)
        {
            Canvas.SetLeft(handle, x - handle.Width / 2);
            Canvas.SetTop(handle, y - handle.Height / 2);
        }
    }

    private void UpdateEdgeExtensionVisualScale()
    {
        if (geometryTool != CanvasTool.EdgeExtension)
            return;

        double inverseScale = 1 / Math.Max(MinZoom, canvasScale.ScaleX);
        var transform = new ScaleTransform(inverseScale, inverseScale);
        transform.Freeze();
        EdgeExtensionLeftHandle.RenderTransform = EdgeExtensionTopHandle.RenderTransform =
            EdgeExtensionRightHandle.RenderTransform = EdgeExtensionBottomHandle.RenderTransform = transform;
        EdgeExtensionOutline.StrokeThickness = 1.5 * inverseScale;
    }

    private bool TryBeginEdgeExtensionDrag(CanvasPointerEvent e)
    {
        if (edgeExtensionDrag is not null)
        {
            e.Handled = true;
            return true;
        }
        if (geometryTool != CanvasTool.EdgeExtension || ViewModel.IsBusy || e.ChangedButton != MouseButton.Left ||
            e.OriginalSource is not Border handle || MainImage.Source is not BitmapSource source)
            return false;

        EdgeExtensionSide side;
        if (handle == EdgeExtensionLeftHandle)
            side = EdgeExtensionSide.Left;
        else if (handle == EdgeExtensionTopHandle)
            side = EdgeExtensionSide.Top;
        else if (handle == EdgeExtensionRightHandle)
            side = EdgeExtensionSide.Right;
        else if (handle == EdgeExtensionBottomHandle)
            side = EdgeExtensionSide.Bottom;
        else
            return false;

        e.Handled = true;
        double unitsPerPixel = side is EdgeExtensionSide.Left or EdgeExtensionSide.Right
            ? MainImage.ActualWidth / source.PixelWidth : MainImage.ActualHeight / source.PixelHeight;
        if (unitsPerPixel <= 0 || !CapturePointer(MainGrid))
            return true;

        StopCanvasTranslateAnimation();
        edgeExtensionDrag = new(side, e.GetPosition(ShapeCanvas), edgeExtensionPreview[side], unitsPerPixel);
        Cursor = handle.Cursor;
        return true;
    }

    private bool TryMoveEdgeExtension(CanvasPointerEvent e)
    {
        if (edgeExtensionDrag is not { } drag)
            return false;

        e.Handled = true;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndEdgeExtensionDrag();
            return true;
        }

        SetEdgeExtensionDragAmount(drag, e.GetPosition(ShapeCanvas));
        if (MainGrid.IsMouseCaptured && GetEdgeExtensionPanStep(drag, e.GetPosition(MainGrid)) > 0)
        {
            if (edgeExtensionPanTimer is null)
                edgeExtensionPanTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input,
                    OnEdgeExtensionPanTick, Dispatcher);
            edgeExtensionPanTimer.Start();
        }
        else
            edgeExtensionPanTimer?.Stop();
        return true;
    }

    private bool TryFinishEdgeExtensionDrag(CanvasPointerEvent e)
    {
        if (edgeExtensionDrag is not { } drag)
            return false;

        e.Handled = true;
        if (e.ChangedButton == MouseButton.Left)
        {
            SetEdgeExtensionDragAmount(drag, e.GetPosition(ShapeCanvas));
            EndEdgeExtensionDrag();
        }
        return true;
    }

    private void EndEdgeExtensionDrag()
    {
        if (edgeExtensionDrag is null)
            return;

        edgeExtensionDrag = null;
        edgeExtensionPanTimer?.Stop();
        if (MainGrid.IsMouseCaptured)
            MainGrid.ReleaseMouseCapture();
        Cursor = null;
    }

    private void SetEdgeExtensionDragAmount(EdgeExtensionDrag drag, Point canvasPoint)
    {
        if (MainImage.Source is not BitmapSource source)
            return;

        int maximum = edgeExtensionPreview.MaximumMargin(drag.Side, source.PixelWidth, source.PixelHeight);
        int pixels = (int)Math.Round(Math.Clamp(drag.OutwardPixels(canvasPoint), 0, maximum));
        var input = drag.Side switch
        {
            EdgeExtensionSide.Left => EdgeExtensionLeftBox,
            EdgeExtensionSide.Top => EdgeExtensionTopBox,
            EdgeExtensionSide.Right => EdgeExtensionRightBox,
            _ => EdgeExtensionBottomBox
        };
        string text = pixels.ToString(CultureInfo.CurrentCulture);
        if (input.Text == text)
            return;

        edgeExtensionPreview = edgeExtensionPreview.WithMargin(drag.Side, pixels);
        input.Text = text;
        UpdateEdgeExtensionPreview();
    }

    private void OnEdgeExtensionPanTick(object? sender, EventArgs e)
    {
        if (!MainGrid.IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed)
            EndEdgeExtensionDrag();
        else if (!AdvanceEdgeExtensionPan(Mouse.GetPosition(MainGrid)))
            edgeExtensionPanTimer?.Stop();
    }

    internal bool AdvanceEdgeExtensionPan(Point viewportPoint)
    {
        if (edgeExtensionDrag is not { } drag)
            return false;

        double step = GetEdgeExtensionPanStep(drag, viewportPoint);
        if (step <= 0)
            return false;

        // Pan opposite the pull, so a stationary pointer keeps extending the canvas.
        if (drag.Horizontal)
            canvasTranslate.X -= drag.Direction * step;
        else
            canvasTranslate.Y -= drag.Direction * step;
        SetEdgeExtensionDragAmount(drag, MainGrid.TranslatePoint(viewportPoint, ShapeCanvas));
        return true;
    }

    private double GetEdgeExtensionPanStep(EdgeExtensionDrag drag, Point viewportPoint)
    {
        if (MainImage.Source is not BitmapSource source || edgeExtensionPreview[drag.Side] <= drag.InitialPixels)
            return 0;

        double axis = drag.Horizontal ? viewportPoint.X : viewportPoint.Y;
        double viewportExtent = drag.Horizontal ? MainGrid.ActualWidth : MainGrid.ActualHeight;
        double gap = drag.Direction < 0 ? axis : viewportExtent - axis;
        double speed = CanvasGestureMath.EdgeExtensionPanStep(gap);
        if (speed <= 0)
            return 0;

        double remainingPixels = edgeExtensionPreview.MaximumMargin(drag.Side, source.PixelWidth, source.PixelHeight)
            - drag.OutwardPixels(MainGrid.TranslatePoint(viewportPoint, ShapeCanvas));
        return Math.Clamp(remainingPixels * drag.UnitsPerPixel * canvasScale.ScaleX, 0, speed);
    }
}
