using AvalonDock;
using AvalonDock.Core.Serialization;
using AvalonDock.Layout;
using AvalonDock.Serializer.Xml;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;

namespace MagickCrop.Workspace;

internal sealed class WorkspaceDockHost
{
    private const string RightPane = "workspace-right";
    private const string Envelope = "MagickCropWorkspace";
    private const double RightWidth = 244;
    private readonly DockingManager dock;
    private readonly ObservableCollection<WorkspaceTab> tabs = [];
    private readonly Dictionary<string, WorkspacePane> panes;
    private readonly HashSet<LayoutAnchorablePane> fittedPanes = [];
    private LayoutRoot? watchedLayout;
    private bool fitPending;
    private bool replacingLayout;

    internal WorkspaceDockHost(DockingManager dock, IEnumerable<WorkspacePane> registry)
    {
        this.dock = dock;
        WorkspaceDockSplitter.Enable(dock);
        Panes = registry.ToArray();
        panes = Panes.ToDictionary(pane => pane.Id, StringComparer.Ordinal);
        Tabs = new(tabs);
        dock.LayoutUpdateStrategy = new Placement();
        dock.LayoutChanged += (_, _) => WatchLayout();
        dock.Layout = DefaultLayout();
        WatchLayout();
        dock.SetBinding(DockingManager.DocumentsSourceProperty, new Binding { Source = Tabs });
        dock.SetBinding(DockingManager.AnchorablesSourceProperty, new Binding { Source = Panes });
        dock.ActiveContentChanged += (_, _) =>
        {
            if (!replacingLayout && dock.ActiveContent is WorkspaceTab tab && tabs.Contains(tab))
                SetActive(tab);
        };
        dock.DocumentClosing += (_, e) =>
        {
            e.Cancel = true;
            if (e.Document.Content is WorkspaceTab tab && tabs.Contains(tab))
                CloseRequested?.Invoke(tab);
        };
    }

    internal event Action<WorkspaceTab?>? ActiveChanged;
    internal event Action<WorkspaceTab>? CloseRequested;
    internal ReadOnlyObservableCollection<WorkspaceTab> Tabs { get; }
    internal IReadOnlyList<WorkspacePane> Panes { get; }
    internal WorkspaceTab? Active { get; private set; }

    internal void Add(WorkspaceTab tab)
    {
        tabs.Add(tab);
        Activate(tab);
    }

    internal void Remove(WorkspaceTab tab)
    {
        var selected = Active;
        var ordered = DocumentsInLayoutOrder().Select(document => (WorkspaceTab)document.Content).ToList();
        int previous = ordered.IndexOf(tab);
        if (!tabs.Contains(tab))
            return;

        replacingLayout = true;
        try
        {
            tabs.Remove(tab);
            if (previous >= 0)
                ordered.RemoveAt(previous);
            Activate(selected == tab ? ordered.ElementAtOrDefault(Math.Min(previous, ordered.Count - 1)) ?? tabs.FirstOrDefault() : selected);
        }
        finally
        {
            replacingLayout = false;
        }
    }

    internal void Activate(WorkspaceTab? tab)
    {
        if (tab is not null)
            FindDocument(tab).IsActive = true;
        else
            dock.ActiveContent = null;
        SetActive(tab);
    }

    private void SetActive(WorkspaceTab? tab)
    {
        if (Active == tab)
            return;
        Active = tab;
        ActiveChanged?.Invoke(tab);
    }

    internal void SelectNext(bool backwards)
    {
        var ordered = DocumentsInLayoutOrder().Select(item => (WorkspaceTab)item.Content).ToArray();
        if (ordered.Length == 0)
            return;
        int current = Array.IndexOf(ordered, Active);
        Activate(ordered[(current + (backwards ? ordered.Length - 1 : 1)) % ordered.Length]);
    }

    internal void UpdateTitle(WorkspaceTab tab)
    {
        var item = dock.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(candidate => candidate.Content == tab);
        if (item is not null)
            item.Title = tab.Title;
    }

    internal void ShowPane(string id)
    {
        if (dock.Layout.Descendents().OfType<LayoutAnchorable>()
            .FirstOrDefault(pane => pane.ContentId == id) is not { } item)
            return;
        if (item.IsHidden)
            item.Show();
        item.IsSelected = true;
    }

    internal void Reset() => ReplaceLayout(() => dock.Layout = DefaultLayout());

    internal void Save(Stream target)
    {
        using var buffer = new MemoryStream();
        new XmlLayoutSerializer(dock).Serialize(buffer);
        buffer.Position = 0;
        var root = XElement.Load(buffer);
        root.Descendants("LayoutDocument").Remove();
        root.Descendants("LayoutDocumentFloatingWindow").Remove();
        new XElement(Envelope, new XAttribute("version", 1), root).Save(target);
    }

