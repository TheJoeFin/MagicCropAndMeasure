using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Ink;
using System.Windows.Input;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace MagickCrop.Helpers;

public sealed class WhiteboardInkOptions
{
    public double Sensitivity { get; set; } = 50;
    public double MinimumMarkSize { get; set; } = 8;
    public double GapDistance { get; set; } = 6;
    public double Smoothing { get; set; } = 70;
    public double InkThickness { get; set; } = 65;
    public double EdgeExclusion { get; set; } = 0.006;
    public bool PreserveSmallDots { get; set; } = true;
}

public sealed class WhiteboardInkConversion
{
    public required List<Stroke> Strokes { get; init; }
    public int CandidateComponents { get; init; }
    public int RejectedComponents { get; init; }
    public int ConnectedPaths { get; init; }
    public bool HadUncertainPixels { get; init; }
}

public static class WhiteboardInkConverter
{
    private const double ReferenceWidth = 1250;
    private const double ReferenceHeight = 750;
    private const int DefaultSpeckleMinArea = 250;

    public static Task<List<Stroke>> ConvertToStrokesAsync(
        string imagePath, double displayWidth, double displayHeight) =>
        ConvertToStrokesAsync(imagePath, displayWidth, displayHeight, new());

    public static async Task<List<Stroke>> ConvertToStrokesAsync(
        string imagePath,
        double displayWidth,
        double displayHeight,
        WhiteboardInkOptions options)
    {
        WhiteboardInkConversion conversion = await AnalyzeAsync(
            imagePath, displayWidth, displayHeight, options);
        return conversion.Strokes;
    }

    public static Task<WhiteboardInkConversion> AnalyzeAsync(
        string imagePath,
        double displayWidth,
        double displayHeight,
        WhiteboardInkOptions options) =>
        Task.Run(() => Analyze(imagePath, displayWidth, displayHeight, options));

    public static Task<string?> RemoveSpecklesAsync(string imagePath, int minArea = DefaultSpeckleMinArea) =>
        RemoveSpecklesAsync(imagePath, allocate: null, minArea);

    internal static Task<string?> RemoveSpecklesAsync(
        string imagePath,
        Func<string>? allocate,
        int minArea = DefaultSpeckleMinArea) =>
        Task.Run(() => RemoveSpeckles(imagePath, minArea, allocate));

    public static Task<double> DetectStrokeWidthAsync(string imagePath) =>
        Task.Run(() => DetectStrokeWidth(imagePath));

    public static Task<string?> FillHollowStrokesAsync(string imagePath) =>
        FillHollowStrokesAsync(imagePath, allocate: null);

    internal static Task<string?> FillHollowStrokesAsync(string imagePath, Func<string>? allocate) =>
        Task.Run(() => RepairStrokeGaps(imagePath, allocate));

    public static Task<string?> RemoveConvertedInkAsync(
        string imagePath,
        IEnumerable<Stroke> strokes,
        double strokeCoordinateWidth,
        double strokeCoordinateHeight,
        Func<string>? allocate = null) =>
        Task.Run(() => RemoveConvertedInk(
            imagePath, strokes.ToList(), strokeCoordinateWidth, strokeCoordinateHeight, allocate));

