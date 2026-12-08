using ImageMagick;
using System.Numerics;

namespace MagickCrop.Helpers;

internal enum EdgeExtensionSide { Left, Top, Right, Bottom }

internal readonly record struct EdgeExtension(int Left, int Top, int Right, int Bottom)
{
    private const int MaxSide = 32_768;
    private const int MaxPixels = 100_000_000;

    internal int this[EdgeExtensionSide side] => side switch
    {
        EdgeExtensionSide.Left => Left,
        EdgeExtensionSide.Top => Top,
        EdgeExtensionSide.Right => Right,
        EdgeExtensionSide.Bottom => Bottom,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    internal EdgeExtension WithMargin(EdgeExtensionSide side, int pixels) => side switch
    {
        EdgeExtensionSide.Left => this with { Left = pixels },
        EdgeExtensionSide.Top => this with { Top = pixels },
        EdgeExtensionSide.Right => this with { Right = pixels },
        EdgeExtensionSide.Bottom => this with { Bottom = pixels },
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    internal int MaximumMargin(EdgeExtensionSide side, int width, int height)
    {
        long expandedWidth = (long)width + Left + Right;
        long expandedHeight = (long)height + Top + Bottom;
        long available = side is EdgeExtensionSide.Left or EdgeExtensionSide.Right
            ? MaximumSide(expandedHeight) - (expandedWidth - this[side])
            : MaximumSide(expandedWidth) - (expandedHeight - this[side]);
        return (int)Math.Max(available, 0);
    }

    internal bool Fits(int width, int height) =>
        (long)width + Left + Right <= MaximumSide((long)height + Top + Bottom);

    private static long MaximumSide(long crossSide) =>
        crossSide is > 0 and <= MaxSide ? Math.Min(MaxSide, MaxPixels / crossSide) : 0;

    internal (int Width, int Height) GetOutputSize(int width, int height)
    {
        if (Left < 0 || Top < 0 || Right < 0 || Bottom < 0)
            throw new ArgumentException("Extension amounts must be non-negative.");
        if (this == default)
            throw new ArgumentException("Enter an extension amount for at least one edge.");

        if (!Fits(width, height))
            throw new ArgumentException($"The result cannot exceed {MaxSide:N0} pixels per side or {MaxPixels / 1_000_000} megapixels.");

        return (width + Left + Right, height + Top + Bottom);
    }
}

internal static class EdgeExtensionHelper
{
    internal static void Extend(MagickImage image, EdgeExtension extension)
    {
        int width = (int)image.Width;
        int height = (int)image.Height;
        var (outputWidth, outputHeight) = extension.GetOutputSize(width, height);
        if (image.ColorSpace == ColorSpace.CMYK)
            image.ColorSpace = ColorSpace.sRGB;

        EdgeProfile? left, top, right, bottom;
        using (var pixels = image.GetPixelsUnsafe())
        {
            left = extension.Left > 0 ? new(pixels, width, height, vertical: true, far: false) : null;
            right = extension.Right > 0 ? new(pixels, width, height, vertical: true, far: true) : null;
            top = extension.Top > 0 ? new(pixels, width, height, vertical: false, far: false) : null;
            bottom = extension.Bottom > 0 ? new(pixels, width, height, vertical: false, far: true) : null;
        }

        image.ResetPage();
        bool hasAlpha = image.HasAlpha;
        CompositeOperator compose = image.Compose;
        image.Compose = CompositeOperator.Copy;
        image.Extent(new MagickGeometry(-extension.Left, -extension.Top, (uint)outputWidth, (uint)outputHeight),
            hasAlpha ? MagickColors.Transparent : MagickColors.Black);
        image.Compose = compose;
        image.ResetPage();

        // Import only the new bands in bounded batches; never resample the original rectangle.
        const int batchPixels = 64 * 1024;
        PixelMapping mapping = hasAlpha ? PixelMapping.RGBA : PixelMapping.RGB;
        var buffer = new ushort[batchPixels * (hasAlpha ? 4 : 3)];
        FillBand(0, 0, outputWidth, extension.Top);
        FillBand(0, extension.Top, extension.Left, height);
        FillBand(extension.Left + width, extension.Top, extension.Right, height);
        FillBand(0, extension.Top + height, outputWidth, extension.Bottom);

        void FillBand(int x, int y, int bandWidth, int bandHeight)
        {
            if (bandWidth == 0 || bandHeight == 0)
                return;
            int batchRows = batchPixels / bandWidth;
            for (int row = 0; row < bandHeight; row += batchRows)
            {
                int rows = Math.Min(batchRows, bandHeight - row);
                int index = 0;
                for (int j = 0; j < rows; j++)
                {
                    int sy = y + row + j - extension.Top;
                    EdgeProfile? yEdge = sy < 0 ? top : sy >= height ? bottom : null;
                    int dy = sy < 0 ? -sy : sy - height + 1;
                    for (int i = 0; i < bandWidth; i++)
                    {
                        int sx = x + i - extension.Left;
                        EdgeProfile? xEdge = sx < 0 ? left : sx >= width ? right : null;
                        int dx = sx < 0 ? -sx : sx - width + 1;
                        Vector4 color;
                        if (yEdge is null)
                            color = xEdge!.Sample(sy, dx);
                        else if (xEdge is null)
                            color = yEdge.Sample(sx, dy);
                        else
                            color = Vector4.Lerp(
                                xEdge.Sample(Math.Clamp(sy, 0, height - 1), dx),
                                yEdge.Sample(Math.Clamp(sx, 0, width - 1), dy),
                                (float)dy / (dx + dy));

                        float alpha = Math.Clamp(color.W, 0, 1);
                        float unpremultiply = alpha > 0 ? 1 / alpha : 0;
                        buffer[index++] = ToQuantum(color.X * unpremultiply);
                        buffer[index++] = ToQuantum(color.Y * unpremultiply);
                        buffer[index++] = ToQuantum(color.Z * unpremultiply);
                        if (hasAlpha)
                            buffer[index++] = ToQuantum(alpha);
                    }
                }
                var settings = new PixelImportSettings(x, y + row, (uint)bandWidth, (uint)rows,
                    StorageType.Quantum, mapping);
                image.ImportPixels(buffer.AsSpan(0, index), settings);
            }
        }
    }

    private static ushort ToQuantum(float value) =>
        (ushort)MathF.Round(Math.Clamp(value, 0, 1) * ushort.MaxValue);

    private sealed class EdgeProfile
    {
        private readonly ushort[] strip;
        private readonly int length, depth, start, alongStep, inwardStep;
        private readonly Vector4[] boundaryMean, innerMean;

        internal EdgeProfile(IPixelCollection<ushort> pixels, int width, int height, bool vertical, bool far)
        {
            int thickness = vertical ? width : height;
            length = vertical ? height : width;
            depth = Math.Min(thickness, Math.Clamp(thickness / 24, 2, 24));
            int origin = far ? thickness - depth : 0;
            strip = pixels.ToShortArray(vertical ? origin : 0, vertical ? 0 : origin,
                (uint)(vertical ? depth : width), (uint)(vertical ? height : depth), PixelMapping.RGBA)
                ?? throw new InvalidOperationException("Could not read pixels along the image edge.");
            alongStep = vertical ? depth : 1;
            inwardStep = vertical ? 1 : width;
            start = far ? (depth - 1) * inwardStep : 0;
            if (far)
                inwardStep = -inwardStep;

            boundaryMean = AverageAlongEdge(0);
            innerMean = depth > 1 ? AverageAlongEdge(depth - 1) : boundaryMean;
        }

        internal Vector4 Sample(int position, int distance)
        {
            if (distance == 1)
                return Read(position, 0);

            int span = Math.Max(1, depth - 1);
            int phase = (distance - 1) % (2 * span);
            int reflected = depth == 1 ? 0 : Math.Min(phase, 2 * span - phase);
            float reach = (float)(distance - 1) / span;

            // Extrapolate the local color trend, while fading reflected detail so edge objects don't repeat.
            Vector4 mean = boundaryMean[position];
            Vector4 inner = innerMean[position];
            Vector4 detail = Read(position, reflected) - Vector4.Lerp(mean, inner, (float)reflected / span);
            return mean + (mean - inner) * (reach / (1 + reach)) + detail / (1 + reach * reach);
        }

        private Vector4 Read(int position, int inward)
        {
            int index = 4 * (start + position * alongStep + inward * inwardStep);
            float alpha = strip[index + 3] / (float)ushort.MaxValue;
            float scale = alpha / ushort.MaxValue;
            return new(strip[index] * scale, strip[index + 1] * scale, strip[index + 2] * scale, alpha);
        }

        private Vector4[] AverageAlongEdge(int inward)
        {
            int radius = Math.Min(length - 1, depth * 3);
            var average = new Vector4[length];
            Vector4 sum = Vector4.Zero;
            for (int i = 0; i < radius; i++)
                sum += Read(i, inward);
            for (int i = 0; i < length; i++)
            {
                if (i + radius < length)
                    sum += Read(i + radius, inward);
                if (i > radius)
                    sum -= Read(i - radius - 1, inward);
                average[i] = sum / (Math.Min(length - 1, i + radius) - Math.Max(0, i - radius) + 1);
            }
            return average;
        }
    }
}
