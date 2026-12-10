using ImageMagick;
using MagickCrop.Helpers;
using MagickCrop.Models;
using MagickCrop.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MagickCrop;

public partial class EditorSurface
{
    private bool isWhiteboardMoveMode;
    private Point whiteboardMoveDragStart;
    private readonly List<Point> whiteboardMoveLassoCanvas = [];
    private readonly List<Point> whiteboardMoveShapePixels = [];
    private Rect whiteboardMoveSourceCanvas;
    private Rect whiteboardMoveDestinationCanvas;
    private Int32Rect whiteboardMoveSourcePixels;
    private string? whiteboardMoveSourcePath;

    private void MoveWhiteboardContentButton_Click(object sender, RoutedEventArgs e) =>
        BeginWhiteboardMove();

    private void BeginWhiteboardMove()
    {
        if (string.IsNullOrWhiteSpace(ViewModel.ImagePath)
            || MainImage.Source is not BitmapSource
            || MainImage.ActualWidth <= 0
            || MainImage.ActualHeight <= 0)
            return;

        HideCroppingControls();
        HideTransformControls();
        HideTriFoldControls();
        HideUnWarpControls();
        HideResizeControls();
        HideEdgeCorrectionControls();
        HideGridStraightenControls();
        HideThresholdControls();
        HideObjectEraseControls();
        DeactivateAllMarkupTools();
        UncheckAllBut();
        isWhiteboardMoveMode = true;
        WhiteboardMoveButtonPanel.Visibility = Visibility.Visible;
        WhiteboardMoveOverlay.Visibility = Visibility.Visible;
        ClearWhiteboardMoveSelection();
        Cursor = Cursors.Cross;
    }

    private void HideWhiteboardMoveControls()
    {
        isWhiteboardMoveMode = false;
        if (draggingMode is DraggingMode.WhiteboardMoveSelect or DraggingMode.WhiteboardMoveDrag)
            draggingMode = DraggingMode.None;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        WhiteboardMoveButtonPanel.Visibility = Visibility.Collapsed;
        WhiteboardMoveOverlay.Visibility = Visibility.Collapsed;
        ClearWhiteboardMoveSelection();
        Cursor = null;
    }

    private void ClearWhiteboardMoveSelection()
    {
        whiteboardMoveSourceCanvas = Rect.Empty;
        whiteboardMoveDestinationCanvas = Rect.Empty;
        whiteboardMoveSourcePixels = Int32Rect.Empty;
        whiteboardMoveSourcePath = null;
        ApplyWhiteboardMoveButton.IsEnabled = false;
        WhiteboardMoveProgressRing.Visibility = Visibility.Collapsed;
        whiteboardMoveLassoCanvas.Clear();
        whiteboardMoveShapePixels.Clear();
        WhiteboardMoveStatusText.Text = "Draw around the content to create a cutout.";
        WhiteboardMoveSourceMask.Visibility = Visibility.Collapsed;
        WhiteboardMovePatchPreview.Visibility = Visibility.Collapsed;
        WhiteboardMoveSelectionPath.Visibility = Visibility.Collapsed;
        WhiteboardMoveSelectionPath.Data = null;
        WhiteboardMoveSourceMask.Data = null;
        WhiteboardMovePatchPreview.Source = null;
        WhiteboardMovePatchPreview.Clip = null;
    }

    private bool TryStartWhiteboardMoveGesture(CanvasPointerEvent e)
    {
        if (!isWhiteboardMoveMode || e.ChangedButton != MouseButton.Left
            || e.LeftButton != MouseButtonState.Pressed
            || ViewModel.IsBusy)
            return false;

        Point point = ClampWhiteboardMovePoint(e.GetPosition(ShapeCanvas));
        if (!whiteboardMoveDestinationCanvas.IsEmpty
            && IsPointInsideWhiteboardMoveSelection(point))
        {
            whiteboardMoveDragStart = point;
            draggingMode = DraggingMode.WhiteboardMoveDrag;
            Cursor = Cursors.SizeAll;
        }
        else
        {
            ClearWhiteboardMoveSelection();
            whiteboardMoveLassoCanvas.Add(point);
            draggingMode = DraggingMode.WhiteboardMoveSelect;
            UpdateWhiteboardMoveSelection();
        }

        CapturePointer(this);
        e.Handled = true;
        return true;
    }

