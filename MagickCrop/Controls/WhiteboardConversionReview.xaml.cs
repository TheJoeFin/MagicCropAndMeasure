using ImageMagick;
using MagickCrop.Helpers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

namespace MagickCrop.Controls;

public partial class WhiteboardConversionReview : UserControl
{
    private string imagePath = string.Empty;
    private bool analyzing;
    private bool initialized;
    private double previewZoom = 1;
    internal event EventHandler<bool>? AnalysisStateChanged;

    public WhiteboardConversionReview()
    {
        InitializeComponent();
    }

    internal bool RemoveSourceInk => RemoveSourceInkCheckBox.IsChecked == true;

    internal WhiteboardInkOptions Options => new()
    {
        Sensitivity = SensitivitySlider.Value,
        MinimumMarkSize = MinimumMarkSlider.Value,
        GapDistance = GapSlider.Value,
        Smoothing = SmoothingSlider.Value,
        InkThickness = InkThicknessSlider.Value,
        EdgeExclusion = EdgeSlider.Value / 100,
        PreserveSmallDots = KeepDotsCheckBox.IsChecked == true
    };

    internal void Initialize(string path)
    {
        imagePath = path;
        using MagickImage raster = new(path);
        var source = raster.ToBitmapSource();
        source.Freeze();
        PreviewImage.Source = source;

        double availableWidth = 840;
        double availableHeight = 560;
        double scale = Math.Min(
            availableWidth / source.PixelWidth,
            availableHeight / source.PixelHeight);
        PreviewSurface.Width = Math.Max(120, source.PixelWidth * scale);
        PreviewSurface.Height = Math.Max(80, source.PixelHeight * scale);
        Loaded += WhiteboardConversionReview_Loaded;
    }

    private async void WhiteboardConversionReview_Loaded(object sender, RoutedEventArgs e)
    {
        if (initialized)
            return;
        initialized = true;
        Loaded -= WhiteboardConversionReview_Loaded;
        await AnalyzeAsync();
    }

    internal List<Stroke> GetAcceptedStrokes(double canvasWidth, double canvasHeight)
    {
        double scaleX = canvasWidth / PreviewSurface.Width;
        double scaleY = canvasHeight / PreviewSurface.Height;
        return [.. PreviewInk.Strokes.Select(stroke =>
        {
            DrawingAttributes attributes = stroke.DrawingAttributes.Clone();
            attributes.Width *= (scaleX + scaleY) / 2;
            attributes.Height *= (scaleX + scaleY) / 2;
            StylusPointCollection points = new(
                stroke.StylusPoints.Select(point =>
                    new StylusPoint(
                        point.X * scaleX,
                        point.Y * scaleY,
                        point.PressureFactor)));
            return new Stroke(points, attributes);
        })];
    }

    private async void AnalyzeButton_Click(object sender, RoutedEventArgs e) =>
        await AnalyzeAsync();

    private void PreviewScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        SetPreviewZoom(previewZoom * (e.Delta > 0 ? 1.2 : 1 / 1.2));
        e.Handled = true;
    }

    private void ZoomInButton_Click(object sender, RoutedEventArgs e) =>
        SetPreviewZoom(previewZoom * 1.2);

    private void ZoomOutButton_Click(object sender, RoutedEventArgs e) =>
        SetPreviewZoom(previewZoom / 1.2);

    private void FitButton_Click(object sender, RoutedEventArgs e) =>
        SetPreviewZoom(1);

    private void SetPreviewZoom(double zoom)
    {
        previewZoom = Math.Clamp(zoom, 0.5, 8);
        PreviewZoomTransform.ScaleX = previewZoom;
        PreviewZoomTransform.ScaleY = previewZoom;
        ZoomText.Text = $"{previewZoom * 100:0}%";
    }

    private async Task AnalyzeAsync()
    {
        if (analyzing || string.IsNullOrEmpty(imagePath))
            return;
        analyzing = true;
        AnalyzeButton.IsEnabled = false;
        AnalysisProgressRing.Visibility = Visibility.Visible;
        StatusText.Text = "Detecting ink...";
        AnalysisStateChanged?.Invoke(this, true);
        try
        {
            WhiteboardInkConversion result = await WhiteboardInkConverter.AnalyzeAsync(
                imagePath, PreviewSurface.Width, PreviewSurface.Height, Options);
            PreviewInk.Strokes.Clear();
            foreach (Stroke stroke in result.Strokes)
                PreviewInk.Strokes.Add(stroke);
            StatusText.Text =
                $"{result.Strokes.Count} strokes. "
                + $"{result.RejectedComponents} isolated components filtered.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Conversion failed: {ex.Message}";
        }
        finally
        {
            analyzing = false;
            AnalyzeButton.IsEnabled = true;
            AnalysisProgressRing.Visibility = Visibility.Collapsed;
            AnalysisStateChanged?.Invoke(this, false);
        }
    }

    private void ShowSource_Changed(object sender, RoutedEventArgs e)
    {
        if (PreviewImage is not null)
            PreviewImage.Visibility =
                ShowSourceCheckBox.IsChecked == true ? Visibility.Visible : Visibility.Hidden;
    }

    private void EraseMode_Changed(object sender, RoutedEventArgs e)
    {
        if (PreviewInk is not null)
            PreviewInk.EditingMode =
                EraseModeCheckBox.IsChecked == true
                    ? InkCanvasEditingMode.EraseByStroke
                    : InkCanvasEditingMode.None;
    }
}

internal sealed record WhiteboardConversionSelection(
    List<Stroke> Strokes,
    WhiteboardInkOptions Options,
    bool RemoveSourceInk);

internal static class WhiteboardConversionDialog
{
    internal static Func<DependencyObject, string, double, double, Task<WhiteboardConversionSelection?>>?
        PromptOverride { get; set; }

    internal static async Task<WhiteboardConversionSelection?> ShowAsync(
        DependencyObject owner,
        string imagePath,
        double canvasWidth,
        double canvasHeight)
    {
        if (PromptOverride is { } prompt)
            return await prompt(owner, imagePath, canvasWidth, canvasHeight);
        if (EditorDialogs.GetHost(owner) is not { } host)
            return null;

        WhiteboardConversionReview review = new();
        review.Initialize(imagePath);
        Wpf.Ui.Controls.ContentDialog dialog = new()
        {
            Title = "Convert whiteboard to editable ink",
            Content = review,
            PrimaryButtonText = "Add reviewed ink",
            CloseButtonText = "Cancel",
            IsPrimaryButtonEnabled = false,
#pragma warning disable CS0618 // Editors host dialogs in a ContentPresenter; ContentDialogHost allows only one per window.
            DialogHost = host
#pragma warning restore CS0618
        };
        review.AnalysisStateChanged += (_, isAnalyzing) =>
            dialog.IsPrimaryButtonEnabled = !isAnalyzing;
        Wpf.Ui.Controls.ContentDialogResult result = await dialog.ShowAsync();
        return result != Wpf.Ui.Controls.ContentDialogResult.Primary
            ? null
            : new(
                review.GetAcceptedStrokes(canvasWidth, canvasHeight),
                review.Options,
                review.RemoveSourceInk);
    }
}