    private static WhiteboardInkConversion Analyze(
        string imagePath,
        double displayWidth,
        double displayHeight,
        WhiteboardInkOptions options)
    {
        using Mat bgr = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
        if (bgr.IsEmpty)
            return new() { Strokes = [] };

        using Mat roughMask = CreateStrokeMask(bgr, options);
        ComponentFilterResult filtered = FilterComponents(roughMask, options, bgr.Size);
        using Mat binary = filtered.Mask;
        using Mat closed = CloseSmallGaps(binary, ScaleFromReference(bgr.Size));
        using Mat skeleton = Skeletonize(closed);
        using Mat distance = new();
        CvInvoke.DistanceTransform(closed, distance, null, DistType.L2, 5);
        using Mat labels = new();
        int labelCount = CvInvoke.ConnectedComponents(
            skeleton, labels, LineType.EightConnected, DepthType.Cv32S);

        Dictionary<int, List<Point>> components = CollectComponents(labels, labelCount);
        double scaleX = displayWidth / bgr.Width;
        double scaleY = displayHeight / bgr.Height;
        double referenceScale = ScaleFromReference(bgr.Size);
        double minimumPathLength = Math.Max(4, options.MinimumMarkSize * 0.5);
        double gapDistance = Math.Max(1, options.GapDistance * referenceScale);
        List<List<Point>> paths = [];

        foreach (List<Point> pixels in components.Values)
        {
            int width = pixels.Max(point => point.X) - pixels.Min(point => point.X) + 1;
            int height = pixels.Max(point => point.Y) - pixels.Min(point => point.Y) + 1;
            bool isCompactDot = options.PreserveSmallDots
                && Math.Max(width, height) <= Math.Max(3, 3 * referenceScale);
            if (pixels.Count < 3 || isCompactDot)
            {
                if (options.PreserveSmallDots && pixels.Count > 0)
                {
                    Point dot = pixels[pixels.Count / 2];
                    paths.Add([dot, new Point(dot.X + 1, dot.Y)]);
                }
                continue;
            }
            paths.AddRange(ExtractPathsFromSkeleton(pixels));
        }

        paths = MergeContinuousPaths(paths, gapDistance);
        List<StrokeCandidate> candidates = [];
        double simplification = Math.Max(0.75, 1.4 * referenceScale);

        foreach (List<Point> path in paths)
        {
            List<Point> simplified = SimplifyPath(path, simplification);
            bool isSmallDot = options.PreserveSmallDots
                && simplified.Count == 2
                && PathLength(simplified) <= Math.Max(1.1, 1.1 * referenceScale);
            if (path.Count < 2 || (!isSmallDot && PathLength(path) < minimumPathLength))
                continue;

            WpfColor color = EstimatePathColor(bgr, closed, simplified);
            double width = EstimatePathThickness(distance, simplified, scaleX, scaleY);
            List<WpfPoint> smoothed = SmoothPath(path, options.Smoothing, isSmallDot);
            smoothed = SimplifySmoothedPath(
                smoothed,
                Math.Max(0.5, 0.45 * referenceScale));
            candidates.Add(new(smoothed, color, width));
        }

        IReadOnlyList<WpfColor> palette = BuildPalette(candidates, 6);
        List<Stroke> strokes = [];
        foreach (StrokeCandidate candidate in candidates)
        {
            WpfColor color = NearestPaletteColor(candidate.Color, palette);
            StylusPointCollection points = new(
                candidate.Points.Select(point => new StylusPoint(
                    point.X * scaleX, point.Y * scaleY, 0.5f)));
            DrawingAttributes attributes = new()
            {
                Color = color,
                Width = Math.Clamp(
                    candidate.Width * options.InkThickness / 100,
                    0.65,
                    24),
                Height = Math.Clamp(
                    candidate.Width * options.InkThickness / 100,
                    0.65,
                    24),
                StylusTip = StylusTip.Ellipse
            };
            strokes.Add(new Stroke(points, attributes));
        }

        return new()
        {
            Strokes = strokes,
            CandidateComponents = filtered.CandidateComponents,
            RejectedComponents = filtered.RejectedComponents,
            ConnectedPaths = paths.Count,
            HadUncertainPixels = filtered.RejectedComponents > 0
        };
    }

    private static Mat CreateStrokeMask(Mat bgr, WhiteboardInkOptions options)
    {
        double sensitivity = Math.Clamp(options.Sensitivity, 0, 100) / 100;
        double sourceScale = ScaleFromReference(bgr.Size);
        int blurSize = ToOdd(Math.Clamp(Math.Min(bgr.Width, bgr.Height) / 12.0, 31, 101));

        using Mat gray = new();
        CvInvoke.CvtColor(bgr, gray, ColorConversion.Bgr2Gray);
        using Mat backgroundGray = new();
        CvInvoke.GaussianBlur(gray, backgroundGray, new Size(blurSize, blurSize), 0);
        using Mat darkness = new();
        CvInvoke.Subtract(backgroundGray, gray, darkness);
        using Mat darkMask = new();
        CvInvoke.Threshold(
            darkness, darkMask, Lerp(25, 9, sensitivity), 255, ThresholdType.Binary);

        using Mat lab = new();
        CvInvoke.CvtColor(bgr, lab, ColorConversion.Bgr2Lab);
        using Mat backgroundLab = new();
        CvInvoke.GaussianBlur(lab, backgroundLab, new Size(blurSize, blurSize), 0);
        using Mat colorDifference = new();
        CvInvoke.AbsDiff(lab, backgroundLab, colorDifference);
        Mat[] differenceChannels = colorDifference.Split();
        using Mat labA = differenceChannels[0];
        using Mat labB = differenceChannels[1];
        using Mat labC = differenceChannels[2];
        using Mat chromaDifference = new();
        CvInvoke.Max(labB, labC, chromaDifference);
        using Mat chromaMask = new();
        CvInvoke.Threshold(
            chromaDifference, chromaMask, Lerp(30, 11, sensitivity), 255, ThresholdType.Binary);

        using Mat hsv = new();
        CvInvoke.CvtColor(bgr, hsv, ColorConversion.Bgr2Hsv);
        Mat[] hsvChannels = hsv.Split();
        using Mat hue = hsvChannels[0];
        using Mat saturation = hsvChannels[1];
        using Mat value = hsvChannels[2];
        using Mat saturated = new();
        CvInvoke.Threshold(
            saturation, saturated, Lerp(48, 22, sensitivity), 255, ThresholdType.Binary);
        using Mat colored = new();
        CvInvoke.BitwiseAnd(chromaMask, saturated, colored);

        Mat combined = new();
        CvInvoke.BitwiseOr(darkMask, colored, combined);

        using Mat median = new();
        CvInvoke.MedianBlur(combined, median, 3);
        median.CopyTo(combined);

        int edge = (int)Math.Ceiling(
            Math.Max(0, Math.Min(options.EdgeExclusion, 0.05))
            * Math.Min(bgr.Width, bgr.Height)
            + Math.Max(4, 4 * sourceScale));
        if (edge > 0)
        {
            CvInvoke.Rectangle(combined, new Rectangle(0, 0, bgr.Width, edge), new MCvScalar(0), -1);
            CvInvoke.Rectangle(combined, new Rectangle(0, bgr.Height - edge, bgr.Width, edge), new MCvScalar(0), -1);
            CvInvoke.Rectangle(combined, new Rectangle(0, 0, edge, bgr.Height), new MCvScalar(0), -1);
            CvInvoke.Rectangle(combined, new Rectangle(bgr.Width - edge, 0, edge, bgr.Height), new MCvScalar(0), -1);
        }

        return combined;
    }

