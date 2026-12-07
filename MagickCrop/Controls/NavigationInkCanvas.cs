using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;

namespace MagickCrop.Controls;

public sealed class NavigationInkCanvas : InkCanvas
{
    private readonly PenAndMouseRenderer renderer = new();
    private StylusDownEventArgs? filteredDown;

    static NavigationInkCanvas()
    {
        EventManager.RegisterClassHandler(typeof(NavigationInkCanvas), Stylus.StylusDownEvent,
            new StylusDownEventHandler((sender, e) => ((NavigationInkCanvas)sender).FilterDown(e)));
        StylusEventHandler filterProximity = (sender, e) => ((NavigationInkCanvas)sender).FilterProximity(e);
        EventManager.RegisterClassHandler(typeof(NavigationInkCanvas), Stylus.StylusInRangeEvent, filterProximity);
        EventManager.RegisterClassHandler(typeof(NavigationInkCanvas), Stylus.StylusInAirMoveEvent, filterProximity);
        EventManager.RegisterClassHandler(typeof(NavigationInkCanvas), Stylus.StylusOutOfRangeEvent, filterProximity);
    }

    public NavigationInkCanvas()
    {
        DynamicRenderer = renderer;
        IsEnabledChanged += (_, _) =>
        {
            if (IsEnabled)
                renderer.PenTablets = Tablet.TabletDevices.Cast<TabletDevice>()
                    .Where(tablet => tablet.Type == TabletDeviceType.Stylus).Select(tablet => tablet.Id).ToArray();
        };
    }

    private void FilterDown(StylusDownEventArgs e)
    {
        TabletDevice tablet = e.StylusDevice.TabletDevice;
        if (tablet.Type == TabletDeviceType.Touch)
        {
            // Run before the InkCanvas class handler, which would start an ink edit and capture the finger.
            filteredDown = e;
            e.Handled = true;
        }
        else
            AddPenTablet(tablet.Id);
    }

    private void FilterProximity(StylusEventArgs e)
    {
        TabletDevice tablet = e.StylusDevice.TabletDevice;
        // InkCanvas treats a stylus entering range as a reason to end a mouse stroke.
        if (tablet.Type == TabletDeviceType.Touch)
            e.Handled = true;
        else
            AddPenTablet(tablet.Id);
    }

    private void AddPenTablet(int tabletId)
    {
        if (!renderer.PenTablets.Contains(tabletId))
            renderer.PenTablets = [.. renderer.PenTablets, tabletId];
    }

    internal void ResumeTouchPromotion(StylusDownEventArgs e)
    {
        if (filteredDown != e)
            return;

        filteredDown = null;
        // The event has passed InkCanvas. WPF can now promote it to touch and start a manipulation.
        e.Handled = false;
    }

    private sealed class PenAndMouseRenderer : DynamicRenderer
    {
        // Raw packets can arrive on the pen thread, where WPF tablet objects cannot be queried.
        internal volatile int[] PenTablets = [];

        protected override void OnStylusDown(RawStylusInput input)
        {
            if (input.StylusDeviceId == 0 || PenTablets.Contains(input.TabletDeviceId))
                base.OnStylusDown(input);
        }
    }
}