using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;
using System.Windows.Threading;

namespace MagickCrop.Controls;

public sealed class NavigationInkCanvas : InkCanvas
{
    // WPF's standard HID property GUID for the pen barrel button.
    private static readonly Guid BarrelButtonGuid =
        new("f0720328-663b-418f-85a6-9531ae3ecdfa");
    private readonly PenAndMouseRenderer renderer = new();
    private StylusDownEventArgs? filteredDown;
    private InkCanvasEditingMode? barrelEditingMode;

    /// <summary>
    /// Gets or sets whether a barrel-held stylus stroke temporarily uses ink selection.
    /// </summary>
    public bool EnableBarrelButtonSelection { get; set; }

    static NavigationInkCanvas()
    {
        EventManager.RegisterClassHandler(typeof(NavigationInkCanvas), Stylus.StylusDownEvent,
            new StylusDownEventHandler((sender, e) => ((NavigationInkCanvas)sender).FilterDown(e)));
        EventManager.RegisterClassHandler(typeof(NavigationInkCanvas), Stylus.StylusUpEvent,
            new StylusEventHandler((sender, _) => ((NavigationInkCanvas)sender).FilterUp()));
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
        {
            if (EnableBarrelButtonSelection && IsBarrelButtonDown(e.StylusDevice))
            {
                barrelEditingMode ??= EditingMode;
                EditingMode = InkCanvasEditingMode.Select;
            }
            AddPenTablet(tablet.Id);
        }
    }

    private static bool IsBarrelButtonDown(StylusDevice stylus) =>
        stylus.StylusButtons
            .Cast<StylusButton>()
            .Any(button =>
                button.Guid == BarrelButtonGuid
                && button.StylusButtonState == StylusButtonState.Down);

    private void FilterUp()
    {
        if (barrelEditingMode is not { } previousMode)
            return;

        barrelEditingMode = null;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (EditingMode == InkCanvasEditingMode.Select)
                    EditingMode = previousMode;
            },
            DispatcherPriority.Input);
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