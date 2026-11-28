using AvalonDock.Layout;
using System.Windows;
using System.Windows.Controls;

namespace MagickCrop.DockingSpike;

internal sealed class DockPlacement : ILayoutUpdateStrategy
{
    private const string RightPane = "spike-right";

    internal static LayoutRoot CreateDefaultLayout() => new()
    {
        RootPanel = new LayoutPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new LayoutDocumentPane(), CreateRightPane() },
        },
    };

    private static LayoutAnchorablePane CreateRightPane() => new()
    {
        Name = RightPane,
        DockWidth = new GridLength(250),
    };

    internal static void AttachPane(PaneSlot slot, LayoutAnchorable item)
    {
        item.ContentId = slot.Id;
        item.Title = slot.Title;
        item.CanDockAsTabbedDocument = false;
        item.CanClose = false;
        item.CanHide = true;
    }

    public bool BeforeInsertAnchorable(LayoutRoot layout, LayoutAnchorable item, ILayoutContainer destination)
    {
        if (item.Content is not PaneSlot slot)
            return false;

        AttachPane(slot, item);
        var pane = layout.RootPanel.Descendents().OfType<LayoutAnchorablePane>()
            .FirstOrDefault(candidate => candidate.Name == RightPane);
        if (pane is null)
        {
            pane = CreateRightPane();
            var panel = layout.RootPanel;
            if (panel.Orientation != Orientation.Horizontal)
            {
                layout.RootPanel = new LayoutPanel { Orientation = Orientation.Horizontal };
                layout.RootPanel.Children.Add(panel);
            }

            layout.RootPanel.Children.Add(pane);
        }

        pane.Children.Add(item);
        return true;
    }

    public bool BeforeInsertDocument(LayoutRoot layout, LayoutDocument item, ILayoutContainer destination)
    {
        if (item.Content is DocumentTab tab)
        {
            item.ContentId = $"document-{tab.Session.Id:N}";
            item.Title = tab.Title;
        }

        return false;
    }

    public void AfterInsertAnchorable(LayoutRoot layout, LayoutAnchorable item) { }
    public void AfterInsertDocument(LayoutRoot layout, LayoutDocument item) { }
}
