using ImageMagick;
using Emgu.CV;
using Emgu.CV.CvEnum;
using MagickCrop.Services;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using WpfPoint = System.Windows.Point;

namespace MagickCrop.Helpers;

internal static class WhiteboardContentMover
{
    internal static async Task<string> InpaintRegionAsync(
        string imagePath,
        IReadOnlyList<WpfPoint> shape,
        Func<string>? allocate = null)
    {
        string? aiResult = await ObjectEraseHelper.TryEraseShapeAsync(
            imagePath, shape, allocate);
        if (aiResult is not null)
            return aiResult;

        return await Task.Run(() =>
        {
            using Mat source = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
            if (source.IsEmpty)
                throw new InvalidDataException("The image could not be decoded.");
            System.Windows.Int32Rect bounds = GetBounds(shape, source.Width, source.Height);

            using Mat mask = CreateMask(shape, source.Size);
            byte[] maskPixels = CopyBytes(mask);

            using Mat result = new();
            double radius = Math.Clamp(
                Math.Ceiling(Math.Min(bounds.Width, bounds.Height) * 0.08),
                3,
                24);
            CvInvoke.Inpaint(source, mask, result, radius, InpaintType.Telea);

            string inpaintedPath = Path.Combine(
                Path.GetTempPath(), Path.GetRandomFileName() + ".png");
            try
            {
                WritePng(result, inpaintedPath);
                using MagickImage fill = new(inpaintedPath);
                using MagickImage output = new(imagePath);
                fill.ColorType = ColorType.TrueColorAlpha;
                output.ColorType = ColorType.TrueColorAlpha;
                byte[] fillPixels = fill.GetPixelsUnsafe().ToByteArray(PixelMapping.RGBA)
                    ?? throw new InvalidDataException("Could not read the rebuilt background pixels.");
                byte[] outputPixels = output.GetPixelsUnsafe().ToByteArray(PixelMapping.RGBA)
                    ?? throw new InvalidDataException("Could not read the original pixels.");
                CopyRgbaRegion(
                    fillPixels,
                    (int)fill.Width,
                    outputPixels,
                    (int)output.Width,
                    bounds,
                    bounds,
                    maskPixels,
                    mask.Step);

                using MagickImage combined = new();
                combined.ReadPixels(outputPixels, new PixelReadSettings(
                    output.Width,
                    output.Height,
                    StorageType.Char,
                    PixelMapping.RGBA));
                combined.Density = output.Density;
                return combined.WriteToTempFile(MagickFormat.Png, allocate);
            }
            finally
            {
                AtomicFile.Delete(inpaintedPath);
            }
        });
    }

    internal static Task<string> MoveRegionAsync(
        string sourcePath,
        string inpaintedPath,
        IReadOnlyList<WpfPoint> shape,
        System.Windows.Int32Rect destinationRegion,
        Func<string>? allocate = null) =>
        Task.Run(() =>
        {
            using MagickImage source = new(sourcePath);
            using MagickImage result = new(inpaintedPath);
            System.Windows.Int32Rect sourceRegion = GetBounds(
                shape, (int)source.Width, (int)source.Height);
            Validate(source, sourceRegion);
            Validate(result, destinationRegion);
            if (sourceRegion.Width != destinationRegion.Width
                || sourceRegion.Height != destinationRegion.Height)
                throw new ArgumentException("The moved region must retain its original size.");

            result.ColorType = ColorType.TrueColorAlpha;
            source.ColorType = ColorType.TrueColorAlpha;
            byte[] sourcePixels = source.GetPixelsUnsafe().ToByteArray(PixelMapping.RGBA)
                ?? throw new InvalidDataException("Could not read the selected image pixels.");
            byte[] resultPixels = result.GetPixelsUnsafe().ToByteArray(PixelMapping.RGBA)
                ?? throw new InvalidDataException("Could not read the background pixels.");
            using Mat mask = CreateMask(
                shape, new Size((int)source.Width, (int)source.Height));
            byte[] maskPixels = CopyBytes(mask);
            CopyRgbaRegion(
                sourcePixels,
                (int)source.Width,
                resultPixels,
                (int)result.Width,
                sourceRegion,
                destinationRegion,
                maskPixels,
                mask.Step);
            using MagickImage moved = new();
            moved.ReadPixels(resultPixels, new PixelReadSettings(
                result.Width,
                result.Height,
                StorageType.Char,
                PixelMapping.RGBA));
            moved.Density = result.Density;
            return moved.WriteToTempFile(MagickFormat.Png, allocate);
        });

