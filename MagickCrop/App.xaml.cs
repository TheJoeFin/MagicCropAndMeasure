using MagickCrop.Behaviors;
using MagickCrop.Helpers;
using MagickCrop.Services;
using MagickCrop.Workspace;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Storage.Streams;
using Wpf.Ui.Appearance;
using IStorageFile = Windows.Storage.IStorageFile;
using ShareOperation = Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation;
using StandardDataFormats = Windows.ApplicationModel.DataTransfer.StandardDataFormats;

namespace MagickCrop;

public partial class App : Application
{
    private readonly UnhandledExceptionPolicy failures = UnhandledExceptionPolicy.ForCurrentUser();
    private bool useWorkspace;
    private bool reportingFailure;
    private WorkspaceActivation? workspaceActivation;

    public App()
    {
        SmoothScrollBehavior.RegisterGlobally();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        // Registered before any window exists, so a startup failure is logged and still ends the process.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        base.OnStartup(e);
        useWorkspace = ShouldUseWorkspace(e.Args, Environment.GetEnvironmentVariable("MAGICKCROP_WORKSPACE_PREVIEW"));
        if (useWorkspace)
            ApplicationThemeManager.ApplySystemTheme();
        else
        {
            new Wpf.Ui.ThemeService().SetTheme(ApplicationTheme.Dark);
            ApplicationAccentColorManager.Apply((Color)ColorConverter.ConvertFromString("#0066FF"));
        }

        if (!useWorkspace)
        {
            var window = new MainWindow();
            window.Show();
            string? path = e.Args.FirstOrDefault(File.Exists);
            if (path is not null && IsProject(path))
                await OpenLegacyFileAsync(window, path);
            else if (GetShareActivation() is { } share)
                await HandleShareAsync(share, request => OpenLegacyShareAsync(window, request), legacy: true);
            return;
        }

        var activationRequest = new WorkspaceActivationRequest(WorkspaceActivationRequest.OpenPaths(e.Args));
        var shareActivation = GetShareActivation();
        workspaceActivation = new();
        if (!workspaceActivation.IsPrimary)
        {
            try
            {
                if (shareActivation is not null)
                    await HandleShareAsync(shareActivation, workspaceActivation.ForwardAsync, legacy: false);
                else
                    await workspaceActivation.ForwardAsync(activationRequest);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or InvalidDataException)
            {
                Trace.TraceError("Could not reach the running workspace: {0}", ex.Message);
                MessageBox.Show($"Could not reach the running workspace. {ex.Message}", "Magick Crop & Measure");
            }
            finally
            {
                Shutdown();
            }
            return;
        }

        _ = Task.Run(() => EditorDocumentSession.SweepAbandonedScratch(Path.GetTempPath(), DateTime.UtcNow));
        // Decided before an editor exists, because editors create some of the folders version 1 used.
        Singleton<AppSettingsService>.Instance.DetectV1Upgrade();
        var workspace = new WorkspaceShell();
        workspace.Show();
        workspaceActivation.Listen(activation => Dispatcher.InvokeAsync(() => OpenWorkspaceActivationAsync(workspace, activation)).Task.Unwrap());
        if (shareActivation is not null)
            await HandleShareAsync(shareActivation, activation => OpenWorkspaceActivationAsync(workspace, activation), legacy: false);
        await OpenWorkspaceActivationAsync(workspace, activationRequest, bringToFront: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        workspaceActivation?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        bool hasVisibleWindow = Windows.OfType<Window>().Any(window => window.IsVisible);
        bool keepRunning = failures.ShouldContinue(e.Exception, useWorkspace, hasVisibleWindow, DateTimeOffset.UtcNow);
        string? log = failures.Log(keepRunning ? "Unhandled UI exception; the app kept running" : "Unhandled UI exception; the app is closing", e.Exception);
        if (!keepRunning)
            return;

        // Keep the process, and every other tab, alive. Recovery snapshots cover the document that failed.
        e.Handled = true;
        if (reportingFailure)
            return;
        reportingFailure = true;
        string message = e.Exception.Message;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                ShowFailure(message, log);
            }
            finally
            {
                reportingFailure = false;
            }
        }, DispatcherPriority.Background);
    }

    // The last-resort dialog uses the system message box: the failure may have broken the shell's own dialog host.
    private void ShowFailure(string message, string? log)
    {
        string text = "Something went wrong, but your open documents are still available. " +
            "Save your work, then restart Magick Crop & Measure if anything looks wrong." +
            $"{Environment.NewLine}{Environment.NewLine}{message}" +
            (log is null ? "" : $"{Environment.NewLine}{Environment.NewLine}Details were saved to {log}");
        var owner = Windows.OfType<Window>().FirstOrDefault(window => window.IsActive && window.IsVisible)
            ?? Windows.OfType<Window>().FirstOrDefault(window => window.IsVisible);
        if (owner is not null)
            MessageBox.Show(owner, text, "Magick Crop & Measure", MessageBoxButton.OK, MessageBoxImage.Error);
        else
            MessageBox.Show(text, "Magick Crop & Measure", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    // Raised on the finalizer thread: log only.
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        failures.Log("Unobserved task exception", e.Exception);
        e.SetObserved();
    }

    // Raised on the failing thread, and the process always ends afterwards: log only.
    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            failures.Log("Unhandled exception; the process is ending", exception);
    }

    internal static bool ShouldUseWorkspace(string[] args, string? setting) =>
        !args.Contains("--legacy-workspace", StringComparer.OrdinalIgnoreCase) &&
        (setting != "0" || args.Contains("--workspace-preview", StringComparer.OrdinalIgnoreCase));

    private static bool IsProject(string path) => Path.GetExtension(path).Equals(".mcm", StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> OpenLegacyFileAsync(MainWindow editor, string path)
    {
        if (IsProject(path))
            await editor.Editor.OpenRecentProjectAsync(path);
        else
            await editor.OpenSharedImageAsync(path);
        return true;
    }

    private static Task<bool> OpenLegacyShareAsync(MainWindow editor, WorkspaceActivationRequest request) =>
        (request.TemporaryImage ?? request.Files.FirstOrDefault()) is { } path
            ? OpenLegacyFileAsync(editor, path) : Task.FromResult(false);

    internal static async Task<bool> OpenWorkspaceActivationAsync(WorkspaceShell workspace, WorkspaceActivationRequest request,
        bool bringToFront = true)
    {
        if (bringToFront)
        {
            if (workspace.WindowState == WindowState.Minimized)
                workspace.WindowState = WindowState.Normal;
            workspace.Activate();
        }
        if (request.TemporaryImage is { } image)
        {
            if (!WorkspaceActivationRequest.IsSharePath(image))
                throw new InvalidDataException("Invalid shared bitmap path.");
            return await workspace.OpenAsync(image, WorkspaceOpenKind.TemporaryImage);
        }
        bool opened = request.Files.Length == 0;
        foreach (string path in request.Files)
            opened |= await workspace.OpenAsync(path);
        return opened;
    }

    private static ShareTargetActivatedEventArgs? GetShareActivation()
    {
        try
        {
            return AppInstance.GetActivatedEventArgs() as ShareTargetActivatedEventArgs;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            Trace.TraceInformation("Share activation is unavailable: {0}", ex.Message);
            return null;
        }
    }

    private static async Task HandleShareAsync(ShareTargetActivatedEventArgs args,
        Func<WorkspaceActivationRequest, Task<bool>> deliver, bool legacy)
    {
        ShareOperation shareOperation = args.ShareOperation;
        shareOperation.ReportStarted();

        string? temporaryBitmap = null;
        bool opened = false;

        try
        {
            if (shareOperation.Data.Contains(StandardDataFormats.StorageItems))
            {
                IReadOnlyList<global::Windows.Storage.IStorageItem> items = await shareOperation.Data.GetStorageItemsAsync();
                string[] paths = WorkspaceActivationRequest.OpenPaths((legacy ? items.Take(1) : items)
                    .OfType<IStorageFile>().Select(file => file.Path));
                if (paths.Length > 0)
                    opened = await deliver(new(paths));
            }
            else if (shareOperation.Data.Contains(StandardDataFormats.Bitmap))
            {
                RandomAccessStreamReference bitmapRef = await shareOperation.Data.GetBitmapAsync();
                using IRandomAccessStreamWithContentType stream = await bitmapRef.OpenReadAsync();

                temporaryBitmap = Path.Combine(Path.GetTempPath(), $"MagickCrop_Share_{Guid.NewGuid()}.png");
                using (FileStream fileStream = new(temporaryBitmap, FileMode.CreateNew, FileAccess.Write))
                {
                    await stream.AsStreamForRead().CopyToAsync(fileStream);
                }

                opened = await deliver(new([], temporaryBitmap));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageMagick.MagickException
            or COMException or InvalidDataException or ArgumentException or System.Text.Json.JsonException or TimeoutException)
        {
            Trace.TraceError("Could not open shared content: {0}", ex.Message);
        }
        finally
        {
            if (opened)
                shareOperation.ReportCompleted();
            else
                shareOperation.ReportError("Magick Crop & Measure could not open the shared image or project.");
            // The legacy editor can still use the Share bitmap for Reset to Original.
            if (temporaryBitmap is not null && (!legacy || !opened))
                AtomicFile.Delete(temporaryBitmap);
        }
    }
}

