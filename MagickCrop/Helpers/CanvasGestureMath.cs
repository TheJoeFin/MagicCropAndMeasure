using System.Windows;
using System.Windows.Input;

namespace MagickCrop.Helpers;

/// <summary>
/// Coordinate decisions behind the editor's canvas gestures, kept free of WPF elements so
/// they can be checked exactly.
/// </summary>
internal static class CanvasGestureMath
{
    /// <summary>
    /// Movement on either axis, in canvas units, beyond which a press and release counts as a
    /// drag rather than a click.
    /// </summary>
    internal const double DragThreshold = 5;

    /// <summary>The smallest width or height the resize grip can drag the image to.</summary>
    internal const double MinimumResizeExtent = 50;

    internal static bool IsDrag(Point start, Point end) =>
        Math.Abs(end.X - start.X) > DragThreshold || Math.Abs(end.Y - start.Y) > DragThreshold;

    /// <summary>
    /// Keeps a transform handle inside the displayed image unless outside placement is allowed.
    /// An image that has not been laid out yet imposes no bounds.
    /// </summary>
    internal static Point ConstrainToImage(Point position, Size image, bool allowOutside)
    {
        if (allowOutside || image.Width <= 0 || image.Height <= 0)
            return position;

        return new Point(
            Math.Clamp(position.X, 0, image.Width),
            Math.Clamp(position.Y, 0, image.Height));
    }

    /// <summary>
    /// The offset an arrow key applies to a transform handle: one unit, ten with Shift, or a
    /// quarter with Ctrl. Returns a zero vector for any other key.
    /// </summary>
    internal static Vector NudgeOffset(Key key, ModifierKeys modifiers)
    {
        Vector direction = key switch
        {
            Key.Left => new Vector(-1, 0),
            Key.Right => new Vector(1, 0),
            Key.Up => new Vector(0, -1),
            Key.Down => new Vector(0, 1),
            _ => default,
        };

        double step = 1;
        if ((modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            step = 10;
        else if ((modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            step = 0.25;

        return direction * step;
    }

    /// <summary>The image grid size while the resize grip is dragged by <paramref name="drag"/>.</summary>
    internal static Size ResizeDragSize(Size start, Vector drag) => new(
        Math.Max(MinimumResizeExtent, start.Width + drag.X),
        Math.Max(MinimumResizeExtent, start.Height + drag.Y));

    internal static double EdgeExtensionPanStep(double gapToViewportEdge) =>
        14 * Math.Clamp(1 - gapToViewportEdge / 28, 0, 1);

    /// <summary>
    /// Projects the dragged display size back onto the full-resolution image, as pixels or as a
    /// percentage of the current size. Returns null until both sizes are positive.
    /// </summary>
    internal static (int Width, int Height)? ResizeTarget(Size actualImage, Size display, Size startDisplay, bool pixels)
    {
        if (actualImage.Width <= 0 || actualImage.Height <= 0 || display.Width <= 0 || display.Height <= 0)
            return null;

        double finalWidth = actualImage.Width * display.Width / startDisplay.Width;
        double finalHeight = actualImage.Height * display.Height / startDisplay.Height;
        if (pixels)
            return ((int)Math.Round(finalWidth), (int)Math.Round(finalHeight));

        return ((int)Math.Round(finalWidth / actualImage.Width * 100.0),
            (int)Math.Round(finalHeight / actualImage.Height * 100.0));
    }

    /// <summary>
    /// The translation that keeps <paramref name="canvasPoint"/> at the same viewport position
    /// when the scale changes from <paramref name="scale"/> to <paramref name="targetScale"/>.
    /// </summary>
    internal static Vector ZoomTranslation(double scale, Vector translation, double targetScale, Point canvasPoint)
    {
        double absoluteX = (canvasPoint.X * scale) + translation.X;
        double absoluteY = (canvasPoint.Y * scale) + translation.Y;
        return new Vector(absoluteX - (canvasPoint.X * targetScale), absoluteY - (canvasPoint.Y * targetScale));
    }

    /// <summary>Converts a viewport point into canvas coordinates under the current view.</summary>
    internal static Point ViewportToCanvas(Point viewport, Vector translation, double scale, double originOffset) => new(
        (viewport.X - originOffset - translation.X) / scale,
        (viewport.Y - originOffset - translation.Y) / scale);
}
