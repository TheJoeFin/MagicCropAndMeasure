using CommunityToolkit.Mvvm.Input;
using MagickCrop.Helpers;
using MagickCrop.Services;
using Microsoft.Windows.Media.Capture;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Windows.ApplicationModel;
using Windows.Devices.Enumeration;

namespace MagickCrop.Workspace;

public partial class WorkspaceShell
{
    private bool cameraAvailable;
    private bool capturingPhoto;
    public AsyncRelayCommand<WorkspaceRecent> OpenRecent { get; }
    public ObservableCollection<WorkspaceRecent> Recents { get; } = [];

    private async Task OpenRecentAsync(WorkspaceRecent? entry)
    {
        if (entry is not null && !checkingClose && !finishingClose)
            await OpenAsync(entry.Path, entry.Kind);
    }

    private void UpdateRecents()
    {
        try
        {
            var entries = storage.GetRecents().Select(item => new WorkspaceRecent(item.Path, item.Kind, item.Label, null))
                .Concat(Singleton<RecentProjectsManager>.Instance.RecentProjects
                    .Select(item => new WorkspaceRecent(item.PackagePath, WorkspaceOpenKind.Recovery, $"{item.Name} (legacy recent)", item.Thumbnail)))
                .DistinctBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).Take(16).ToArray();
            Recents.Clear();
            foreach (var entry in entries)
                Recents.Add(entry);
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            Report($"Could not read recent projects: {ex.Message}");
        }
    }

    private void RecentMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menu || e.Source != sender)
            return;

        UpdateRecents();
        menu.Items.Clear();
        foreach (var entry in Recents)
            menu.Items.Add(new MenuItem { Header = entry.Label, ToolTip = entry.Path, Command = OpenRecent, CommandParameter = entry });
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
    }

    private async Task PasteAsync()
    {
        if (ClipboardHelper.GetImageFromClipboard() is not { } image)
        {
            Report("The clipboard does not contain a readable image.");
            return;
        }
        await OpenAsync(ClipboardHelper.SaveImageToTempFile(image), WorkspaceOpenKind.TemporaryImage);
    }

    private async void CheckCameraAvailability()
    {
        try
        {
            _ = Package.Current.Id;
            cameraAvailable = (await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture)).Count > 0;
            Run.NotifyCanExecuteChanged();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            Trace.TraceInformation("Camera import is unavailable: {0}", ex.Message);
        }
    }

    private async Task CapturePhotoAsync()
    {
        capturingPhoto = true;
        Run.NotifyCanExecuteChanged();
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var camera = new CameraCaptureUI(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
            camera.PhotoSettings.Format = CameraCaptureUIPhotoFormat.Png;
            if (await camera.CaptureFileAsync(CameraCaptureUIMode.Photo) is { } file)
            {
                string path = Path.Combine(Path.GetTempPath(), $"Camera-{Guid.NewGuid():N}.png");
                File.Copy(file.Path, path);
                await OpenAsync(path, WorkspaceOpenKind.TemporaryImage);
            }
        }
        catch (COMException ex)
        {
            Report($"Camera import failed: {ex.Message}");
        }
        finally
        {
            capturingPhoto = false;
            Run.NotifyCanExecuteChanged();
        }
    }

    private static void OnWorkspaceDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnWorkspaceDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths)
        {
            // Prevent the legacy editor handler from replacing an existing document.
            if (e.Data.GetData(DataFormats.Text) is string text && File.Exists(text))
                paths = [text];
            else
                paths = [];
        }
        e.Handled = true;
        foreach (var path in paths)
            if (File.Exists(path))
                await OpenAsync(path);
    }
}

public sealed class WorkspaceRecent
{
    internal WorkspaceRecent(string path, WorkspaceOpenKind kind, string label, BitmapSource? thumbnail) =>
        (Path, Kind, Label, Thumbnail) = (path, kind, label, thumbnail);
    public string Path { get; }
    internal WorkspaceOpenKind Kind { get; }
    public string Label { get; }
    public BitmapSource? Thumbnail { get; }
}