    private static System.Windows.Int32Rect GetBounds(
        IReadOnlyList<WpfPoint> shape,
        int imageWidth,
        int imageHeight)
    {
        if (shape.Count < 3)
            throw new ArgumentException("A cutout needs at least three points.", nameof(shape));

        int left = (int)Math.Floor(shape.Min(point => point.X));
        int top = (int)Math.Floor(shape.Min(point => point.Y));
        int right = (int)Math.Ceiling(shape.Max(point => point.X));
        int bottom = (int)Math.Ceiling(shape.Max(point => point.Y));
        left = Math.Clamp(left, 0, imageWidth - 1);
        top = Math.Clamp(top, 0, imageHeight - 1);
        right = Math.Clamp(right, left + 1, imageWidth);
        bottom = Math.Clamp(bottom, top + 1, imageHeight);
        return new System.Windows.Int32Rect(
            left, top, right - left, bottom - top);
    }

    private static Mat CreateMask(
        IReadOnlyList<WpfPoint> shape,
        Size imageSize)
    {
        using var contour = new Emgu.CV.Util.VectorOfPoint(
            shape.Select(point => new Point(
                Math.Clamp((int)Math.Round(point.X), 0, imageSize.Width - 1),
                Math.Clamp((int)Math.Round(point.Y), 0, imageSize.Height - 1))).ToArray());
        using var contours = new Emgu.CV.Util.VectorOfVectorOfPoint([contour]);
        Mat mask = new(imageSize, DepthType.Cv8U, 1);
        mask.SetTo(new Emgu.CV.Structure.MCvScalar(0));
        CvInvoke.FillPoly(
            mask,
            contours,
            new Emgu.CV.Structure.MCvScalar(255),
            LineType.EightConnected,
            0,
            Point.Empty);
        return mask;
    }

    internal static byte[] CreateMaskBytes(
        IReadOnlyList<WpfPoint> shape,
        int imageWidth,
        int imageHeight,
        out int stride)
    {
        using Mat mask = CreateMask(shape, new Size(imageWidth, imageHeight));
        stride = mask.Step;
        return CopyBytes(mask);
    }

    private static byte[] CopyBytes(Mat mat)
    {
        byte[] bytes = new byte[mat.Rows * mat.Step];
        Marshal.Copy(mat.DataPointer, bytes, 0, bytes.Length);
        return bytes;
    }

    private static void Validate(
        MagickImage image,
        System.Windows.Int32Rect region)
    {
        if (region.Width <= 0 || region.Height <= 0
            || region.X < 0 || region.Y < 0
            || region.X + region.Width > image.Width
            || region.Y + region.Height > image.Height)
            throw new ArgumentOutOfRangeException(nameof(region), "The image region is outside the image bounds.");
    }

    private static void CopyRgbaRegion(
        byte[] source,
        int sourceWidth,
        byte[] destination,
        int destinationWidth,
        System.Windows.Int32Rect sourceRegion,
        System.Windows.Int32Rect destinationRegion,
        byte[] mask,
        int maskStep)
    {
        const int channels = 4;
        for (int row = 0; row < sourceRegion.Height; row++)
        {
            int sourceOffset = ((sourceRegion.Y + row) * sourceWidth * channels)
                + (sourceRegion.X * channels);
            int destinationOffset = ((destinationRegion.Y + row) * destinationWidth * channels)
                + (destinationRegion.X * channels);
            int maskOffset = ((sourceRegion.Y + row) * maskStep) + sourceRegion.X;
            for (int column = 0; column < sourceRegion.Width; column++)
            {
                if (mask[maskOffset + column] == 0)
                    continue;
                Buffer.BlockCopy(
                    source,
                    sourceOffset + (column * channels),
                    destination,
                    destinationOffset + (column * channels),
                    channels);
            }
        }
    }

    private static void WritePng(Mat image, string path)
    {
        if (!CvInvoke.Imwrite(path, image))
            throw new IOException("Could not write the moved image.");
    }
}
