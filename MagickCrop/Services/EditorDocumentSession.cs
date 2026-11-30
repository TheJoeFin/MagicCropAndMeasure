using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ImageMagick;

namespace MagickCrop.Services;

internal sealed class EditorDocumentSession : INotifyPropertyChanged, IAsyncDisposable
{
    internal enum InitialState { Unsaved, SavedProject, CleanImage }
    internal const int HistoryLimit = 100;

    private readonly LinkedList<EditorDocumentSnapshot> undo = [];
    private readonly LinkedList<EditorDocumentSnapshot> redo = [];
    private readonly HashSet<string> temporaryImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> observedImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly string temporaryDirectory;
    private readonly FileStream ownership;
    private EditorDocumentSnapshot? current;
    private EditorDocumentSnapshot? cleanCheckpoint;
    private EditorDocumentSnapshot? recovered;
    private Task? pending;
    private Task? recoveryWrite;
    private EditorDocumentSnapshot? operationSnapshot;
    private EditorDocumentSnapshot? recoverySnapshot;
    private string? projectedImage;
    private string? displayedImage;
    private string? originalImage;
    private bool closed;
    private ProjectFileStamp? explicitStamp;

    internal EditorDocumentSession(string? sourcePath, string name, string? projectPath)
    {
        SourcePath = sourcePath is null ? null : NormalizePath(sourcePath);
        ExplicitSavePath = projectPath is null ? null : NormalizePath(projectPath);
        if (ExplicitSavePath is not null)
            explicitStamp = ProjectFileStamp.Read(ExplicitSavePath);
        DisplayName = name;
        temporaryDirectory = Directory.CreateTempSubdirectory("MagickCrop-Editor-").FullName;
        ownership = WorkspaceFileOwnership.Create(temporaryDirectory);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal Guid Id { get; } = Guid.NewGuid();
    internal Guid RecoverySlot { get; } = Guid.NewGuid();
    internal string? RecoveredFrom { get; set; }
    internal string? SourcePath { get; }
    internal string? ExplicitSavePath { get; private set; }
    internal string DisplayName { get; private set; }
    internal long Revision { get; private set; }
    internal long ImageRevision { get; private set; }
    internal long? SavedRevision { get; private set; }
    internal long? RecoveryRevision { get; private set; }
    internal bool IsBusy => pending is not null;
    internal bool IsRecovering => recoveryWrite is not null;
    internal bool CanUndo => undo.Count != 0;
    internal bool CanRedo => redo.Count != 0;
    internal bool IsDirty => current is not null && cleanCheckpoint?.HasSameContents(current) != true;
    internal bool NeedsRecovery => IsDirty && current is not null && recovered?.HasSameContents(current) != true;
    internal EditorDocumentSnapshot Snapshot => current ?? throw new InvalidOperationException("The document has not loaded.");

    internal static string NormalizePath(string path) => Path.GetFullPath(path);

    internal bool MatchesPath(string fullPath) =>
        StringComparer.OrdinalIgnoreCase.Equals(fullPath, SourcePath) ||
        StringComparer.OrdinalIgnoreCase.Equals(fullPath, ExplicitSavePath);

    internal string AllocateWorkingImage() => AllocateWorkingImage(MagickFormat.Png);

    internal string AllocateWorkingImage(MagickFormat format)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        string path = Path.Combine(temporaryDirectory, $"{Guid.NewGuid():N}.{format.ToString().ToLowerInvariant()}");
        lock (temporaryImages)
            temporaryImages.Add(path);
        return path;
    }

    internal void TrackWorkingImage(string path)
    {
        string fullPath = NormalizePath(path);
        lock (temporaryImages)
            if (temporaryImages.Contains(fullPath))
                observedImages.Add(fullPath);
    }

    internal void RetainEditorImages(string? projected, string? displayed, string? original)
    {
        projectedImage = projected;
        displayedImage = displayed;
        originalImage = original;
        PruneWorkingImages();
    }

