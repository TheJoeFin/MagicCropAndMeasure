using MagickCrop.Models;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace MagickCrop.Services;

internal sealed record WorkspaceRecentFile(string Path, WorkspaceOpenKind Kind, DateTime WriteTimeUtc, BitmapSource? Thumbnail);

internal sealed partial class WorkspaceStorage
{
    private const int RecentLimit = 16;

    internal void Remember(string path, BitmapSource? thumbnail = null)
    {
        path = EditorDocumentSession.NormalizePath(path);
        string record = RecentRecord(path);
        Directory.CreateDirectory(RecentDirectory);
        if (thumbnail is not null)
        {
            AtomicFile.Write(record + ".png", stream =>
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(thumbnail));
                encoder.Save(stream);
            });
        }
        AtomicFile.Write(record + ".txt", stream => stream.Write(Encoding.UTF8.GetBytes(path)));
        File.Delete(record + ".hidden");
    }

    internal void RemoveRecent(string path)
    {
        string record = RecentRecord(EditorDocumentSession.NormalizePath(path));
        Directory.CreateDirectory(RecentDirectory);
        // Hide legacy entries in this workspace without editing the legacy index.
        AtomicFile.Write(record + ".hidden", static _ => { });
        File.Delete(record + ".txt");
        File.Delete(record + ".png");
    }

    private string RecentRecord(string fullPath) => Path.Combine(RecentDirectory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()))));

    internal IReadOnlyList<WorkspaceRecentFile> GetRecents()
    {
        Dictionary<string, WorkspaceRecentFile> entries = new(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(RecentDirectory))
        {
            foreach (var entry in new DirectoryInfo(RecentDirectory).EnumerateFiles("*.txt")
                .OrderByDescending(entry => entry.LastWriteTimeUtc))
            {
                try
                {
                    string path = EditorDocumentSession.NormalizePath(File.ReadAllText(entry.FullName));
                    if (File.Exists(path) && !File.Exists(RecentRecord(path) + ".hidden"))
                    {
                        entries.TryAdd(path, new(path, WorkspaceOpenKind.File, entry.LastWriteTimeUtc,
                            ReadThumbnail(Path.ChangeExtension(entry.FullName, ".png"))));
                        if (entries.Count == RecentLimit)
                            break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Trace.TraceWarning("Could not read recent entry {0}: {1}", entry.FullName, ex.Message);
                }
            }
        }

        if (legacyRecentIndex is not null && File.Exists(legacyRecentIndex))
        {
            try
            {
                using var stream = File.OpenRead(legacyRecentIndex);
                foreach (var project in JsonSerializer.Deserialize<List<RecentProjectInfo>>(stream) ?? [])
                {
                    if (!File.Exists(project.PackagePath))
                        continue;
                    string path = EditorDocumentSession.NormalizePath(project.PackagePath);
                    if (!entries.ContainsKey(path) && !File.Exists(RecentRecord(path) + ".hidden"))
                        entries.Add(path, new(path, WorkspaceOpenKind.Recovery, project.LastModified.ToUniversalTime(),
                            ReadThumbnail(project.ThumbnailPath)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                Trace.TraceWarning("Could not read legacy recents: {0}", ex.Message);
            }
        }

        return entries.Values.OrderByDescending(entry => entry.WriteTimeUtc)
            .ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase).Take(RecentLimit).ToArray();
    }

    private static BitmapSource? ReadThumbnail(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            using var stream = File.OpenRead(path);
            BitmapImage bitmap = new();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 72;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Trace.TraceWarning("Could not load recent thumbnail {0}: {1}", path, ex.Message);
            return null;
        }
    }
}
