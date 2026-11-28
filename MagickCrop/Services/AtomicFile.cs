using System.Diagnostics;
using System.IO;

namespace MagickCrop.Services;

internal static class AtomicFile
{
    internal static void Write(string destination, Action<Stream> write, Action<string, string>? replace = null)
    {
        string target = Path.GetFullPath(destination);
        string staging = Path.Combine(Path.GetDirectoryName(target)!, $".magickcrop-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            if (replace is not null)
                replace(staging, target);
            else if (File.Exists(target))
                File.Replace(staging, target, destinationBackupFileName: null);
            else
                File.Move(staging, target);
        }
        finally
        {
            Delete(staging);
        }
    }

    internal static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // The file is already absent.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not remove temporary file {0}: {1}", path, ex.Message);
        }
    }
}