    private void PruneWorkingImages()
    {
        HashSet<string> live = new(StringComparer.OrdinalIgnoreCase);
        foreach (var snapshot in undo.Concat(redo)
            .Concat([current, cleanCheckpoint, recovered, operationSnapshot, recoverySnapshot]))
            if (snapshot is not null)
                live.Add(snapshot.ImagePath);
        foreach (string? path in new[] { projectedImage, displayedImage, originalImage })
            if (path is not null)
                live.Add(path);

        lock (temporaryImages)
        {
            foreach (string path in observedImages.ToArray())
            {
                if (live.Contains(path) || MatchesPath(path))
                    continue;
                AtomicFile.Delete(path);
                if (!File.Exists(path))
                {
                    observedImages.Remove(path);
                    temporaryImages.Remove(path);
                }
            }
        }
    }

    internal void Initialize(MagickCropMeasurementPackage package, InitialState state)
    {
        if (current is not null)
            throw new InvalidOperationException("This session already has a document.");

        var initial = new EditorDocumentSnapshot(package);
        if (state is InitialState.SavedProject or InitialState.CleanImage)
            cleanCheckpoint = initial;
        SelectSnapshot(initial);
        if (state == InitialState.SavedProject)
        {
            SavedRevision = Revision;
            NotifyChanged();
        }
    }

    internal bool Commit(MagickCropMeasurementPackage package) => Commit(new EditorDocumentSnapshot(package));

    internal bool Commit(EditorDocumentSnapshot next)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (Snapshot.HasSameContents(next))
            return false;

