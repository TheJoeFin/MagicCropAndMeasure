using System.Diagnostics;
using System.IO;
using MagickCrop.Models.MeasurementControls;

namespace MagickCrop.Services;

internal sealed record WorkspaceRecovery(string Path, string Name, DateTime WriteTimeUtc);

internal sealed partial class WorkspaceStorage(string root, string? legacyIndexPath = null) : IDisposable
{
    private readonly string ownerId = $"{Environment.ProcessId}-{Guid.NewGuid():N}";
    private readonly string? legacyRecentIndex = legacyIndexPath;
    private FileStream? ownership;
    internal string LayoutPath => Path.Combine(root, "layout-v1.xml");
    private string RecoveryDirectory => Path.Combine(root, "Recovery");
    private string OwnedRecoveryDirectory => Path.Combine(RecoveryDirectory, ownerId);
    private string RecentDirectory => Path.Combine(root, "Recent");

    internal static WorkspaceStorage ForCurrentUser()
    {
        string appRoot = AppProfile.DataRoot;
        return new(Path.Combine(appRoot, "Workspace"), Path.Combine(appRoot, "project_index.json"));
    }

    internal async Task RecoverAsync(EditorDocumentSession session)
    {
        if (!session.NeedsRecovery || session.IsBusy || session.IsRecovering)
            return;

        ownership ??= WorkspaceFileOwnership.Create(OwnedRecoveryDirectory);
        await session.SaveAsync(RecoveryPath(session), recovery: true);
    }

    internal void ForgetRecovery(EditorDocumentSession session)
    {
        AtomicFile.Delete(RecoveryPath(session));
        ForgetRecoveredSource(session);
    }

    internal string RecoveryPath(EditorDocumentSession session) =>
        Path.Combine(OwnedRecoveryDirectory, $"{session.RecoverySlot:N}.mcm");

    internal void ForgetRecoveredSource(EditorDocumentSession session)
    {
        if (session.RecoveredFrom is { } path && (DiscardRecovery(path) || !File.Exists(path)))
            session.RecoveredFrom = null;
    }

    internal bool IsOrphanedRecovery(string path) => UseOrphan(path, static _ => { });

    internal bool DiscardRecovery(string path) => UseOrphan(path, File.Delete);

    internal bool IsRecoveryPath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        return Path.GetExtension(fullPath).Equals(".mcm", StringComparison.OrdinalIgnoreCase) &&
            (IsSamePath(directory, RecoveryDirectory) || IsSamePath(directory is null ? null : Path.GetDirectoryName(directory), RecoveryDirectory));
    }

    private static bool IsSamePath(string? path, string other) =>
        path is not null && StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(path), Path.GetFullPath(other));

    private bool UseOrphan(string path, Action<string> use)
    {
        if (!IsRecoveryPath(path))
            return false;

        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        try
        {
            if (!File.Exists(fullPath) || File.GetAttributes(fullPath).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(RecoveryDirectory).HasFlag(FileAttributes.ReparsePoint) || IsSamePath(directory, OwnedRecoveryDirectory))
                return false;
            if (IsSamePath(directory, RecoveryDirectory))
                use(fullPath);
            else
            {
                using var claim = WorkspaceFileOwnership.TryAcquire(directory);
                if (claim is null)
                    return false;
                use(fullPath);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not access recovery file {0}: {1}", path, ex.Message);
            return false;
        }
    }

    internal IReadOnlyList<WorkspaceRecovery> GetOrphanedRecoveries()
    {
        if (!Directory.Exists(RecoveryDirectory) || File.GetAttributes(RecoveryDirectory).HasFlag(FileAttributes.ReparsePoint))
            return [];

        List<WorkspaceRecovery> entries = [];
        AddFiles(RecoveryDirectory);
        foreach (var directory in Directory.EnumerateDirectories(RecoveryDirectory))
        {
            if (IsSamePath(directory, OwnedRecoveryDirectory))
                continue;
            using var claim = WorkspaceFileOwnership.TryAcquire(directory);
            if (claim is not null)
                AddFiles(directory);
        }
        return entries.OrderByDescending(entry => entry.WriteTimeUtc).ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).ToArray();

        void AddFiles(string directory)
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.mcm"))
            {
                if (!file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    MagickCropMeasurementPackage.TryReadProjectName(file.FullName, out var name))
                    entries.Add(new(file.FullName, name, file.LastWriteTimeUtc));
            }
        }
    }

    public void Dispose()
    {
        if (ownership is null)
            return;
        ownership.Dispose();
        ownership = null;
        try
        {
            string lockPath = Path.Combine(OwnedRecoveryDirectory, WorkspaceFileOwnership.LockName);
            if (Directory.EnumerateFileSystemEntries(OwnedRecoveryDirectory).Any(path => !IsSamePath(path, lockPath)))
                return;
            File.Delete(lockPath);
            Directory.Delete(OwnedRecoveryDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not remove empty recovery directory {0}: {1}", OwnedRecoveryDirectory, ex.Message);
        }
    }

}
