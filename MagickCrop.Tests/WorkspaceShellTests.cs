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
    public void CompactChromeFitsMinimumWidthAndRailTracksTheActiveDocument()
    {
        WpfTestDispatcher.Run(async () =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-CompactChrome-").FullName;
            string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
            var shell = new WorkspaceShell(new WorkspaceStorage(scratch));
            var root = DetachShellRoot(shell);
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
                Assert.IsTrue(angle.IsChecked);
                Assert.AreEqual("Active", shapes.Tag);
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
            var root = DetachShellRoot(shell);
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
                await shell.Run.ExecuteAsync("Redo");
                Assert.HasCount(3, first.Session.Snapshot.CreatePackage().Measurements.DistanceMeasurements);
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
                Assert.Contains("Could not open 'broken.mcm'", shell.WorkspaceFeedback.Text);

                Assert.IsTrue(await shell.OpenAsync(Path.Combine(fixtures, "calibration-v1.mcm")));
                var open = dock.Active!;
                long revision = open.Session.Revision;
                foreach (string bad in new[] { notZip, noImage })
                {
                    Assert.IsFalse(await shell.OpenAsync(bad));
                    Assert.Contains($"Could not open '{Path.GetFileName(bad)}'", shell.WorkspaceFeedback.Text);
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
                Assert.Contains("not supported", shell.WorkspaceFeedback.Text);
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
                Assert.Contains("no document area", shell.WorkspaceFeedback.Text);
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

    private static Grid DetachShellRoot(WorkspaceShell shell)
    {
        var root = shell.ShellRoot;
        shell.Content = null;
        var shellPanel = (DockPanel)root.Children[0];
        shellPanel.Children.Remove(shellPanel.Children.OfType<Wpf.Ui.Controls.TitleBar>().Single());
        root.DataContext = shell;
        return root;
    }
}