        undo.AddFirst(Snapshot);
        if (undo.Count > HistoryLimit)
            undo.RemoveLast();
        redo.Clear();
        SelectSnapshot(next);
        return true;
    }

    internal EditorDocumentSnapshot? MoveHistory(bool forward)
    {
        var from = forward ? redo : undo;
        var to = forward ? undo : redo;
        if (from.First is not { Value: var previous })
            return null;

        from.RemoveFirst();
        to.AddFirst(Snapshot);
        SelectSnapshot(previous);
        return previous;
    }

    private void SelectSnapshot(EditorDocumentSnapshot next)
    {
        if (current?.ImagePath != next.ImagePath)
            ImageRevision++;
        Revision++;
        current = next;
        TrackWorkingImage(next.ImagePath);
        PruneWorkingImages();
        NotifyChanged();
    }

    internal async Task SaveAsync(string destination, bool recovery,
        Func<EditorDocumentSnapshot, string, Task>? write = null)
    {
        string path = NormalizePath(destination);
        var captured = Snapshot;
        long revision = Revision;
        ProjectFileStamp? expected = recovery ? null : StringComparer.OrdinalIgnoreCase.Equals(path, ExplicitSavePath)
            ? explicitStamp : ProjectFileStamp.Read(path);
        if (recovery)
            await RunRecoveryWriteAsync(captured, WriteAsync);
        else
            await RunSnapshotOperationAsync(captured, WriteAsync);

        async Task WriteAsync(EditorDocumentSnapshot snapshot)
        {
            ProjectFileStamp? written;
            if (write is null)
                written = await Task.Run(() => WriteSnapshot(snapshot, path, expected, recovery));
            else
            {
                await write(snapshot, path);
                written = recovery ? null : ProjectFileStamp.Read(path);
            }

            if (recovery)
            {
                recovered = snapshot;
                RecoveryRevision = revision;
            }
            else
            {
                cleanCheckpoint = snapshot;
                SavedRevision = revision;
                ExplicitSavePath = path;
                explicitStamp = written;
                DisplayName = Path.GetFileNameWithoutExtension(path);
            }
        }
    }

    private static ProjectFileStamp? WriteSnapshot(EditorDocumentSnapshot snapshot, string path, ProjectFileStamp? expected, bool recovery)
    {
        var package = snapshot.CreatePackage();
        package.Metadata.LastModified = DateTime.Now;
        if (recovery)
        {
            package.WriteArchive(path, encodeJpeg: true);
            return null;
        }

        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        using var writer = new Mutex(initiallyOwned: false, $@"Local\MagickCrop.Project.{key}");
        bool acquired = false;
        try
        {
            try
            {
                acquired = writer.WaitOne(TimeSpan.FromSeconds(10));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
                throw new IOException("Another workspace is saving this project. Try again when it finishes.");
            if (ProjectFileStamp.Read(path) != expected)
                throw new IOException("The project changed on disk. Use Save As to keep your edits in a separate file.");
            package.WriteArchive(path, encodeJpeg: true);
            return ProjectFileStamp.Read(path);
        }
        finally
        {
            if (acquired)
                writer.ReleaseMutex();
        }
    }

    private readonly record struct ProjectFileStamp(long Length, DateTime WriteTime)
    {
        internal static ProjectFileStamp? Read(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
        }
    }

    internal Task RunSnapshotOperationAsync(Func<EditorDocumentSnapshot, Task> work) =>
        RunSnapshotOperationAsync(Snapshot, work);

    internal Task WaitForRecoveryAsync() => recoveryWrite ?? Task.CompletedTask;

    private async Task RunRecoveryWriteAsync(EditorDocumentSnapshot captured, Func<EditorDocumentSnapshot, Task> work)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (IsBusy || IsRecovering)
            throw new InvalidOperationException("This document is already running a snapshot operation.");

        TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        recoveryWrite = settled.Task;
        recoverySnapshot = captured;
        try
        {
            await work(captured);
        }
        finally
        {
            recoveryWrite = null;
            recoverySnapshot = null;
            settled.SetResult();
            PruneWorkingImages();
            NotifyChanged();
        }
    }

    private async Task RunSnapshotOperationAsync(EditorDocumentSnapshot captured, Func<EditorDocumentSnapshot, Task> work)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (pending is not null)
            throw new InvalidOperationException("This document is already running a snapshot operation.");

        TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = settled.Task;
        operationSnapshot = captured;
        try
        {
            NotifyChanged();
            await WaitForRecoveryAsync();
            await work(captured);
        }
        finally
        {
            pending = null;
            operationSnapshot = null;
            settled.SetResult();
            PruneWorkingImages();
            NotifyChanged();
        }
    }

    private void NotifyChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public async ValueTask DisposeAsync()
    {
        if (closed)
            return;

        closed = true;
        if (pending is { } operation)
            await operation;
        await WaitForRecoveryAsync();

        lock (temporaryImages)
            foreach (string image in temporaryImages)
                if (!MatchesPath(image))
                    AtomicFile.Delete(image);
        ownership.Dispose();

        try
        {
            File.Delete(Path.Combine(temporaryDirectory, WorkspaceFileOwnership.LockName));
            Directory.Delete(temporaryDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not remove editor scratch directory {0}: {1}", temporaryDirectory, ex.Message);
        }
    }

    internal static void SweepAbandonedScratch(string root, DateTime nowUtc)
    {
        try
        {
            foreach (var directory in new DirectoryInfo(root).EnumerateDirectories("MagickCrop-Editor-*"))
            {
                if (directory.LastWriteTimeUtc >= nowUtc.AddDays(-1))
                    continue;
                using var claim = WorkspaceFileOwnership.TryAcquire(directory.FullName, allowMissingLock: true);
                if (claim is null)
                    continue;
                try
                {
                    foreach (var file in directory.EnumerateFiles())
                    {
                        if (!file.Name.Equals(WorkspaceFileOwnership.LockName, StringComparison.OrdinalIgnoreCase))
                            file.Delete();
                    }
                    claim.Dispose();
                    File.Delete(Path.Combine(directory.FullName, WorkspaceFileOwnership.LockName));
                    directory.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning("Could not sweep editor scratch directory {0}: {1}", directory.FullName, ex.Message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not enumerate editor scratch directories: {0}", ex.Message);
        }
    }
}