    private static ComponentFilterResult FilterComponents(
        Mat mask,
        WhiteboardInkOptions options,
        Size imageSize,
        int? minimumAreaOverride = null)
    {
        using Mat labels = new();
        int count = CvInvoke.ConnectedComponents(
            mask, labels, LineType.EightConnected, DepthType.Cv32S);
        int rows = labels.Rows;
        int cols = labels.Cols;
        int step = labels.Step;
        byte[] labelData = CopyBytes(labels);
        int[] area = new int[count];
        int[] left = new int[count];
        int[] right = new int[count];
        int[] top = new int[count];
        int[] bottom = new int[count];
        Array.Fill(left, int.MaxValue);
        Array.Fill(top, int.MaxValue);
        Array.Fill(right, -1);
        Array.Fill(bottom, -1);

        for (int y = 0; y < rows; y++)
        {
            int row = y * step;
            for (int x = 0; x < cols; x++)
            {
                int label = BitConverter.ToInt32(labelData, row + x * sizeof(int));
                if (label == 0)
                    continue;
                area[label]++;
                left[label] = Math.Min(left[label], x);
                right[label] = Math.Max(right[label], x);
                top[label] = Math.Min(top[label], y);
                bottom[label] = Math.Max(bottom[label], y);
            }
        }

        double sourceScale = ScaleFromReference(imageSize);
        int minimumArea = minimumAreaOverride ?? (int)Math.Max(
                4,
                Math.Round(options.MinimumMarkSize * sourceScale * sourceScale));
        bool[] keep = new bool[count];
        int rejected = 0;
        for (int label = 1; label < count; label++)
        {
            int width = right[label] - left[label] + 1;
            int height = bottom[label] - top[label] + 1;
            bool smallDot = options.PreserveSmallDots
                && width <= 3 * sourceScale
                && height <= 3 * sourceScale
                && area[label] >= Math.Max(3, minimumArea / 2);
            bool hasStrokeShape = Math.Max(width, height) >= options.MinimumMarkSize * sourceScale * 0.75
                && area[label] >= Math.Max(3, minimumArea / 2);
            keep[label] = smallDot || hasStrokeShape && area[label] >= minimumArea;
            if (!keep[label])
                rejected++;
        }

        Mat filtered = new(mask.Size, DepthType.Cv8U, 1);
        filtered.SetTo(new MCvScalar(0));
        byte[] filteredData = CopyBytes(filtered);
        for (int y = 0; y < rows; y++)
        {
            int row = y * step;
            int outputRow = y * filtered.Step;
            for (int x = 0; x < cols; x++)
            {
                int label = BitConverter.ToInt32(labelData, row + x * sizeof(int));
                if (label > 0 && keep[label])
                    filteredData[outputRow + x] = 255;
            }
        }
        Marshal.Copy(filteredData, 0, filtered.DataPointer, filteredData.Length);
        return new(filtered, count - 1, rejected);
    }

    private static string? RemoveSpeckles(string imagePath, int minArea, Func<string>? allocate)
    {
        using Mat bgr = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
        if (bgr.IsEmpty)
            return null;

        WhiteboardInkOptions options = new()
        {
            MinimumMarkSize = Math.Sqrt(Math.Max(minArea, 4)),
            PreserveSmallDots = false
        };
        using Mat binary = CreateStrokeMask(bgr, options);
        ComponentFilterResult filtered = FilterComponents(
            binary, options, bgr.Size, Math.Max(minArea, 1));
        using Mat kept = filtered.Mask;
        using Mat rejected = new();
        CvInvoke.Subtract(binary, kept, rejected);
        if (CvInvoke.CountNonZero(rejected) == 0)
            return null;

        using Mat expanded = new();
        int radius = ToOdd(Math.Clamp(Math.Round(3 * ScaleFromReference(bgr.Size)), 3, 7));
        using Mat kernel = CvInvoke.GetStructuringElement(
            MorphShapes.Ellipse, new Size(radius, radius), new Point(-1, -1));
        CvInvoke.Dilate(rejected, expanded, kernel, new Point(-1, -1), 1, BorderType.Default, default);
        using Mat result = new();
        CvInvoke.Inpaint(
            bgr, expanded, result,
            Math.Max(1, Math.Ceiling(radius / 2.0)), InpaintType.Telea);
        return WriteWorkingImage(result, allocate);
    }

