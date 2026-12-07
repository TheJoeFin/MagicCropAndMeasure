using MagickCrop.Controls;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MagickCrop;

/// <summary>
/// The WPF pointer handlers. Each one wraps its routed event and the live device state in a
/// <see cref="CanvasPointerEvent"/> and forwards it to the gesture logic, which tests drive
/// directly with explicit coordinates and button state.
/// </summary>
public partial class EditorSurface
{
    /// <summary>
    /// Takes mouse capture for a gesture. Component tests replace it, because a hidden test window
    /// cannot rely on being granted OS capture, and because refusal has to be testable.
    /// </summary>
    internal Func<UIElement, bool> PointerCapture { get; set; } = static element => element.CaptureMouse();

    private bool CapturePointer(UIElement element) => PointerCapture(element);

    private static void Forward(MouseEventArgs e, Action<CanvasPointerEvent> gesture)
    {
        CanvasPointerEvent pointer = CanvasPointerEvent.FromInput(e);
        gesture(pointer);
        e.Handled = pointer.Handled;
    }

    private void ShapeCanvas_MouseDown(object sender, MouseButtonEventArgs e) => Forward(e, OnCanvasPointerDown);

    private void ShapeCanvas_MouseUp(object sender, MouseButtonEventArgs e) => Forward(e, OnCanvasPointerUp);

    private void TopLeft_MouseMove(object sender, MouseEventArgs e) => Forward(e, OnPointerMove);

    private void TopLeft_MouseDown(object sender, MouseButtonEventArgs e) =>
        Forward(e, pointer => OnTransformHandlePointerDown(sender, pointer));

    private void ImageResizeGrip_MouseDown(object sender, MouseButtonEventArgs e) => Forward(e, OnResizeGripPointerDown);

    private void MainGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!SuppressCanvasTouchMouse(e))
            Forward(e, OnViewportPointerDown);
    }

    private void MainGrid_PreviewMouseMove(object sender, MouseEventArgs e) => SuppressCanvasTouchMouse(e);

    private void MainGrid_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!SuppressCanvasTouchMouse(e))
            Forward(e, OnViewportPointerUp);
    }

    private void ResumeCanvasTouchPromotion(object sender, StylusDownEventArgs e)
    {
        if (e.Handled && e.OriginalSource is DependencyObject source)
            FindAncestor<NavigationInkCanvas>(source)?.ResumeTouchPromotion(e);
    }

    private bool SuppressCanvasTouchMouse(MouseEventArgs e)
    {
        if (!IsCanvasNavigationTouch(e.StylusDevice?.TabletDevice.Type, e.OriginalSource))
            return false;

        // Some touch contacts also produce legacy mouse messages. They must never enter an edit gesture.
        e.Handled = true;
        return true;
    }

    internal bool IsCanvasNavigationTouch(TabletDeviceType? deviceType, object? source) =>
        deviceType == TabletDeviceType.Touch && !IsOverCornerNavButton(source) &&
        source is Visual target && (target == MainGrid || target == ShapeCanvas || ShapeCanvas.IsAncestorOf(target));

    private void ShapeCanvas_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Only zoom when the mouse is over the canvas area so ScrollViewers elsewhere still work
        if (!MainGrid.IsMouseOver)
            return;

        Forward(e, pointer => OnCanvasWheel(pointer, e.Delta));
    }

    private void EdgeCorrectionMarker_MouseDown(object sender, MouseButtonEventArgs e) =>
        Forward(e, pointer => OnEdgeCorrectionMarkerPointerDown(sender, pointer));

    private void GridStraightenMarker_MouseDown(object sender, MouseButtonEventArgs e) =>
        Forward(e, pointer => OnGridStraightenMarkerPointerDown(sender, pointer));
}