    internal void Restore(Stream source)
    {
        using var reader = XmlReader.Create(source, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            MaxCharactersInDocument = 1024 * 1024
        });
        var root = XElement.Load(reader);
        if (root.Name != Envelope || (string?)root.Attribute("version") != "1" ||
            root.Element("LayoutRoot") is not { } layout)
            throw new InvalidDataException("This workspace layout version is not supported.");

        layout.Descendants("LayoutDocument").Remove();
        layout.Descendants("LayoutDocumentFloatingWindow").Remove();
        NormalizeFloatingBounds(layout);

        var available = new Dictionary<string, WorkspacePane>(panes, StringComparer.Ordinal);
        var serializer = new PaneSerializer(dock);
        serializer.LayoutSerializationCallback += (_, args) =>
        {
            if (args.Model is LayoutAnchorable item && item.ContentId is { } id && available.Remove(id, out var slot))
            {
                Placement.SetPane(item, slot);
                args.Content = slot;
            }
            else
                args.Cancel = true;
        };

        using var layoutText = new StringReader(layout.ToString(SaveOptions.DisableFormatting));
        ReplaceLayout(() => serializer.Deserialize(layoutText));
    }

    private void ReplaceLayout(Action replace)
    {
        var selected = Active;
        var order = DocumentsInLayoutOrder().Select(item => (WorkspaceTab)item.Content).ToArray();
        replacingLayout = true;
        try
        {
            replace();
            RestoreDocumentOrder(order);
            if (selected is not null)
                Activate(selected);
        }
        finally
        {
            replacingLayout = false;
        }
    }

    private IEnumerable<LayoutDocument> DocumentsInLayoutOrder() => dock.Layout.Descendents()
        .OfType<LayoutDocument>().Where(item => item.Content is WorkspaceTab tab && tabs.Contains(tab));

    private void RestoreDocumentOrder(WorkspaceTab[] order)
    {
        if (order.Length < 2)
            return;

        var priorities = order.Select((tab, index) => (tab, index)).ToDictionary(item => item.tab, item => item.index);
        foreach (var pane in dock.Layout.Descendents().OfType<LayoutDocumentPane>().ToArray())
        {
            var sorted = pane.Children.OrderBy(item =>
                item.Content is WorkspaceTab tab && priorities.TryGetValue(tab, out int index) ? index : int.MaxValue).ToArray();
            for (int i = 0; i < sorted.Length; i++)
            {
                int current = pane.Children.IndexOf(sorted[i]);
                if (current != i)
                    pane.MoveChild(current, i);
            }
        }
    }

    private static void NormalizeFloatingBounds(XElement layout)
    {
        var primary = SystemParameters.WorkArea;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (screen.Width < 120 || screen.Height < 90)
            screen = primary;
        foreach (var element in layout.Descendants())
        {
            double width = Constrain("FloatingWidth", Math.Min(120, screen.Width), screen.Width, Math.Min(320, screen.Width));
            double height = Constrain("FloatingHeight", Math.Min(90, screen.Height), screen.Height, Math.Min(360, screen.Height));
            Constrain("FloatingLeft", screen.Left, screen.Right - width, primary.Left + 24);
            Constrain("FloatingTop", screen.Top, screen.Bottom - height, primary.Top + 24);

            double Constrain(string name, double min, double max, double fallback)
            {
                double fallbackValue = Math.Clamp(fallback, min, max);
                var attribute = element.Attribute(name);
                if (attribute is null)
                    return fallbackValue;
                if (double.TryParse(attribute.Value, CultureInfo.InvariantCulture, out double value) &&
                    double.IsFinite(value) && value >= min && value <= max)
                    return value;
                attribute.Value = fallbackValue.ToString(CultureInfo.InvariantCulture);
                return fallbackValue;
            }
        }
    }

    // AvalonDock resets every pane in a vertical group to a star height whenever it rebuilds the
    // group's rows, so fixed-size panes would share space by fraction. A pane whose content has a
    // natural height is held at Auto instead and the remaining star panes absorb resizing. The
    // reset runs inside a guard that makes the grid ignore DockHeight changes, so restoring Auto
    // from PropertyChanged lands before the rows are built; outside the guard the grid copies the
    // value to its live row, which also undoes splitter drags against a fitted pane.
    private void WatchLayout()
    {
        if (watchedLayout != dock.Layout)
        {
            if (watchedLayout is not null)
                watchedLayout.Updated -= OnLayoutUpdated;
            foreach (var pane in fittedPanes)
                pane.PropertyChanged -= KeepFitHeight;
            fittedPanes.Clear();
            watchedLayout = dock.Layout;
            if (watchedLayout is not null)
                watchedLayout.Updated += OnLayoutUpdated;
        }
        FitPanes();
    }

    // Updated fires per reparented element, mid-drag included, so evaluate once the move settles.
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (fitPending)
            return;
        fitPending = true;
        dock.Dispatcher.BeginInvoke(() =>
        {
            fitPending = false;
            FitPanes();
        }, DispatcherPriority.Send);
    }

    private void FitPanes()
    {
        var fit = watchedLayout?.Descendents().OfType<LayoutAnchorablePane>().Where(FitsContent).ToHashSet() ?? [];
        foreach (var pane in fittedPanes.Where(pane => !fit.Contains(pane)).ToArray())
        {
            pane.PropertyChanged -= KeepFitHeight;
            fittedPanes.Remove(pane);
            if (pane.DockHeight.IsAuto)
                pane.DockHeight = new GridLength(1, GridUnitType.Star);
        }
        foreach (var pane in fit)
        {
            if (fittedPanes.Add(pane))
                pane.PropertyChanged += KeepFitHeight;
            pane.DockHeight = GridLength.Auto;
        }
    }

    private static bool FitsContent(LayoutAnchorablePane pane) =>
        pane.Parent is ILayoutOrientableGroup { Orientation: Orientation.Vertical } &&
        pane.Children.Count > 0 &&
        pane.Children.All(item => item.Content is WorkspacePane { FitsContent: true });

    private static void KeepFitHeight(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LayoutAnchorablePane.DockHeight) && sender is LayoutAnchorablePane { DockHeight.IsAuto: false } pane)
            pane.DockHeight = GridLength.Auto;
    }

    private LayoutDocument FindDocument(WorkspaceTab tab) =>
        dock.Layout.Descendents().OfType<LayoutDocument>().Single(item => item.Content == tab);

    // Panes stack on the right in registry order. A pane missing from a restored layout joins the
    // flexible one.
    private LayoutRoot DefaultLayout()
    {
        var right = new LayoutAnchorablePaneGroup { Orientation = Orientation.Vertical, DockWidth = new GridLength(RightWidth) };
        var flexible = Panes.LastOrDefault(pane => !pane.FitsContent) ?? Panes[^1];
        foreach (var pane in Panes)
        {
            var item = new LayoutAnchorable { Content = pane };
            Placement.SetPane(item, pane);
            var group = new LayoutAnchorablePane { Children = { item } };
            if (pane == flexible)
                group.Name = RightPane;
            right.Children.Add(group);
        }

        return new LayoutRoot
        {
            RootPanel = new LayoutPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new LayoutDocumentPane(), right }
            }
        };
    }

    private static LayoutAnchorablePane CreateRightPane() => new() { Name = RightPane, DockWidth = new GridLength(RightWidth) };

    private sealed class Placement : ILayoutUpdateStrategy
    {
        internal static void SetPane(LayoutAnchorable model, WorkspacePane pane)
        {
            model.ContentId = pane.Id;
            model.Title = pane.Title;
            model.CanDockAsTabbedDocument = false;
            model.CanClose = false;
            model.CanHide = true;
        }

        public bool BeforeInsertAnchorable(LayoutRoot layout, LayoutAnchorable item, ILayoutContainer destination)
        {
            if (item.Content is not WorkspacePane pane)
                return false;

            SetPane(item, pane);
            // Showing a hidden pane passes where it was; let AvalonDock put it back there.
            if (item.IsHidden && destination is ILayoutGroup { Root: var root } && root == layout)
                return false;
            var target = layout.RootPanel.Descendents().OfType<LayoutAnchorablePane>().FirstOrDefault(group => group.Name == RightPane);
            if (target is null)
            {
                var panel = layout.RootPanel;
                if (panel.Orientation != Orientation.Horizontal)
                {
                    layout.RootPanel = new LayoutPanel { Orientation = Orientation.Horizontal };
                    layout.RootPanel.Children.Add(panel);
                }
                target = CreateRightPane();
                layout.RootPanel.Children.Add(target);
            }

            target.Children.Add(item);
            return true;
        }

        public bool BeforeInsertDocument(LayoutRoot layout, LayoutDocument item, ILayoutContainer destination)
        {
            if (item.Content is WorkspaceTab tab)
            {
                item.ContentId = $"editor-{tab.Session.Id:N}";
                item.Title = tab.Title;
                item.CanFloat = false;
                item.ToolTip = tab.Session.SourcePath ?? tab.Session.DisplayName;
            }
            return false;
        }

        public void AfterInsertAnchorable(LayoutRoot layout, LayoutAnchorable item) { }
        public void AfterInsertDocument(LayoutRoot layout, LayoutDocument item) { }
    }

    private sealed class PaneSerializer(DockingManager dock) : XmlLayoutSerializer(dock)
    {
        protected override void FixupLayout(ISerializableLayoutRoot layout)
        {
            base.FixupLayout(layout);
            if (layout is not LayoutRoot root || !root.RootPanel.Descendents().OfType<LayoutDocumentPane>().Any())
                throw new InvalidDataException("The saved layout has no document area.");
        }
    }
}