    private static double DetectStrokeWidth(string imagePath)
    {
        using Mat bgr = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
        if (bgr.IsEmpty)
            return 0;

        using Mat binary = CreateStrokeMask(bgr, new());
        ComponentFilterResult filtered = FilterComponents(binary, new(), bgr.Size);
        using Mat mask = filtered.Mask;
        using Mat closed = CloseSmallGaps(mask, ScaleFromReference(bgr.Size));
        using Mat skeleton = Skeletonize(closed);
        using Mat distance = new();
        CvInvoke.DistanceTransform(closed, distance, null, DistType.L2, 5);
        List<float> radii = SampleDistances(distance, skeleton);
        if (radii.Count == 0)
            return 3;
        radii.Sort();
        return Math.Round(radii[radii.Count * 3 / 4] * 2, 1);
    }

    private static string? RepairStrokeGaps(string imagePath, Func<string>? allocate)
    {
        using Mat bgr = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
        if (bgr.IsEmpty)
            return null;

        using Mat binary = CreateStrokeMask(bgr, new());
        ComponentFilterResult filtered = FilterComponents(binary, new(), bgr.Size);
        using Mat mask = filtered.Mask;
        using Mat additions = FindStrokeGapAdditions(mask, ScaleFromReference(bgr.Size));
        if (CvInvoke.CountNonZero(additions) == 0)
            return null;

        using Mat result = bgr.Clone();
        MCvScalar color = CvInvoke.Mean(bgr, mask);
        result.SetTo(color, additions);
        return WriteWorkingImage(result, allocate);
    }

    private static string? RemoveConvertedInk(
        string imagePath,
        List<Stroke> strokes,
        double coordinateWidth,
        double coordinateHeight,
        Func<string>? allocate)
    {
        if (strokes.Count == 0 || coordinateWidth <= 0 || coordinateHeight <= 0)
            return null;
        using Mat bgr = CvInvoke.Imread(imagePath, ImreadModes.AnyColor);
        if (bgr.IsEmpty)
            return null;

        using Mat mask = new(bgr.Size, DepthType.Cv8U, 1);
        mask.SetTo(new MCvScalar(0));
        double scaleX = bgr.Width / coordinateWidth;
        double scaleY = bgr.Height / coordinateHeight;
        foreach (Stroke stroke in strokes)
        {
            StylusPoint[] points = [.. stroke.StylusPoints];
            Point[] sourcePoints = [.. points.Select(point => new Point(
                (int)Math.Round(point.X * scaleX),
                (int)Math.Round(point.Y * scaleY)))];
            int thickness = Math.Max(
                2,
                (int)Math.Ceiling(stroke.DrawingAttributes.Width * Math.Max(scaleX, scaleY) * 1.5));
            if (sourcePoints.Length == 1)
                CvInvoke.Circle(mask, sourcePoints[0], thickness / 2, new MCvScalar(255), -1);
            else
            {
                using VectorOfPoint polyline = new(sourcePoints);
                CvInvoke.Polylines(mask, polyline, false, new MCvScalar(255), thickness);
            }
        }

        if (CvInvoke.CountNonZero(mask) == 0)
            return null;
        using Mat result = new();
        CvInvoke.Inpaint(
            bgr, mask, result,
            Math.Clamp(3 * ScaleFromReference(bgr.Size), 3, 9), InpaintType.Telea);
        return WriteWorkingImage(result, allocate);
    }

    private static Mat CloseSmallGaps(Mat binary, double sourceScale)
    {
        int size = ToOdd(Math.Clamp(Math.Round(3 * sourceScale), 3, 5));
        using Mat kernel = CvInvoke.GetStructuringElement(
            MorphShapes.Ellipse, new Size(size, size), new Point(-1, -1));
        Mat closed = new();
        CvInvoke.MorphologyEx(
            binary, closed, MorphOp.Close, kernel,
            new Point(-1, -1), 1, BorderType.Default, default);
        return closed;
    }