    private bool TryHandleWhiteboardMovePointer(CanvasPointerEvent e)
    {
        if (!isWhiteboardMoveMode)
            return false;

        Point point = ClampWhiteboardMovePoint(e.GetPosition(ShapeCanvas));
        if (draggingMode == DraggingMode.WhiteboardMoveSelect)
        {
            if (e.LeftButton == MouseButtonState.Released)
                FinishWhiteboardMoveSelection();
            else
            {
                if (whiteboardMoveLassoCanvas.Count == 0
                    || (point - whiteboardMoveLassoCanvas[^1]).Length >= 1.5)
                    whiteboardMoveLassoCanvas.Add(point);
                UpdateWhiteboardMoveSelection();
            }
            e.Handled = true;
            return true;
        }

        if (draggingMode == DraggingMode.WhiteboardMoveDrag)
        {
            if (e.LeftButton == MouseButtonState.Released)
            {
                draggingMode = DraggingMode.None;
                Cursor = Cursors.Cross;
                if (IsMouseCaptured)
                    ReleaseMouseCapture();
            }
            else
            {
                Vector delta = point - whiteboardMoveDragStart;
                whiteboardMoveDragStart = point;
                double left = Math.Clamp(
                    whiteboardMoveDestinationCanvas.Left + delta.X,
                    0,
                    MainImage.ActualWidth - whiteboardMoveDestinationCanvas.Width);
                double top = Math.Clamp(
                    whiteboardMoveDestinationCanvas.Top + delta.Y,
                    0,
                    MainImage.ActualHeight - whiteboardMoveDestinationCanvas.Height);
                whiteboardMoveDestinationCanvas = new Rect(
                    left, top,
                    whiteboardMoveDestinationCanvas.Width,
                    whiteboardMoveDestinationCanvas.Height);
                UpdateWhiteboardMoveVisuals();
            }
            e.Handled = true;
            return true;
        }

        return false;
    }

    private bool TryFinishWhiteboardMovePointer(CanvasPointerEvent e)
    {
        if (!isWhiteboardMoveMode || e.ChangedButton != MouseButton.Left)
            return false;

        if (draggingMode == DraggingMode.WhiteboardMoveSelect)
            FinishWhiteboardMoveSelection();
        else if (draggingMode == DraggingMode.WhiteboardMoveDrag)
        {
            draggingMode = DraggingMode.None;
            Cursor = Cursors.Cross;
            if (IsMouseCaptured)
                ReleaseMouseCapture();
        }
        else
            return false;

        e.Handled = true;
        return true;
    }

    private Point ClampWhiteboardMovePoint(Point point) =>
        new(
            Math.Clamp(point.X, 0, MainImage.ActualWidth),
            Math.Clamp(point.Y, 0, MainImage.ActualHeight));

    private void UpdateWhiteboardMoveSelection()
    {
        if (whiteboardMoveLassoCanvas.Count == 0)
            return;

        whiteboardMoveSourceCanvas = BoundsOf(whiteboardMoveLassoCanvas);
        whiteboardMoveDestinationCanvas = whiteboardMoveSourceCanvas;
        WhiteboardMoveSelectionPath.Data =
            BuildWhiteboardMoveGeometry(whiteboardMoveLassoCanvas);
        WhiteboardMoveSelectionPath.Visibility = Visibility.Visible;
    }

    private void FinishWhiteboardMoveSelection()
    {
        draggingMode = DraggingMode.None;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        if (whiteboardMoveLassoCanvas.Count < 3
            || whiteboardMoveSourceCanvas.Width < 4
            || whiteboardMoveSourceCanvas.Height < 4
            || Math.Abs(PolygonArea(whiteboardMoveLassoCanvas)) < 16)
        {
            ClearWhiteboardMoveSelection();
            Cursor = Cursors.Cross;
            return;
        }

        whiteboardMoveShapePixels.Clear();
        whiteboardMoveShapePixels.AddRange(
            whiteboardMoveLassoCanvas.Select(ConvertCanvasToImageCoordinates));
        whiteboardMoveSourcePixels = ConvertWhiteboardMovePointsToPixels(
            whiteboardMoveShapePixels);
        if (whiteboardMoveSourcePixels.Width <= 0 || whiteboardMoveSourcePixels.Height <= 0)
        {
            ClearWhiteboardMoveSelection();
            return;
        }

        whiteboardMoveSourceCanvas =
            ConvertWhiteboardMovePixelsToCanvas(whiteboardMoveSourcePixels);
        whiteboardMoveDestinationCanvas = whiteboardMoveSourceCanvas;

        if (MainImage.Source is not BitmapSource source)
            return;
        CroppedBitmap patch = new(source, whiteboardMoveSourcePixels);
        patch.Freeze();
        Geometry clip = BuildWhiteboardMoveLocalClip();
        WhiteboardMovePatchPreview.Source = patch;
        WhiteboardMovePatchPreview.Clip = clip;
        SetWhiteboardMoveElementRect(WhiteboardMovePatchPreview, whiteboardMoveDestinationCanvas);
        WhiteboardMovePatchPreview.Visibility = Visibility.Visible;
        WhiteboardMoveSourceMask.Data =
            BuildWhiteboardMoveGeometry(whiteboardMoveLassoCanvas);
        WhiteboardMoveSourceMask.Visibility = Visibility.Visible;
        ApplyWhiteboardMoveButton.IsEnabled = true;
        WhiteboardMoveStatusText.Text = "Drag the cutout, then apply to rebuild the background.";
        if (string.IsNullOrWhiteSpace(ViewModel.ImagePath))
            return;
        whiteboardMoveSourcePath = ViewModel.ImagePath;
    }

