using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MagickCrop.Services;

internal sealed class WorkspaceStorage(string root)
{
    private const int RecentLimit = 12;
    internal string LayoutPath => Path.Combine(root, "layout-v1.xml");
    private string RecoveryDirectory => Path.Combine(root, "Recovery");
    private string RecentDirectory => Path.Combine(root, "Recent");

    internal static WorkspaceStorage ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagickCrop", "Workspace"));

    internal async Task RecoverAsync(EditorDocumentSession session)
    {
        if (!session.NeedsRecovery || session.IsBusy)
            return;

        Directory.CreateDirectory(RecoveryDirectory);
        await session.SaveAsync(RecoveryPath(session), recovery: true);
    }

    internal void ForgetRecovery(EditorDocumentSession session) => AtomicFile.Delete(RecoveryPath(session));

    private string RecoveryPath(EditorDocumentSession session) =>
        Path.Combine(RecoveryDirectory, $"{session.RecoverySlot:N}.mcm");

    internal void Remember(string path)
    {
        path = EditorDocumentSession.NormalizePath(path);
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        Directory.CreateDirectory(RecentDirectory);
        AtomicFile.Write(Path.Combine(RecentDirectory, $"{key}.txt"), stream =>
        {
            byte[] data = Encoding.UTF8.GetBytes(path);
            stream.Write(data);
        });
    }

    internal IEnumerable<(string Path, WorkspaceOpenKind Kind, string Label)> GetRecents()
    {
        if (Directory.Exists(RecoveryDirectory))
        {
            foreach (var file in new DirectoryInfo(RecoveryDirectory).EnumerateFiles("*.mcm")
                .OrderByDescending(entry => entry.LastWriteTimeUtc).Take(RecentLimit))
            {
                // Skip a damaged file, but leave it on disk: recovery data is only deleted by a user action.
                if (MagickCrop.Models.MeasurementControls.MagickCropMeasurementPackage.TryReadProjectName(file.FullName, out var name))
                    yield return (file.FullName, WorkspaceOpenKind.Recovery, $"{name} (recovery)");
            }
        }

        if (Directory.Exists(RecentDirectory))
        {
            foreach (var entry in new DirectoryInfo(RecentDirectory).EnumerateFiles("*.txt")
                .OrderByDescending(entry => entry.LastWriteTimeUtc).Take(RecentLimit))
            {
                string path;
                try
                {
                    path = File.ReadAllText(entry.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning("Could not read recent entry {0}: {1}", entry.FullName, ex.Message);
                    continue;
                }
                if (File.Exists(path))
                    yield return (path, WorkspaceOpenKind.File, Path.GetFileName(path));
            }
        }
    }
}
