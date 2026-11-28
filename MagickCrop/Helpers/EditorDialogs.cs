using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace MagickCrop.Helpers;

internal static class EditorDialogs
{
    internal static readonly RoutedEvent OverlayEditedEvent = EventManager.RegisterRoutedEvent(
        "OverlayEdited", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(EditorDialogs));

    internal static void NotifyOverlayEdited(UIElement overlay) => overlay.RaiseEvent(new RoutedEventArgs(OverlayEditedEvent));

    private static readonly DependencyProperty HostProperty = DependencyProperty.RegisterAttached(
        "Host", typeof(ContentPresenter), typeof(EditorDialogs),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    internal static void SetHost(DependencyObject editor, ContentPresenter presenter) =>
        editor.SetValue(HostProperty, presenter);

    internal static ContentPresenter? GetHost(DependencyObject source)
    {
        var host = (ContentPresenter?)source.GetValue(HostProperty);
        if (host is null)
            Trace.TraceWarning("No dialog host is available for {0}.", source.GetType().Name);
        return host;
    }
}
