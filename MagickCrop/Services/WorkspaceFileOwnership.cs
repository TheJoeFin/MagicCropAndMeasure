using System.Diagnostics;
using System.IO;

namespace MagickCrop.Services;

internal static class WorkspaceFileOwnership
{
    internal const string LockName = "owner.lock";

    internal static FileStream Create(string directory)
    {
        Directory.CreateDirectory(directory);
        return Open(directory, FileMode.CreateNew);
    }

    internal static FileStream? TryAcquire(string directory, bool allowMissingLock = false)
    {
        try
        {
            if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
                return null;
            return Open(directory, allowMissingLock ? FileMode.OpenOrCreate : FileMode.Open);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException ||
            (ex.HResult & 0xFFFF) is 32 or 33)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not check ownership of {0}: {1}", directory, ex.Message);
            return null;
        }
    }

    private static FileStream Open(string directory, FileMode mode) =>
        new(Path.Combine(directory, LockName), mode, FileAccess.ReadWrite, FileShare.None);
}
