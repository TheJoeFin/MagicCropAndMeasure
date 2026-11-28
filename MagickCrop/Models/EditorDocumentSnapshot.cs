using MagickCrop.Models.MeasurementControls;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace MagickCrop.Models;

internal sealed class EditorDocumentSnapshot
{
    private readonly string metadataJson;
    private readonly string measurementsJson;

    internal EditorDocumentSnapshot(MagickCropMeasurementPackage package)
    {
        ImagePath = package.ImagePath ?? throw new ArgumentException("A document snapshot requires an image.", nameof(package));
        metadataJson = JsonSerializer.Serialize(package.Metadata);
        measurementsJson = JsonSerializer.Serialize(package.Measurements);
        Basis = new(package.Metadata.CurrentImageSize, package.Metadata.ImageStretch);
        Units = package.Measurements.GlobalUnits;
        Scale = package.Measurements.GlobalScaleFactor;
    }

    internal string ImagePath { get; }
    internal EditorCoordinateBasis Basis { get; }
    internal string Units { get; }
    internal double Scale { get; }

    internal bool HasSameContents(EditorDocumentSnapshot other) =>
        ImagePath == other.ImagePath && Basis == other.Basis &&
        measurementsJson == other.measurementsJson && metadataJson == other.metadataJson;

    internal MagickCropMeasurementPackage CreatePackage() => new()
    {
        ImagePath = ImagePath,
        Metadata = JsonSerializer.Deserialize<PackageMetadata>(metadataJson)!,
        Measurements = JsonSerializer.Deserialize<MeasurementCollection>(measurementsJson)!
    };
}

internal readonly record struct EditorCoordinateBasis(Size GridSize, Stretch Stretch)
{
    // V1 stores the grid, including its stock resize grip, but overlays are in canvas DIPs.
    // The projected image's origin and rendered size (after stretch) exclude that grip.
    internal static Point ToImagePixels(Point canvasPoint, Rect renderedImage, Size imagePixels) =>
        new((canvasPoint.X - renderedImage.X) * imagePixels.Width / renderedImage.Width,
            (canvasPoint.Y - renderedImage.Y) * imagePixels.Height / renderedImage.Height);
}
