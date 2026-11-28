using AvalonDock.Themes;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace MagickCrop.DockingSpike;

public partial class SpikeWindow : FluentWindow
{
    private static readonly string LayoutPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MagickCrop.DockingSpike", "layout-v1.xml");

    private readonly DockWorkspace _workspace;
    private readonly HashSet<Window> _shortcutHosts = [];
    private TaskCompletionSource<bool>? _closeDecision;

    public ICommand OpenPairCommand { get; }
    public ICommand NextDocumentCommand { get; }
    public ICommand CloseDocumentCommand { get; }
    public ICommand ProbeActiveCommand { get; }
    public ICommand PickFileCommand { get; }
    public ICommand ShowPanesCommand { get; }
    public ICommand SaveLayoutCommand { get; }
    public ICommand RestoreLayoutCommand { get; }
    public ICommand ResetLayoutCommand { get; }
    public ICommand CopyHostingSnapshotCommand { get; }

    public SpikeWindow()
    {
        InitializeComponent();

        OpenPairCommand = new ProbeCommand(_ => _workspace!.OpenPair());
        NextDocumentCommand = new ProbeCommand(_ => _workspace!.NextDocument());
        CloseDocumentCommand = new ProbeCommand(_ => _workspace!.RequestActiveClose());
        ProbeActiveCommand = new ProbeCommand(ProbeActive);
        PickFileCommand = new ProbeCommand(PickFile);
        ShowPanesCommand = new ProbeCommand(_ => _workspace!.ShowPanes());
        SaveLayoutCommand = new ProbeCommand(_ => SaveLayout());
        RestoreLayoutCommand = new ProbeCommand(_ => RestoreLayout());
        ResetLayoutCommand = new ProbeCommand(_ =>
        {
            _workspace!.ResetLayout();
            Report("Workspace defaults restored; saved file was not changed.");
        });
        CopyHostingSnapshotCommand = new ProbeCommand(_ => CopyHostingSnapshot());

        var panes = new PaneSlot[]
        {
            Pane("tool-options", "Tool Options"),
            Pane("measurements", "Measurements"),
            Pane("navigator", "Navigator"),
            Pane("document-info", "Document Info"),
        };
        _workspace = new DockWorkspace(Dock, panes, AskCloseAsync, Report);
        ((RibbonCommandSource)Resources["Commands"]).Shell = this;

        AddShortcuts(this);
        Dock.LayoutFloatingWindowControlCreated += (_, _) => AddFloatingShortcuts();
        Dock.LayoutChanged += (_, _) => AddFloatingShortcuts();
        Dock.Loaded += (_, _) => AddFloatingShortcuts();
        Loaded += OnFirstLoad;

        PaneSlot Pane(string id, string title) => new(id, title, ProbeActiveCommand, PickFileCommand, NextDocumentCommand);
    }

