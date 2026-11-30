using ImageMagick;
using System;

namespace MagickCrop.Helpers;

public record LensMetadata(
    string? CameraMake,
    string? CameraModel,
    string? LensMake,
    string? LensModel,
    double? FocalLength,
    double? FNumber,
    int? Orientation
);

public static class LensMetadataHelper
{
    public static LensMetadata? Read(string imagePath)
    {
        try
        {
            using MagickImage img = new(imagePath);
            var exif = img.GetExifProfile();
            if (exif is null)
                return null;

            return new LensMetadata(
                exif.GetValue(ExifTag.Make)?.Value,
                exif.GetValue(ExifTag.Model)?.Value,
                exif.GetValue(ExifTag.LensMake)?.Value,
                exif.GetValue(ExifTag.LensModel)?.Value,
                ReadRational(exif.GetValue(ExifTag.FocalLength)?.Value),
                ReadRational(exif.GetValue(ExifTag.FNumber)?.Value),
                exif.GetValue(ExifTag.Orientation)?.Value);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static double? ReadRational(Rational? value) =>
        value is { Denominator: > 0 } number ? number.ToDouble() : null;
}
