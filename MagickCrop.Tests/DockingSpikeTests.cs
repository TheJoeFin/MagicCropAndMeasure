using AvalonDock;
using AvalonDock.Layout;
using MagickCrop.DockingSpike;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DockingSpikeTests
{
    [STATestMethod]
    public void NextDocumentUsesReorderedTabsInsteadOfSourceOrder()
    {
        var dock = new DockingManager();
        var workspace = CreateWorkspace(dock);
        workspace.OpenPair();
        // Two tabs always cycle to each other; a third distinguishes model order from source order.
        workspace.OpenDocuments("Order control");
        var first = workspace.Documents[0];
        var second = workspace.Documents[1];
        var third = workspace.Documents[2];
        Assert.AreSame(workspace.Documents, dock.DocumentsSource);

        var moved = GetDocument(dock, second);
        moved.IsActive = true;
        var group = (LayoutDocumentPane)moved.Parent;
        group.MoveChild(1, 0);
        CollectionAssert.AreEqual(new[] { second, first, third }, group.Children.Select(model => model.Content).ToArray());
        CollectionAssert.AreEqual(new[] { first, second, third }, workspace.Documents.ToArray());
        Assert.AreSame(second, workspace.ActiveDocument);
        Assert.AreSame(moved, group.SelectedContent);

        workspace.NextDocument();
        Assert.AreSame(first, workspace.ActiveDocument);
        Assert.AreSame(first, dock.ActiveContent);
        Assert.AreSame(GetDocument(dock, first), group.SelectedContent);
        workspace.NextDocument();
        Assert.AreSame(third, workspace.ActiveDocument);
        workspace.NextDocument();
        Assert.AreSame(second, workspace.ActiveDocument);
        StringAssert.Contains(workspace.CaptureHostingSnapshot(),
            $"Document tabs: {second.Title} ({second.Session.Id:N}) [selected] | {first.Title} ({first.Session.Id:N}) | {third.Title} ({third.Session.Id:N})");
    }

    [STATestMethod]
    public void MovingAndFloatingInspectorKeepsItsSlotAndDoesNotReplaceActiveDocument()
    {
        var dock = new DockingManager();
        var workspace = CreateWorkspace(dock, "inspector", "navigator");
        workspace.OpenPair();
        var tab = workspace.Documents[1];
        GetDocument(dock, tab).IsActive = true;
        Assert.AreSame(workspace.Panes, dock.AnchorablesSource);
        var inspector = GetPane(dock, "inspector");
        var navigator = GetPane(dock, "navigator");
        var slot = workspace.Panes[0];
        Assert.AreSame(slot, inspector.Content);
        Assert.AreEqual(AnchorSide.Right, inspector.Parent.GetSide());

        var left = new LayoutAnchorablePane { DockWidth = new GridLength(320) };
        dock.Layout.RootPanel.Children.Insert(0, left);
        left.Children.Add(inspector);
        left.Children.Add(navigator);
        dock.Layout.CollectGarbage();
        Assert.AreEqual(AnchorSide.Left, inspector.Parent.GetSide());
        CollectionAssert.AreEqual(new[] { inspector, navigator }, left.Children.ToArray());
        inspector.IsActive = true;
        Assert.AreSame(slot, dock.ActiveContent);
        Assert.AreSame(tab, workspace.ActiveDocument);
        var grouped = workspace.CaptureHostingSnapshot();
        StringAssert.Contains(grouped, "Inspector tabs (320 x ");
        StringAssert.Contains(grouped, "Inspector inspector [selected] | Inspector navigator");

        FloatModel(dock, inspector);
        // Return briefly to the tab, then simulate activation from the floating layout model.
        GetDocument(dock, tab).IsActive = true;
        inspector.IsActive = true;
        Assert.IsTrue(inspector.IsFloating);
        Assert.AreSame(slot, inspector.Content);
        Assert.AreSame(slot, dock.ActiveContent);
        Assert.AreSame(tab, workspace.ActiveDocument);
        var floating = workspace.CaptureHostingSnapshot();
        StringAssert.Contains(floating, "Dock active: Inspector inspector");
        StringAssert.Contains(floating, $"App active: {tab.Title} ({tab.Session.Id:N})");
        StringAssert.Contains(floating, "Floating window 1: inspectors");

        dock.ActiveContent = null;
        Assert.IsNull(dock.Layout.ActiveContent);
        Assert.AreSame(tab, workspace.ActiveDocument);
        StringAssert.Contains(workspace.CaptureHostingSnapshot(), "Dock active: (none)");

        inspector.Dock();
        CollectionAssert.AreEqual(new[] { inspector, navigator }, left.Children.ToArray());
        Assert.IsFalse(inspector.IsFloating);
        Assert.AreSame(slot, GetPane(dock, "inspector").Content);
        Assert.AreSame(tab, workspace.ActiveDocument);
        inspector.ToggleSingleAutoHide();
        Assert.IsTrue(inspector.IsAutoHidden);
        StringAssert.Contains(workspace.CaptureHostingSnapshot(), "Auto-hide Left: Inspector inspector");
        inspector.ToggleSingleAutoHide();
        Assert.AreSame(left, inspector.Parent);
        Assert.AreSame(slot, inspector.Content);
        Assert.AreSame(tab, workspace.ActiveDocument);
    }

    [STATestMethod]
    public void SplitAndFloatingDocumentModelsCanRemountTheSameEditorsAndNotes()
    {
        const string firstNotes = "Unsaved note for the first editor";
        const string secondNotes = "Unsaved note for the second editor";
        const string floatingNotes = "Additional edit made while floating";
        var dock = new DockingManager();
        var workspace = CreateWorkspace(dock);
        workspace.OpenPair();
        var first = workspace.Documents[0];
        var second = workspace.Documents[1];
        var firstModel = GetDocument(dock, first);
        var secondModel = GetDocument(dock, second);
        var secondSession = second.Session;
        var firstHost = MountEditor(firstModel);
        var initialHost = MountEditor(secondModel);
        EditorNotes(firstHost).Text = firstNotes;
        var notes = EditorNotes(initialHost);
        notes.Text = secondNotes;

        var originalPane = (LayoutDocumentPane)secondModel.Parent;
        var split = new LayoutDocumentPaneGroup { Orientation = Orientation.Vertical };
        dock.Layout.RootPanel.ReplaceChild(originalPane, split);
        split.Children.Add(originalPane);
        split.Children.Add(new LayoutDocumentPane { Children = { secondModel } });
        secondModel.IsActive = true;
        var splitHost = MountEditor(secondModel);
        UnmountEditor(initialHost);
        Assert.IsNull(initialHost.Child);
        Assert.AreSame(notes, EditorNotes(splitHost));
        Assert.AreEqual(secondNotes, EditorNotes(splitHost).Text);
        Assert.AreSame(second, workspace.ActiveDocument);
        var splitSnapshot = workspace.CaptureHostingSnapshot();
        StringAssert.Contains(splitSnapshot, "Top to bottom:");
        StringAssert.Contains(splitSnapshot, $"Document tabs: {first.Title} ({first.Session.Id:N})");
        StringAssert.Contains(splitSnapshot, $"Document tabs: {second.Title} ({second.Session.Id:N}) [selected]");

        UnmountEditor(splitHost);
        firstModel.IsActive = true;
        FloatModel(dock, secondModel);
        secondModel.IsActive = true;
        var floatingHost = MountEditor(secondModel);
        Assert.IsTrue(secondModel.IsFloating);
        Assert.AreSame(second, workspace.ActiveDocument);
        Assert.AreSame(notes, EditorNotes(floatingHost));
        Assert.AreEqual(secondNotes, EditorNotes(floatingHost).Text);
        EditorNotes(floatingHost).Text = floatingNotes;
        var floatingSnapshot = workspace.CaptureHostingSnapshot();
        StringAssert.Contains(floatingSnapshot, "Floating window 1: documents (comparison only)");
        Assert.IsFalse(floatingSnapshot.Contains(firstNotes, StringComparison.Ordinal));
        Assert.IsFalse(floatingSnapshot.Contains(floatingNotes, StringComparison.Ordinal));

        secondModel.DockAsDocument();
        var redockedHost = MountEditor(secondModel);
        UnmountEditor(floatingHost);
        Assert.IsNull(floatingHost.Child);
        Assert.IsFalse(secondModel.IsFloating);
        Assert.AreSame(originalPane, secondModel.Parent);
        Assert.AreSame(second.View, redockedHost.Child);
        Assert.AreSame(notes, EditorNotes(redockedHost));
        Assert.AreEqual(floatingNotes, EditorNotes(redockedHost).Text);
        Assert.AreEqual(firstNotes, EditorNotes(firstHost).Text);
        Assert.AreSame(secondSession, workspace.ActiveDocument?.Session);
        CollectionAssert.AreEquivalent(new[] { first, second }, DockedDocuments(dock).Select(model => model.Content).ToArray());
    }

    [STATestMethod]
    public void DockCloseWaitsForApprovalAndClosesOnlyTheRequestingDocument()
    {
        var dock = new DockingManager();
        SpikeDocument? requested = null;
        TaskCompletionSource<bool> decision = new();
        var workspace = new DockWorkspace(dock, CreatePanes("inspector"), document =>
        {
            Assert.IsNull(requested);
            requested = document;
            return decision.Task;
        }, _ => { });
        workspace.OpenPair();
        var first = workspace.Documents[0];
        var second = workspace.Documents[1];
        dock.ActiveContent = GetPane(dock, "inspector").Content;
        Assert.AreSame(first, workspace.ActiveDocument);
        GetPane(dock, "inspector").Hide();
        Assert.HasCount(2, workspace.Documents);

        GetDocument(dock, first).Close();
        Assert.HasCount(2, DockedDocuments(dock));
        Assert.IsNull(requested);
        PumpDispatcher(dock);
        Assert.AreSame(first.Session, requested);
        decision.SetResult(false);
        PumpDispatcher(dock);
        AssertCloseCompleted(workspace);
        Assert.HasCount(2, DockedDocuments(dock));
        Assert.AreEqual(0, workspace.ClosedCount);

        requested = null;
        decision = new();
        GetDocument(dock, first).Close();
        GetDocument(dock, first).Close();
        PumpDispatcher(dock);
        Assert.AreSame(first.Session, requested);
        GetDocument(dock, second).IsActive = true;
        decision.SetResult(true);
        PumpDispatcher(dock);
        AssertCloseCompleted(workspace);

        Assert.AreSame(second, workspace.Documents.Single());
        Assert.AreSame(second, workspace.ActiveDocument);
        Assert.AreSame(second, DockedDocuments(dock).Single().Content);
        Assert.AreEqual(1, workspace.ClosedCount);
    }

    [STATestMethod]
    public void PaneLayoutRoundTripsWithoutDocumentsAndDropsUnknownOrDuplicateEntries()
    {
        var dock = new DockingManager();
        var original = CreateWorkspace(dock, "docked", "hidden", "auto", "float", "obsolete");
        original.OpenPair();
        GetPane(dock, "hidden").Hide();
        GetPane(dock, "auto").ToggleSingleAutoHide();
        var floatModel = (LayoutAnchorableFloatingWindow)FloatModel(dock, GetPane(dock, "float"));
        floatModel.RootPanel.FloatingLeft = 100000;
        floatModel.RootPanel.FloatingTop = 100000;
        floatModel.RootPanel.FloatingWidth = 350;
        floatModel.RootPanel.FloatingHeight = 250;

        using var buffer = new MemoryStream();
        PaneLayoutFile.Save(dock, buffer);
        buffer.Position = 0;
        var xml = XElement.Load(buffer);
        Assert.IsEmpty(xml.Descendants("LayoutDocument"));
        var docPane = xml.Descendants("LayoutDocumentPane").Single();
        docPane.Add(new XElement("LayoutDocument", new XAttribute("ContentId", "document-stale")));
        var known = xml.Descendants("LayoutAnchorable").Single(item => (string?)item.Attribute("ContentId") == "docked");
        known.Parent!.Add(new XElement(known));
        using var fixture = new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()));

        var restartedDock = new DockingManager();
        var restarted = CreateWorkspace(restartedDock, "docked", "hidden", "auto", "float", "new");
        Assert.IsTrue(restarted.RestoreLayout(fixture));

        Assert.IsEmpty(restarted.Documents);
        Assert.IsEmpty(DockedDocuments(restartedDock));
        Assert.IsTrue(GetPane(restartedDock, "hidden").IsHidden);
        Assert.IsTrue(GetPane(restartedDock, "auto").IsAutoHidden);
        Assert.IsTrue(GetPane(restartedDock, "float").IsFloating);
        Assert.IsInstanceOfType<LayoutAnchorablePane>(GetPane(restartedDock, "new").Parent);
        CollectionAssert.AreEquivalent(new[] { "docked", "hidden", "auto", "float", "new" },
            restartedDock.Layout.Descendents().OfType<LayoutAnchorable>().Select(pane => pane.ContentId).ToArray());
    }

    [STATestMethod]
    public void ResetRemountsSameEditorAndKeepsSelectionAfterInvalidLayout()
    {
        var dock = new DockingManager();
        var workspace = CreateWorkspace(dock, "inspector");
        workspace.OpenPair();
        var first = workspace.Documents[0];
        var second = workspace.Documents[1];
        var oldHost = MountEditor(GetDocument(dock, second));
        Assert.AreSame(second.View, oldHost.Child);
        GetDocument(dock, second).IsActive = true;
        second.Session.ProbeCount = 3;

        using var malformed = new MemoryStream("<DockingSpikeLayout"u8.ToArray());
        GetPane(dock, "inspector").Hide();
        Assert.IsFalse(workspace.RestoreLayout(malformed));
        Assert.IsFalse(GetPane(dock, "inspector").IsHidden);

        using var incompatible = new MemoryStream("<DockingSpikeLayout version=\"99\"><LayoutRoot /></DockingSpikeLayout>"u8.ToArray());
        Assert.IsFalse(workspace.RestoreLayout(incompatible));

        workspace.ResetLayout();
        var newHost = MountEditor(GetDocument(dock, second));
        UnmountEditor(oldHost);

        Assert.IsNull(oldHost.Child);
        Assert.AreSame(second.View, newHost.Child);
        Assert.AreSame(second, workspace.ActiveDocument);
        Assert.AreSame(second, dock.Layout.ActiveContent?.Content);
        Assert.AreEqual(3, second.Session.ProbeCount);
        CollectionAssert.AreEquivalent(new[] { first, second }, DockedDocuments(dock).Select(model => model.Content).ToArray());

        workspace.RequestActiveClose();
        PumpDispatcher(dock);
        AssertCloseCompleted(workspace);
        Assert.HasCount(2, DockedDocuments(dock));
    }

    private static void PumpDispatcher(DockingManager dock)
        => dock.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static LayoutFloatingWindow FloatModel(DockingManager dock, LayoutContent content)
    {
        // The first Float() would schedule a native window. Move the same model into its floating container instead.
        var previous = (ILayoutGroup)content.Parent;
        ((ILayoutPreviousContainer)content).PreviousContainer = previous;
        content.PreviousContainerIndex = previous.IndexOfChild(content);
        LayoutFloatingWindow window = content switch
        {
            LayoutDocument document => new LayoutDocumentFloatingWindow
            {
                RootPanel = new LayoutDocumentPaneGroup { Children = { new LayoutDocumentPane { Children = { document } } } },
            },
            LayoutAnchorable inspector => new LayoutAnchorableFloatingWindow
            {
                RootPanel = new LayoutAnchorablePaneGroup { Children = { new LayoutAnchorablePane { Children = { inspector } } } },
            },
            _ => throw new ArgumentException("Expected a document or inspector.", nameof(content)),
        };
        dock.Layout.FloatingWindows.Add(window);
        dock.Layout.CollectGarbage();
        return window;
    }

    private static EditorHost MountEditor(LayoutDocument document)
    {
        var host = new EditorHost { View = ((DocumentTab)document.Content).View };
        host.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        return host;
    }

    private static void UnmountEditor(EditorHost host)
        => host.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

    private static TextBox EditorNotes(EditorHost host)
        => ((StackPanel)host.Child).Children.OfType<TextBox>().Single();

    private static void AssertCloseCompleted(DockWorkspace workspace)
    {
        Assert.IsTrue(workspace.PendingClose?.IsCompleted);
        workspace.PendingClose.GetAwaiter().GetResult();
    }

    private static DockWorkspace CreateWorkspace(DockingManager dock, params string[] panes)
        => new(dock, CreatePanes(panes), _ => Task.FromResult(false), _ => { });

    private static PaneSlot[] CreatePanes(params string[] ids)
    {
        var noop = new ProbeCommand(_ => { });
        return ids.Select(id => new PaneSlot(id, id, noop, noop, noop)).ToArray();
    }

    private static LayoutDocument[] DockedDocuments(DockingManager dock)
        => dock.Layout.Descendents().OfType<LayoutDocument>().ToArray();

    private static LayoutDocument GetDocument(DockingManager dock, DocumentTab tab)
        => DockedDocuments(dock).Single(document => document.Content == tab);

    private static LayoutAnchorable GetPane(DockingManager dock, string id)
        => dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(pane => pane.ContentId == id);
}
