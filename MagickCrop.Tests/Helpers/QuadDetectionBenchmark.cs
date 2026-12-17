using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using ImageMagick;
using ImageMagick.Drawing;
using MagickCrop.Helpers;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;

namespace MagickCrop.Tests.Helpers;

/// <summary>
/// Opt-in benchmark for tuning <see cref="QuadrilateralDetector"/>: runs it and a frozen copy of the
/// original single-pass detector on 22 full-size scenes, and writes a report and overlays (green
/// dashed: truth; red: first candidate; orange: the rest) to the folder named by QUAD_BENCH_OUT.
/// QUAD_BENCH_MIN_AREA overrides the minimum area, which defaults to the app's. Generated scenes
/// are cached under the output folder; delete them after changing a scene.
/// </summary>
[TestClass]
public class QuadDetectionBenchmark
{
    private static readonly string? OutDir = Environment.GetEnvironmentVariable("QUAD_BENCH_OUT");

    private sealed record Scenario(string Name, string Path, Point[] Truth);

    private static readonly double MinArea = double.TryParse(Environment.GetEnvironmentVariable("QUAD_BENCH_MIN_AREA"), out double a) ? a : 0.01;

    [TestMethod]
    [TestCategory("Benchmark")]
    public void CompareDetectors()
    {
        if (OutDir is null)
            Assert.Inconclusive("Set QUAD_BENCH_OUT to an output folder to run the benchmark.");
        Directory.CreateDirectory(OutDir);
        List<Scenario> scenarios = BuildScenarios();
        var report = new StringBuilder();
        report.AppendLine($"{"scenario",-18} | {"legacy rank",11} {"err",6} {"n",3} {"ms",6} | {"new rank",8} {"err",6} {"n",3} {"ms",6}");
        int legacyTop = 0, newTop = 0, legacyAny = 0, newAny = 0;
        foreach (var s in scenarios)
        {
            var sw = Stopwatch.StartNew();
            var legacy = LegacyDetector.Detect(s.Path, 0.02, 5);
            long legacyMs = sw.ElapsedMilliseconds;
            sw.Restart();
            var found = QuadrilateralDetector.DetectQuadrilateralsWithDimensions(s.Path, MinArea, 10);
            long newMs = sw.ElapsedMilliseconds;
            var fresh = found.Quadrilaterals.Select(q => new[] { q.TopLeft, q.TopRight, q.BottomRight, q.BottomLeft }).ToList();

            double shortSide = Math.Min(found.ImageWidth, found.ImageHeight);
            var (lr, le) = Match(legacy, s.Truth, shortSide);
            var (nr, ne) = Match(fresh, s.Truth, shortSide);
            if (lr == 1) legacyTop++;
            if (nr == 1) newTop++;
            if (lr > 0) legacyAny++;
            if (nr > 0) newAny++;
            report.AppendLine($"{s.Name,-18} | {Rank(lr),11} {Err(le),6} {legacy.Count,3} {legacyMs,6} | {Rank(nr),8} {Err(ne),6} {fresh.Count,3} {newMs,6}");
            Overlay(s, legacy, Path.Combine(OutDir, $"{s.Name}-legacy.png"));
            Overlay(s, fresh, Path.Combine(OutDir, $"{s.Name}-new.png"));
            if (s.Name == "letter" && fresh.Count > 0)
                CornerZoom(s, fresh[0], legacy.FirstOrDefault(), Path.Combine(OutDir, "letter-corners.png"));
        }
        report.AppendLine($"top-1 correct: legacy {legacyTop}/{scenarios.Count}, new {newTop}/{scenarios.Count}");
        report.AppendLine($"listed at all: legacy {legacyAny}/{scenarios.Count}, new {newAny}/{scenarios.Count}");
        File.WriteAllText(Path.Combine(OutDir, "report.txt"), report.ToString());
        Console.WriteLine(report);
    }

    private static string Rank(int r) => r > 0 ? $"#{r}" : "miss";
    private static string Err(double e) => double.IsNaN(e) ? "-" : e.ToString("0.0");

    private static (int Rank, double Error) Match(List<Point[]> quads, Point[] truth, double shortSide)
    {
        for (int i = 0; i < quads.Count; i++)
        {
            double err = CornerError(quads[i], truth);
            if (err <= 0.02 * shortSide)
                return (i + 1, err);
        }
        return (0, double.NaN);
    }

    internal static double CornerError(Point[] quad, Point[] truth)
    {
        double best = double.MaxValue;
        for (int dir = 0; dir < 2; dir++)
        {
            for (int shift = 0; shift < 4; shift++)
            {
                double worst = 0;
                for (int k = 0; k < 4; k++)
                {
                    int j = dir == 0 ? (k + shift) % 4 : (shift - k + 4) % 4;
                    worst = Math.Max(worst, (quad[j] - truth[k]).Length);
                }
                best = Math.Min(best, worst);
            }
        }
        return best;
    }

