using MagickCrop.Models;
using MagickCrop.Models.MeasurementControls;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MagickCrop.Services;

internal sealed class EditorDocumentSession : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly Stack<EditorDocumentSnapshot> undo = [];
    private readonly Stack<EditorDocumentSnapshot> redo = [];
    private readonly HashSet<string> temporaryImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly string temporaryDirectory = Directory.CreateTempSubdirectory("MagickCrop-Editor-").FullName;
    private EditorDocumentSnapshot? current;
    private EditorDocumentSnapshot? saved;
    private EditorDocumentSnapshot? recovered;
    private Task? pending;
    private bool closed;
    private ProjectFileStamp? explicitStamp;

    internal EditorDocumentSession(string? sourcePath, string name, string? projectPath)
    {
        SourcePath = sourcePath is null ? null : NormalizePath(sourcePath);
        ExplicitSavePath = projectPath is null ? null : NormalizePath(projectPath);
        if (ExplicitSavePath is not null)
            explicitStamp = ProjectFileStamp.Read(ExplicitSavePath);
        DisplayName = name;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal Guid Id { get; } = Guid.NewGuid();
    internal Guid RecoverySlot { get; } = Guid.NewGuid();
    internal string? SourcePath { get; }
    internal string? ExplicitSavePath { get; private set; }
    internal string DisplayName { get; private set; }
    internal long Revision { get; private set; }
    internal long ImageRevision { get; private set; }
    internal long? SavedRevision { get; private set; }
    internal long? RecoveryRevision { get; private set; }
    internal bool IsBusy => pending is not null;
    internal bool CanUndo => undo.Count != 0;
    internal bool CanRedo => redo.Count != 0;
    internal bool IsDirty => current is not null && saved?.HasSameContents(current) != true;
    internal bool NeedsRecovery => IsDirty && current is not null && recovered?.HasSameContents(current) != true;
    internal EditorDocumentSnapshot Snapshot => current ?? throw new InvalidOperationException("The document has not loaded.");

    internal static string NormalizePath(string path) => Path.GetFullPath(path);

    internal bool MatchesPath(string fullPath) =>
        StringComparer.OrdinalIgnoreCase.Equals(fullPath, SourcePath) ||
        StringComparer.OrdinalIgnoreCase.Equals(fullPath, ExplicitSavePath);

    internal string AllocateWorkingImage()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        string path = Path.Combine(temporaryDirectory, $"{Guid.NewGuid():N}.jpg");
        temporaryImages.Add(path);
        return path;
    }

    internal void TrackWorkingImage(string path)
    {
        string fullPath = NormalizePath(path);
        if (!MatchesPath(fullPath) &&
            fullPath.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
            temporaryImages.Add(fullPath);
    }

    internal void Initialize(MagickCropMeasurementPackage package, bool isSaved)
    {
        if (current is not null)
            throw new InvalidOperationException("This session already has a document.");

        SelectSnapshot(new(package));
        if (isSaved)
        {
            saved = Snapshot;
            SavedRevision = Revision;
            NotifyChanged();
        }
    }

    internal bool Commit(MagickCropMeasurementPackage package)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var next = new EditorDocumentSnapshot(package);
        if (Snapshot.HasSameContents(next))
            return false;

        undo.Push(Snapshot);
        redo.Clear();
        SelectSnapshot(next);
        return true;
    }

    internal EditorDocumentSnapshot? MoveHistory(bool forward)
    {
        var from = forward ? redo : undo;
        var to = forward ? undo : redo;
        if (!from.TryPop(out var previous))
            return null;

        to.Push(Snapshot);
        SelectSnapshot(previous);
        return previous;
    }

    private void SelectSnapshot(EditorDocumentSnapshot next)
    {
        if (current?.ImagePath != next.ImagePath)
            ImageRevision++;
        Revision++;
        current = next;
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
        await RunSnapshotOperationAsync(captured, async snapshot =>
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
                saved = snapshot;
                SavedRevision = revision;
                ExplicitSavePath = path;
                explicitStamp = written;
                DisplayName = Path.GetFileNameWithoutExtension(path);
            }
        });
    }

    private static ProjectFileStamp? WriteSnapshot(EditorDocumentSnapshot snapshot, string path, ProjectFileStamp? expected, bool recovery)
    {
        var package = snapshot.CreatePackage();
        package.Metadata.LastModified = DateTime.Now;
        if (recovery)
        {
            package.WriteArchive(path);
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
            package.WriteArchive(path);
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

    private async Task RunSnapshotOperationAsync(EditorDocumentSnapshot captured, Func<EditorDocumentSnapshot, Task> work)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (pending is not null)
            throw new InvalidOperationException("This document is already running a snapshot operation.");

        TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = settled.Task;
        try
        {
            NotifyChanged();
            await work(captured);
        }
        finally
        {
            pending = null;
            settled.SetResult();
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

        foreach (string image in temporaryImages)
            AtomicFile.Delete(image);

        try
        {
            Directory.Delete(temporaryDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not remove editor scratch directory {0}: {1}", temporaryDirectory, ex.Message);
        }
    }
}
