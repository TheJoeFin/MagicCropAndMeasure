using AvalonDock.Themes;
using CommunityToolkit.Mvvm.Input;
using ImageMagick;
using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Services;
using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Appearance;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using InfoBarSeverity = Wpf.Ui.Controls.InfoBarSeverity;

namespace MagickCrop.Workspace;

public partial class WorkspaceShell : FluentWindow
{
    private const string OpenFilter = "Images and projects|*.mcm;*.png;*.jpg;*.jpeg;*.heic;*.heif;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*";
    // Rail groups unfold into one-click tiles in this order while there is room for them.
    private static readonly string[] RailGroupPriority =
        ["TransformToolsRail", "ShapesRail", "MarkupToolsRail", "PickersRail", "ConstructionToolsRail"];
    // A group unfolds only with this much to spare, so a taller options strip does not fold the tool just picked.
    private const double RailUnfoldSlack = 20;
    // With labels the rail is a scrolling list wide enough for the longest tool name and its shortcut.
    private const double LabelledRailWidth = 210;
    // WPF-UI draws the scroll bar over the content, so the labelled list keeps clear of it.
    private const double RailScrollBarRoom = 14;
    private const string ToolLabelsHint = "Show tool labels";
    private const string NarrowToolLabelsHint = "Widen the window to show tool labels";
    private readonly double compactRailWidth;
    private bool railShowsLabels;
    // Labels never leave the documents less room than the icon rail leaves them in the narrowest window.
    private bool railLabelsFit = true;
    private double LabelledRailMinWindowWidth => MinWidth + LabelledRailWidth - compactRailWidth;
    private readonly List<RailGroup> railGroups = [];
    private readonly Dictionary<FrameworkElement, RailGroup> railItemGroups = [];
    private readonly HashSet<RailGroup> unfoldedRailGroups = [];
    private readonly WorkspaceDocuments documents = new();
    private readonly WorkspaceStorage storage;
    private readonly AppSettingsService appSettings;
    private readonly Dictionary<EditorDocumentSession, WorkspaceTab> tabs = [];
    private readonly WorkspaceDockHost dockHost;
    private readonly WorkspacePane measurements = new("measurements", "Measure");
    private readonly WorkspacePane navigator = new("navigator", "Navigator", fitsContent: true);
    private readonly WorkspacePane histogram = new("histogram", "Histogram", fitsContent: true);
    private readonly DispatcherTimer recoveryTimer;
    private readonly HashSet<Window> inputHosts = [];
    private WorkspaceTab? activeTab;
    private WorkspaceAction? activeRailTool;
    private readonly List<string> openRequests = [];
    private bool checkingClose;
    private bool finishingClose;
    private bool layoutCanAutosave = true;

    public AsyncRelayCommand<string> Run { get; }
    internal WorkspaceDockHost DockHost => dockHost;

    public WorkspaceShell() : this(WorkspaceStorage.ForCurrentUser()) { }

    internal WorkspaceShell(WorkspaceStorage storage, AppSettingsService? appSettings = null)
    {
        this.storage = storage;
        this.appSettings = appSettings ?? Singleton<AppSettingsService>.Instance;
        Run = new(ExecuteAsync, CanExecute, AsyncRelayCommandOptions.AllowConcurrentExecutions);
        OpenRecent = new(OpenRecentAsync);
        RemoveRecent = new(RemoveRecentAsync);
        InitializeComponent();
        DataContext = this;
        compactRailWidth = ToolRailHost.Width;
        BuildRailTiles();
        ShowToolLabels(this.appSettings.ShowToolLabels);
        EditorDialogs.SetHost(ShellRoot, ShellDialogHost);
        AddInputHost(this);

        dockHost = new(Dock, [histogram, navigator, measurements]);
        dockHost.ActiveChanged += OnActiveChanged;
        dockHost.CloseRequested += tab => Dispatcher.InvokeAsync(() => CloseTabsAsync([tab]));
        Dock.LayoutFloatingWindowControlCreated += (_, _) => Dispatcher.InvokeAsync(BindFloatingHosts);
        Dock.LayoutChanged += (_, _) => Dispatcher.InvokeAsync(BindFloatingHosts);

        recoveryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        recoveryTimer.Tick += RecoverDirtyTabs;
        Loaded += FirstLoad;
        UpdateShell();
    }