    private static Mat FindStrokeGapAdditions(Mat binary, double sourceScale)
    {
        byte[] data = CopyBytes(binary);
        byte[] additions = new byte[data.Length];
        int radius = Math.Max(2, (int)Math.Ceiling(2 * sourceScale));
        for (int y = radius; y < binary.Rows - radius; y++)
        for (int x = radius; x < binary.Cols - radius; x++)
        {
            if (data[y * binary.Step + x] != 0)
                continue;
            bool bridgesHorizontal = false;
            bool bridgesVertical = false;
            bool bridgesDownDiagonal = false;
            bool bridgesUpDiagonal = false;
            for (int distance = 1; distance <= radius; distance++)
            {
                int left = (y * binary.Step) + x - distance;
                int right = (y * binary.Step) + x + distance;
                int above = (y - distance) * binary.Step + x;
                int below = (y + distance) * binary.Step + x;
                bridgesHorizontal |= data[left] != 0 && data[right] != 0;
                bridgesVertical |= data[above] != 0 && data[below] != 0;
                bridgesDownDiagonal |=
                    data[(y - distance) * binary.Step + x - distance] != 0
                    && data[(y + distance) * binary.Step + x + distance] != 0;
                bridgesUpDiagonal |=
                    data[(y + distance) * binary.Step + x - distance] != 0
                    && data[(y - distance) * binary.Step + x + distance] != 0;
            }
            if (bridgesHorizontal || bridgesVertical || bridgesDownDiagonal || bridgesUpDiagonal)
                additions[y * binary.Step + x] = 255;
        }
        Mat result = new(binary.Size, DepthType.Cv8U, 1);
        result.SetTo(new MCvScalar(0));
        Marshal.Copy(additions, 0, result.DataPointer, additions.Length);
        return result;
    }

    private static Mat Skeletonize(Mat binary)
    {
        using Mat crossKernel = CvInvoke.GetStructuringElement(
            MorphShapes.Cross, new Size(3, 3), new Point(1, 1));
        Mat skeleton = new(binary.Size, DepthType.Cv8U, 1);
        skeleton.SetTo(new MCvScalar(0));
        Mat remaining = binary.Clone();
        using Mat eroded = new();
        using Mat opened = new();
        try
        {
            while (CvInvoke.CountNonZero(remaining) > 0)
            {
                CvInvoke.Erode(
                    remaining, eroded, crossKernel,
                    new Point(-1, -1), 1, BorderType.Default, default);
                CvInvoke.Dilate(
                    eroded, opened, crossKernel,
                    new Point(-1, -1), 1, BorderType.Default, default);
                CvInvoke.Subtract(remaining, opened, opened);
                CvInvoke.BitwiseOr(skeleton, opened, skeleton);
                eroded.CopyTo(remaining);
            }
        }
        finally
        {
            remaining.Dispose();
        }
        return skeleton;
    }

    private static Dictionary<int, List<Point>> CollectComponents(Mat labels, int count)
    {
        byte[] data = CopyBytes(labels);
        Dictionary<int, List<Point>> components = new(count);
        for (int y = 0; y < labels.Rows; y++)
        {
            int row = y * labels.Step;
            for (int x = 0; x < labels.Cols; x++)
            {
                int label = BitConverter.ToInt32(data, row + x * sizeof(int));
                if (label == 0)
                    continue;
                if (!components.TryGetValue(label, out List<Point>? points))
                {
                    points = [];
                    components[label] = points;
                }
                points.Add(new Point(x, y));
            }
        }
        return components;
    }

    private static List<List<Point>> ExtractPathsFromSkeleton(List<Point> pixels)
    {
        HashSet<Point> pixelSet = [.. pixels];
        Dictionary<Point, List<Point>> adjacency = new(pixels.Count);
        foreach (Point pixel in pixels)
            adjacency[pixel] = SkeletonNeighbors(pixel, pixelSet);

        HashSet<(Point From, Point To)> usedEdges = [];
        List<List<Point>> paths = [];
        void Follow(Point start, Point first)
        {
            if (!usedEdges.Add((start, first)))
                return;
            usedEdges.Add((first, start));
            List<Point> path = [start, first];
            Point previous = start;
            Point current = first;
            while (adjacency[current].Count == 2)
            {
                Point nextPoint = default;
                bool found = false;
                foreach (Point neighbor in adjacency[current])
                {
                    if (neighbor == previous || usedEdges.Contains((current, neighbor)))
                        continue;
                    nextPoint = neighbor;
                    found = true;
                    break;
                }
                if (!found)
                    break;
                usedEdges.Add((current, nextPoint));
                usedEdges.Add((nextPoint, current));
                path.Add(nextPoint);
                previous = current;
                current = nextPoint;
            }
            if (path.Count >= 2)
                paths.Add(path);
        }

        foreach (Point endpoint in pixels.Where(pixel => adjacency[pixel].Count == 1))
            foreach (Point neighbor in adjacency[endpoint])
                Follow(endpoint, neighbor);
        foreach (Point junction in pixels.Where(pixel => adjacency[pixel].Count >= 3))
            foreach (Point neighbor in adjacency[junction])
                Follow(junction, neighbor);
        foreach (Point pixel in pixels)
            foreach (Point neighbor in adjacency[pixel])
                Follow(pixel, neighbor);
        return paths;
    }

