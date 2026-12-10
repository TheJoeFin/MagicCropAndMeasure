using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Helpers;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using static MagickCrop.Tests.TestRaster;

namespace MagickCrop.Tests;

[TestClass]
public sealed class WhiteboardContentMoverTests
{
    [TestMethod]
    public async Task MoveRegionRebuildsSourceAndCopiesContent()
    {
        string directory = Directory.CreateTempSubdirectory("MagickCrop-Move-").FullName;
        string sourcePath = Path.Combine(directory, "source.png");
        string inpaintedPath = Path.Combine(directory, "inpainted.png");
        string resultPath = Path.Combine(directory, "result.png");
        try
        {
            using (Mat source = new(24, 24, DepthType.Cv8U, 3))
            {
                source.SetTo(new MCvScalar(240, 240, 240));
                CvInvoke.Rectangle(
                    source, new Rectangle(5, 5, 5, 5), new MCvScalar(255, 0, 0), -1);
                Assert.IsTrue(CvInvoke.Imwrite(sourcePath, source));
            }

            System.Windows.Point[] selection =
            [
                new(5, 5),
                new(10, 5),
                new(10, 10),
                new(5, 10)
            ];
            Int32Rect destination = new(14, 14, 5, 5);
            await WhiteboardContentMover.InpaintRegionAsync(sourcePath, selection, () => inpaintedPath);
            await WhiteboardContentMover.MoveRegionAsync(
                sourcePath, inpaintedPath, selection, destination, () => resultPath);

            using Mat result = CvInvoke.Imread(resultPath, ImreadModes.AnyColor);
            byte[] pixels = new byte[result.Rows * result.Step];
            Marshal.Copy(result.DataPointer, pixels, 0, pixels.Length);
            int sourcePixel = 7 * result.Step + (7 * 3);
            int destinationPixel = 16 * result.Step + (16 * 3);
            Assert.IsTrue(pixels[sourcePixel] > 220);
            Assert.AreEqual(255, pixels[destinationPixel]);
            Assert.IsTrue(pixels[destinationPixel + 1] < 10);
            Assert.IsTrue(pixels[destinationPixel + 2] < 10);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task MoveRegionPreservesAlphaOutsideTheEditedArea()
    {
        using var scratch = new TestDirectory();
        string sourcePath = scratch.File("transparent.png");
        WriteRaster(
            sourcePath,
            24,
            24,
            new Drawables().FillColor(MagickColors.Blue).Rectangle(5, 5, 9, 9),
            MagickColors.Transparent);
        using (MagickImage source = new(sourcePath))
            AssertPixel(source, 7, 7, MagickColors.Blue);

        System.Windows.Point[] selection =
        [
            new(5, 5),
            new(10, 5),
            new(10, 10),
            new(5, 10)
        ];
        Int32Rect destination = new(14, 14, 5, 5);
        string inpaintedPath = await WhiteboardContentMover.InpaintRegionAsync(
            sourcePath, selection, () => scratch.File("inpainted.png"));
        string resultPath = await WhiteboardContentMover.MoveRegionAsync(
            sourcePath,
            inpaintedPath,
            selection,
            destination,
            () => scratch.File("result.png"));

        using MagickImage result = new(resultPath);
        AssertPixel(result, 16, 16, MagickColors.Blue);
        Assert.AreEqual(0, result.GetPixels().GetPixel(1, 1).ToColor()!.A);
    }

    [TestMethod]
    public async Task MoveShapeCopiesOnlyPixelsInsideTheLasso()
    {
        using var scratch = new TestDirectory();
        string sourcePath = scratch.File("lasso.png");
        WriteRaster(
            sourcePath,
            30,
            30,
            new Drawables().FillColor(MagickColors.Blue).Rectangle(4, 4, 14, 14),
            MagickColors.White);

        System.Windows.Point[] triangle =
        [
            new(5, 5),
            new(14, 5),
            new(5, 14)
        ];
        string inpaintedPath = await WhiteboardContentMover.InpaintRegionAsync(
            sourcePath, triangle, () => scratch.File("inpainted.png"));
        string resultPath = await WhiteboardContentMover.MoveRegionAsync(
            sourcePath,
            inpaintedPath,
            triangle,
            new Int32Rect(18, 18, 9, 9),
            () => scratch.File("result.png"));

        using MagickImage result = new(resultPath);
        AssertPixel(result, 13, 13, MagickColors.Blue);
        AssertPixel(result, 20, 20, MagickColors.Blue);
        AssertPixel(result, 25, 26, MagickColors.White);
    }
}
