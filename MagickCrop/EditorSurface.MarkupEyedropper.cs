using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MagickCrop;

public partial class EditorSurface
{
    private bool isUpdatingMarkupColor;
    private CanvasTool markupEyedropperReturnTool = CanvasTool.MarkupPen;

    private void MarkupEyedropperButton_Click(object sender, RoutedEventArgs e) =>
        ActivateMarkupTool(CanvasTool.MarkupEyedropper);

    private bool TryPickMarkupColor(CanvasPointerEvent e)
    {
        if (markupTool != CanvasTool.MarkupEyedropper
            || e.ChangedButton != MouseButton.Left
            || e.LeftButton != MouseButtonState.Pressed
            || MainImage.Source is not BitmapSource source
            || MainImage.ActualWidth <= 0
            || MainImage.ActualHeight <= 0)
            return false;

        Point point = e.GetPosition(ShapeCanvas);
        if (point.X < 0 || point.Y < 0
            || point.X >= MainImage.ActualWidth || point.Y >= MainImage.ActualHeight)
            return false;

        Point pixelPoint = ConvertCanvasToImageCoordinates(point);
        int x = Math.Clamp((int)Math.Floor(pixelPoint.X), 0, source.PixelWidth - 1);
        int y = Math.Clamp((int)Math.Floor(pixelPoint.Y), 0, source.PixelHeight - 1);
        FormatConvertedBitmap converted = new(
            source, PixelFormats.Bgra32, null, 0);
        byte[] pixel = new byte[4];
        converted.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        Color color = Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        CanvasTool returnTool = markupEyedropperReturnTool;
        SetMarkupColor(color);
        ActivateMarkupTool(returnTool);
        if (returnTool == CanvasTool.MarkupSelect)
            ApplyColorToSelectedStrokes();
        HidePixelZoom();
        e.Handled = true;
        return true;
    }

    private void SetMarkupColor(Color color)
    {
        markupColor = color;
        MarkupCustomColorButton.Background = new SolidColorBrush(color);
        MarkupCustomColorButton.Tag = color.ToString();
        MarkupCustomColorButton.ToolTip = $"Custom color {color}";

        isUpdatingMarkupColor = true;
        try
        {
            ToggleButton? match = null;
            foreach (ToggleButton swatch in MarkupColorPalette.Children.OfType<ToggleButton>())
            {
                swatch.IsChecked = false;
                if (match is null && swatch != MarkupCustomColorButton
                    && swatch.Tag is string tag
                    && TryParseColor(tag, out Color swatchColor)
                    && swatchColor == color)
                    match = swatch;
            }
            (match ?? MarkupCustomColorButton).IsChecked = true;
        }
        finally
        {
            isUpdatingMarkupColor = false;
        }

        if (isMarkupPenMode) UpdateMarkupCanvasForPen();
        else if (isMarkupHighlighterMode) UpdateMarkupCanvasForHighlighter();
        else if (isMarkupSelectMode) ApplyColorToSelectedStrokes();
    }

    private static bool TryParseColor(string value, out Color color)
    {
        try
        {
            color = (Color)ColorConverter.ConvertFromString(value);
            return true;
        }
        catch (FormatException)
        {
            color = default;
            return false;
        }
    }
}
