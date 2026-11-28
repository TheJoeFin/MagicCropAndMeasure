using AvalonDock;
using AvalonDock.Layout;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Controls;
using System.Windows.Data;
using System.Xml;

namespace MagickCrop.DockingSpike;

internal sealed class DockWorkspace
{
    private readonly DockingManager _dock;
    private readonly Func<SpikeDocument, Task<bool>> _approveClose;
    private readonly Action<string> _report;
    private readonly ObservableCollection<DocumentTab> _documents = [];
    private bool _changingLayout;
    private DocumentTab? _closing;

    public ReadOnlyObservableCollection<DocumentTab> Documents { get; }
    public IReadOnlyList<PaneSlot> Panes { get; }
    internal DocumentTab? ActiveDocument { get; private set; }
    internal Task? PendingClose { get; private set; }
    internal int ClosedCount { get; private set; }

    internal DockWorkspace(DockingManager dock, IReadOnlyList<PaneSlot> panes,
        Func<SpikeDocument, Task<bool>> approveClose, Action<string> report)
    {
        _dock = dock;
        _approveClose = approveClose;
        _report = report;
        Documents = new(_documents);
        Panes = panes;

        _dock.LayoutUpdateStrategy = new DockPlacement();
        _dock.Layout = DockPlacement.CreateDefaultLayout();
        _dock.SetBinding(DockingManager.DocumentsSourceProperty, new Binding(nameof(Documents)) { Source = this });
        _dock.SetBinding(DockingManager.AnchorablesSourceProperty, new Binding(nameof(Panes)) { Source = this });
        _dock.ActiveContentChanged += OnDockActivation;
        _dock.DocumentClosing += OnDockClose;
    }

    internal void OpenPair()
    {
        OpenDocuments("Photo A", "Plan B");
        _report("Disposable documents are open.");
    }

    internal void OpenDocuments(params string[] titles)
    {
        foreach (var title in titles)
        {
            if (!_documents.Any(tab => tab.Title == title))
                _documents.Add(new DocumentTab(new SpikeDocument(title)));
        }

        Activate(ActiveDocument ?? _documents.FirstOrDefault());
    }

    internal void NextDocument()
    {
        var tabs = _dock.Layout.Descendents().OfType<LayoutDocument>()
            .Select(model => model.Content).OfType<DocumentTab>().ToArray();
        if (tabs.Length == 0)
        {
            _report("No document to switch to.");
            return;
        }

        Activate(tabs[(Array.IndexOf(tabs, ActiveDocument) + 1) % tabs.Length]);
    }

    internal void RequestActiveClose()
    {
        if (ActiveDocument is { } tab)
            FindDocument(tab).Close();
        else
            _report("No active document to close.");
    }

    private LayoutDocument FindDocument(DocumentTab tab)
        => _dock.Layout.Descendents().OfType<LayoutDocument>().Single(model => model.Content == tab);

    internal string CaptureHostingSnapshot()
    {
        var layout = _dock.Layout;
        var snapshot = new StringBuilder();
        snapshot.AppendLine("Hosting snapshot (dock model)");
        snapshot.AppendLine($"Dock active: {DescribeContent(_dock.ActiveContent)}");
        snapshot.AppendLine($"App active: {DescribeContent(ActiveDocument)}");
        snapshot.AppendLine("Main dock:");
        AppendLayout(layout.RootPanel, "  ");

        var floatNumber = 0;
        foreach (var window in layout.FloatingWindows)
        {
            var kind = window is LayoutDocumentFloatingWindow ? "documents (comparison only)" : "inspectors";
            snapshot.AppendLine($"Floating window {++floatNumber}: {kind}");
            foreach (var child in window.Children)
                AppendLayout(child, "  ");
        }

        foreach (var side in new[] { layout.LeftSide, layout.TopSide, layout.RightSide, layout.BottomSide })
        {
            foreach (var group in side.Children)
                snapshot.AppendLine($"Auto-hide {side.Side}: {DescribeTabs(group.Children)}");
        }

        if (layout.Hidden.Count > 0)
            snapshot.AppendLine($"Hidden inspectors: {DescribeTabs(layout.Hidden)}");

        return snapshot.ToString();

        void AppendLayout(ILayoutElement element, string indent)
        {
            switch (element)
            {
                case LayoutDocumentPane tabs:
                    snapshot.AppendLine($"{indent}Document tabs: {DescribeTabs(tabs.Children)}");
                    break;
                case LayoutAnchorablePane inspectors:
                    snapshot.AppendLine($"{indent}Inspector tabs ({inspectors.DockWidth} x {inspectors.DockHeight}): {DescribeTabs(inspectors.Children)}");
                    break;
                case ILayoutOrientableGroup group:
                    var direction = group.Orientation == Orientation.Horizontal ? "Left to right" : "Top to bottom";
                    snapshot.AppendLine($"{indent}{direction}:");
                    foreach (var child in group.Children)
                        AppendLayout(child, indent + "  ");
                    break;
            }
        }
    }