    private void UpdateWhiteboardMoveVisuals()
    {
        SetWhiteboardMoveElementRect(WhiteboardMovePatchPreview, whiteboardMoveDestinationCanvas);
        double deltaX = whiteboardMoveDestinationCanvas.Left - whiteboardMoveSourceCanvas.Left;
        double deltaY = whiteboardMoveDestinationCanvas.Top - whiteboardMoveSourceCanvas.Top;
        WhiteboardMoveSelectionPath.Data = BuildWhiteboardMoveGeometry(
            whiteboardMoveLassoCanvas.Select(point =>
                new Point(point.X + deltaX, point.Y + deltaY)));
    }

    private Geometry BuildWhiteboardMoveLocalClip() =>
        BuildWhiteboardMoveGeometry(
            whiteboardMoveLassoCanvas.Select(point => new Point(
                point.X - whiteboardMoveSourceCanvas.Left,
                point.Y - whiteboardMoveSourceCanvas.Top)));

    private static Geometry BuildWhiteboardMoveGeometry(IEnumerable<Point> points)
    {
        Point[] vertices = points as Point[] ?? [.. points];
        StreamGeometry geometry = new();
        if (vertices.Length > 0)
        {
            using StreamGeometryContext context = geometry.Open();
            context.BeginFigure(vertices[0], true, true);
            context.PolyLineTo(vertices.Skip(1).ToList(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static Rect BoundsOf(IReadOnlyList<Point> points)
    {
        double left = points.Min(point => point.X);
        double top = points.Min(point => point.Y);
        double right = points.Max(point => point.X);
        double bottom = points.Max(point => point.Y);
        return new Rect(left, top, right - left, bottom - top);
    }

    private static double PolygonArea(IReadOnlyList<Point> points)
    {
        double twiceArea = 0;
        for (int index = 0; index < points.Count; index++)
        {
            Point current = points[index];
            Point next = points[(index + 1) % points.Count];
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }
        return twiceArea / 2;
    }

    private bool IsPointInsideWhiteboardMoveSelection(Point point)
    {
        if (whiteboardMoveDestinationCanvas.IsEmpty
            || !whiteboardMoveDestinationCanvas.Contains(point))
            return false;

        Vector offset = new(
            whiteboardMoveDestinationCanvas.Left - whiteboardMoveSourceCanvas.Left,
            whiteboardMoveDestinationCanvas.Top - whiteboardMoveSourceCanvas.Top);
        Point sourcePoint = point - offset;
        return IsPointInPolygon(sourcePoint, whiteboardMoveLassoCanvas);
    }

    private static bool IsPointInPolygon(
        Point point,
        IReadOnlyList<Point> polygon)
    {
        bool inside = false;
        for (int index = 0, previous = polygon.Count - 1;
            index < polygon.Count;
            previous = index++)
        {
            Point currentPoint = polygon[index];
            Point previousPoint = polygon[previous];
            bool crosses = (currentPoint.Y > point.Y) != (previousPoint.Y > point.Y)
                && point.X < ((previousPoint.X - currentPoint.X)
                    * (point.Y - currentPoint.Y)
                    / (previousPoint.Y - currentPoint.Y))
                    + currentPoint.X;
            if (crosses)
                inside = !inside;
        }
        return inside;
    }

    private Int32Rect ConvertWhiteboardMoveRectToPixels(
        Rect displayRect,
        int? exactWidth = null,
        int? exactHeight = null)
    {
        if (MainImage.Source is not BitmapSource image)
            return Int32Rect.Empty;

        double scaleX = image.PixelWidth / MainImage.ActualWidth;
        double scaleY = image.PixelHeight / MainImage.ActualHeight;
        int width = exactWidth ?? Math.Max(1, (int)Math.Ceiling(displayRect.Right * scaleX)
            - (int)Math.Floor(displayRect.Left * scaleX));
        int height = exactHeight ?? Math.Max(1, (int)Math.Ceiling(displayRect.Bottom * scaleY)
            - (int)Math.Floor(displayRect.Top * scaleY));
        int x = Math.Clamp((int)Math.Round(displayRect.Left * scaleX), 0, image.PixelWidth - width);
        int y = Math.Clamp((int)Math.Round(displayRect.Top * scaleY), 0, image.PixelHeight - height);
        return new Int32Rect(x, y, width, height);
    }

    private Int32Rect ConvertWhiteboardMovePointsToPixels(
        IReadOnlyList<Point> points)
    {
        int left = (int)Math.Floor(points.Min(point => point.X));
        int top = (int)Math.Floor(points.Min(point => point.Y));
        int right = (int)Math.Ceiling(points.Max(point => point.X));
        int bottom = (int)Math.Ceiling(points.Max(point => point.Y));
        if (MainImage.Source is not BitmapSource image)
            return Int32Rect.Empty;
        left = Math.Clamp(left, 0, image.PixelWidth - 1);
        top = Math.Clamp(top, 0, image.PixelHeight - 1);
        right = Math.Clamp(right, left + 1, image.PixelWidth);
        bottom = Math.Clamp(bottom, top + 1, image.PixelHeight);
        return new Int32Rect(left, top, right - left, bottom - top);
    }

    private Rect ConvertWhiteboardMovePixelsToCanvas(Int32Rect region)
    {
        if (MainImage.Source is not BitmapSource image)
            return Rect.Empty;

        double scaleX = MainImage.ActualWidth / image.PixelWidth;
        double scaleY = MainImage.ActualHeight / image.PixelHeight;
        return new Rect(
            region.X * scaleX,
            region.Y * scaleY,
            region.Width * scaleX,
            region.Height * scaleY);
    }

    private static void SetWhiteboardMoveElementRect(FrameworkElement element, Rect rect)
    {
        Canvas.SetLeft(element, rect.Left);
        Canvas.SetTop(element, rect.Top);
        element.Width = rect.Width;
        element.Height = rect.Height;
    }

    private async void ApplyWhiteboardMoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!isWhiteboardMoveMode
            || whiteboardMoveSourcePath is not { } sourcePath)
            return;

        Int32Rect destination = ConvertWhiteboardMoveRectToPixels(
            whiteboardMoveDestinationCanvas,
            whiteboardMoveSourcePixels.Width,
            whiteboardMoveSourcePixels.Height);
        if (destination.X == whiteboardMoveSourcePixels.X
            && destination.Y == whiteboardMoveSourcePixels.Y)
        {
            WhiteboardMoveStatusText.Text = "Move the copy to a new position first.";
            return;
        }

        WhiteboardMoveProgressRing.Visibility = Visibility.Visible;
        WhiteboardMoveStatusText.Text = "Rebuilding the background...";
        SetUiForLongTask("Rebuilding board background");
        string? inpaintedPath = null;
        try
        {
            inpaintedPath = await WhiteboardContentMover.InpaintRegionAsync(
                sourcePath,
                whiteboardMoveShapePixels,
                WorkingImageAllocator);
            string resultPath = await WhiteboardContentMover.MoveRegionAsync(
                sourcePath,
                inpaintedPath,
                whiteboardMoveShapePixels,
                destination,
                WorkingImageAllocator);
            UndoRedo.AddUndo(new MagickImageUndoRedoItem(MainImage, sourcePath, resultPath));
            ViewModel.ImagePath = resultPath;
            using MagickImage image = new(resultPath);
            MainImage.Source = image.ToBitmapSource();
            ViewModel.ActualImageSize = new Size(image.Width, image.Height);
        }
        catch (Exception ex)
        {
            ShowEditorNotice($"Move board content failed: {ex.Message}", "Move Board Content", MessageBoxImage.Error);
        }
        finally
        {
            if (inpaintedPath is not null)
                AtomicFile.Delete(inpaintedPath);
            HideWhiteboardMoveControls();
            SetUiForCompletedTask();
        }
    }

    private void CancelWhiteboardMoveButton_Click(object sender, RoutedEventArgs e) =>
        HideWhiteboardMoveControls();
}