    private void OnFirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoad;
        SystemThemeWatcher.Watch(this, WindowBackdropType.None);
        ApplicationThemeManager.Changed += OnAppThemeChanged;
        Closing += (_, _) =>
        {
            ResolveClose(false);
            ApplicationThemeManager.Changed -= OnAppThemeChanged;
            SystemThemeWatcher.UnWatch(this);
        };
        ApplicationThemeManager.ApplySystemTheme();
        UpdateDockTheme();
        RestoreLayout();
    }

    private void AddFloatingShortcuts()
    {
        foreach (var host in Dock.FloatingWindows)
            AddShortcuts(host);
    }

    private void AddShortcuts(Window host)
    {
        if (!_shortcutHosts.Add(host))
            return;

        host.InputBindings.Add(new KeyBinding(NextDocumentCommand, Key.Tab, ModifierKeys.Control));
        host.InputBindings.Add(new KeyBinding(ProbeActiveCommand, Key.F8, ModifierKeys.None));
        host.InputBindings.Add(new KeyBinding(CopyHostingSnapshotCommand, Key.F9, ModifierKeys.None));
        host.Closed += (_, _) => _shortcutHosts.Remove(host);
    }

    private Task<bool> AskCloseAsync(SpikeDocument document)
    {
        _closeDecision = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ClosePromptText.Text = $"Close {document.Title}? You can switch documents before deciding.";
        ClosePrompt.Visibility = Visibility.Visible;
        Report($"Awaiting a close decision for {document.Title}.");
        return _closeDecision.Task;
    }

    private void CancelClose(object sender, RoutedEventArgs e) => ResolveClose(false);

    private void ApproveClose(object sender, RoutedEventArgs e) => ResolveClose(true);

    private void ResolveClose(bool approved)
    {
        ClosePrompt.Visibility = Visibility.Collapsed;
        _closeDecision?.TrySetResult(approved);
        _closeDecision = null;
    }

    private void ProbeActive(object? parameter)
    {
        var tab = _workspace.ActiveDocument;
        if (tab is null)
        {
            Report("No active document for the probe.");
            return;
        }

        tab.Session.ProbeCount++;
        Report($"Probe applied to {tab.Title} ({tab.Session.ProbeCount}).");
    }

    private void PickFile(object? parameter)
    {
        // A floating view can still inherit from the dock manager's logical tree.
        var owner = parameter is FrameworkElement source
            ? PresentationSource.FromVisual(source)?.RootVisual as Window ?? Window.GetWindow(source) ?? this
            : this;
        var ownerName = owner == this ? "shell" : "floating window";
        var dialog = new OpenFileDialog { Title = $"Disposable input probe - owned by {ownerName}" };
        var picked = dialog.ShowDialog(owner) == true;
        Report($"File dialog owned by {ownerName}: {(picked ? "accepted" : "canceled")}. No file was opened.");
    }

    private void CopyHostingSnapshot()
    {
        try
        {
            Clipboard.SetText(_workspace.CaptureHostingSnapshot());
            Report("Hosting snapshot copied.");
        }
        catch (ExternalException)
        {
            Report("Could not copy the hosting snapshot. Try again when the clipboard is available.");
        }
    }

    private void SaveLayout()
    {
        try
        {
            using var layout = new MemoryStream();
            PaneLayoutFile.Save(Dock, layout);
            Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
            File.WriteAllBytes(LayoutPath, layout.ToArray());
            Report($"Pane layout saved to {LayoutPath}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Report($"Could not save pane layout: {ex.Message}");
        }
    }

    private void RestoreLayout()
    {
        try
        {
            using var source = File.OpenRead(LayoutPath);
            if (_workspace.RestoreLayout(source))
                Report("Saved panes restored; document sessions were not read from the layout.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Report("No saved pane layout. Open the test pair to begin or use Save layout.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _workspace.ResetLayout();
            Report($"Could not restore pane layout; using workspace defaults: {ex.Message}");
        }
    }

    private void RibbonModeChanged(object sender, RoutedEventArgs e)
    {
        if (NativeRibbon is null || CompactRibbon is null)
            return;

        var native = UseRibbon.IsChecked == true;
        NativeRibbon.Visibility = native ? Visibility.Visible : Visibility.Collapsed;
        CompactRibbon.Visibility = native ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PaneThemeChanged(object sender, RoutedEventArgs e) => UpdateDockTheme();

    private void OnAppThemeChanged(ApplicationTheme theme, System.Windows.Media.Color accent) => UpdateDockTheme();

    private void UpdateDockTheme()
    {
        if (Dock is null)
            return;

        Dock.Theme = UseArc.IsChecked != true || SystemParameters.HighContrast ? null :
            ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark ? new ArcDarkTheme() : new ArcLightTheme();
    }

    private void Report(string message)
    {
        var tab = _workspace?.ActiveDocument;
        Summary.Text = $"Active: {tab?.Title ?? "(none)"} | Open: {_workspace?.Documents.Count ?? 0} | Closed: {_workspace?.ClosedCount ?? 0}";
        LastAction.Text = message;
        Trace.WriteLine(message);
    }
}
