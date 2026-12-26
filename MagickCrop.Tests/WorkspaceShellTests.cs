using AvalonDock.Controls;
using AvalonDock.Layout;
using MagickCrop.Helpers;
using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using MagickCrop.Workspace;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorkspaceShellTests
{
    [TestMethod]
    [DataRow("", null, true)]
    [DataRow("project.mcm", null, true)]
    [DataRow("", "1", true)]
    [DataRow("", "0", false)]
    [DataRow("--workspace-preview", "0", true)]
    [DataRow("--LEGACY-WORKSPACE", null, false)]
    [DataRow("--workspace-preview --legacy-workspace", "1", false)]
    public void StartupDefaultsToWorkspaceAndHonorsExplicitOptOut(string arguments, string? setting, bool useWorkspace)
    {
        Assert.AreEqual(useWorkspace, App.ShouldUseWorkspace(arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries), setting));
    }

    [TestMethod]
    public void ActivationOpensAllExistingArgumentsAndReusesOpenTabs()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Activation-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            string first = Path.Combine(fixtures, "calibration-v1.mcm");
            string second = Path.Combine(fixtures, "calibration-source.png");
            using var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage);
            try
            {
                var args = new[] { first, "--workspace-preview", Path.Combine(scratch, "missing.mcm"), second, first };
                CollectionAssert.AreEqual(new[] { first, second, first }, WorkspaceActivationRequest.OpenPaths(args));
                Assert.IsTrue(await App.OpenWorkspaceActivationAsync(shell, new(WorkspaceActivationRequest.OpenPaths(args)),
                    bringToFront: false));
                CollectionAssert.AreEqual(new[] { first, second }, shell.DockHost.Tabs.Select(t => t.Session.SourcePath).ToArray());
                Assert.AreEqual(first, shell.DockHost.Active!.Session.SourcePath);

                string shared = WorkspaceActivationRequest.NewSharePath();
                File.Copy(second, shared);
                try
                {
                    Assert.IsTrue(await App.OpenWorkspaceActivationAsync(shell, new([], shared), bringToFront: false));
                    Assert.IsFalse(File.Exists(shared));
                    Assert.IsTrue(shell.DockHost.Active!.Session.IsDirty);
                }
                finally
                {
                    File.Delete(shared);
                }
                await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
                    App.OpenWorkspaceActivationAsync(shell, new([], second), bringToFront: false));
                Assert.IsTrue(File.Exists(second));
            }
            finally
            {
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void SecondaryActivationReceivesPrimaryResultAcrossThePipe()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string channel = $"MagickCrop.Tests.{Guid.NewGuid():N}";
            using var primary = new WorkspaceActivation(channel);
            using var secondary = new WorkspaceActivation(channel);
            Assert.IsTrue(primary.IsPrimary);
            Assert.IsFalse(secondary.IsPrimary);
            var delivered = new TaskCompletionSource<WorkspaceActivationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
            primary.Listen(request =>
            {
                delivered.SetResult(request);
                return Task.FromResult(false);
            });
            string[] paths = ["first.mcm", "folder with spaces\\b.png"];
            Assert.IsFalse(await secondary.ForwardAsync(new(paths)).WaitAsync(TimeSpan.FromSeconds(20)));
            CollectionAssert.AreEqual(paths, (await delivered.Task).Files);
        });
    }

    [TestMethod]
    [DataRow(Key.Z, ModifierKeys.Control, false, false, WorkspaceAction.Undo)]
    [DataRow(Key.Z, ModifierKeys.Control | ModifierKeys.Shift, false, false, WorkspaceAction.Redo)]
    [DataRow(Key.W, ModifierKeys.Control | ModifierKeys.Shift, false, false, WorkspaceAction.CloseAll)]
    [DataRow(Key.NumPad0, ModifierKeys.Control, false, false, WorkspaceAction.Fit)]
    [DataRow(Key.D1, ModifierKeys.Control, false, false, WorkspaceAction.ActualSize)]
    [DataRow(Key.T, ModifierKeys.None, false, false, WorkspaceAction.MarkupText)]
    [DataRow(Key.T, ModifierKeys.Shift, false, false, null)]
    [DataRow(Key.T, ModifierKeys.None, true, false, null)]
    [DataRow(Key.D, ModifierKeys.None, false, true, null)]
    [DataRow(Key.Space, ModifierKeys.None, false, false, null)]
    public void KeyMappingRespectsModifiersAndInputContext(Key key, ModifierKeys modifiers, bool typing, bool menuOpen, WorkspaceAction? expected) =>
        Assert.AreEqual(expected, WorkspaceShortcuts.Find(key, modifiers, typing, menuOpen));

    [TestMethod]
    [DataRow(ModifierKeys.None, false, false, false, WorkspaceAction.ApplyTool)]
    [DataRow(ModifierKeys.None, true, false, false, null)]
    [DataRow(ModifierKeys.None, false, true, false, null)]
    [DataRow(ModifierKeys.None, false, false, true, null)]
    [DataRow(ModifierKeys.Shift, false, false, false, null)]
    public void EnterAppliesTheToolUnlessTypingInAMenuOrOnAButton(ModifierKeys modifiers, bool typing, bool menuOpen,
        bool buttonFocused, WorkspaceAction? expected) =>
        Assert.AreEqual(expected, WorkspaceShortcuts.Find(Key.Enter, modifiers, typing, menuOpen, buttonFocused));

    [TestMethod]
    public void CompactChromeFitsMinimumWidthAndRailTracksTheActiveDocument()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-CompactChrome-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            // Own settings with tool labels off: this covers the icon rail.
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch), new AppSettingsService(scratch) { ShowToolLabels = false });
            var root = WpfTestDispatcher.DetachShellRoot(shell);
            root.Width = shell.MinWidth;
            root.Height = shell.MinHeight;
            using var source = new HwndSource(new HwndSourceParameters("Compact workspace chrome", 1180, 820) { WindowStyle = 0 });
            try
            {
                source.RootVisual = root;
                await LayoutAsync();

                var quickButtons = shell.QuickCommands.Children.OfType<Wpf.Ui.Controls.Button>().ToArray();
                Assert.IsTrue(quickButtons.All(button => button.Icon is not null && AutomationProperties.GetName(button).Length > 0));
                AssertShortcutsFit();
                Assert.IsFalse(shell.ExportShortcut.IsVisible, "Export should move to the File menu in a narrow window.");
                // The narrowest width that shows every shortcut.
                root.Width = 520;
                await LayoutAsync();
                AssertShortcutsFit();
                root.Width = 800;
                await LayoutAsync();
                AssertShortcutsFit();
                Assert.IsTrue(shell.ExportShortcut.IsVisible, "Export should return to the command bar when there is room.");
                Assert.IsTrue(shell.ToolRail.ActualWidth <= 36);
                Assert.IsFalse(shell.ToolRail.IsEnabled);

                var actions = MenuActions(shell.CommandMenu).Concat(MenuActions(shell.ToolRail))
                    .Concat(quickButtons.Select(button => (string)button.CommandParameter));
                CollectionAssert.AreEquivalent(Enum.GetNames<WorkspaceAction>(), actions.Distinct().ToArray());
                var fileMenu = (MenuItem)shell.CommandMenu.Items[0];
                fileMenu.IsSubmenuOpen = true;
                await LayoutAsync();
                Assert.IsTrue(fileMenu.Items.OfType<MenuItem>().Single(item => Equals(item.CommandParameter, "Export")).IsVisible);
                fileMenu.IsSubmenuOpen = false;

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                await LayoutAsync();
                var first = shell.DockHost.Active!;
                Assert.IsTrue(shell.ToolRail.IsEnabled);
                var pan = Tool("Pan");
                var distance = Tool("Distance");
                var shapes = Tool("Shapes and guides");
                var angle = shapes.Items.OfType<MenuItem>().Single(item => Equals(item.CommandParameter, "Angle"));
                Assert.IsTrue(pan.IsChecked);
                Assert.AreSame(shell.Run, angle.Command);
                shapes.IsSubmenuOpen = true;
                await LayoutAsync();
                Assert.IsTrue(((Popup)shapes.Template.FindName("PART_Popup", shapes)).IsOpen);
                Assert.IsTrue(angle.IsCheckable && angle.IsVisible);
                shapes.IsSubmenuOpen = false;

                await shell.Run.ExecuteAsync("Angle");
                await LayoutAsync();
                Assert.IsTrue(angle.IsChecked);
                Assert.AreEqual("Active", shapes.Tag);
                Assert.AreEqual("Angle", WorkspaceRail.GetPrimaryAction(shapes));
                var primary = (Wpf.Ui.Controls.Button)shapes.Template.FindName("PrimaryTool", shapes);
                Assert.AreSame(shell.Run, primary.Command);
                Assert.AreEqual("Angle", primary.CommandParameter);
                Assert.IsFalse(primary.IsHitTestVisible, "A click on the selected tool should open its choices.");
                // A tool's flyout choice and its one-click tile share a glyph that no other tool uses.
                var toolIcons = Leaves(shell.ToolRail.Items.OfType<MenuItem>())
                    .GroupBy(item => item.CommandParameter)
                    .Select(tool => tool.Select(item => IconIdentity(item.Icon)).Distinct().Single()).ToArray();
                Assert.HasCount(toolIcons.Length, toolIcons.Distinct());

                // The rail copies the active choice's icon, whether it is a filled glyph or a drawn one.
                var pickers = Tool("Pickers and regions");
                await shell.Run.ExecuteAsync("BlackPicker");
                await LayoutAsync();
                Assert.AreEqual("Eyedropper24 filled", IconIdentity(pickers.Icon));
                await shell.Run.ExecuteAsync("Rectangle");
                await LayoutAsync();
                Assert.AreEqual("RectangleLandscape24", IconIdentity(shapes.Icon));
                await shell.Run.ExecuteAsync("Angle");
                await LayoutAsync();
                Assert.AreEqual("drawn Angle", IconIdentity(shapes.Icon));
                Assert.AreNotSame(angle.Icon, shapes.Icon);
                Assert.IsFalse(pan.IsChecked);
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "legacy-defaults.mcm")));
                Assert.IsTrue(pan.IsChecked);
                Assert.IsFalse(angle.IsChecked);

                await shell.Run.ExecuteAsync("Distance");
                Assert.IsTrue(distance.IsChecked);
                shell.DockHost.Activate(first);
                Assert.IsTrue(angle.IsChecked);
                Assert.IsFalse(distance.IsChecked);
                await shell.Run.ExecuteAsync("Pan");
                Assert.IsTrue(pan.IsChecked);
                Assert.IsNull(shapes.Tag);
                Assert.AreEqual("Angle", WorkspaceRail.GetPrimaryAction(shapes));
                await LayoutAsync();
                Assert.IsTrue(((UIElement)shapes.Template.FindName("PrimaryTool", shapes)).IsHitTestVisible,
                    "A click on an unselected tool should select it.");
                Assert.IsTrue(await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray()));
                await LayoutAsync();
                Assert.IsTrue(shell.Welcome.IsVisible);
                Assert.IsFalse(shell.ToolRail.IsEnabled);
                Assert.IsFalse(shell.ToolOptionsRow.IsVisible);
                Assert.IsNotEmpty(shell.Recents);
            }

            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }

            MenuItem Tool(string name) => shell.ToolRail.Items.OfType<MenuItem>().Single(item => Equals(item.Header, name));

            static string IconIdentity(object icon) => icon switch
            {
                Wpf.Ui.Controls.SymbolIcon symbol => symbol.Filled ? $"{symbol.Symbol} filled" : $"{symbol.Symbol}",
                MagickCrop.Controls.AppIcon drawn => $"drawn {drawn.Kind}",
                _ => throw new AssertFailedException($"Unexpected rail icon {icon}.")
            };

            void AssertShortcutsFit()
            {
                var lastShortcut = shell.QuickCommands.Children.OfType<Wpf.Ui.Controls.Button>().Last(button => button.IsVisible);
                double shortcutEdge = lastShortcut.TranslatePoint(new Point(lastShortcut.ActualWidth, 0), root).X;
                Assert.IsTrue(shortcutEdge <= root.ActualWidth,
                    $"Shortcuts extend to {shortcutEdge:F0} in a {root.ActualWidth:F0} DIP window.");
                Assert.IsTrue(shell.CommandBar.ActualHeight <= 34, "Commands consumed more than one compact row.");
            }

            async Task LayoutAsync()
            {
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }

            static IEnumerable<string> MenuActions(ItemsControl menu) => menu.Items.OfType<MenuItem>()
                .SelectMany(item => item.CommandParameter is string action ? [action] : MenuActions(item));

            static IEnumerable<MenuItem> Leaves(IEnumerable<MenuItem> items) =>
                items.SelectMany(item => item.HasItems ? Leaves(item.Items.OfType<MenuItem>()) : [item]);
        });
    }

    [TestMethod]
    public void ToolRailUnfoldsGroupsIntoOneClickToolsWhenItHasRoom()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-RailRoom-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch), new AppSettingsService(scratch) { ShowToolLabels = false });
            var root = WpfTestDispatcher.DetachShellRoot(shell);
            const double titleBar = 32; // The detached root has no title bar, so heights below are window heights.
            const double tall = 1540; // Room for every tile above the labels toggle.
            root.Width = 800;
            root.Height = tall - titleBar;
            using var source = new HwndSource(new HwndSourceParameters("Tool rail room", 1180, 820) { WindowStyle = 0 });
            try
            {
                source.RootVisual = root;
                Assert.IsTrue(await shell.OpenAsync(fixture));
                await LayoutAsync();

                var flyouts = shell.ToolRail.Items.OfType<MenuItem>().Where(item => item.HasItems).ToArray();
                Assert.IsTrue(flyouts.All(flyout => !flyout.IsVisible), "Every group should unfold in a tall window.");
                var tiles = Shown().OfType<MenuItem>().ToArray();
                CollectionAssert.AreEquivalent(
                    flyouts.SelectMany(flyout => flyout.Items.OfType<MenuItem>()).Select(choice => choice.CommandParameter)
                        .Append("Pan").Append("Distance").ToArray(),
                    tiles.Select(tile => tile.CommandParameter).ToArray());
                Assert.IsTrue(tiles.All(tile => !tile.HasItems && ReferenceEquals(tile.Command, shell.Run)));
                var names = tiles.Select(tile => AutomationProperties.GetName(tile)).ToArray();
                Assert.AreEqual(names.Length, names.Distinct().Count(), string.Join(", ", names));
                Assert.AreEqual("Rectangle (R)", AutomationProperties.GetName(Tile("Rectangle")));
                Assert.AreEqual("Markup rectangle", AutomationProperties.GetName(Tile("MarkupRectangle")));
                Assert.AreEqual("MarkupRectangleRailTile", AutomationProperties.GetAutomationId(Tile("MarkupRectangle")));
                AssertRailFits();

                await shell.Run.ExecuteAsync("MarkupRectangle");
                await LayoutAsync();
                Assert.IsTrue(Tile("MarkupRectangle").IsChecked);
                Assert.IsFalse(Tile("Rectangle").IsChecked);
                Assert.IsFalse(Tile("Pan").IsChecked);

                // A default-height window unfolds the most important group first.
                root.Height = 820 - titleBar;
                await LayoutAsync();
                Assert.IsFalse(Flyout("Transform tools").IsVisible);
                Assert.IsTrue(Tile("Perspective").IsVisible);
                AssertRailFits();

                // The minimum window folds every group; each group button offers the last tool used.
                root.Height = shell.MinHeight - titleBar;
                await LayoutAsync();
                Assert.IsTrue(flyouts.All(flyout => flyout.IsVisible));
                Assert.IsTrue(Shown().OfType<MenuItem>().All(item => item.HasItems || item.CommandParameter is "Pan" or "Distance"));
                var markup = Flyout("Markup tools");
                Assert.AreEqual("Active", markup.Tag);
                Assert.AreEqual("MarkupRectangle", WorkspaceRail.GetPrimaryAction(markup));
                AssertRailFits();

                root.Height = tall - titleBar;
                await LayoutAsync();
                Assert.IsTrue(flyouts.All(flyout => !flyout.IsVisible));
                Assert.IsTrue(Tile("MarkupRectangle").IsVisible && Tile("MarkupRectangle").IsChecked);
            }
            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }

            IEnumerable<FrameworkElement> Shown() =>
                shell.ToolRail.Items.OfType<FrameworkElement>().Where(item => item.IsVisible);
            MenuItem Tile(string action) => shell.ToolRail.Items.OfType<MenuItem>()
                .Single(item => !item.HasItems && Equals(item.CommandParameter, action));
            MenuItem Flyout(string header) => shell.ToolRail.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));

            void AssertRailFits()
            {
                var shown = Shown().ToArray();
                Assert.IsFalse(shown[0] is Separator || shown[^1] is Separator, "The rail starts or ends with a separator.");
                Assert.IsFalse(shown.Zip(shown.Skip(1)).Any(pair => pair.First is Separator && pair.Second is Separator),
                    "The rail shows two separators in a row.");
                // Without labels the tools end above the labels toggle, with no need to scroll.
                var last = shown[^1];
                double bottom = last.TranslatePoint(new Point(0, last.ActualHeight), shell.ToolRailScroller).Y;
                Assert.IsTrue(bottom <= shell.ToolRailScroller.ActualHeight,
                    $"The rail overflows its {shell.ToolRailScroller.ActualHeight:0} DIP by {bottom - shell.ToolRailScroller.ActualHeight:0}.");
                Assert.IsTrue(shell.ToolLabelsToggle.IsVisible);
            }

            async Task LayoutAsync()
            {
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }
        });
    }

    [TestMethod]
    public void ToolLabelsListEveryToolByNameInAScrollingRailAndAreRemembered()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-RailLabels-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            var settings = new AppSettingsService(scratch);
            var shell = new WorkspaceShell(new WorkspaceStorage(Path.Combine(scratch, "first")), settings);
            WorkspaceShell? reopened = null;
            var root = WpfTestDispatcher.DetachShellRoot(shell);
            const double titleBar = 32; // The detached root has no title bar, so heights below are window heights.
            root.Width = 800;
            root.Height = shell.MinHeight - titleBar;
            using var source = new HwndSource(new HwndSourceParameters("Tool rail labels", 1180, 820) { WindowStyle = 0 });
            try
            {
                source.RootVisual = root;
                await LayoutAsync();
                Assert.IsTrue(settings.ShowToolLabels, "A new profile starts with named tools.");
                Assert.IsTrue(shell.ToolLabelsToggle.IsChecked == true && shell.ShowToolLabelsItem.IsChecked);
                Assert.IsTrue(WorkspaceRail.GetShowsLabels(shell.ToolRailHost));
                Assert.AreEqual("Show tool labels", AutomationProperties.GetName(shell.ToolLabelsToggle));
                await shell.Run.ExecuteAsync("ToggleToolLabels");
                await LayoutAsync();
                double compactWidth = shell.ToolRailHost.ActualWidth;

                // The view can change before any document is open; the menu item and the toggle agree.
                Assert.IsFalse(shell.ToolRail.IsEnabled);
                Assert.IsTrue(shell.ToolLabelsToggle.IsEnabled && shell.Run.CanExecute("ToggleToolLabels"));
                await shell.Run.ExecuteAsync("ToggleToolLabels");
                await LayoutAsync();
                Assert.IsTrue(shell.ToolLabelsToggle.IsChecked == true && shell.ShowToolLabelsItem.IsChecked);
                Assert.IsTrue(new AppSettingsService(scratch).ShowToolLabels, "The choice should be saved at once.");
                Assert.IsTrue(shell.ToolRailHost.ActualWidth > compactWidth * 4);

                Assert.IsTrue(await shell.OpenAsync(fixture));
                await LayoutAsync();
                var flyouts = shell.ToolRail.Items.OfType<MenuItem>().Where(item => item.HasItems).ToArray();
                Assert.IsTrue(flyouts.All(flyout => !flyout.IsVisible), "Labels put every tool in the list.");
                var tiles = Shown().OfType<MenuItem>().ToArray();
                CollectionAssert.AreEquivalent(
                    flyouts.SelectMany(flyout => flyout.Items.OfType<MenuItem>()).Select(choice => choice.CommandParameter)
                        .Append("Pan").Append("Distance").ToArray(),
                    tiles.Select(tile => tile.CommandParameter).ToArray());
                // The scroll bar is drawn over the list, so the tiles must stop short of it.
                var scrollBar = (ScrollBar)shell.ToolRailScroller.Template.FindName("PART_VerticalScrollBar", shell.ToolRailScroller);
                Assert.IsTrue(scrollBar.IsVisible);
                double scrollBarLeft = scrollBar.TranslatePoint(new Point(), shell.ToolRailScroller).X;
                foreach (var tile in tiles)
                {
                    var caption = (TextBlock)tile.Template.FindName("Caption", tile);
                    Assert.IsTrue(caption.IsVisible && caption.Text == (string)tile.Header && caption.Text.Length > 0);
                    Assert.IsTrue(caption.ActualWidth >= FullWidth(caption) - 0.5, $"'{caption.Text}' is cut short in the rail.");
                    double right = tile.TranslatePoint(new Point(tile.ActualWidth, 0), shell.ToolRailScroller).X;
                    Assert.IsTrue(right <= scrollBarLeft + 0.5,
                        $"'{caption.Text}' ends at {right:0}, under the scroll bar at {scrollBarLeft:0} ({scrollBar.ActualWidth:0} DIP wide).");
                }
                Assert.AreEqual("R", ((TextBlock)Tile("Rectangle").Template.FindName("Shortcut", Tile("Rectangle"))).Text);
                CollectionAssert.AreEqual(
                    new[] { "Transform tools", "Pickers and regions", "Measure", "Shapes and guides", "Construction tools", "Markup tools" },
                    Shown().OfType<Separator>().Select(WorkspaceRail.GetHeading).ToArray(),
                    "With labels, each group is named and the separators give way to the headings.");
                foreach (var heading in Shown().OfType<Separator>())
                {
                    var text = (TextBlock)VisualTreeHelper.GetChild(heading, 0);
                    Assert.AreEqual(WorkspaceRail.GetHeading(heading), text.Text, "The heading should draw its name.");
                    Assert.AreEqual(WorkspaceRail.GetHeading(heading), AutomationProperties.GetName(heading));
                }
                Assert.IsTrue(shell.ToolRailScroller.ScrollableHeight > 0, "A short window should scroll the list.");
                Assert.AreEqual(0, shell.ToolRailScroller.VerticalOffset);

                // A tool picked by its shortcut scrolls into view, and resizing does not fold the list.
                await shell.Run.ExecuteAsync("MarkupText");
                await LayoutAsync();
                Assert.IsTrue(Tile("MarkupText").IsChecked);
                Assert.IsTrue(shell.ToolRailScroller.VerticalOffset > 0);
                AssertInView(Tile("MarkupText"));
                root.Height = 820 - titleBar;
                await LayoutAsync();
                Assert.IsTrue(flyouts.All(flyout => !flyout.IsVisible));

                // A narrow window keeps the icon rail so the document keeps its room, says why, and keeps the choice.
                root.Width = shell.MinWidth;
                await LayoutAsync();
                Assert.AreEqual(compactWidth, shell.ToolRailHost.ActualWidth, 0.5);
                Assert.IsFalse(shell.ToolLabelsToggle.IsEnabled, "The toggle stays enabled in a narrow window.");
                // A menu item asks the command only when its menu opens, so ask the command for the View menu's item.
                Assert.IsFalse(shell.Run.CanExecute("ToggleToolLabels"));
                Assert.IsFalse(shell.ToolLabelsToggle.IsChecked == true || shell.ShowToolLabelsItem.IsChecked);
                Assert.AreEqual("Widen the window to show tool labels", shell.ToolLabelsToggle.ToolTip);
                Assert.IsTrue(new AppSettingsService(scratch).ShowToolLabels);
                root.Width = 800;
                await LayoutAsync();
                Assert.IsTrue(shell.ToolLabelsToggle.IsEnabled && shell.ToolLabelsToggle.IsChecked == true);
                Assert.IsTrue(shell.ToolRailHost.ActualWidth > compactWidth * 4);
                AssertInView(Tile("MarkupText"));

                // Back to icons: the rail fits the window again and the group shows the tool in use.
                root.Height = shell.MinHeight - titleBar;
                await LayoutAsync();
                await shell.Run.ExecuteAsync("ToggleToolLabels");
                await LayoutAsync();
                Assert.IsFalse(new AppSettingsService(scratch).ShowToolLabels);
                Assert.AreEqual(compactWidth, shell.ToolRailHost.ActualWidth, 0.5);
                Assert.AreEqual(0, shell.ToolRailScroller.VerticalOffset);
                Assert.IsTrue(flyouts.All(flyout => flyout.IsVisible), "The minimum window folds every group.");
                Assert.AreEqual("Active", flyouts.Single(flyout => Equals(flyout.Header, "Markup tools")).Tag);
                var shown = Shown().ToArray();
                Assert.IsFalse(shown.OfType<Separator>().Any(separator => WorkspaceRail.GetHeading(separator) is not null));
                Assert.IsFalse(shown.OfType<MenuItem>().Any(item => ((TextBlock)item.Template.FindName("Caption", item)).IsVisible));
                Assert.IsTrue(shown[^1].TranslatePoint(new Point(0, shown[^1].ActualHeight), shell.ToolRailScroller).Y
                    <= shell.ToolRailScroller.ActualHeight);

                // A new window opens in the view chosen last.
                await shell.Run.ExecuteAsync("ToggleToolLabels");
                reopened = new WorkspaceShell(new WorkspaceStorage(Path.Combine(scratch, "second")), new AppSettingsService(scratch));
                Assert.IsTrue(reopened.ToolLabelsToggle.IsChecked == true && reopened.ShowToolLabelsItem.IsChecked);
                Assert.IsTrue(WorkspaceRail.GetShowsLabels(reopened.ToolRailHost));
            }
            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                reopened?.Close();
                Directory.Delete(scratch, recursive: true);
            }

            IEnumerable<FrameworkElement> Shown() =>
                shell.ToolRail.Items.OfType<FrameworkElement>().Where(item => item.IsVisible);
            MenuItem Tile(string action) => shell.ToolRail.Items.OfType<MenuItem>()
                .Single(item => !item.HasItems && Equals(item.CommandParameter, action));

            void AssertInView(FrameworkElement item)
            {
                double top = item.TranslatePoint(new Point(), shell.ToolRailScroller).Y;
                Assert.IsTrue(top >= 0 && top + item.ActualHeight <= shell.ToolRailScroller.ViewportHeight + 0.5,
                    $"The active tool is at {top:0} in a {shell.ToolRailScroller.ViewportHeight:0} DIP list.");
            }

            static double FullWidth(TextBlock text)
            {
                var copy = new TextBlock
                {
                    Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize,
                    FontWeight = text.FontWeight, FontStyle = text.FontStyle
                };
                copy.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return copy.DesiredSize.Width;
            }

            async Task LayoutAsync()
            {
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }
        });
    }

    [TestMethod]
    public void ToolOptionsFollowTheActiveTabInOneCompactRow()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-ToolOptions-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var settings = new AppSettingsService(scratch) { DefaultAspectRatioId = "original" };
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch), settings);
            var root = WpfTestDispatcher.DetachShellRoot(shell);
            root.Width = shell.MinWidth;
            root.Height = shell.MinHeight;
            using var source = new HwndSource(new HwndSourceParameters("Tool options strip", 1180, 820) { WindowStyle = 0 });
            try
            {
                source.RootVisual = root;
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var first = shell.DockHost.Active!;
                long revision = first.Session.Revision;
                await LayoutAsync();

                await shell.Run.ExecuteAsync("Perspective");
                await LayoutAsync();
                var surface = first.Surface;
                Assert.AreEqual(shell.CommandBar.ActualHeight,
                    shell.ToolOptionsRow.TranslatePoint(new Point(), root).Y, 1);
                Assert.IsTrue(shell.ToolOptionsRow.ActualHeight <= 48, "The options strip should remain compact.");
                Assert.AreSame(surface.WorkspaceOptions, shell.ToolOptionsHost.Content);
                Assert.IsTrue(shell.ToolOptionsHost.IsAncestorOf(surface.AspectRatioPickerButton) && surface.AspectRatioPickerButton.IsVisible);
                Assert.IsTrue(surface.DetectShapeButton.IsVisible && surface.AlsoCropAndScaleCheckBox.IsVisible);
                Assert.IsTrue(surface.ApplyTransformButton.IsVisible && surface.CancelTransformButton.IsVisible);
                Assert.IsTrue(surface.CancelTransformButton.TranslatePoint(new Point(surface.CancelTransformButton.ActualWidth, 0), root).X
                    <= root.ActualWidth, "Cancel was clipped at the minimum window width.");
                Assert.AreSame(shell.ShellDialogHost, EditorDialogs.GetHost(surface.AspectRatioPickerButton));
                Assert.IsFalse(surface.BottomBorder.IsVisible);

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "legacy-defaults.mcm")));
                var second = shell.DockHost.Active!;
                await shell.Run.ExecuteAsync("MarkupPen");
                await LayoutAsync();
                Assert.AreSame(second.Surface.WorkspaceOptions, shell.ToolOptionsHost.Content);
                Assert.IsTrue(second.Surface.MarkupSizeSlider.IsVisible);
                Assert.IsFalse(surface.AspectRatioPickerButton.IsVisible);

                shell.DockHost.Activate(first);
                await LayoutAsync();
                Assert.IsTrue(surface.ApplyTransformButton.IsVisible);
                Assert.IsTrue(surface.HasWorkspaceTransform());
                surface.CancelTransformButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await LayoutAsync();
                Assert.IsFalse(surface.HasWorkspaceTransform());
                Assert.IsFalse(surface.ApplyTransformButton.IsVisible);
                Assert.AreEqual(revision, first.Session.Revision);

                await shell.Run.ExecuteAsync("Resize");
                await LayoutAsync();
                Assert.IsTrue(surface.WidthTextBox.IsVisible && surface.HeightTextBox.IsVisible);
                Assert.IsTrue(surface.ApplyResizeButton.IsVisible && surface.CancelResizeButton.IsVisible);
                Assert.AreEqual(surface.WidthTextBox.TranslatePoint(new Point(), root).Y,
                    surface.HeightTextBox.TranslatePoint(new Point(), root).Y, 1);
                var overlayOptions = VisualDescendants(shell.ToolOptionsHost).OfType<ToggleButton>()
                    .Single(button => AutomationProperties.GetName(button) == "Scale overlays");
                overlayOptions.IsChecked = true;
                await LayoutAsync();
                Assert.IsTrue(surface.ResizeScaleMeasurementsCheckBox.IsVisible);
                Assert.IsTrue(surface.ResizeScaleMarkupsCheckBox.IsVisible);

                shell.DockHost.Activate(second);
                await LayoutAsync();
                Assert.IsFalse(overlayOptions.IsChecked);
                Assert.IsFalse(surface.ResizeScaleMeasurementsCheckBox.IsVisible);
            }
            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }

            async Task LayoutAsync()
            {
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }

            static IEnumerable<DependencyObject> VisualDescendants(DependencyObject parent)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent, i);
                    yield return child;
                    foreach (var descendant in VisualDescendants(child))
                        yield return descendant;
                }
            }
        });
    }

    [TestMethod]
    public void DockedPanesRenderTheActiveEditorsControls()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-PaneRendering-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var root = shell.Dock;
            ((Panel)root.Parent).Children.Remove(root);
            root.Theme = new AvalonDock.Themes.ArcDarkTheme();
            root.Height = 760; // Tall enough for all three stacked panes at any display scale.
            using var source = new HwndSource(new HwndSourceParameters("Workspace pane rendering", 1180, 820)
            {
                WindowStyle = 0
            });
            try
            {
                source.RootVisual = root;
                await LayoutAsync();
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var first = shell.DockHost.Active!;
                long revision = first.Session.Revision;
                await AssertPanesAsync(first.Surface);
                await shell.Run.ExecuteAsync("Fit");
                var viewport = first.Surface.MainGrid.RenderSize;
                var imageSize = first.Surface.ImageGrid.RenderSize;
                double zoom = first.Surface.canvasScale.ScaleX;
                Assert.AreEqual(24, Math.Min(viewport.Width - imageSize.Width * zoom, viewport.Height - imageSize.Height * zoom), 0.1);
                first.Surface.CanvasZoomSlider.Value = 1.7;
                Assert.AreEqual(1.7, first.Surface.canvasScale.ScaleX, 0.0001);
                Assert.AreEqual(1.7.ToString("P0"), first.Surface.CanvasZoomText.Text);

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "legacy-defaults.mcm")));
                var second = shell.DockHost.Active!;
                await AssertPanesAsync(second.Surface);
                second.Surface.CanvasZoomSlider.Value = 2.3;
                shell.DockHost.Reset();
                shell.DockHost.Activate(first);
                await AssertPanesAsync(first.Surface);
                Assert.AreEqual(1.7, first.Surface.CanvasZoomSlider.Value, 0.0001);

                await shell.Run.ExecuteAsync("ActualSize");
                var image = first.Surface.MainImage;
                var bitmap = (BitmapSource)image.Source;
                var dpi = VisualTreeHelper.GetDpi(image);
                Assert.AreEqual(bitmap.PixelWidth, image.ActualWidth * first.Surface.canvasScale.ScaleX * dpi.DpiScaleX, 0.0001);
                Assert.AreEqual(bitmap.PixelHeight, image.ActualHeight * first.Surface.canvasScale.ScaleY * dpi.DpiScaleY, 0.0001);

                first.Surface.canvasTranslate.X = 42;
                await shell.Run.ExecuteAsync("ResetView");
                Assert.AreEqual(1.0, first.Surface.CanvasZoomSlider.Value);
                Assert.AreEqual(new Point(0, 0), new Point(first.Surface.canvasTranslate.X, first.Surface.canvasTranslate.Y));
                Assert.AreEqual(2.3, second.Surface.canvasScale.ScaleX, 0.0001);
                Assert.AreEqual(revision, first.Session.Revision);
            }
            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }

            async Task AssertPanesAsync(EditorSurface surface)
            {
                await LayoutAsync();
                Assert.IsTrue(root.IsAncestorOf(surface), "The active document is not mounted.");
                Assert.IsFalse(surface.CanvasNavigationBar.IsVisible, "The old canvas bar is still visible.");
                Assert.IsNull(surface.MainGrid.ContextMenu, "The old canvas controls can still be enabled from the canvas.");
                foreach (var (id, view) in new (string, FrameworkElement?)[]
                {
                    ("measurements", surface.WorkspaceMeasurements),
                    ("navigator", surface.WorkspaceNavigator),
                    ("histogram", surface.WorkspaceHistogram)
                })
                {
                    shell.DockHost.ShowPane(id);
                    await LayoutAsync();
                    Assert.IsNotNull(view, id);
                    Assert.IsTrue(root.IsAncestorOf(view), $"{id}: view is not in the dock's visual tree");
                    Assert.IsTrue(view.IsVisible && view.ActualHeight > 0, $"{id}: view is not visible or arranged");
                    if (id == "navigator")
                    {
                        Assert.IsTrue(view.IsAncestorOf(surface.CanvasZoomSlider) && surface.CanvasZoomSlider.IsVisible);
                        Assert.IsTrue(view.IsAncestorOf(surface.CanvasZoomText) && surface.CanvasZoomText.IsVisible);
                        Assert.IsTrue(view.IsAncestorOf(surface.CanvasMiniMap) && surface.CanvasMiniMap.IsVisible);
                    }
                    if (id == "measurements")
                    {
                        Assert.IsTrue(view.IsAncestorOf(surface.ScaleInput) && view.IsAncestorOf(surface.MeasurementUnits));
                        Assert.AreEqual(surface.ScaleInput.TranslatePoint(new Point(), view).Y,
                            surface.MeasurementUnits.TranslatePoint(new Point(), view).Y, 1);
                    }
                }
            }

            async Task LayoutAsync()
            {
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }
        });
    }

    [TestMethod]
    [DataRow(Orientation.Horizontal)]
    [DataRow(Orientation.Vertical)]
    public void DockSplitterPreviewsInsideTheWindowAndCommitsOnlyCompletedDrags(Orientation orientation)
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-DockSplitter-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.Dock;
            ((Panel)dock.Parent).Children.Remove(dock);
            var model = dock.Layout.RootPanel;
            model.Orientation = orientation;
            var document = model.Children.OfType<LayoutDocumentPane>().Single();
            var pane = model.Children.OfType<LayoutAnchorablePaneGroup>().Single();
            pane.DockHeight = new GridLength(244);
            var decorator = new AdornerDecorator { Child = dock };
            using var source = new HwndSource(new HwndSourceParameters("Workspace splitter", 1180, 820) { WindowStyle = 0 });
            try
            {
                source.RootVisual = decorator;
                Assert.IsTrue(await shell.OpenAsync(fixture));
                await LayoutAsync();

                var splitter = dock.LayoutRootPanel.Children.OfType<LayoutGridResizerControl>().Single();
                bool columns = orientation == Orientation.Horizontal;
                GridLength PaneSize() => columns ? pane.DockWidth : pane.DockHeight;
                GridLength DocumentSize() => columns ? document.DockWidth : document.DockHeight;
                var initialPane = PaneSize();
                var initialDocument = DocumentSize();
                int windows = Application.Current.Windows.Count;

                Drag(40, canceled: true);
                Assert.AreEqual(initialPane, PaneSize());
                Assert.AreEqual(initialDocument, DocumentSize());

                Drag(-40, canceled: false);
                await LayoutAsync();
                Assert.AreEqual(initialPane.Value + 40, PaneSize().Value, 0.5);
                Assert.IsTrue(DocumentSize().IsStar);
                Assert.IsLessThan(initialDocument.Value, DocumentSize().Value);

                Drag(5000, canceled: false);
                await LayoutAsync();
                // A stacked column's minimum height is the sum of its panes', which AvalonDock puts on the row.
                var column = dock.LayoutRootPanel.Children.OfType<FrameworkElement>()
                    .Single(child => child is ILayoutControl control && control.Model == pane);
                Assert.AreEqual(columns ? pane.DockMinWidth : dock.LayoutRootPanel.RowDefinitions[Grid.GetRow(column)].MinHeight,
                    PaneSize().Value, 0.5);

                splitter.RaiseEvent(new DragStartedEventArgs(0, 0));
                Assert.IsNotNull(decorator.AdornerLayer.GetAdorners(splitter));
                shell.DockHost.Reset();
                await LayoutAsync();
                Assert.IsNull(decorator.AdornerLayer.GetAdorners(splitter), "Replacing the layout should remove an active preview.");

                void Drag(double delta, bool canceled)
                {
                    try
                    {
                        splitter.RaiseEvent(new DragStartedEventArgs(0, 0));
                        Assert.AreEqual(windows, Application.Current.Windows.Count, "The resize preview must not create a window.");
                        var preview = decorator.AdornerLayer.GetAdorners(splitter);
                        Assert.IsNotNull(preview);
                        Assert.HasCount(1, preview);
                        Assert.IsFalse(preview[0].IsHitTestVisible);
                        var before = PaneSize();
                        splitter.RaiseEvent(new DragDeltaEventArgs(columns ? delta : 0, columns ? 0 : delta));
                        Assert.AreEqual(before, PaneSize(), "Previewing should not resize the pane before release.");
                    }
                    finally
                    {
                        splitter.RaiseEvent(new DragCompletedEventArgs(columns ? delta : 0, columns ? 0 : delta, canceled));
                    }
                    Assert.IsNull(decorator.AdornerLayer.GetAdorners(splitter), "The preview should be removed when the drag ends.");
                }
            }
            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }

            async Task LayoutAsync()
            {
                decorator.UpdateLayout();
                await decorator.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                decorator.UpdateLayout();
            }
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)] // Stock AvalonDock styling, as used in High Contrast.
    public void StackedFixedPanesFitTheirContentAndTheFlexiblePaneAbsorbsResizing(bool arcTheme)
    {
        // Saved from a real session: three panes stacked with fractional heights.
        const string stacked = """
            <MagickCropWorkspace version="1">
              <LayoutRoot>
                <RootPanel Orientation="Horizontal">
                  <LayoutDocumentPane DockWidth="1.0595382746051034*" />
                  <LayoutAnchorablePaneGroup DockWidth="229" Orientation="Vertical">
                    <LayoutAnchorablePane DockWidth="229" DockHeight="0.71705209784223*">
                      <LayoutAnchorable Title="Histogram" ContentId="histogram" IsSelected="true" CanDockAsTabbedDocument="false" />
                    </LayoutAnchorablePane>
                    <LayoutAnchorablePane DockHeight="1.0243401059577977*">
                      <LayoutAnchorable Title="Navigator" ContentId="navigator" IsSelected="true" CanDockAsTabbedDocument="false" />
                    </LayoutAnchorablePane>
                    <LayoutAnchorablePane DockHeight="1.6659436008676791*">
                      <LayoutAnchorable Title="Measure" ContentId="measurements" IsSelected="true" CanDockAsTabbedDocument="false" />
                    </LayoutAnchorablePane>
                  </LayoutAnchorablePaneGroup>
                </RootPanel>
                <TopSide /><RightSide /><LeftSide /><BottomSide /><FloatingWindows /><Hidden />
              </LayoutRoot>
            </MagickCropWorkspace>
            """;
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-FittedPanes-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var root = shell.Dock;
            ((Panel)root.Parent).Children.Remove(root);
            root.Theme = arcTheme ? new AvalonDock.Themes.ArcDarkTheme() : null;
            using var source = new HwndSource(new HwndSourceParameters("Fitted panes", 1180, 820) { WindowStyle = 0 });
            try
            {
                source.RootVisual = root;
                root.Height = 760;
                await LayoutAsync();
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                using (var layout = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(stacked)))
                    shell.DockHost.Restore(layout);
                await LayoutAsync();
                AssertFitted();
                double histogram = Height("histogram"), navigator = Height("navigator"), measure = Height("measurements");

                shell.DockHost.Reset();
                await LayoutAsync();
                var column = root.Layout.RootPanel.Children.OfType<LayoutAnchorablePaneGroup>().Single();
                Assert.AreEqual(Orientation.Vertical, column.Orientation);
                CollectionAssert.AreEqual(new[] { "histogram", "navigator", "measurements" },
                    column.Descendents().OfType<LayoutAnchorable>().Select(item => item.ContentId).ToArray());
                AssertFitted();
                Assert.AreEqual(measure, Height("measurements"), 1);

                Assert.IsTrue(measure > histogram + navigator, "The flexible pane should take the free height.");

                root.Height = 560;
                await LayoutAsync();
                Assert.AreEqual(histogram, Height("histogram"), 0.5);
                Assert.AreEqual(navigator, Height("navigator"), 0.5);
                Assert.AreEqual(measure - 200, Height("measurements"), 1);
                root.Height = 760;
                await LayoutAsync();
                Assert.AreEqual(measure, Height("measurements"), 1);

                // A splitter drag writes a pixel height; the fitted pane keeps its content height.
                PaneOf("histogram").DockHeight = new GridLength(300);
                await LayoutAsync();
                Assert.AreEqual(histogram, Height("histogram"), 0.5);

                using (var saved = new MemoryStream())
                {
                    shell.DockHost.Save(saved);
                    saved.Position = 0;
                    shell.DockHost.Restore(saved);
                }
                await LayoutAsync();
                AssertFitted();
                Assert.AreEqual(measure, Height("measurements"), 1);

                // View menu hide/show and pin/unpin return the pane to its content height.
                Anchorable("histogram").Hide();
                await LayoutAsync();
                shell.DockHost.ShowPane("histogram");
                await LayoutAsync();
                Assert.IsInstanceOfType<LayoutAnchorablePaneGroup>(PaneOf("histogram").Parent, "Show should return the pane to its stacked place.");
                AssertFitted();
                Assert.AreEqual(histogram, Height("histogram"), 0.5);
                Anchorable("navigator").ToggleAutoHide();
                await LayoutAsync();
                Anchorable("navigator").ToggleAutoHide();
                await LayoutAsync();
                AssertFitted();
                Assert.AreEqual(navigator, Height("navigator"), 0.5);
                Assert.AreEqual(measure, Height("measurements"), 1);

                // Tabbed with Measure, the histogram's pane becomes flexible and shares the space again.
                var measureItem = Anchorable("measurements");
                ((LayoutAnchorablePane)measureItem.Parent).RemoveChild(measureItem);
                PaneOf("histogram").Children.Add(measureItem);
                await LayoutAsync();
                Assert.IsTrue(PaneOf("histogram").DockHeight.IsStar);
                Assert.IsTrue(PaneOf("navigator").DockHeight.IsAuto);
                Assert.IsTrue(Height("histogram") > histogram + 200, "The flexible pane should absorb the free height.");
            }
            finally
            {
                source.RootVisual = null;
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }

            void AssertFitted()
            {
                var surface = shell.DockHost.Active!.Surface;
                Assert.IsTrue(PaneOf("histogram").DockHeight.IsAuto);
                Assert.IsTrue(PaneOf("navigator").DockHeight.IsAuto);
                Assert.IsTrue(PaneOf("measurements").DockHeight.IsStar);
                var histogramView = shell.DockHost.Panes.Single(pane => pane.Id == "histogram").View;
                Assert.AreEqual(surface.WorkspaceHistogram!.ActualHeight, histogramView.ActualHeight, 0.5, "The histogram pane has slack below its plot.");
                var navigatorView = (ScrollViewer)surface.WorkspaceNavigator!;
                Assert.AreEqual(navigatorView.ExtentHeight, navigatorView.ViewportHeight, 0.5, "The navigator pane does not fit its content.");
            }

            LayoutAnchorable Anchorable(string id) => root.Layout.Descendents().OfType<LayoutAnchorable>().Single(item => item.ContentId == id);
            LayoutAnchorablePane PaneOf(string id) => (LayoutAnchorablePane)Anchorable(id).Parent;
            double Height(string id)
            {
                DependencyObject? node = ((WorkspacePane)PaneOf(id).SelectedContent!.Content).View;
                while (node is not null and not AvalonDock.Controls.LayoutAnchorablePaneControl)
                    node = VisualTreeHelper.GetParent(node);
                return ((FrameworkElement)node!).ActualHeight;
            }

            async Task LayoutAsync()
            {
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }
        });
    }

    [TestMethod]
    public void ViewMenuSharesThePersistedHandleBoundsPreferenceAcrossTabs()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-HandleBounds-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var settings = new AppSettingsService(scratch) { AllowHandlesOutsideImage = false };
            settings.Save();
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch), settings);
            try
            {
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var first = shell.DockHost.Active!;
                Assert.AreEqual(false, shell.AllowOutsideHandles.IsChecked);
                Assert.IsFalse(first.Surface.WorkspaceAllowsOutsideHandles);

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "legacy-defaults.mcm")));
                var second = shell.DockHost.Active!;
                await shell.Run.ExecuteAsync("ToggleAllowOutside");
                Assert.AreEqual(true, shell.AllowOutsideHandles.IsChecked);
                Assert.IsTrue(new AppSettingsService(scratch).AllowHandlesOutsideImage);

                shell.DockHost.Activate(first);
                Assert.AreEqual(true, shell.AllowOutsideHandles.IsChecked);
                Assert.IsTrue(first.Surface.WorkspaceAllowsOutsideHandles);
                await shell.Run.ExecuteAsync("ToggleAllowOutside");

                shell.DockHost.Activate(second);
                Assert.AreEqual(false, shell.AllowOutsideHandles.IsChecked);
                Assert.IsFalse(second.Surface.WorkspaceAllowsOutsideHandles);
                Assert.IsFalse(new AppSettingsService(scratch).AllowHandlesOutsideImage);
            }
            finally
            {
                await shell.CloseTabsAsync(shell.DockHost.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void FileBackedPhotoStaysCleanThroughLayoutAndUndo()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-CleanPhoto-").FullName;
            string photo = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-source.png");
            var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage);
            var dock = shell.DockHost;
            var root = WpfTestDispatcher.DetachShellRoot(shell);
            root.Width = 1180;
            root.Height = 820;
            using var source = new HwndSource(new HwndSourceParameters("Clean photo", 1180, 820) { WindowStyle = 0 });
            try
            {
                Assert.IsTrue(await shell.OpenAsync(photo));
                var tab = dock.Active!;
                var session = tab.Session;
                Assert.IsFalse(session.IsDirty);
                Assert.IsNull(session.SavedRevision);
                Assert.IsNull(session.ExplicitSavePath);
                Assert.AreEqual("calibration-source", tab.Title);
                long initialRevision = session.Revision;

                source.RootVisual = root;
                root.UpdateLayout();
                await root.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
                Assert.IsTrue(tab.Surface.IsLoaded && tab.Surface.MainImage.ActualWidth > 0);
                await shell.Run.ExecuteAsync("Fit");
                tab.Surface.FlushDocumentEdits();
                Assert.IsFalse(session.IsDirty);
                Assert.AreEqual(initialRevision, session.Revision);
                Assert.IsTrue(await WorkspaceDocuments.ApproveCloseAsync(session,
                    () => throw new AssertFailedException("An untouched photo should not prompt to save."),
                    () => throw new AssertFailedException("An untouched photo should not be saved on close.")));
                await storage.RecoverAsync(session);
                Assert.IsFalse(Directory.Exists(Path.Combine(scratch, "Recovery")));

                tab.Surface.CreateDistanceMeasurement(new Point(40, 100), new Point(90, 100));
                tab.Surface.FlushDocumentEdits();
                Assert.IsTrue(session.IsDirty);
                Assert.IsTrue(session.NeedsRecovery);
                Assert.HasCount(1, session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
                await shell.Run.ExecuteAsync("Undo");
                tab.Surface.FlushDocumentEdits();
                Assert.IsFalse(session.IsDirty);
                Assert.IsFalse(session.NeedsRecovery);
                Assert.IsNull(session.SavedRevision);
                Assert.IsEmpty(session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
                Assert.IsTrue(await shell.CloseTabsAsync([tab]));
            }
            finally
            {
                source.RootVisual = null;
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void TemporaryAndRecoveryOpensStillNeedAnExplicitSave()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-UnsavedPhoto-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                foreach (var (fixture, kind) in new[]
                {
                    ("calibration-source.png", WorkspaceOpenKind.TemporaryImage),
                    ("calibration-v1.mcm", WorkspaceOpenKind.Recovery)
                })
                {
                    string input = Path.Combine(scratch, fixture);
                    File.Copy(Path.Combine(fixtures, fixture), input);
                    Assert.IsTrue(await shell.OpenAsync(input, kind));
                    var session = dock.Active!.Session;
                    Assert.IsTrue(session.IsDirty, kind.ToString());
                    Assert.IsTrue(session.NeedsRecovery, kind.ToString());
                    Assert.IsNull(session.SavedRevision);
                    Assert.IsNull(session.ExplicitSavePath);
                    Assert.AreEqual(kind == WorkspaceOpenKind.Recovery, File.Exists(input));
                }
            }
            finally
            {
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void PilotKeepsDistanceHistoryInItsOwnTabAndRestoresOnlyPanes()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Pilot-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            string otherFixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-source.png");
            string firstPath = Path.Combine(scratch, "first.mcm");
            string secondPath = Path.Combine(scratch, "second.png");
            File.Copy(fixture, firstPath);
            File.Copy(otherFixture, secondPath);
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(firstPath));
                var first = dock.Active!;
                Assert.IsTrue(await shell.OpenAsync(secondPath));
                var second = dock.Active!;
                Assert.AreNotSame(first.Surface, second.Surface);

                dock.Activate(first);
                first.Surface.Measure(new Size(900, 600));
                first.Surface.Arrange(new Rect(0, 0, 900, 600));
                first.Surface.CanvasZoomSlider.Value = 1.7;
                string viewport = first.Surface.WorkspaceViewportStatus;
                long initialRevision = first.Session.Revision;
                first.Surface.Measure(new Size(620, 480));
                first.Surface.Arrange(new Rect(0, 0, 620, 480));
                first.Surface.FlushDocumentEdits();
                Assert.AreEqual(viewport, first.Surface.WorkspaceViewportStatus);
                Assert.AreEqual(initialRevision, first.Session.Revision);
                Assert.AreEqual(new Size(497, 257), first.Session.Snapshot.Basis.GridSize);
                first.Surface.CreateDistanceMeasurement(new Point(40, 100), new Point(90, 100));
                first.Surface.FlushDocumentEdits();
                var measuredImage = first.Surface.MainImage.Source;
                dock.Activate(second);
                Assert.AreEqual("pixels", second.Session.Snapshot.Units);
                Assert.IsEmpty(second.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
                Assert.IsTrue(await shell.OpenAsync(secondPath));
                Assert.AreSame(second, dock.Active);
                Assert.IsFalse(await shell.OpenAsync(Path.Combine(scratch, "missing.png")));
                Assert.AreSame(second, dock.Active);
                dock.Activate(first);
                await shell.Run.ExecuteAsync("Undo");
                Assert.HasCount(2, first.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
                Assert.AreSame(measuredImage, first.Surface.MainImage.Source);
                await shell.Run.ExecuteAsync("Redo");
                Assert.HasCount(3, first.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
                Assert.AreSame(measuredImage, first.Surface.MainImage.Source);
                await first.Session.SaveAsync(firstPath, recovery: false);
                await second.Session.SaveAsync(Path.Combine(scratch, "second.mcm"), recovery: false);
                var saved = MagickCropMeasurementPackage.ReadArchive(firstPath, first.Session.AllocateWorkingImage());
                Assert.AreEqual("mm", saved.Measurements.DistanceMeasurements.Last().Units);

                using var layout = new MemoryStream();
                dock.Save(layout);
                dock.Reset();
                Assert.AreSame(first, dock.Active);
                Assert.AreSame(second, dock.Tabs[1]);
                Assert.IsTrue(await shell.CloseTabsAsync(dock.Tabs.ToArray()));
                Assert.IsEmpty(dock.Tabs);
                layout.Position = 0;
                dock.Restore(layout);
                Assert.IsEmpty(dock.Tabs);
                Assert.IsTrue(await shell.OpenAsync(firstPath));
                Assert.HasCount(3, dock.Active!.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
            }
            finally
            {
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void TransformToolsAndHistoryRemainScopedToTheirDocument()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Transforms-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-source.png");
            string otherFixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(otherFixture));
                var untouched = dock.Active!;
                Assert.IsTrue(await shell.OpenAsync(fixture));
                var edited = dock.Active!;
                edited.Surface.Measure(new Size(900, 600));
                edited.Surface.Arrange(new Rect(0, 0, 900, 600));
                edited.Surface.UpdateLayout();
                long revision = edited.Session.Revision;
                await shell.Run.ExecuteAsync("Resize");
                Assert.IsTrue(edited.Surface.HasWorkspaceTransform());
                await shell.Run.ExecuteAsync("ConstructionPoint");
                Assert.IsTrue(edited.Surface.HasWorkspaceTransform());
                dock.Activate(untouched);
                dock.Reset();
                dock.Activate(edited);
                Assert.IsTrue(edited.Surface.HasWorkspaceTransform());
                Assert.AreEqual(revision, edited.Session.Revision);

                await shell.Run.ExecuteAsync("Pan");
                Assert.IsFalse(edited.Surface.HasWorkspaceTransform());
                await shell.Run.ExecuteAsync("RotateClockwise");
                edited.Surface.FlushDocumentEdits();
                Assert.AreEqual(240, ImageWidth(edited));
                Assert.AreEqual(640, ImageWidth(untouched));
                Assert.IsFalse(untouched.Session.CanUndo);

                await edited.Surface.ResetWorkspaceImageAsync(fixture);
                Assert.AreEqual(320, ImageWidth(edited));
                await shell.Run.ExecuteAsync("Undo");
                Assert.AreEqual(240, ImageWidth(edited));
                await shell.Run.ExecuteAsync("Undo");
                Assert.AreEqual(320, ImageWidth(edited));
            }
            finally
            {
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });

        static int ImageWidth(WorkspaceTab tab) => ((BitmapSource)tab.Surface.MainImage.Source).PixelWidth;
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TransparentWorkImageSurvivesRotationsAndResetButArchiveRemainsJpeg(bool temporary)
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Lossless-").FullName;
            string input = Path.Combine(scratch, "transparent.png");
            string save = Path.Combine(scratch, "saved.mcm");
            using (var raster = new ImageMagick.MagickImage(ImageMagick.MagickColors.Transparent, 32, 18))
            {
                new ImageMagick.Drawing.Drawables().FillColor(ImageMagick.MagickColors.Red)
                    .Rectangle(4, 3, 10, 7).Draw(raster);
                raster.Write(input);
            }
            using var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage);
            var dock = shell.DockHost;
            try
            {
                string path = input;
                if (!temporary)
                {
                    path = Path.Combine(scratch, "legacy-transparent.mcm");
                    new MagickCropMeasurementPackage { ImagePath = input }.WriteArchive(path);
                }
                Assert.IsTrue(await shell.OpenAsync(path, temporary ? WorkspaceOpenKind.TemporaryImage : WorkspaceOpenKind.File));
                var tab = dock.Active!;
                string originalPath = tab.Surface.ViewModel.OriginalFilePath!;
                Assert.AreEqual(!temporary, File.Exists(input));
                byte[] original = Pixels(tab);
                Assert.AreEqual((byte)0, original[3]);
                Assert.AreEqual((byte)255, original[(4 * 32 + 5) * 4 + 3]);
                for (int i = 0; i < 4; i++)
                    await shell.Run.ExecuteAsync("RotateClockwise");
                tab.Surface.FlushDocumentEdits();
                CollectionAssert.AreEqual(original, Pixels(tab));
                Assert.IsTrue(await shell.SaveAsync(tab, saveAs: true, save));
                using (var archive = ZipFile.OpenRead(save))
                using (var image = archive.GetEntry("image.jpg")!.Open())
                {
                    var header = new byte[3];
                    image.ReadExactly(header);
                    CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 0xFF }, header);
                }

                var package = tab.Session.Snapshot.CreatePackage();
                for (int i = 0; i <= EditorDocumentSession.HistoryLimit; i++)
                {
                    package.Measurements.GlobalUnits = $"unit{i}";
                    Assert.IsTrue(tab.Session.Commit(package));
                }
                Assert.IsTrue(File.Exists(originalPath));
                await tab.Surface.ResetWorkspaceImageAsync(originalPath);
                CollectionAssert.AreEqual(original, Pixels(tab));
            }
            finally
            {
                await shell.CloseTabsAsync(dock.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });

        static byte[] Pixels(WorkspaceTab tab)
        {
            var bitmap = new FormatConvertedBitmap((BitmapSource)tab.Surface.MainImage.Source, PixelFormats.Bgra32, null, 0);
            int stride = bitmap.PixelWidth * 4;
            byte[] data = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(data, stride, 0);
            return data;
        }
    }

    [TestMethod]
    public void ImageAdjustmentAndProgressFollowTheInitiatingTab()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Adjustments-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-source.png")));
                var edited = dock.Active!;
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var untouched = dock.Active!;
                var original = edited.Session.Snapshot;
                var other = untouched.Session.Snapshot;

                dock.Activate(edited);
                var adjustment = shell.Run.ExecuteAsync("Invert");
                Assert.IsTrue(edited.Surface.ViewModel.IsBusy);
                Assert.IsFalse(shell.Run.CanExecute("Invert"));
                Assert.IsFalse(await shell.CloseTabsAsync([edited]));
                dock.Activate(untouched);
                Assert.IsTrue(shell.Run.CanExecute("Invert"));
                Assert.IsFalse(untouched.Surface.ViewModel.IsBusy);
                await adjustment;
                Assert.AreSame(untouched, dock.Active);
                Assert.AreSame(other, untouched.Session.Snapshot);
                Assert.AreNotEqual(original.ImagePath, edited.Session.Snapshot.ImagePath);
                Assert.AreEqual(edited.Session.Snapshot.ImagePath, edited.Surface.EditHistogram.ImagePath);

                dock.Activate(edited);
                await shell.Run.ExecuteAsync("Undo");
                Assert.AreEqual(original.ImagePath, edited.Session.Snapshot.ImagePath);
            }
            finally
            {
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void MarkupDraftsAndMixedSelectionUseDocumentHistoryAndRoundTrip()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Markup-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            string projectPath = Path.Combine(scratch, "markup.mcm");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var edited = dock.Active!;
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-source.png")));
                var other = dock.Active!;
                dock.Activate(edited);

                await shell.Run.ExecuteAsync("MarkupText");
                var draft = edited.Surface.PlaceMarkupText(new Point(120, 80));
                draft.EditBox.Text = "Unsaved draft";
                edited.Surface.FlushDocumentEdits();
                Assert.IsFalse(edited.Session.IsDirty);
                draft.CancelEdit();
                Assert.HasCount(1, edited.Session.Snapshot.CreatePackage().Measurements.MarkupTexts);

                var label = edited.Surface.PlaceMarkupText(new Point(120, 80));
                label.EditBox.Text = "Workspace label";
                dock.Activate(other);
                Assert.IsEmpty(other.Session.Snapshot.CreatePackage().Measurements.MarkupTexts);
                Assert.AreEqual("Workspace label", edited.Session.Snapshot.CreatePackage().Measurements.MarkupTexts.Last().Text);
                dock.Activate(edited);
                await shell.Run.ExecuteAsync("Undo");
                Assert.HasCount(1, edited.Session.Snapshot.CreatePackage().Measurements.MarkupTexts);
                await shell.Run.ExecuteAsync("Redo");

                await shell.Run.ExecuteAsync("MarkupSelectAll");
                await shell.Run.ExecuteAsync("MarkupDelete");
                var deleted = edited.Session.Snapshot.CreatePackage().Measurements;
                Assert.IsEmpty(deleted.MarkupTexts);
                Assert.IsEmpty(deleted.MarkupShapes);
                Assert.IsEmpty(deleted.MarkupStrokes);
                Assert.HasCount(2, deleted.DistanceMeasurements);
                await shell.Run.ExecuteAsync("Undo");
                await edited.Session.SaveAsync(projectPath, recovery: false);
                var saved = MagickCropMeasurementPackage.ReadArchive(projectPath, edited.Session.AllocateWorkingImage());
                Assert.AreEqual("Workspace label", saved.Measurements.MarkupTexts.Last().Text);
                Assert.HasCount(1, saved.Measurements.MarkupShapes);
                Assert.HasCount(1, saved.Measurements.MarkupStrokes);
                await shell.Run.ExecuteAsync("ClearMeasurements");
                var cleared = edited.Session.Snapshot.CreatePackage().Measurements;
                Assert.IsEmpty(cleared.DistanceMeasurements);
                Assert.HasCount(2, cleared.MarkupTexts);
                Assert.HasCount(1, cleared.MarkupStrokes);
                await shell.Run.ExecuteAsync("Undo");
            }
            finally
            {
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void ProductionLayoutRestoresLivePanesAndRecoversWithoutReplacingTabs()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Layout-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage);
            var dock = shell.DockHost;
            bool closed = false;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var first = dock.Active!;
                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "legacy-defaults.mcm")));
                var second = dock.Active!;
                var group = (LayoutDocumentPane)Documents()[0].Parent;
                group.MoveChild(1, 0);
                var inspector = Pane("navigator");
                var previous = (ILayoutGroup)inspector.Parent;
                ((ILayoutPreviousContainer)inspector).PreviousContainer = previous;
                inspector.PreviousContainerIndex = previous.IndexOfChild(inspector);
                var floatingGroup = new LayoutAnchorablePaneGroup
                {
                    FloatingLeft = 100000,
                    FloatingTop = 100000,
                    FloatingWidth = 320,
                    FloatingHeight = 250,
                    Children = { new LayoutAnchorablePane { Children = { inspector } } }
                };
                shell.Dock.Layout.FloatingWindows.Add(new LayoutAnchorableFloatingWindow { RootPanel = floatingGroup });
                shell.Dock.Layout.FloatingWindows.Add(new LayoutAnchorableFloatingWindow
                {
                    RootPanel = new LayoutAnchorablePaneGroup
                    {
                        Children = { new LayoutAnchorablePane { Children = { new LayoutAnchorable { ContentId = "tool-options", Title = "Options" } } } }
                    }
                });
                inspector.IsActive = true;
                Assert.AreSame(second, dock.Active);
                Pane("measurements").Hide();
                Pane("histogram").ToggleSingleAutoHide();

                await shell.Run.ExecuteAsync("SaveLayout");
                var xml = XElement.Load(storage.LayoutPath);
                Assert.IsEmpty(xml.Descendants("LayoutDocument"));
                xml.Descendants("LayoutDocumentPane").Single()
                    .Add(new XElement("LayoutDocument", new XAttribute("ContentId", "stale-document")));
                var navigator = xml.Descendants("LayoutAnchorable").Single(item => (string?)item.Attribute("ContentId") == "navigator");
                navigator.AddAfterSelf(new XElement(navigator));
                var floatXml = navigator.Ancestors("LayoutAnchorablePaneGroup").First();
                floatXml.SetAttributeValue("FloatingWidth", "NaN");
                xml.Save(storage.LayoutPath);

                shell.RestoreLayout();
                Assert.AreSame(second, dock.Active);
                CollectionAssert.AreEqual(new[] { second, first }, Documents().Select(doc => doc.Content).ToArray());
                Assert.AreSame(dock.Panes.Single(pane => pane.Id == "navigator"), Pane("navigator").Content);
                Assert.IsTrue(Pane("navigator").IsFloating);
                Assert.IsTrue(Pane("measurements").IsHidden);
                Assert.IsTrue(Pane("histogram").IsAutoHidden);
                Assert.IsInstanceOfType<LayoutAnchorablePane>(Pane("navigator").Parent);
                Assert.HasCount(3, shell.Dock.Layout.Descendents().OfType<LayoutAnchorable>());
                var restored = ((LayoutAnchorableFloatingWindow)shell.Dock.Layout.FloatingWindows.Single()).RootPanel;
                Assert.IsTrue(restored.FloatingLeft < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth);
                Assert.IsTrue(restored.FloatingTop < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight);
                Assert.IsTrue(double.IsFinite(restored.FloatingWidth) && restored.FloatingWidth >= 120);

                const string malformed = "<MagickCropWorkspace";
                File.WriteAllText(storage.LayoutPath, malformed);
                shell.RestoreLayout();
                Assert.AreSame(second, dock.Active);
                Assert.IsFalse(Pane("navigator").IsFloating);
                Assert.IsFalse(Pane("measurements").IsHidden);
                CollectionAssert.AreEqual(new[] { second, first }, Documents().Select(doc => doc.Content).ToArray());
                shell.Dock.ActiveContent = null;
                Assert.AreSame(second, dock.Active);
                dock.SelectNext(backwards: false);
                Assert.AreSame(first, dock.Active);
                var closing = Documents().Single(doc => doc.Content == first);
                closing.Close();
                closing.Close();
                Assert.HasCount(2, dock.Tabs, "The dock must wait for app-owned close.");
                await shell.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                CollectionAssert.AreEqual(new[] { second }, dock.Tabs.ToArray());
                Assert.IsTrue(await shell.CloseTabsAsync(dock.Tabs.ToArray()));
                shell.Close();
                closed = true;
                Assert.AreEqual(malformed, File.ReadAllText(storage.LayoutPath));
            }
            finally
            {
                if (!closed)
                {
                    foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                        await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                    await shell.CloseTabsAsync(dock.Tabs.ToArray());
                    shell.Close();
                }
                Directory.Delete(scratch, recursive: true);
            }

            LayoutDocument[] Documents() => shell.Dock.Layout.Descendents().OfType<LayoutDocument>().ToArray();
            LayoutAnchorable Pane(string id) => shell.Dock.Layout.Descendents().OfType<LayoutAnchorable>()
                .Single(pane => pane.ContentId == id);
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CancelClosesOnlyApprovedTabsForCloseAllButKeepsAllForExit(bool closeApproved)
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-CloseAll-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-source.png");
            using var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage);
            var dock = shell.DockHost;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    string image = Path.Combine(scratch, $"{i}.png");
                    File.Copy(fixture, image);
                    var active = dock.Active;
                    var open = shell.OpenAsync(image);
                    if (active is not null)
                    {
                        Assert.AreSame(active, dock.Active);
                        Assert.AreEqual(Visibility.Visible, shell.OpenProgress.Visibility);
                        Assert.Contains($"Opening {i}.png", shell.WorkspaceStatus.Text);
                    }
                    Assert.IsTrue(await open);
                    Assert.AreEqual(Visibility.Collapsed, shell.OpenProgress.Visibility);
                    var surface = dock.Active!.Surface;
                    surface.CreateDistanceMeasurement(new Point(20, 20), new Point(50, 20));
                    surface.FlushDocumentEdits();
                }

                var tabs = dock.Tabs.ToArray();
                List<WorkspaceTab> asked = [];
                Assert.IsFalse(await shell.CloseTabsAsync(tabs, tab =>
                {
                    asked.Add(tab);
                    return Task.FromResult(tab == tabs[0] ? WorkspaceCloseChoice.Discard : WorkspaceCloseChoice.Cancel);
                }, closeApproved));
                CollectionAssert.AreEqual(tabs[..2], asked.ToArray());
                CollectionAssert.AreEqual(closeApproved ? tabs[1..] : tabs, dock.Tabs.ToArray());
                Assert.IsTrue(dock.Tabs.All(tab => tab.Session.IsDirty));
            }
            finally
            {
                await shell.CloseTabsAsync(dock.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void RailToolActionsOwnStateAndEscapeReturnsToPan()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-ToolState-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-source.png");
            var settings = new AppSettingsService(scratch) { DefaultAspectRatioId = "original" };
            using var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage, settings);
            var dock = shell.DockHost;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(fixture));
                var surface = dock.Active!.Surface;
                surface.Measure(new Size(900, 600));
                surface.Arrange(new Rect(0, 0, 900, 600));
                surface.UpdateLayout();

                WorkspaceAction[] tools =
                [
                    WorkspaceAction.Distance, WorkspaceAction.Angle, WorkspaceAction.Rectangle, WorkspaceAction.Circle,
                    WorkspaceAction.Polygon, WorkspaceAction.HorizontalGuide, WorkspaceAction.VerticalGuide, WorkspaceAction.MeasureInk,
                    WorkspaceAction.ConstructionEdge, WorkspaceAction.ConstructionPoint, WorkspaceAction.ConstructionLine,
                    WorkspaceAction.ConstructionBoundary, WorkspaceAction.ConstructionFace,
                    WorkspaceAction.Crop, WorkspaceAction.Resize, WorkspaceAction.EdgeExtension, WorkspaceAction.Perspective, WorkspaceAction.TriFold,
                    WorkspaceAction.UnWarp, WorkspaceAction.EdgeCorrection, WorkspaceAction.GridStraighten, WorkspaceAction.PreciseRotate,
                    WorkspaceAction.Threshold, WorkspaceAction.LocalArea, WorkspaceAction.WhitePicker, WorkspaceAction.BlackPicker, WorkspaceAction.ObjectErase,
                    WorkspaceAction.MarkupSelect, WorkspaceAction.MarkupPen, WorkspaceAction.MarkupHighlighter, WorkspaceAction.MarkupEraser,
                    WorkspaceAction.MarkupLine, WorkspaceAction.MarkupArrow, WorkspaceAction.MarkupRectangle, WorkspaceAction.MarkupEllipse,
                    WorkspaceAction.MarkupText
                ];
                foreach (var action in tools)
                {
                    await surface.RunEditorActionAsync(action, shell);
                    Assert.AreEqual(action, surface.WorkspaceActiveTool.Action);
                    Assert.IsTrue(surface.CancelWorkspaceToolOnEscape(), action.ToString());
                    Assert.AreEqual(WorkspaceAction.Pan, surface.WorkspaceActiveTool.Action, action.ToString());
                }
            }
            finally
            {
                await shell.CloseTabsAsync(dock.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void RecoverySourceIsRemovedOnlyOnSuccessfulSaveOrDiscard()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-RecoverySource-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            string recoveryDirectory = Path.Combine(scratch, "Recovery");
            Directory.CreateDirectory(recoveryDirectory);
            string recovered = Path.Combine(recoveryDirectory, "unsaved.mcm");
            string legacy = Path.Combine(scratch, "legacy.mcm");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                File.Copy(fixture, recovered);
                Assert.IsTrue(await shell.OpenAsync(recovered, WorkspaceOpenKind.Recovery));
                var tab = dock.Active!;
                Assert.IsFalse(await shell.CloseTabsAsync([tab], _ => Task.FromResult(WorkspaceCloseChoice.Cancel)));
                Assert.IsTrue(File.Exists(recovered));
                Assert.IsFalse(await shell.SaveAsync(tab, saveAs: true, Path.Combine(scratch, "missing", "saved.mcm")));
                Assert.IsTrue(File.Exists(recovered));
                Assert.IsTrue(await shell.SaveAsync(tab, saveAs: true, Path.Combine(scratch, "saved.mcm")));
                Assert.IsFalse(File.Exists(recovered));
                Assert.IsTrue(await shell.CloseTabsAsync([tab]));

                File.Copy(fixture, recovered);
                Assert.IsTrue(await shell.OpenAsync(recovered, WorkspaceOpenKind.Recovery));
                Assert.IsTrue(await shell.CloseTabsAsync([dock.Active!], _ => Task.FromResult(WorkspaceCloseChoice.Discard)));
                Assert.IsFalse(File.Exists(recovered));

                File.Copy(fixture, legacy);
                Assert.IsTrue(await shell.OpenAsync(legacy, WorkspaceOpenKind.Recovery));
                Assert.IsTrue(await shell.CloseTabsAsync([dock.Active!], _ => Task.FromResult(WorkspaceCloseChoice.Discard)));
                Assert.IsTrue(File.Exists(legacy));
            }
            finally
            {
                await shell.CloseTabsAsync(dock.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SaveAndCloseWaitForRecoveryWithoutBeingDisabled(bool save)
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-SlowRecovery-").FullName;
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            string project = Path.Combine(scratch, "plan.mcm");
            File.Copy(fixture, project);
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? recovery = null;
            Task<bool>? command = null;
            try
            {
                Assert.IsTrue(await shell.OpenAsync(project));
                var tab = dock.Active!;
                long? before = tab.Session.SavedRevision;
                var edit = tab.Session.Snapshot.CreatePackage();
                edit.Measurements.GlobalUnits = "cm";
                Assert.IsTrue(tab.Session.Commit(edit));
                recovery = tab.Session.SaveAsync(Path.Combine(scratch, "in-flight.mcm"), recovery: true,
                    async (snapshot, path) =>
                    {
                        await release.Task;
                        snapshot.CreatePackage().WriteArchive(path);
                    });
                Assert.IsTrue(shell.Run.CanExecute(save ? "Save" : "Close"));
                command = save ? shell.SaveAsync(tab, saveAs: false) :
                    shell.CloseTabsAsync([tab], _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                Assert.IsFalse(command.IsCompleted);
                release.SetResult();
                await recovery;
                Assert.IsTrue(await command);
                if (save)
                {
                    Assert.AreNotEqual(before, tab.Session.SavedRevision);
                    Assert.IsFalse(tab.Session.IsDirty);
                    Assert.AreEqual("cm", MagickCropMeasurementPackage.ReadArchive(project, tab.Session.AllocateWorkingImage()).Measurements.GlobalUnits);
                }
                else
                    Assert.IsEmpty(dock.Tabs);
            }
            finally
            {
                release.TrySetResult();
                if (recovery is not null)
                    await recovery;
                if (command is not null)
                    await command;
                await shell.CloseTabsAsync(dock.Tabs.ToArray(), _ => Task.FromResult(WorkspaceCloseChoice.Discard));
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void CorruptProjectOpenReportsFailureWithoutThrowing()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Corrupt-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            string notZip = Path.Combine(scratch, "broken.mcm");
            File.WriteAllText(notZip, "not a zip");
            string noImage = Path.Combine(scratch, "no-image.mcm");
            WriteArchiveWithoutImage(noImage);
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var dock = shell.DockHost;
            try
            {
                Assert.IsFalse(await shell.OpenAsync(notZip));
                Assert.IsEmpty(dock.Tabs);
                Assert.IsTrue(shell.WorkspaceNotice.IsOpen);
                Assert.AreEqual(Wpf.Ui.Controls.InfoBarSeverity.Error, shell.WorkspaceNotice.Severity);
                Assert.Contains("Could not open 'broken.mcm'", shell.WorkspaceNotice.Message);

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var open = dock.Active!;
                long revision = open.Session.Revision;
                foreach (string bad in new[] { notZip, noImage })
                {
                    Assert.IsFalse(await shell.OpenAsync(bad));
                    Assert.Contains($"Could not open '{Path.GetFileName(bad)}'", shell.WorkspaceNotice.Message);
                    Assert.AreSame(open, dock.Active);
                    CollectionAssert.AreEqual(new[] { open }, dock.Tabs.ToArray());
                }
                Assert.AreEqual(revision, open.Session.Revision);
                Assert.IsTrue(File.Exists(notZip) && File.Exists(noImage));

                // A failed open must not leave a session or tab behind that a later open of the same path would reuse.
                File.Copy(Path.Combine(fixtures, "legacy-defaults.mcm"), notZip, overwrite: true);
                Assert.IsTrue(await shell.OpenAsync(notZip));
                Assert.HasCount(2, dock.Tabs);
                Assert.AreNotSame(open, dock.Active);
            }
            finally
            {
                foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                    await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                await shell.CloseTabsAsync(dock.Tabs.ToArray());
                shell.Close();
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    [TestMethod]
    public void UnsupportedLayoutVersionFallsBackWithoutThrowingOrOverwriting()
    {
        WpfTestDispatcher.Run(() =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-Layout-").FullName;
            var storage = new WorkspaceStorage(scratch);
            const string future = "<MagickCropWorkspace version=\"2\"><LayoutRoot/></MagickCropWorkspace>";
            File.WriteAllText(storage.LayoutPath, future);
            var shell = new WorkspaceShell(storage);
            try
            {
                shell.RestoreLayout(); // must not throw
                Assert.Contains("not supported", shell.WorkspaceNotice.Message);
                shell.Close();
                Assert.AreEqual(future, File.ReadAllText(storage.LayoutPath));
            }
            finally
            {
                Directory.Delete(scratch, recursive: true);
            }
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public void LayoutWithoutADocumentAreaFallsBackToLivePanes()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-NoDocuments-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var storage = new WorkspaceStorage(scratch);
            var shell = new WorkspaceShell(storage);
            var dock = shell.DockHost;
            bool closed = false;
            try
            {
                using (var layout = new MemoryStream())
                {
                    dock.Save(layout);
                    layout.Position = 0;
                    var xml = XElement.Load(layout);
                    xml.Descendants("LayoutDocumentPane").Remove();
                    Assert.HasCount(3, xml.Descendants("LayoutAnchorable"));
                    xml.Save(storage.LayoutPath);
                }
                string saved = File.ReadAllText(storage.LayoutPath);

                shell.RestoreLayout(); // must not throw
                Assert.Contains("no document area", shell.WorkspaceNotice.Message);
                var live = shell.Dock.Layout;
                Assert.IsNotEmpty(live.Descendents().OfType<LayoutDocumentPane>());
                var anchorables = live.Descendents().OfType<LayoutAnchorable>().ToArray();
                Assert.HasCount(3, anchorables);
                foreach (var pane in dock.Panes)
                    Assert.AreSame(pane, anchorables.Single(item => item.ContentId == pane.Id).Content, pane.Id);

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                Assert.HasCount(1, dock.Tabs);
                Assert.IsTrue(await shell.CloseTabsAsync(dock.Tabs.ToArray()));
                shell.Close();
                closed = true;
                Assert.AreEqual(saved, File.ReadAllText(storage.LayoutPath));
            }
            finally
            {
                if (!closed)
                {
                    foreach (var tab in dock.Tabs.Where(tab => tab.Session.IsDirty).ToArray())
                        await tab.Session.SaveAsync(Path.Combine(scratch, $"{tab.Session.Id:N}.mcm"), recovery: false);
                    await shell.CloseTabsAsync(dock.Tabs.ToArray());
                    shell.Close();
                }
                Directory.Delete(scratch, recursive: true);
            }
        });
    }

    internal static void WriteArchiveWithoutImage(string path)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry("metadata.json").Open());
        writer.Write("{}");
    }

}