    private static List<Point> SkeletonNeighbors(Point point, HashSet<Point> pixels)
    {
        List<Point> neighbors = [];
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                    continue;
                Point neighbor = new(point.X + dx, point.Y + dy);
                if (!pixels.Contains(neighbor))
                    continue;
                if (dx != 0 && dy != 0)
                {
                    bool hasOrthogonalBridge =
                        pixels.Contains(new Point(point.X + dx, point.Y))
                        || pixels.Contains(new Point(point.X, point.Y + dy));
                    if (hasOrthogonalBridge)
                        continue;
                }
                neighbors.Add(neighbor);
            }
        }
        return neighbors;
    }

    private static List<List<Point>> MergeContinuousPaths(List<List<Point>> paths, double gapDistance)
    {
        List<List<Point>> merged = [.. paths.Where(path => path.Count >= 2)];
        int cellSize = Math.Max(1, (int)Math.Ceiling(gapDistance));
        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            for (int index = 0; index < merged.Count; index++)
            {
                List<Point> first = merged[index];
                PathMerge? best = null;
                foreach ((List<Point> Path, int PathIndex) candidate in SpatialCandidates(
                             merged, index, first, cellSize))
                {
                    foreach (bool reverseFirst in new[] { false, true })
                    foreach (bool reverseSecond in new[] { false, true })
                    {
                        List<Point> a = reverseFirst ? [.. first.AsEnumerable().Reverse()] : first;
                        List<Point> b = reverseSecond
                            ? [.. candidate.Path.AsEnumerable().Reverse()]
                            : candidate.Path;
                        double distance = Distance(a[^1], b[0]);
                        if (distance > gapDistance)
                            continue;
                        double continuity = DirectionContinuity(a, b);
                        if (continuity < 0.35)
                            continue;
                        double score = continuity - distance / Math.Max(gapDistance, 1);
                        if (best is null || score > best.Value.Score)
                        {
                            best = new(
                                candidate.PathIndex,
                                score,
                                [.. a, .. b.Skip(1)]);
                        }
                    }
                }
                if (best is not { } merge)
                    continue;
                merged[index] = merge.Path;
                merged.RemoveAt(merge.OtherIndex);
                changed = true;
                if (merge.OtherIndex < index)
                    index--;
            }
            if (!changed)
                break;
        }
        return merged;
    }

    private static IEnumerable<(List<Point> Path, int PathIndex)> SpatialCandidates(
        List<List<Point>> paths,
        int excludedIndex,
        List<Point> current,
        int cellSize)
    {
        for (int index = 0; index < paths.Count; index++)
        {
            if (index == excludedIndex)
                continue;
            bool nearby = false;
            foreach (Point endpoint in new[] { current[0], current[^1] })
            {
                int cx = (int)Math.Floor((double)endpoint.X / cellSize);
                int cy = (int)Math.Floor((double)endpoint.Y / cellSize);
                foreach (Point other in new[] { paths[index][0], paths[index][^1] })
                {
                    int otherX = (int)Math.Floor((double)other.X / cellSize);
                    int otherY = (int)Math.Floor((double)other.Y / cellSize);
                    if (Math.Abs(otherX - cx) > 1 || Math.Abs(otherY - cy) > 1)
                        continue;
                    nearby = true;
                    break;
                }
                if (nearby)
                    break;
            }
            if (nearby)
                yield return (paths[index], index);
        }
    }

    private static double DirectionContinuity(List<Point> first, List<Point> second)
    {
        int firstPrevious = Math.Max(0, first.Count - 4);
        Point a = first[firstPrevious];
        Point b = second[Math.Min(3, second.Count - 1)];
        double ax = first[^1].X - a.X;
        double ay = first[^1].Y - a.Y;
        double bx = b.X - second[0].X;
        double by = b.Y - second[0].Y;
        double length = Math.Sqrt(ax * ax + ay * ay) * Math.Sqrt(bx * bx + by * by);
        return length <= 0 ? 0 : (ax * bx + ay * by) / length;
    }

    private static WpfColor EstimatePathColor(Mat bgr, Mat mask, List<Point> path)
    {
        List<(byte R, byte G, byte B, double Strength)> samples = [];
        int step = bgr.Step;
        byte[] imageData = CopyBytes(bgr);
        byte[] maskData = CopyBytes(mask);
        foreach (Point point in SamplePath(path, 80))
        {
            for (int y = Math.Max(0, point.Y - 1); y <= Math.Min(bgr.Height - 1, point.Y + 1); y++)
            for (int x = Math.Max(0, point.X - 1); x <= Math.Min(bgr.Width - 1, point.X + 1); x++)
            {
                if (maskData[y * mask.Step + x] == 0)
                    continue;
                int offset = y * step + x * bgr.NumberOfChannels;
                byte r = imageData[offset + 2];
                byte g = imageData[offset + 1];
                byte b = imageData[offset];
                int maximum = Math.Max(r, Math.Max(g, b));
                int minimum = Math.Min(r, Math.Min(g, b));
                double darkness = 255 - (r + g + b) / 3.0;
                samples.Add((r, g, b, Math.Max(maximum - minimum, darkness)));
            }
        }
        if (samples.Count == 0)
            return WpfColor.FromRgb(0, 0, 0);
        var coreSamples = samples
            .OrderByDescending(sample => sample.Strength)
            .Take(Math.Max(3, samples.Count / 3))
            .ToList();
        return WpfColor.FromRgb(
            Median(coreSamples.Select(sample => sample.R).ToArray()),
            Median(coreSamples.Select(sample => sample.G).ToArray()),
            Median(coreSamples.Select(sample => sample.B).ToArray()));
    }

    private static double EstimatePathThickness(
        Mat distance,
        List<Point> path,
        double scaleX,
        double scaleY)
    {
        byte[] data = CopyBytes(distance);
        List<float> radii = [];
        foreach (Point point in SamplePath(path, 100))
        {
            float radius = BitConverter.ToSingle(data, point.Y * distance.Step + point.X * sizeof(float));
            if (radius > 0.25)
                radii.Add(radius);
        }
        if (radii.Count == 0)
            return 3 * Math.Min(scaleX, scaleY);
        radii.Sort();
        double displayScale = (scaleX + scaleY) / 2;
        return Math.Clamp(radii[radii.Count / 2] * 2 * displayScale, 0.65, 24);
    }

    private static IReadOnlyList<WpfColor> BuildPalette(
        IReadOnlyList<StrokeCandidate> candidates,
        int maximumColors)
    {
        if (candidates.Count == 0)
            return [];
        int count = Math.Min(maximumColors, candidates.Count);
        List<(double R, double G, double B)> centers = [];
        WpfColor first = candidates[0].Color;
        centers.Add((first.R, first.G, first.B));
        while (centers.Count < count)
        {
            WpfColor next = candidates
                .Select(candidate => candidate.Color)
                .MaxBy(color => centers.Min(center => ColorDistanceSquared(color, center)))!;
            centers.Add((next.R, next.G, next.B));
        }

        for (int iteration = 0; iteration < 7; iteration++)
        {
            double[] sumsR = new double[count];
            double[] sumsG = new double[count];
            double[] sumsB = new double[count];
            int[] populations = new int[count];
            foreach (StrokeCandidate candidate in candidates)
            {
                int cluster = NearestCenter(candidate.Color, centers);
                sumsR[cluster] += candidate.Color.R;
                sumsG[cluster] += candidate.Color.G;
                sumsB[cluster] += candidate.Color.B;
                populations[cluster]++;
            }
            for (int cluster = 0; cluster < count; cluster++)
            {
                if (populations[cluster] == 0)
                    continue;
                centers[cluster] = (
                    sumsR[cluster] / populations[cluster],
                    sumsG[cluster] / populations[cluster],
                    sumsB[cluster] / populations[cluster]);
            }
        }

        return [.. centers.Select(center => WpfColor.FromRgb(
            (byte)Math.Clamp(Math.Round(center.R), 0, 255),
            (byte)Math.Clamp(Math.Round(center.G), 0, 255),
            (byte)Math.Clamp(Math.Round(center.B), 0, 255))).Distinct()];
    }

    private static WpfColor NearestPaletteColor(WpfColor color, IReadOnlyList<WpfColor> palette)
    {
        if (palette.Count == 0)
            return color;
        return palette.MinBy(other => ColorDistanceSquared(color, (other.R, other.G, other.B)))!;
    }

    private static int NearestCenter(
        WpfColor color,
        IReadOnlyList<(double R, double G, double B)> centers)
    {
        int best = 0;
        double distance = double.MaxValue;
        for (int index = 0; index < centers.Count; index++)
        {
            double candidate = ColorDistanceSquared(color, centers[index]);
            if (candidate >= distance)
                continue;
            best = index;
            distance = candidate;
        }
        return best;
    }

    private static double ColorDistanceSquared(
        WpfColor color,
        (double R, double G, double B) other)
    {
        double dr = color.R - other.R;
        double dg = color.G - other.G;
        double db = color.B - other.B;
        return dr * dr + dg * dg + db * db;
    }

    private static List<float> SampleDistances(Mat distance, Mat skeleton)
    {
        byte[] distanceData = CopyBytes(distance);
        byte[] skeletonData = CopyBytes(skeleton);
        List<float> result = [];
        for (int y = 0; y < skeleton.Rows; y++)
        for (int x = 0; x < skeleton.Cols; x++)
        {
            if (skeletonData[y * skeleton.Step + x] == 0)
                continue;
            float radius = BitConverter.ToSingle(
                distanceData, y * distance.Step + x * sizeof(float));
            if (radius > 0.25)
                result.Add(radius);
        }
        return result;
    }

    private static IEnumerable<Point> SamplePath(List<Point> path, int maximumSamples)
    {
        if (path.Count <= maximumSamples)
            return path;
        int stride = (int)Math.Ceiling((double)path.Count / maximumSamples);
        return path.Where((_, index) => index % stride == 0);
    }

    private static List<Point> SimplifyPath(List<Point> points, double epsilon)
    {
        if (points.Count <= 2)
            return points;
        using VectorOfPoint input = new([.. points]);
        using VectorOfPoint output = new();
        CvInvoke.ApproxPolyDP(input, output, epsilon, false);
        return [.. output.ToArray()];
    }

    internal static List<WpfPoint> SmoothPath(
        List<Point> points,
        double amount,
        bool preserveAllCorners = false)
    {
        List<WpfPoint> smoothed = [.. points.Select(point =>
            new WpfPoint(point.X, point.Y))];
        if (preserveAllCorners || smoothed.Count < 4 || amount <= 0)
            return smoothed;

        double blend = Math.Clamp(amount, 0, 100) / 100;
        int iterations = blend >= 0.5 ? 2 : 1;
        double weight = 0.22 + 0.06 * blend;
        double cornerCosine = Math.Cos(48 * Math.PI / 180);

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            List<WpfPoint> next = [smoothed[0]];
            for (int index = 1; index < smoothed.Count - 1; index++)
            {
                WpfPoint previous = smoothed[index - 1];
                WpfPoint current = smoothed[index];
                WpfPoint following = smoothed[index + 1];
                double incomingX = current.X - previous.X;
                double incomingY = current.Y - previous.Y;
                double outgoingX = following.X - current.X;
                double outgoingY = following.Y - current.Y;
                double magnitude =
                    Math.Sqrt(incomingX * incomingX + incomingY * incomingY)
                    * Math.Sqrt(outgoingX * outgoingX + outgoingY * outgoingY);
                double directionCosine = magnitude <= double.Epsilon
                    ? 1
                    : (incomingX * outgoingX + incomingY * outgoingY) / magnitude;

                if (directionCosine < cornerCosine)
                {
                    next.Add(current);
                    continue;
                }

                next.Add(new(
                    (1 - weight) * current.X + weight * previous.X,
                    (1 - weight) * current.Y + weight * previous.Y));
                next.Add(new(
                    (1 - weight) * current.X + weight * following.X,
                    (1 - weight) * current.Y + weight * following.Y));
            }
            next.Add(smoothed[^1]);
            smoothed = next;
        }
        return smoothed;
    }

    private static List<WpfPoint> SimplifySmoothedPath(
        List<WpfPoint> points,
        double epsilon)
    {
        if (points.Count <= 2)
            return points;

        int last = points.Count - 1;
        int split = -1;
        double maximumDistance = epsilon;
        for (int index = 1; index < last; index++)
        {
            double distance = DistanceToSegment(points[index], points[0], points[last]);
            if (distance <= maximumDistance)
                continue;
            maximumDistance = distance;
            split = index;
        }
        if (split < 0)
            return [points[0], points[last]];

        List<WpfPoint> left = SimplifySmoothedPath(points[..(split + 1)], epsilon);
        List<WpfPoint> right = SimplifySmoothedPath(points[split..], epsilon);
        left.AddRange(right.Skip(1));
        return left;
    }

    private static double DistanceToSegment(
        WpfPoint point,
        WpfPoint start,
        WpfPoint end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= double.Epsilon)
            return (point - start).Length;
        double projection = Math.Clamp(
            ((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared,
            0,
            1);
        double x = start.X + projection * dx;
        double y = start.Y + projection * dy;
        return Math.Sqrt(
            Math.Pow(point.X - x, 2)
            + Math.Pow(point.Y - y, 2));
    }

    private static double PathLength(List<Point> points)
    {
        double length = 0;
        for (int index = 1; index < points.Count; index++)
            length += Distance(points[index - 1], points[index]);
        return length;
    }

    private static double Distance(Point first, Point second) =>
        Math.Sqrt(
            Math.Pow(first.X - second.X, 2)
            + Math.Pow(first.Y - second.Y, 2));

    private static double ScaleFromReference(Size size) =>
        Math.Min(size.Width / ReferenceWidth, size.Height / ReferenceHeight);

    private static int ToOdd(double value)
    {
        int rounded = Math.Max(3, (int)Math.Round(value));
        return rounded % 2 == 0 ? rounded + 1 : rounded;
    }

    private static double Lerp(double from, double to, double amount) =>
        from + (to - from) * Math.Clamp(amount, 0, 1);

    private static byte Median(byte[] values)
    {
        Array.Sort(values);
        return values[values.Length / 2];
    }

    private static byte[] CopyBytes(Mat mat)
    {
        byte[] data = new byte[mat.Rows * mat.Step];
        Marshal.Copy(mat.DataPointer, data, 0, data.Length);
        return data;
    }

    private static string WriteWorkingImage(Mat image, Func<string>? allocate)
    {
        string path = allocate?.Invoke()
            ?? Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".png");
        CvInvoke.Imwrite(path, image);
        return path;
    }

    private readonly record struct ComponentFilterResult(
        Mat Mask,
        int CandidateComponents,
        int RejectedComponents);

    private readonly record struct PathMerge(
        int OtherIndex,
        double Score,
        List<Point> Path);

    private sealed record StrokeCandidate(
        List<WpfPoint> Points,
        WpfColor Color,
        double Width);
}
