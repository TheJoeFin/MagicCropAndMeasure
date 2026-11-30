using ImageMagick;
using MagickCrop.Services;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace MagickCrop.Models.MeasurementControls;

/// <summary>
/// Represents a package containing both image and measurement data for MagickCrop
/// </summary>
public class MagickCropMeasurementPackage
{
    private const string MetadataFileName = "metadata.json";
    private const string MeasurementsFileName = "measurements.json";
    private const string ImageFileName = "image.jpg";

    /// <summary>
    /// Metadata for the package
    /// </summary>
    public PackageMetadata Metadata { get; set; } = new();

    /// <summary>
    /// Collection of measurement data
    /// </summary>
    public MeasurementCollection Measurements { get; set; } = new();

    /// <summary>
    /// Path to the image file
    /// </summary>
    public string? ImagePath { get; set; }

    /// <summary>
    /// Save the package to a .mcm file (zip archive with measurements and image)
    /// </summary>
    /// <param name="packagePath">Path to save the package to</param>
    /// <returns>True if successful, false otherwise</returns>
    public bool SaveToFileAsync(string packagePath)
    {
        try
        {
            WriteArchive(packagePath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            Trace.TraceError("Could not save project: {0}", ex.Message);
            return false;
        }
    }

    internal void WriteArchive(string packagePath, Action<string, string>? replace = null, bool encodeJpeg = false)
    {
        string image = ImagePath ?? throw new InvalidDataException("The project does not have an image.");
        AtomicFile.Write(packagePath, destination =>
        {
            using ZipArchive archive = new(destination, ZipArchiveMode.Create, leaveOpen: true);
            using (var metadata = archive.CreateEntry(MetadataFileName).Open())
                JsonSerializer.Serialize(metadata, Metadata);
            using (var measurements = archive.CreateEntry(MeasurementsFileName).Open())
                JsonSerializer.Serialize(measurements, Measurements);
            if (!encodeJpeg)
                archive.CreateEntryFromFile(image, ImageFileName);
            else if (new MagickImageInfo(image).Format is MagickFormat.Jpeg or MagickFormat.Jpg or MagickFormat.Jpe)
                archive.CreateEntryFromFile(image, ImageFileName, CompressionLevel.NoCompression);
            else
            {
                using MagickImage working = new(image);
                working.BackgroundColor = MagickColors.White;
                working.Alpha(AlphaAction.Remove);
                working.Quality = 95;
                using var entry = archive.CreateEntry(ImageFileName, CompressionLevel.NoCompression).Open();
                working.Write(entry, MagickFormat.Jpeg);
            }
        }, replace);
    }

    internal static MagickCropMeasurementPackage ReadArchive(string packagePath, string workingImagePath)
    {
        using ZipArchive archive = ZipFile.OpenRead(packagePath);
        var image = archive.GetEntry(ImageFileName) ?? throw new InvalidDataException("The project does not contain an image.");
        var package = new MagickCropMeasurementPackage
        {
            Metadata = ReadEntry<PackageMetadata>(MetadataFileName) ?? new(),
            Measurements = ReadEntry<MeasurementCollection>(MeasurementsFileName) ?? new(),
            ImagePath = workingImagePath
        };
        image.ExtractToFile(workingImagePath);
        return package;

        T? ReadEntry<T>(string name) where T : class
        {
            if (archive.GetEntry(name) is not { } entry)
                return null;
            using var stream = entry.Open();
            return JsonSerializer.Deserialize<T>(stream);
        }
    }

    /// <summary>
    /// Reads the display name of a project archive. Returns false when the file could not be opened as a
    /// project: it is not a zip, has no image, or its metadata is unreadable.
    /// </summary>
    internal static bool TryReadProjectName(string path, out string name)
    {
        name = Path.GetFileNameWithoutExtension(path);
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(path);
            if (archive.GetEntry(ImageFileName) is null)
                throw new InvalidDataException("The project does not contain an image.");
            if (archive.GetEntry(MetadataFileName) is { } entry)
            {
                using var stream = entry.Open();
                if (JsonSerializer.Deserialize<PackageMetadata>(stream)?.OriginalFilename is { Length: > 0 } original)
                    name = original;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or NotSupportedException)
        {
            Trace.TraceWarning("Could not read project name from {0}: {1}", path, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Load a package from a .mcm file
    /// </summary>
    /// <param name="packagePath">Path to the .mcm package file</param>
    /// <returns>A MagickCropMeasurementPackage object or null if loading fails</returns>
    public static MagickCropMeasurementPackage? LoadFromFileAsync(string packagePath)
    {
        if (!File.Exists(packagePath))
            return null;

        string tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        string tempImagePath = string.Empty;

        try
        {
            // Extract the archive
            Directory.CreateDirectory(tempDir);
            ZipFile.ExtractToDirectory(packagePath, tempDir, true);

            // Create the package
            MagickCropMeasurementPackage package = new();

            // Load metadata if available
            string metadataPath = Path.Combine(tempDir, MetadataFileName);
            if (File.Exists(metadataPath))
            {
                string metadataJson = File.ReadAllText(metadataPath);
                package.Metadata = JsonSerializer.Deserialize<PackageMetadata>(metadataJson) ?? new PackageMetadata();
            }

            // Load measurements
            string measurementsPath = Path.Combine(tempDir, MeasurementsFileName);
            if (File.Exists(measurementsPath))
            {
                package.Measurements = MeasurementCollection.LoadFromFile(measurementsPath) ?? new MeasurementCollection();
            }

            // Extract image to a separate temp file that will persist
            string packageImagePath = Path.Combine(tempDir, ImageFileName);
            if (File.Exists(packageImagePath))
            {
                tempImagePath = Path.GetTempFileName();
                tempImagePath = Path.ChangeExtension(tempImagePath, ".jpg");
                File.Copy(packageImagePath, tempImagePath, true);
                package.ImagePath = tempImagePath;
            }

            return package;
        }
        catch (Exception)
        {
            // On failure, clean up any extracted image file
            if (!string.IsNullOrEmpty(tempImagePath) && File.Exists(tempImagePath))
            {
                try { File.Delete(tempImagePath); } catch { /* ignore */ }
            }
            return null;
        }
        finally
        {
            // Clean up temporary directory
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { /* ignore */ }
            }
        }
    }
}