    private async void FirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoad;
        SystemThemeWatcher.Watch(this, Wpf.Ui.Controls.WindowBackdropType.None);
        ApplicationThemeManager.Changed += OnThemeChanged;
        ApplicationThemeManager.ApplySystemTheme();
        UpdateDockTheme();
        RestoreLayout();
        await UpdateRecentsAsync();
        CheckCameraAvailability();
        recoveryTimer.Start();
        await OfferV2WelcomeAsync();
        await OfferRecoveryAsync();
    }

    private void OnThemeChanged(ApplicationTheme theme, Color accent) => UpdateDockTheme();
    private void UpdateDockTheme() => Dock.Theme = SystemParameters.HighContrast ? null :
        ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark ? new ArcDarkTheme() : new ArcLightTheme();

    internal async Task<bool> OpenAsync(string path, WorkspaceOpenKind kind = WorkspaceOpenKind.File)
    {
        if (checkingClose || finishingClose)
        {
            if (kind == WorkspaceOpenKind.TemporaryImage)
                AtomicFile.Delete(path);
            return false;
        }
        string openingName = Path.GetFileName(path);
        openRequests.Add(openingName);
        UpdateShell();
        try
        {
            var session = await documents.OpenAsync(path, kind, async (target, input, project) =>
            {
                var editor = new EditorSurface(isolated: true, appSettings) { HostingWindow = this };
                try
                {
                    if (kind == WorkspaceOpenKind.Recovery && storage.IsRecoveryPath(input))
                    {
                        if (!storage.IsOrphanedRecovery(input))
                            throw new IOException("That recovery file is no longer available.");
                        target.RecoveredFrom = input;
                    }
                    await editor.LoadDocumentAsync(target, input, project, kind);
                    if (kind == WorkspaceOpenKind.TemporaryImage)
                        editor.ViewModel.OriginalFilePath = target.Snapshot.ImagePath;
                    editor.PrepareWorkspaceViews();
                    var tab = new WorkspaceTab(target, editor);
                    target.PropertyChanged += OnSessionChanged;
                    editor.ViewModel.PropertyChanged += OnEditorChanged;
                    editor.WorkspaceStatusChanged += OnViewportChanged;
                    editor.WorkspaceNoticeRaised += OnEditorNotice;
                    editor.WorkspaceCapabilitiesChanged += OnEditorCapabilitiesChanged;
                    // Register last so a failed load never leaves a tab behind.
                    tabs.Add(target, tab);
                }
                catch
                {
                    target.PropertyChanged -= OnSessionChanged;
                    editor.ViewModel.PropertyChanged -= OnEditorChanged;
                    editor.WorkspaceStatusChanged -= OnViewportChanged;
                    editor.WorkspaceNoticeRaised -= OnEditorNotice;
                    editor.WorkspaceCapabilitiesChanged -= OnEditorCapabilitiesChanged;
                    editor.DetachDocument();
                    throw;
                }
            });

            var opened = tabs[session];
            if (dockHost.Tabs.Contains(opened))
                dockHost.Activate(opened);
            else
                dockHost.Add(opened);

            if (kind == WorkspaceOpenKind.File)
                await RememberRecentAsync(path, opened);
            Report($"Opened {session.DisplayName}.");
            return true;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            Report($"Could not open '{Path.GetFileName(path)}': {ex.Message}", InfoBarSeverity.Error);
            return false;
        }
        finally
        {
            openRequests.Remove(openingName);
            UpdateShell();
        }
    }

    private async Task ExecuteAsync(string? parameter)
    {
        if (!Enum.TryParse(parameter, out WorkspaceAction action) || !CanExecute(parameter))
            return;

        var target = activeTab;
        try
        {
            switch (action)
            {
                case WorkspaceAction.Open:
                    var picker = new OpenFileDialog { Filter = OpenFilter, Multiselect = true };
                    AppProfile.IsolateFileDialog(picker);
                    if (picker.ShowDialog(this) == true)
                        foreach (var path in picker.FileNames)
                            await OpenAsync(path);
                    break;
                case WorkspaceAction.Paste:
                    await PasteAsync();
                    break;
                case WorkspaceAction.Sample:
                    await OpenAsync(Path.Combine(AppContext.BaseDirectory, "Images", "LetterPaperTest.jpg"));
                    break;
                case WorkspaceAction.Camera:
                    await CapturePhotoAsync();
                    break;
                case WorkspaceAction.Save:
                case WorkspaceAction.SaveAs:
                    await SaveAsync(target!, action == WorkspaceAction.SaveAs);
                    break;
                case WorkspaceAction.Undo:
                    target!.Surface.ViewModel.UndoCommand.Execute(null);
                    break;
                case WorkspaceAction.Redo:
                    target!.Surface.ViewModel.RedoCommand.Execute(null);
                    break;
                case WorkspaceAction.Export:
                    await target!.Surface.ExportImageAsync(this);
                    break;
                case WorkspaceAction.Share:
                    await target!.Surface.ViewModel.ShareCommand.ExecuteAsync(null);
                    break;
                case WorkspaceAction.Destination:
                    target!.Surface.ViewModel.OpenFolderCommand.Execute(null);
                    break;
                case WorkspaceAction.Close:
                    await CloseTabsAsync([target!]);
                    break;
                case WorkspaceAction.CloseAll:
                    await CloseTabsAsync(dockHost.Tabs.ToArray(), closeApproved: true);
                    break;
                case WorkspaceAction.Navigator:
                    dockHost.ShowPane(navigator.Id);
                    break;
                case WorkspaceAction.Measurements:
                    dockHost.ShowPane(measurements.Id);
                    break;
                case WorkspaceAction.Histogram:
                    dockHost.ShowPane(histogram.Id);
                    break;
                case WorkspaceAction.SaveLayout:
                    SaveLayout(explicitCommand: true);
                    break;
                case WorkspaceAction.ResetLayout:
                    dockHost.Reset();
                    layoutCanAutosave = true;
                    Report("Default pane layout restored.");
                    break;
                case WorkspaceAction.HowToGuides:
                    ShowHelp();
                    break;
                case WorkspaceAction.V2Welcome:
                    await ShowV2WelcomeAsync();
                    break;
                case WorkspaceAction.About:
                    new Windows.AboutWindow { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
                    break;
                case WorkspaceAction.ToggleToolLabels:
                    appSettings.ShowToolLabels = !railShowsLabels;
                    appSettings.Save();
                    ShowToolLabels(appSettings.ShowToolLabels);
                    break;
                default:
                    if (action == WorkspaceAction.Threshold)
                        dockHost.ShowPane(histogram.Id);
                    if (action == WorkspaceAction.MeasureInk)
                        dockHost.ShowPane(measurements.Id);
                    await target!.Surface.RunEditorActionAsync(action, ShellRoot);
                    UpdateShell();
                    break;
            }
        }
        catch (Exception ex) when (IsFileFailure(ex) || ex is InvalidOperationException)
        {
            Report($"Could not complete {action}: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private bool CanExecute(string? parameter)
    {
        if (!Enum.TryParse(parameter, out WorkspaceAction action) || checkingClose || finishingClose)
            return false;
        if (action is WorkspaceAction.Open or WorkspaceAction.Paste or WorkspaceAction.Sample
            or WorkspaceAction.Navigator or WorkspaceAction.Measurements or WorkspaceAction.Histogram
            or WorkspaceAction.SaveLayout or WorkspaceAction.ResetLayout
            or WorkspaceAction.HowToGuides or WorkspaceAction.V2Welcome or WorkspaceAction.About)
            return true;
        if (action == WorkspaceAction.ToggleToolLabels)
            return railLabelsFit;
        if (action == WorkspaceAction.Camera)
            return cameraAvailable && !capturingPhoto;
        if (activeTab is not { } target || target.Surface.ViewModel.IsBusy)
            return false;
        return action switch
        {
            WorkspaceAction.Undo => target.Session.CanUndo,
            WorkspaceAction.Redo => target.Session.CanRedo,
            WorkspaceAction.Save or WorkspaceAction.SaveAs or WorkspaceAction.Export or WorkspaceAction.Close or WorkspaceAction.CloseAll => !target.Session.IsBusy,
            WorkspaceAction.Destination => target.Surface.ViewModel.OpenFolderCommand.CanExecute(null),
            WorkspaceAction.ObjectErase => target.Surface.WorkspaceSupportsObjectErase,
            // A dialog over the canvas (such as the ratio picker) keeps Enter; the tool behind it must not apply.
            WorkspaceAction.ApplyTool => ShellDialogHost.Content is null && target.Surface.CanApplyWorkspaceTool,
            _ => true
        };
    }

    internal async Task<bool> SaveAsync(WorkspaceTab tab, bool saveAs, string? destination = null)
    {
        tab.Surface.CommitPendingMarkupTextEdit();
        tab.Surface.FlushDocumentEdits();
        string? path = destination ?? tab.Session.ExplicitSavePath;
        if (path is null || saveAs && destination is null)
        {
            var picker = new SaveFileDialog { Filter = "Magick Crop Project|*.mcm", DefaultExt = ".mcm", FileName = tab.Session.DisplayName };
            AppProfile.IsolateFileDialog(picker);
            if (picker.ShowDialog(this) != true)
                return false;
            path = picker.FileName;
        }

        try
        {
            if (storage.IsRecoveryPath(path))
                throw new IOException("Choose a destination outside the workspace recovery folder.");
            await documents.SaveAsync(tab.Session, path);
            tab.Surface.ViewModel.SavedPath = path;
            if (!tab.Session.IsDirty)
                storage.ForgetRecovery(tab.Session);
            else
                storage.ForgetRecoveredSource(tab.Session);
            await RememberRecentAsync(path, tab);
            Report($"Saved {Path.GetFileName(path)}.");
            return true;
        }
        catch (Exception ex) when (IsFileFailure(ex) || ex is InvalidOperationException)
        {
            Report($"Could not save {tab.Session.DisplayName}: {ex.Message}", InfoBarSeverity.Error);
            return false;
        }
    }

    internal async Task<bool> CloseTabsAsync(IReadOnlyList<WorkspaceTab> closing,
        Func<WorkspaceTab, Task<WorkspaceCloseChoice>>? ask = null, bool closeApproved = false)
    {
        if (checkingClose || !closeApproved && closing.Any(IsBusy))
        {
            Report("A document operation is still pending. Try closing again when it finishes.", InfoBarSeverity.Warning);
            return false;
        }
        checkingClose = true;
        foreach (var tab in closing)
            tab.Surface.SetWorkspaceClosePending(true);
        UpdateShell();
        try
        {
            foreach (var tab in closing)
            {
                if (!tabs.ContainsKey(tab.Session))
                    continue;
                await tab.Session.WaitForRecoveryAsync();
                if (IsBusy(tab))
                {
                    Report($"{tab.Session.DisplayName} is busy. Try closing again when it finishes.", InfoBarSeverity.Warning);
                    return false;
                }
                tab.Surface.CancelWorkspaceGesture();
                tab.Surface.CommitPendingMarkupTextEdit();
                tab.Surface.FlushDocumentEdits();
                if (!await WorkspaceDocuments.ApproveCloseAsync(tab.Session, () => (ask ?? AskToCloseAsync)(tab), () => SaveAsync(tab, saveAs: false)))
                    return false;
                if (closeApproved)
                    await RemoveTabAsync(tab);
            }
            if (!closeApproved)
                foreach (var tab in closing)
                    await RemoveTabAsync(tab);
            return true;
        }
        finally
        {
            foreach (var tab in closing)
                if (tabs.ContainsKey(tab.Session))
                    tab.Surface.SetWorkspaceClosePending(false);
            checkingClose = false;
            UpdateShell();
        }
    }

    private static bool IsBusy(WorkspaceTab tab) => tab.Session.IsBusy || tab.Surface.ViewModel.IsBusy;

    private async Task RemoveTabAsync(WorkspaceTab tab)
    {
        if (!tabs.Remove(tab.Session))
            return;
        tab.Session.PropertyChanged -= OnSessionChanged;
        tab.Surface.ViewModel.PropertyChanged -= OnEditorChanged;
        tab.Surface.WorkspaceStatusChanged -= OnViewportChanged;
        tab.Surface.WorkspaceNoticeRaised -= OnEditorNotice;
        tab.Surface.WorkspaceCapabilitiesChanged -= OnEditorCapabilitiesChanged;
        dockHost.Remove(tab);
        tab.Surface.DetachDocument();
        storage.ForgetRecovery(tab.Session);
        await documents.RemoveAsync(tab.Session);
    }

    private async Task<WorkspaceCloseChoice> AskToCloseAsync(WorkspaceTab tab)
    {
#pragma warning disable CS0618 // The shell hosts dialogs in a ContentPresenter; see ShellDialogHost.
        var dialog = new Wpf.Ui.Controls.ContentDialog(ShellDialogHost)
#pragma warning restore CS0618
        {
            Title = "Save changes?",
            Content = $"Save changes to {tab.Session.DisplayName} before closing?",
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Discard",
            CloseButtonText = "Cancel"
        };
        return await dialog.ShowAsync() switch
        {
            Wpf.Ui.Controls.ContentDialogResult.Primary => WorkspaceCloseChoice.Save,
            Wpf.Ui.Controls.ContentDialogResult.Secondary => WorkspaceCloseChoice.Discard,
            _ => WorkspaceCloseChoice.Cancel
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!finishingClose && (dockHost.Tabs.Count != 0 || openRequests.Count > 0 || capturingPhoto))
        {
            e.Cancel = true;
            if (openRequests.Count > 0 || capturingPhoto)
                Report("Wait for the import to finish before exiting.", InfoBarSeverity.Warning);
            else if (!checkingClose)
                Dispatcher.InvokeAsync(CloseWindowAsync);
        }
        base.OnClosing(e);
        if (!e.Cancel && IsLoaded)
            SystemThemeWatcher.UnWatch(this);
    }

    private async Task CloseWindowAsync()
    {
        if (await CloseTabsAsync(dockHost.Tabs.ToArray()))
        {
            finishingClose = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        finishingClose = true;
        recoveryTimer.Stop();
        recoveryTimer.Tick -= RecoverDirtyTabs;
        storage.Dispose();
        SaveLayout(explicitCommand: false);
        ApplicationThemeManager.Changed -= OnThemeChanged;
        foreach (var host in inputHosts.ToArray())
            RemoveInputHost(host);
        base.OnClosed(e);
    }

    private async void RecoverDirtyTabs(object? sender, EventArgs e)
    {
        recoveryTimer.Stop();
        try
        {
            if (!checkingClose)
                foreach (var tab in dockHost.Tabs.ToArray())
                {
                    if (checkingClose)
                        break;
                    if (!tabs.ContainsKey(tab.Session) || tab.Surface.ViewModel.IsBusy)
                        continue;
                    try
                    {
                        await storage.RecoverAsync(tab.Session);
                    }
                    catch (Exception ex) when (IsFileFailure(ex))
                    {
                        Report($"Could not recover {tab.Session.DisplayName}: {ex.Message}", InfoBarSeverity.Error);
                    }
                }
        }
        finally
        {
            if (!finishingClose && IsLoaded)
                recoveryTimer.Start();
        }
    }

    private void OnActiveChanged(WorkspaceTab? next)
    {
        if (activeTab is { } previous && tabs.ContainsKey(previous.Session))
        {
            previous.Surface.CancelWorkspaceGesture();
            previous.Surface.CommitPendingMarkupTextEdit();
            previous.Surface.FlushDocumentEdits();
        }
        activeTab = next;
        next?.Surface.RefreshWorkspaceHandleBounds();
        ToolOptionsHost.Content = next?.Surface.WorkspaceOptions;
        ToolOptionsRow.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        measurements.View.Show(next?.Surface.WorkspaceMeasurements);
        navigator.View.Show(next?.Surface.WorkspaceNavigator);
        histogram.View.Show(next?.Surface.WorkspaceHistogram);
        UpdateShell();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is EditorDocumentSession session && tabs.TryGetValue(session, out var tab))
            dockHost.UpdateTitle(tab);
        UpdateShell();
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e) => UpdateShell();
    private void OnEditorCapabilitiesChanged(object? sender, EventArgs e) => Run.NotifyCanExecuteChanged();
    private void OnEditorNotice(object? sender, (string Message, InfoBarSeverity Severity) notice) =>
        Report(notice.Message, notice.Severity);
    private void OnViewportChanged(object? sender, EventArgs e)
    {
        if (sender == activeTab?.Surface)
            UpdateStatus();
    }

    // A narrow window drops the shortcuts that the File menu and the start screen also offer.
    private void CommandBar_SizeChanged(object sender, SizeChangedEventArgs e) =>
        OpenShortcut.Visibility = ExportShortcut.Visibility =
            e.NewSize.Width < 520 ? Visibility.Collapsed : Visibility.Visible;

    private void UpdateShell()
    {
        var tab = activeTab;
        Welcome.Visibility = tab is null ? Visibility.Visible : Visibility.Collapsed;
        AllowOutsideHandles.IsChecked = tab?.Surface.WorkspaceAllowsOutsideHandles == true;
        ToolRail.IsEnabled = tab is not null;
        UpdateStatus(refreshToolRail: true);
        Run.NotifyCanExecuteChanged();
    }

    private void UpdateStatus(bool refreshToolRail = false)
    {
        var tab = activeTab;
        OpenProgress.Visibility = openRequests.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (tab is null)
        {
            WorkspaceStatus.Text = "No document";
            UpdateToolRail(null, refreshToolRail);
        }
        else
        {
            var size = tab.Surface.ViewModel.ActualImageSize;
            var tool = tab.Surface.WorkspaceActiveTool;
            tab.Surface.UpdateWorkspaceOptionTitle(tool);
            var snapshot = tab.Session.Snapshot;
            string calibration = snapshot.Scale == 1 && string.Equals(snapshot.Units, "pixels", StringComparison.OrdinalIgnoreCase)
                ? "Pixel units" : $"{snapshot.Scale:G4} {snapshot.Units}/px";
            var busy = tab.Surface.ViewModel.IsBusy ? tab.Surface.ViewModel.BusyMessage :
                tab.Session.IsBusy ? "Writing snapshot..." : tab.Surface.WorkspaceViewportStatus;
            WorkspaceStatus.Text = $"{size.Width:0} x {size.Height:0} px  |  {calibration}  |  {busy}  |  {tool.Label}";
            UpdateToolRail(tool.Action, refreshToolRail);
        }
        if (openRequests.Count > 0)
            WorkspaceStatus.Text = $"Opening {openRequests[0]}...";
    }

    private void UpdateToolRail(WorkspaceAction? action, bool force)
    {
        bool changed = action != activeRailTool;
        if (!force && !changed)
            return;

        activeRailTool = action;
        // Only a new tool scrolls the list, so other refreshes leave the user's scroll position alone.
        if (changed)
            BringActiveRailToolIntoView();
        string? command = action?.ToString();
        foreach (var item in ToolRail.Items.OfType<MenuItem>())
        {
            if (!item.HasItems)
            {
                item.IsChecked = Equals(item.CommandParameter, command);
                continue;
            }

            var choices = item.Items.OfType<MenuItem>().ToArray();
            MenuItem? active = null;
            foreach (var choice in choices)
            {
                choice.IsChecked = Equals(choice.CommandParameter, command);
                if (choice.IsChecked)
                    active = choice;
            }
            item.Tag = active is null ? null : "Active";
            var previous = WorkspaceRail.GetPrimaryAction(item);
            var primary = active ?? choices.FirstOrDefault(choice => Equals(choice.CommandParameter, previous)) ?? choices.First();
            if (Equals(primary.CommandParameter, previous))
                continue;
            WorkspaceRail.SetPrimaryAction(item, (string)primary.CommandParameter);
            if (CreateRailIcon(primary.Icon) is { } icon)
                item.Icon = icon;
            item.ToolTip = primary.ToolTip ?? primary.Header;
            AutomationProperties.SetName(item, $"{item.Header}, more choices");
        }
    }

    // An element can only sit in one place, so the rail shows its own copy of the choice's icon.
    private static Wpf.Ui.Controls.IconElement? CreateRailIcon(object? source) => source switch
    {
        Wpf.Ui.Controls.SymbolIcon symbol =>
            new Wpf.Ui.Controls.SymbolIcon(symbol.Symbol) { FontSize = 18, Filled = symbol.Filled },
        AppIcon drawn => new AppIcon { Kind = drawn.Kind, FontSize = 18 },
        _ => null
    };

    private sealed record RailGroup(MenuItem Flyout, MenuItem[] Tiles, Separator Before, Separator After);

    // Each flyout gets a one-click tile per choice, shown in its place when the rail is tall enough,
    // and a heading that names the tiles when the rail shows labels.
    private void BuildRailTiles()
    {
        var tileStyle = (Style)FindResource("WorkspaceRailItem");
        var separatorStyle = (Style)FindResource("WorkspaceRailSeparator");
        var headingStyle = (Style)FindResource("WorkspaceRailHeading");
        var groups = new List<RailGroup>();
        foreach (var flyout in ToolRail.Items.OfType<MenuItem>().Where(item => item.HasItems).ToArray())
        {
            var group = new RailGroup(flyout,
                flyout.Items.OfType<MenuItem>().Select(choice => CreateRailTile(choice, tileStyle)).ToArray(),
                new Separator { Style = separatorStyle }, new Separator { Style = separatorStyle });
            var heading = new Separator { Style = headingStyle };
            WorkspaceRail.SetHeading(heading, (string)flyout.Header);
            FrameworkElement[] members = [flyout, group.Before, .. group.Tiles, group.After];
            int index = ToolRail.Items.IndexOf(flyout);
            ToolRail.Items.Insert(++index, heading);
            foreach (var item in members[1..])
                ToolRail.Items.Insert(++index, item);
            foreach (var item in members)
                railItemGroups.Add(item, group);
            groups.Add(group);
        }
        railGroups.AddRange(groups.OrderBy(Rank));

        static int Rank(RailGroup group)
        {
            int rank = Array.IndexOf(RailGroupPriority, AutomationProperties.GetAutomationId(group.Flyout));
            return rank < 0 ? int.MaxValue : rank;
        }
    }

    private MenuItem CreateRailTile(MenuItem choice, Style style)
    {
        string action = (string)choice.CommandParameter;
        string label = EditorSurface.ToolLabel(Enum.Parse<WorkspaceAction>(action)) ?? (string)choice.Header;
        string name = string.IsNullOrEmpty(choice.InputGestureText) ? label : $"{label} ({choice.InputGestureText})";
        var tile = new MenuItem
        {
            Style = style,
            Header = label,
            Icon = CreateRailIcon(choice.Icon),
            IsCheckable = true,
            Command = Run,
            CommandParameter = action,
            InputGestureText = choice.InputGestureText,
            ToolTip = name
        };
        AutomationProperties.SetName(tile, name);
        AutomationProperties.SetAutomationId(tile, $"{action}RailTile");
        return tile;
    }

    // With labels every group is unfolded into a list that scrolls; without them the rail fits the window.
    private void ShowToolLabels(bool labels)
    {
        railShowsLabels = labels;
        WorkspaceRail.SetShowsLabels(ToolRailHost, labels);
        ToolRailHost.Width = labels ? LabelledRailWidth : compactRailWidth;
        ToolRailScroller.VerticalScrollBarVisibility = labels ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        ToolRailScroller.PanningMode = labels ? PanningMode.VerticalOnly : PanningMode.None;
        ToolRail.Margin = new Thickness(0, 0, labels ? RailScrollBarRoom : 0, 0);
        ToolLabelsToggle.IsChecked = labels;
        ShowToolLabelsItem.IsChecked = labels;
        if (labels)
        {
            ShowRailGroups(railGroups.ToHashSet());
            BringActiveRailToolIntoView();
        }
        else
        {
            ToolRailScroller.ScrollToTop();
            FitToolRail(force: true);
        }
    }

    // Waits for layout, because a tile that has just been shown has no size to scroll to.
    private void BringActiveRailToolIntoView()
    {
        if (railShowsLabels)
            Dispatcher.InvokeAsync(() =>
            {
                if (railShowsLabels && ToolRail.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsChecked && item.IsVisible) is { } tile)
                    tile.BringIntoView();
            }, DispatcherPriority.Loaded);
    }

    // A narrow window keeps the icon rail, without forgetting that labels were chosen.
    private void ShellRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool fit = e.NewSize.Width >= LabelledRailMinWindowWidth;
        if (fit == railLabelsFit)
            return;
        railLabelsFit = fit;
        ToolLabelsToggle.ToolTip = fit ? ToolLabelsHint : NarrowToolLabelsHint;
        AutomationProperties.SetHelpText(ToolLabelsToggle, fit ? "" : NarrowToolLabelsHint);
        ShowToolLabels(fit && appSettings.ShowToolLabels);
        Run.NotifyCanExecuteChanged();
    }

    private void ToolRailScroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
            FitToolRail();
    }

    // Panning past either end of the list must not move the window.
    private void ToolRailScroller_ManipulationBoundaryFeedback(object? sender, ManipulationBoundaryFeedbackEventArgs e) =>
        e.Handled = true;

    // The rail's height comes from the window, not its items, so changing them cannot loop back here.
    private void FitToolRail(bool force = false)
    {
        if (railShowsLabels)
            return;
        double room = ToolRailScroller.ActualHeight;
        var unfolded = new HashSet<RailGroup>(unfoldedRailGroups);
        foreach (var group in Enumerable.Reverse(railGroups))
            if (RailHeight(unfolded) > room)
                unfolded.Remove(group);
        foreach (var group in railGroups)
            if (!unfolded.Contains(group) && RailHeight(new HashSet<RailGroup>(unfolded) { group }) + RailUnfoldSlack <= room)
                unfolded.Add(group);
        if (force || !unfolded.SetEquals(unfoldedRailGroups))
            ShowRailGroups(unfolded);
    }

    private void ShowRailGroups(IReadOnlySet<RailGroup> unfolded)
    {
        unfoldedRailGroups.Clear();
        unfoldedRailGroups.UnionWith(unfolded);
        foreach (var group in unfolded)
            group.Flyout.IsSubmenuOpen = false;
        var shown = ShownRailItems(unfolded, railShowsLabels).ToHashSet();
        foreach (FrameworkElement item in ToolRail.Items)
            item.Visibility = shown.Contains(item) ? Visibility.Visible : Visibility.Collapsed;
    }

    // Without labels, rail items take fixed heights from WorkspaceRailItem and WorkspaceRailSeparator.
    private double RailHeight(IReadOnlySet<RailGroup> unfolded) =>
        ShownRailItems(unfolded, labels: false).Sum(item => item.Height + item.Margin.Top + item.Margin.Bottom);

    // A separator shows only between two shown tools, so adjacent groups share one.
    // With labels, headings take the place of separators and show only above a shown tool.
    private IEnumerable<FrameworkElement> ShownRailItems(IReadOnlySet<RailGroup> unfolded, bool labels)
    {
        Separator? pending = null;
        bool started = false;
        foreach (FrameworkElement item in ToolRail.Items)
        {
            if (railItemGroups.TryGetValue(item, out var group) && (item == group.Flyout) == unfolded.Contains(group))
                continue;
            if (item is Separator separator)
            {
                bool heading = WorkspaceRail.GetHeading(separator) is not null;
                if (heading && labels)
                    pending = separator;
                else if (!heading && !labels && started)
                    pending ??= separator;
                continue;
            }
            if (pending is not null)
                yield return pending;
            pending = null;
            started = true;
            yield return item;
        }
    }

    private void SaveLayout(bool explicitCommand)
    {
        if (!explicitCommand && !layoutCanAutosave)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(storage.LayoutPath)!);
            AtomicFile.Write(storage.LayoutPath, dockHost.Save);
            layoutCanAutosave = true;
            if (explicitCommand)
                Report("Pane layout saved.");
        }
        catch (Exception ex) when (IsFileFailure(ex) || ex is InvalidOperationException)
        {
            Report($"Could not save the pane layout: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    internal void RestoreLayout()
    {
        if (!File.Exists(storage.LayoutPath))
            return;
        try
        {
            using var stream = File.OpenRead(storage.LayoutPath);
            dockHost.Restore(stream);
        }
        catch (Exception ex) when (!UnhandledExceptionPolicy.IsCritical(ex))
        {
            // The layout is only a preference. Fall back, and keep the file in case a newer build wrote it.
            layoutCanAutosave = false;
            dockHost.Reset();
            Report($"Using the default panes. The saved layout could not be restored: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private void BindFloatingHosts()
    {
        foreach (var window in Dock.FloatingWindows)
            AddInputHost(window);
    }

    private void AddInputHost(Window host)
    {
        if (!inputHosts.Add(host))
            return;
        host.PreviewKeyDown += OnHostKeyDown;
        host.PreviewKeyUp += OnHostKeyUp;
        host.AllowDrop = true;
        host.PreviewDragOver += OnWorkspaceDragOver;
        host.PreviewDrop += OnWorkspaceDrop;
        host.Closed += OnInputHostClosed;
    }

    private void OnInputHostClosed(object? sender, EventArgs e)
    {
        if (sender is Window window)
            RemoveInputHost(window);
    }

    private void RemoveInputHost(Window window)
    {
        window.PreviewKeyDown -= OnHostKeyDown;
        window.PreviewKeyUp -= OnHostKeyUp;
        window.PreviewDragOver -= OnWorkspaceDragOver;
        window.PreviewDrop -= OnWorkspaceDrop;
        window.Closed -= OnInputHostClosed;
        inputHosts.Remove(window);
    }

    private async void OnHostKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Tab)
        {
            dockHost.SelectNext(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
            return;
        }
        bool editingInput = IsEditingInput(Keyboard.FocusedElement as DependencyObject);
        bool menuOpen = Keyboard.FocusedElement is MenuItem ||
            CommandMenu.Items.OfType<MenuItem>().Concat(ToolRail.Items.OfType<MenuItem>())
            .Any(item => item.IsSubmenuOpen);
        WorkspaceAction? action = WorkspaceShortcuts.Find(e.Key, Keyboard.Modifiers, editingInput, menuOpen,
            Keyboard.FocusedElement is ButtonBase);
        // Enter only applies a tool that has something to apply; otherwise it keeps its usual meaning.
        if (action == WorkspaceAction.ApplyTool && !CanExecute(action.ToString()))
            action = null;
        if (action is { } command)
        {
            e.Handled = true;
            if (CanExecute(command.ToString()))
                await ExecuteAsync(command.ToString());
            else
                Report(activeTab is null ? "Open a document first." : IsBusy(activeTab) || checkingClose
                    ? "A document operation is pending. Try again when it finishes."
                    : command is WorkspaceAction.Undo or WorkspaceAction.Redo
                        ? $"Nothing to {command.ToString().ToLowerInvariant()}." : "This command is not available.",
                    InfoBarSeverity.Warning);
            return;
        }
        if (!editingInput && !menuOpen && activeTab is { } target && !KeyboardIsInEditor(target.Surface))
            target.Surface.RouteWorkspaceKeyDown(sender, e);
    }

    private void OnHostKeyUp(object sender, KeyEventArgs e)
    {
        if (activeTab is { } target && !KeyboardIsInEditor(target.Surface))
            target.Surface.RouteWorkspaceKeyUp(sender, e);
    }

    private static bool KeyboardIsInEditor(EditorSurface editor) => editor.IsKeyboardFocusWithin;

    private static bool IsEditingInput(DependencyObject? element)
    {
        for (var current = element; current is not null;
            current = current is Visual ? VisualTreeHelper.GetParent(current) : (current as FrameworkContentElement)?.Parent)
            if (current is TextBoxBase or ComboBox or Wpf.Ui.Controls.NumberBox)
                return true;
        return false;
    }

    private void Report(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        switch (severity)
        {
            case InfoBarSeverity.Error:
                Trace.TraceError(message);
                break;
            case InfoBarSeverity.Warning:
                Trace.TraceWarning(message);
                break;
            default:
                WorkspaceFeedback.Text = message;
                Trace.TraceInformation(message);
                return;
        }
        WorkspaceNotice.Severity = severity;
        WorkspaceNotice.Message = message;
        WorkspaceNotice.IsOpen = true;
        UIElementAutomationPeer.CreatePeerForElement(WorkspaceNotice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // InvalidDataException is not an IOException; ZipFile throws it for truncated or non-zip files.
    private static bool IsFileFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or MagickException
            or InvalidDataException or NotSupportedException;
}
