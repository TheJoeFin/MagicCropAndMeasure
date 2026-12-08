using ImageMagick;
using MagickCrop.Helpers;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MagickCrop;

public partial class EditorSurface
{
    private const string EdgeExtensionTitle = "Edge extension";

    private void EdgeExtensionMenuItem_Click(object sender, RoutedEventArgs e)
    {
        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        CancelWorkspacePickers();
        SetLocalArea(false);
        UncheckAllBut();
        ShowEdgeExtensionControls();
    }

    private void ShowEdgeExtensionControls()
    {
        EdgeExtensionLeftBox.Text = EdgeExtensionTopBox.Text =
            EdgeExtensionRightBox.Text = EdgeExtensionBottomBox.Text = "0";
        edgeExtensionPreview = default;
        geometryTool = CanvasTool.EdgeExtension;
        EdgeExtensionButtonPanel.Visibility = Visibility.Visible;
        UpdateLayout();
        UpdateEdgeExtensionPreview();
        UpdateEdgeExtensionVisualScale();
        if (!edgeExtensionPreviewBounds.IsEmpty)
            ZoomToFitBounds(edgeExtensionPreviewBounds);
    }

    private void HideEdgeExtensionControls()
    {
        if (geometryTool == CanvasTool.EdgeExtension)
        {
            EndEdgeExtensionDrag();
            geometryTool = CanvasTool.None;
        }
        edgeExtensionPreviewBounds = Rect.Empty;
        EdgeExtensionOverlay.Visibility = Visibility.Collapsed;
        EdgeExtensionButtonPanel.Visibility = Visibility.Collapsed;
    }

    private void CancelEdgeExtensionButton_Click(object sender, RoutedEventArgs e)
    {
        HideEdgeExtensionControls();
        ReportWorkspaceViewport();
    }