    private static void Overlay(Scenario s, List<Point[]> quads, string path)
    {
        using var image = new MagickImage(s.Path);
        image.ColorType = ColorType.TrueColor;
        double stroke = Math.Max(2, image.Width / 500.0);
        var draw = new Drawables().FillOpacity(new Percentage(0));
        draw.StrokeColor(MagickColors.Lime).StrokeWidth(stroke).StrokeDashArray(stroke * 4, stroke * 4)
            .Polygon(s.Truth.Select(p => new PointD(p.X, p.Y)));
        draw.StrokeDashArray();
        for (int i = quads.Count - 1; i >= 0; i--)
        {
            var color = i == 0 ? MagickColors.Red : MagickColors.Orange;
            draw.StrokeColor(color).StrokeWidth(i == 0 ? stroke * 1.5 : stroke * 0.6)
                .Polygon(quads[i].Select(p => new PointD(p.X, p.Y)));
        }
        draw.Draw(image);
        image.Resize(new MagickGeometry(1000, 1000));
        image.Write(path, MagickFormat.Png);
    }

    /// <summary>Four 160 px crops around the truth corners at 4x: green truth, red new, blue legacy.</summary>
    private static void CornerZoom(Scenario s, Point[] found, Point[]? legacy, string path)
    {
        using var source = new MagickImage(s.Path);
        using var strip = new MagickImageCollection();
        for (int i = 0; i < 4; i++)
        {
            Point t = s.Truth[i];
            int x0 = (int)t.X - 40, y0 = (int)t.Y - 40;
            var tile = (MagickImage)source.CloneArea(new MagickGeometry(x0, y0, 80, 80));
            tile.ResetPage();
            tile.FilterType = FilterType.Point;
            tile.Resize(320, 320);
            var draw = new Drawables().FillOpacity(new Percentage(0)).StrokeWidth(2);
            void Mark(Point p, MagickColor c)
            {
                double x = (p.X - x0) * 4 + 2, y = (p.Y - y0) * 4 + 2;
                draw.StrokeColor(c).Line(x - 12, y, x + 12, y).Line(x, y - 12, x, y + 12);
            }
            Mark(t, MagickColors.Lime);
            Mark(found.OrderBy(p => (p - t).Length).First(), MagickColors.Red);
            if (legacy is not null)
                Mark(legacy.OrderBy(p => (p - t).Length).First(), MagickColors.Blue);
            draw.Draw(tile);
            strip.Add(tile);
        }
        using var joined = strip.AppendHorizontally();
        joined.Write(path, MagickFormat.Png);
    }

    // ---------------------------------------------------------------- scenarios

