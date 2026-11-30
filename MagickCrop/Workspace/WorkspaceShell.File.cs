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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.ApplicationModel;
using Windows.Devices.Enumeration;
using InfoBarSeverity = Wpf.Ui.Controls.InfoBarSeverity;

namespace MagickCrop.Workspace;

public partial class WorkspaceShell
{
    private bool cameraAvailable;
    private bool capturingPhoto;
    private int recentsVersion;
    public AsyncRelayCommand<WorkspaceRecent> OpenRecent { get; }
    public AsyncRelayCommand<WorkspaceRecent> RemoveRecent { get; }
    public ObservableCollection<WorkspaceRecent> Recents { get; } = [];

    private async Task OpenRecentAsync(WorkspaceRecent? entry)
    {
        if (entry is not null && !checkingClose && !finishingClose)
            await OpenAsync(entry.Path, entry.Kind);
    }

    private async Task UpdateRecentsAsync()
    {
        int version = ++recentsVersion;
        try
        {
            var entries = await Task.Run(storage.GetRecents);
            if (version != recentsVersion || finishingClose)
                return;
            Recents.Clear();
            foreach (var entry in entries)
                Recents.Add(new(entry.Path, entry.Kind, entry.Thumbnail));
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            Report($"Could not read recent projects: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private async Task RemoveRecentAsync(WorkspaceRecent? entry)
    {
        if (entry is null)
            return;
        try
        {
            await Task.Run(() => storage.RemoveRecent(entry.Path));
            await UpdateRecentsAsync();
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            Report($"Could not remove the recent file: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private async Task RememberRecentAsync(string path, WorkspaceTab tab)
    {
        try
        {
            BitmapSource? thumbnail = null;
            if (tab.Surface.MainImage.Source is BitmapSource image)
            {
                double scale = Math.Min(1, 72.0 / Math.Max(image.PixelWidth, image.PixelHeight));
                thumbnail = new TransformedBitmap(image, new ScaleTransform(scale, scale));
                thumbnail.Freeze();
            }
            await Task.Run(() => storage.Remember(path, thumbnail));
            await UpdateRecentsAsync();
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            Trace.TraceWarning("Could not remember a recent: {0}", ex.Message);
        }
    }

    private async void RecentMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menu || e.Source != sender)
            return;

        await UpdateRecentsAsync();
        PopulateRecentMenu(menu);
    }

    private void PopulateRecentMenu(MenuItem menu)
    {
        menu.Items.Clear();
        foreach (var entry in Recents)
        {
            var caption = new StackPanel();
            caption.Children.Add(new TextBlock { Text = entry.Label });
            var folder = new TextBlock { Text = entry.Folder, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250 };
            folder.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            caption.Children.Add(folder);
            var remove = new MenuItem { Header = "Remove from list", Command = RemoveRecent, CommandParameter = entry };
            var row = new MenuItem
            {
                Header = caption,
                Icon = entry.Thumbnail is null ? null : new Image { Source = entry.Thumbnail, Width = 24, Height = 20 },
                ToolTip = entry.Path,
                Command = OpenRecent,
                CommandParameter = entry,
                ContextMenu = new ContextMenu { Items = { remove } }
            };
            remove.Click += async (_, _) =>
            {
                if (RemoveRecent.ExecutionTask is { } removal)
                    await removal;
                PopulateRecentMenu(menu);
            };
            menu.Items.Add(row);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
    }

    private async Task PasteAsync()
    {
        if (ClipboardHelper.GetImageFromClipboard() is not { } image)
        {
            Report("The clipboard does not contain a readable image.", InfoBarSeverity.Warning);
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
            Report($"Camera import failed: {ex.Message}", InfoBarSeverity.Error);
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
    internal WorkspaceRecent(string path, WorkspaceOpenKind kind, BitmapSource? thumbnail) =>
        (Path, Kind, Thumbnail) = (path, kind, thumbnail);
    public string Path { get; }
    internal WorkspaceOpenKind Kind { get; }
    public string Label => System.IO.Path.GetFileName(Path);
    public string? Folder => System.IO.Path.GetDirectoryName(Path);
    public BitmapSource? Thumbnail { get; }
}