    private async void ApplyEdgeExtensionButton_Click(object sender, RoutedEventArgs e)
    {
        if (geometryTool != CanvasTool.EdgeExtension || ViewModel.IsBusy)
            return;
        if (ViewModel.ImagePath is not { Length: > 0 } sourcePath || MainImage.Source is not BitmapSource source)
        {
            ShowEditorNotice("Open an image before extending its edges.", EdgeExtensionTitle, MessageBoxImage.Warning);
            return;
        }

        if (!TryReadEdgeExtension(out var extension))
        {
            ShowEditorNotice("Enter non-negative whole numbers of pixels for the edges to extend.",
                EdgeExtensionTitle, MessageBoxImage.Warning);
            return;
        }

        try
        {
            extension.GetOutputSize(source.PixelWidth, source.PixelHeight);
        }
        catch (ArgumentException ex)
        {
            ShowEditorNotice(ex.Message, EdgeExtensionTitle, MessageBoxImage.Warning);
            return;
        }

        UpdateLayout();
        Point oldOrigin = MainImage.TranslatePoint(new Point(), ShapeCanvas);
        double unitsX = MainImage.ActualWidth / source.PixelWidth;
        double unitsY = MainImage.ActualHeight / source.PixelHeight;
        if (unitsX <= 0 || unitsY <= 0)
        {
            ShowEditorNotice("The image is not ready to extend.", EdgeExtensionTitle, MessageBoxImage.Warning);
            return;
        }

        var oldGrid = (ImageGrid.Width, ImageGrid.Height);
        Stretch oldStretch = MainImage.Stretch;
        double gripWidth = ImageGrid.ColumnDefinitions[1].ActualWidth;
        double gripHeight = ImageGrid.RowDefinitions[1].ActualHeight;
        var allocate = WorkingImageAllocator;
        CommitPendingMarkupTextEdit();
        FlushDocumentEdits();
        EndEdgeExtensionDrag();
        EdgeExtensionOverlay.Visibility = Visibility.Collapsed;
        SetUiForLongTask("Extending image edges");

        try
        {
            string path;
            BitmapSource bitmap;
            try
            {
                (path, bitmap) = await Task.Run(() =>
                {
                    using var image = new MagickImage(sourcePath);
                    EdgeExtensionHelper.Extend(image, extension);
                    BitmapSource result = image.ToBitmapSource();
                    result.Freeze();
                    return (image.WriteToTempFile(MagickFormat.Png, allocate), result);
                });
            }
            catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException or
                                       ArgumentException or InvalidOperationException or NotSupportedException)
            {
                Trace.TraceError("Could not extend the image edges: {0}", ex.Message);
                ShowEditorNotice(ex.Message, EdgeExtensionTitle, MessageBoxImage.Error);
                return;
            }

            // Preserve the display scale for ordinary edits, but keep very large additions navigable.
            double displayWidth = bitmap.PixelWidth * unitsX;
            double displayHeight = bitmap.PixelHeight * unitsY;
            double maxDisplaySide = Math.Max(4 * ImageWidthConst, Math.Max(MainImage.ActualWidth, MainImage.ActualHeight));
            double projectionScale = Math.Min(1, maxDisplaySide / Math.Max(displayWidth, displayHeight));
            var newGrid = (displayWidth * projectionScale + gripWidth, displayHeight * projectionScale + gripHeight);
            var oldSize = new Size(source.PixelWidth, source.PixelHeight);
            var newSize = new Size(bitmap.PixelWidth, bitmap.PixelHeight);
            SetLayout(newGrid, Stretch.Fill, newSize);
            MainImage.Source = bitmap;
            UpdateLayout();
            Vector offset = (Vector)MainImage.TranslatePoint(
                new Point(extension.Left * unitsX * projectionScale, extension.Top * unitsY * projectionScale), ShapeCanvas)
                - (Vector)oldOrigin * projectionScale;
            bool rescale = projectionScale != 1;
            var overlays = offset != default || rescale ? CaptureOverlayBaseline() : null;
            var forward = new OverlayTransform(projectionScale, projectionScale, offset, rescale);
            ApplyTransform(forward);

            if (documentSession is null)
            {
                UndoRedo.AddUndo(new MagickImageUndoRedoItem(MainImage, sourcePath, path,
                    () =>
                    {
                        SetLayout(oldGrid, oldStretch, oldSize);
                        ApplyTransform(new OverlayTransform(1, 1, Rescale: rescale));
                    },
                    () =>
                    {
                        SetLayout(newGrid, Stretch.Fill, newSize);
                        ApplyTransform(forward);
                    }));
            }
            ViewModel.ImagePath = path;
            HideEdgeExtensionControls();
            CenterAndZoomToFit();

            void ApplyTransform(OverlayTransform transform)
            {
                if (overlays is null)
                    return;
                foreach (var apply in overlays.Measurements)
                    apply(transform);
                foreach (var apply in overlays.Markups)
                    apply(transform);
            }
        }
        finally
        {
            SetUiForCompletedTask();
            UpdateEdgeExtensionPreview();
        }

        void SetLayout((double Width, double Height) grid, Stretch stretch, Size raster)
        {
            ImageGrid.Width = grid.Width;
            ImageGrid.Height = grid.Height;
            MainImage.Stretch = stretch;
            ViewModel.ActualImageSize = raster;
        }
    }

    private bool TryReadEdgeExtension(out EdgeExtension extension)
    {
        extension = default;
        if (!TryReadPixels(EdgeExtensionLeftBox.Text, out int left) ||
            !TryReadPixels(EdgeExtensionTopBox.Text, out int top) ||
            !TryReadPixels(EdgeExtensionRightBox.Text, out int right) ||
            !TryReadPixels(EdgeExtensionBottomBox.Text, out int bottom))
            return false;

        extension = new(left, top, right, bottom);
        return true;
    }

    private static bool TryReadPixels(string text, out int pixels)
    {
        pixels = 0;
        return string.IsNullOrWhiteSpace(text) || (int.TryParse(text, out pixels) && pixels >= 0);
    }
}