    private static List<Scenario> BuildScenarios()
    {
        string dir = Path.Combine(OutDir!, "inputs");
        Directory.CreateDirectory(dir);
        var list = new List<Scenario>();
        Point[] doc = [new(420, 260), new(1230, 300), new(1290, 930), new(350, 960)];
        var paper = new MagickColor("#f2f2ee");
        var wood = new MagickColor("#3a2618");

        list.Add(Make(dir, "clean", doc, img => { Fill(img, doc, paper); }, wood, noise: 0.3));
        list.Add(Make(dir, "wood-texture", doc, img => { Fill(img, doc, paper); }, wood, noise: 3, grain: true));
        list.Add(Make(dir, "low-contrast", doc, img => { Fill(img, doc, new MagickColor("#dadada")); }, new MagickColor("#cdcdcd"), noise: 0.6));
        list.Add(Make(dir, "color-only", doc, img => { Fill(img, doc, new MagickColor("#b4b4b4")); }, new MagickColor("#c8b07c"), noise: 0.4));
        list.Add(Make(dir, "rounded-corners", RotatedRect(800, 600, 560, 400, 7), img =>
        {
            new Drawables().Translation(800, 600).Rotation(7).FillColor(paper)
                .RoundRectangle(-560, -400, 560, 400, 140, 140).Draw(img);
        }, wood, noise: 0.5));
        list.Add(Make(dir, "dog-ear", doc, img =>
        {
            Point tr = doc[1];
            Point a = tr + (doc[0] - tr) * 0.2, b = tr + (doc[2] - tr) * 0.25;
            Fill(img, [doc[0], a, b, doc[2], doc[3]], paper);
        }, wood, noise: 0.5));
        list.Add(Make(dir, "thumb", doc, img =>
        {
            Fill(img, doc, paper);
            new Drawables().FillColor(new MagickColor("#b07a5a")).Ellipse(800, 960, 90, 150, 0, 360)
                .FillColor(new MagickColor("#b07a5a")).Ellipse(1290, 600, 140, 70, 0, 360).Draw(img);
        }, wood, noise: 0.5));
        list.Add(Make(dir, "objects-across", doc, img =>
        {
            Fill(img, doc, paper);
            new Drawables().StrokeColor(new MagickColor("#101010")).StrokeWidth(18).Line(150, 500, 700, 760)
                .StrokeWidth(0).FillColor(new MagickColor("#f5e050")).Rectangle(1050, 150, 1300, 400)
                .FillColor(new MagickColor("#202838")).Rectangle(150, 950, 600, 1150).Draw(img);
        }, wood, noise: 0.5));
        Point[] offDoc = [new(700, 250), new(1800, 280), new(1850, 950), new(650, 980)];
        list.Add(Make(dir, "off-frame", [new(700, 250), new(1600, 274.5), new(1600, 956.25), new(650, 980)],
            img => Fill(img, offDoc, paper), wood, noise: 0.5));
        list.Add(Make(dir, "shadow", doc, img =>
        {
            Fill(img, doc, paper);
            using var shade = new MagickImage("gradient:#202020-#ffffff", 1200, 1600);
            shade.Rotate(-90);
            img.Composite(shade, CompositeOperator.Multiply);
        }, new MagickColor("#6a5040"), noise: 0.5));
        list.Add(Make(dir, "out-of-focus", doc, img => { Fill(img, doc, paper); img.Blur(0, 7); }, wood, noise: 0.5));
        list.Add(Make(dir, "rotated-40", RotatedRect(800, 600, 380, 300, 40), img =>
        {
            new Drawables().Translation(800, 600).Rotation(40).FillColor(paper).Rectangle(-380, -300, 380, 300).Draw(img);
        }, wood, noise: 0.5));
        list.Add(Make(dir, "clutter", doc, img =>
        {
            new Drawables().FillColor(new MagickColor("#8090a0")).Rectangle(1100, 700, 1550, 1150)
                .FillColor(new MagickColor("#e0e0e0")).Ellipse(250, 250, 140, 140, 0, 360).Draw(img);
            Fill(img, doc, paper);
            new Drawables().FillColor(new MagickColor("#c03030")).Rectangle(1150, 820, 1400, 1100).Draw(img);
        }, wood, noise: 2, grain: true));
        var gray = Make(dir, "grayscale", doc, img => { Fill(img, doc, paper); img.ColorType = ColorType.Grayscale; }, wood, noise: 0.5);
        list.Add(gray);
        Point[] big = [.. doc.Select(p => new Point(p.X * 2.5, p.Y * 2.5))];
        list.Add(Make(dir, "large-wood", big, img => Fill(img, big, paper), wood, noise: 3, grain: true, width: 4000, height: 3000));

        // The app's sample photo; corners read by eye, to within about five pixels.
        string letter = Path.Combine(AppContext.BaseDirectory, "Images", "LetterPaperTest.jpg");
        Point[] letterTruth = [new(801, 304), new(2406, 238), new(2753, 1409), new(701, 1563)];
        list.Add(new("letter", letter, letterTruth));
        list.Add(Variant(dir, letter, "letter-flat", letterTruth, i => i.BrightnessContrast(new Percentage(10), new Percentage(-70))));
        list.Add(Variant(dir, letter, "letter-noisy", letterTruth, i => { i.AddNoise(NoiseType.Gaussian, 4); }));
        list.Add(Variant(dir, letter, "letter-blurred", letterTruth, i => i.Blur(0, 8)));
        list.Add(Variant(dir, letter, "letter-stroke", letterTruth, i =>
            new Drawables().StrokeColor(new MagickColor("#181818")).StrokeWidth(40).Line(400, 1700, 1800, 1300)
                .StrokeWidth(0).FillColor(new MagickColor("#a07050")).Ellipse(2500, 700, 160, 260, 0, 360).Draw(i)));
        list.Add(Variant(dir, letter, "letter-cropped", letterTruth,
            i => i.Crop(new MagickGeometry(0, 0, 2600, 1836))));
        list.Add(Variant(dir, letter, "letter-gray", letterTruth, i => { i.ColorType = ColorType.Grayscale; i.Depth = 8; }));
        return list;
    }

    private static Scenario Variant(string dir, string source, string name, Point[] truth, Action<MagickImage> change)
    {
        string path = Path.Combine(dir, name + ".png");
        if (File.Exists(path))
            return new(name, path, truth);
        using var image = new MagickImage(source);
        change(image);
        image.ResetPage();
        image.Write(path, MagickFormat.Png);
        return new(name, path, truth);
    }