    private static string DescribeTabs(IReadOnlyCollection<LayoutContent> items) => items.Count == 0 ? "(empty)"
        : string.Join(" | ", items.Select(item => DescribeContent(item.Content) + (item.IsSelected ? " [selected]" : "")));

    private static string DescribeContent(object? content) => content switch
    {
        DocumentTab tab => $"{tab.Title} ({tab.Session.Id:N})",
        PaneSlot pane => $"Inspector {pane.Id}",
        null => "(none)",
        _ => "(unknown)",
    };

    internal void ShowPanes()
    {
        foreach (var pane in _dock.Layout.Hidden.ToArray())
            pane.Show();
        _report("Hidden panes shown.");
    }

    internal void ResetLayout() => ChangeLayout(() => _dock.Layout = DockPlacement.CreateDefaultLayout());

    internal bool RestoreLayout(Stream source)
    {
        try
        {
            ChangeLayout(() => PaneLayoutFile.Restore(_dock, Panes, source));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException
            or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            ResetLayout();
            _report($"Could not restore pane layout; using workspace defaults: {ex.Message}");
            return false;
        }
    }

    private void ChangeLayout(Action change)
    {
        var selected = ActiveDocument;
        _changingLayout = true;
        try
        {
            change();
            if (selected is not null)
                Activate(selected);
        }
        finally
        {
            _changingLayout = false;
        }
    }

    private void OnDockActivation(object? sender, EventArgs e)
    {
        if (!_changingLayout && _dock.ActiveContent is DocumentTab tab && _documents.Contains(tab))
            SetActiveDocument(tab);
    }

    private void Activate(DocumentTab? tab)
    {
        if (tab is not null)
            FindDocument(tab).IsActive = true;
        else
            _dock.ActiveContent = null;
        SetActiveDocument(tab);
    }

    private void SetActiveDocument(DocumentTab? tab)
    {
        if (ActiveDocument == tab)
            return;

        ActiveDocument = tab;
        _report(tab is not null ? $"Active document: {tab.Title}." : "No active document.");
    }

    private void OnDockClose(object? sender, DocumentClosingEventArgs e)
    {
        e.Cancel = true;
        if (e.Document.Content is not DocumentTab tab || !_documents.Contains(tab))
        {
            _report("Ignored a docking close request for an unknown document.");
            return;
        }

        if (_closing is not null)
        {
            _report($"Still waiting for the close decision for {_closing.Title}.");
            return;
        }

        _closing = tab;
        // Return the synchronous cancellation to AvalonDock before an approval can mutate the source.
        PendingClose = _dock.Dispatcher.InvokeAsync(() => CompleteCloseAsync(tab)).Task.Unwrap();
    }

    private async Task CompleteCloseAsync(DocumentTab tab)
    {
        try
        {
            if (!await _approveClose(tab.Session))
            {
                _report($"Close canceled for {tab.Title}.");
                return;
            }

            var selected = ActiveDocument;
            _documents.Remove(tab);
            ClosedCount++;
            Activate(selected == tab ? _documents.FirstOrDefault() : selected);
            _report($"Closed {tab.Title} once via DocumentsSource.");
        }
        finally
        {
            _closing = null;
        }
    }
}
