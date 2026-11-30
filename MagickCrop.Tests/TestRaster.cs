using ImageMagick;
using ImageMagick.Drawing;

namespace MagickCrop.Tests;

internal static class TestRaster
{
    public static void WriteRaster(string path, uint width, uint height, IDrawables<ushort> drawing, IMagickColor<ushort>? background = null)
    {
        using MagickImage raster = new(background ?? MagickColors.Black, width, height);
        drawing.Draw(raster);
        raster.Write(path, MagickFormat.Png);
    }

    public static void AssertPixel(MagickImage raster, int x, int y, IMagickColor<ushort> expected, double tolerance = 0.04)
    {
        using var pixels = raster.GetPixels();
        var actual = pixels.GetPixel(x, y).ToColor();
        Assert.IsNotNull(actual);
        double delta = ushort.MaxValue * tolerance;
        Assert.AreEqual(expected.R, actual.R, delta, $"Red at {x},{y}");
        Assert.AreEqual(expected.G, actual.G, delta, $"Green at {x},{y}");
        Assert.AreEqual(expected.B, actual.B, delta, $"Blue at {x},{y}");
        Assert.AreEqual(expected.A, actual.A, delta, $"Alpha at {x},{y}");
    }
}
