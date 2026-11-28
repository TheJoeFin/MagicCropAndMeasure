using MagickCrop.Behaviors;
using MagickCrop.Workspace;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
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
    private bool useWorkspace;

    public App()
    {
        SmoothScrollBehavior.RegisterGlobally();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageMagick.MagickException or System.Runtime.InteropServices.COMException)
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

