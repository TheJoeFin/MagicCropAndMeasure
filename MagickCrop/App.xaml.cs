using MagickCrop.Behaviors;
using MagickCrop.Helpers;
using MagickCrop.Workspace;
using System.Diagnostics;
using System.IO;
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

    public App()
    {
        SmoothScrollBehavior.RegisterGlobally();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Registered before any window exists, so a startup failure is logged and still ends the process.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        base.OnStartup(e);
        new Wpf.Ui.ThemeService().SetTheme(ApplicationTheme.Dark);
        ApplicationAccentColorManager.Apply((Color)ColorConverter.ConvertFromString("#0066FF"));
        useWorkspace = ShouldUseWorkspace(e.Args, Environment.GetEnvironmentVariable("MAGICKCROP_WORKSPACE_PREVIEW"));

        string? path = e.Args.FirstOrDefault(File.Exists);
        if (path is not null && (useWorkspace || IsProject(path)))
        {
            var window = CreateWindow();
            window.Show();
            OpenActivatedFile(window, path);
            return;
        }

        // Check for Share Target activation (packaged app only)
        if (TryHandleShareActivation())
            return;

        CreateWindow().Show();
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

    private Window CreateWindow() => useWorkspace ? new WorkspaceShell() : new MainWindow();

    private static bool IsProject(string path) => Path.GetExtension(path).Equals(".mcm", StringComparison.OrdinalIgnoreCase);

    private static async void OpenActivatedFile(Window window, string path) => await OpenFileAsync(window, path);

    private static async Task<bool> OpenFileAsync(Window window, string path)
    {
        if (window is WorkspaceShell workspace)
            return await workspace.OpenAsync(path);

        var editor = (MainWindow)window;
        if (IsProject(path))
            await editor.Editor.OpenRecentProjectAsync(path);
        else
            await editor.OpenSharedImageAsync(path);
        return true;
    }

    private bool TryHandleShareActivation()
    {
        try
        {
            IActivatedEventArgs? activationArgs = AppInstance.GetActivatedEventArgs();
            if (activationArgs is ShareTargetActivatedEventArgs shareArgs)
            {
                HandleShareAsync(shareArgs);
                return true;
            }
        }
        catch
        {
            // Not running as a packaged app, or activation args unavailable
        }

        return false;
    }

    private async void HandleShareAsync(ShareTargetActivatedEventArgs args)
    {
        ShareOperation shareOperation = args.ShareOperation;
        shareOperation.ReportStarted();

        var window = CreateWindow();
        window.Show();
        string? temporaryBitmap = null;
        bool opened = false;

        try
        {
            if (shareOperation.Data.Contains(StandardDataFormats.StorageItems))
            {
                IReadOnlyList<global::Windows.Storage.IStorageItem> items = await shareOperation.Data.GetStorageItemsAsync();
                if (items.Count > 0 && items[0] is IStorageFile file)
                {
                    string path = file.Path;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                        opened = await OpenFileAsync(window, path);
                }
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

                opened = window is WorkspaceShell workspace
                    ? await workspace.OpenAsync(temporaryBitmap, Services.WorkspaceOpenKind.TemporaryImage)
                    : await OpenFileAsync(window, temporaryBitmap);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageMagick.MagickException
            or System.Runtime.InteropServices.COMException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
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
            if (temporaryBitmap is not null && (window is WorkspaceShell || !opened))
                Services.AtomicFile.Delete(temporaryBitmap);
        }
    }
}

