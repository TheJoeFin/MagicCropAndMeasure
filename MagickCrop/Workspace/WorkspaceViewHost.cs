using MagickCrop.Helpers;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace MagickCrop.Workspace;

public sealed class WorkspaceViewHost : Decorator
{
    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(
        nameof(View), typeof(FrameworkElement), typeof(WorkspaceViewHost),
        new PropertyMetadata(null, (owner, _) =>
        {
            var host = (WorkspaceViewHost)owner;
            if (host.IsLoaded)
                host.Attach();
        }));

    public FrameworkElement? View
    {
        get => (FrameworkElement?)GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    public WorkspaceViewHost()
    {
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Child = null;
    }

    // Expose the dynamically attached editor under AvalonDock's selected tab.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void Attach()
    {
        if (View is { } view && VisualTreeHelper.GetParent(view) is WorkspaceViewHost previous && previous != this)
            previous.Child = null;
        Child = View;
    }
}

internal sealed class WorkspacePaneView : Grid
{
    private readonly ContentControl content = new();
    private readonly TextBlock placeholder = new() { Text = "Open a document to use this pane.", Margin = new(12), TextWrapping = TextWrapping.Wrap };

    internal WorkspacePaneView()
    {
        var dialogHost = new ContentPresenter();
        Children.Add(content);
        Children.Add(placeholder);
        Children.Add(dialogHost);
        EditorDialogs.SetHost(this, dialogHost);
    }

    internal void Show(FrameworkElement? view)
    {
        content.Content = view;
        placeholder.Visibility = view is null ? Visibility.Visible : Visibility.Collapsed;
    }
}