    private static Scenario Make(string dir, string name, Point[] truth, Action<MagickImage> paint, MagickColor background,
        double noise = 0, bool grain = false, uint width = 1600, uint height = 1200)
    {
        string path = Path.Combine(dir, name + ".png");
        if (File.Exists(path))
            return new(name, path, truth);
        using var image = new MagickImage(background, width, height);
        if (grain)
        {
            // Stretched noise gives long horizontal streaks, like wood grain, at a fraction of a motion blur's cost.
            using var streaks = new MagickImage(background, 24, height / 2);
            streaks.AddNoise(NoiseType.Gaussian, 5);
            streaks.Resize(new MagickGeometry(width, height) { IgnoreAspectRatio = true });
            image.Composite(streaks, CompositeOperator.Over);
        }
        paint(image);
        if (noise > 0)
            image.AddNoise(NoiseType.Gaussian, noise * 0.3);
        image.Depth = 8;
        image.Write(path, MagickFormat.Png);
        return new(name, path, truth);
    }

    private static void Fill(MagickImage image, Point[] polygon, MagickColor color) =>
        new Drawables().FillColor(color).Polygon(polygon.Select(p => new PointD(p.X, p.Y))).Draw(image);

    private static Point[] RotatedRect(double cx, double cy, double hw, double hh, double degrees)
    {
        double a = degrees * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        return [.. new[] { (-hw, -hh), (hw, -hh), (hw, hh), (-hw, hh) }
            .Select(p => new Point(cx + p.Item1 * c - p.Item2 * s, cy + p.Item1 * s + p.Item2 * c))];
    }

    // ---------------------------------------------------------------- frozen copy of the original detector

    private static class LegacyDetector
    {
        public static List<Point[]> Detect(string imagePath, double minArea, int maxResults)
        {
            var quads = new List<(Point[] P, double Area, double Confidence)>();
            try
            {
                using Mat image = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
                if (image.IsEmpty) return [];
                double w = image.Width, h = image.Height, imageArea = w * h;
                using Mat gray = new();
                CvInvoke.CvtColor(image, gray, ColorConversion.Bgr2Gray);
                using Mat blurred = new();
                CvInvoke.GaussianBlur(gray, blurred, new System.Drawing.Size(5, 5), 0);
                using Mat edges = new();
                CvInvoke.Canny(blurred, edges, 50, 150);
                using Mat kernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle, new System.Drawing.Size(3, 3), new System.Drawing.Point(-1, -1));
                using Mat dilated = new();
                CvInvoke.Dilate(edges, dilated, kernel, new System.Drawing.Point(-1, -1), 1, BorderType.Constant, new MCvScalar());
                using VectorOfVectorOfPoint contours = new();
                using Mat hierarchy = new();
                CvInvoke.FindContours(dilated, contours, hierarchy, RetrType.List, ChainApproxMethod.ChainApproxSimple);
                for (int i = 0; i < contours.Size; i++)
                {
                    using VectorOfPoint contour = contours[i];
                    double area = CvInvoke.ContourArea(contour);
                    if (area < imageArea * minArea) continue;
                    using VectorOfPoint approx = new();
                    CvInvoke.ApproxPolyDP(contour, approx, 0.02 * CvInvoke.ArcLength(contour, true), true);
                    if (approx.Size != 4) continue;
                    Point[] pts = [.. Enumerable.Range(0, 4).Select(j => new Point(approx[j].X, approx[j].Y))];
                    if (!IsConvex(pts)) continue;
                    double size = Math.Min(area / imageArea, 1.0);
                    double dev = 0;
                    for (int k = 0; k < 4; k++) dev += Math.Abs(Angle(pts[k], pts[(k + 1) % 4], pts[(k + 2) % 4]) - 90);
                    double conf = 0.6 * size + 0.4 * Math.Max(0, 1 - dev / 4 / 45);
                    quads.Add((pts, area, conf));
                }
                double threshold = 0.02 * Math.Min(w, h);
                var filtered = new List<(Point[] P, double Area, double Confidence)>();
                foreach (var q in quads)
                {
                    int dup = filtered.FindIndex(f => CornerError(f.P, q.P) < threshold);
                    if (dup < 0) filtered.Add(q);
                    else if (q.Area < filtered[dup].Area) filtered[dup] = q;
                }
                return [.. filtered.OrderByDescending(q => q.Confidence).Take(maxResults).Select(q => q.P)];
            }
            catch (Exception)
            {
                return [];
            }
        }

        private static bool IsConvex(Point[] p)
        {
            bool? sign = null;
            for (int i = 0; i < 4; i++)
            {
                Point a = p[i], b = p[(i + 1) % 4], c = p[(i + 2) % 4];
                bool s = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) > 0;
                if (sign is null) sign = s;
                else if (sign != s) return false;
            }
            return true;
        }

        private static double Angle(Point a, Point b, Point c)
        {
            double d = Math.Abs(Math.Atan2(a.Y - b.Y, a.X - b.X) - Math.Atan2(c.Y - b.Y, c.X - b.X)) * 180 / Math.PI;
            return d > 180 ? 360 - d : d;
        }
    }
}
