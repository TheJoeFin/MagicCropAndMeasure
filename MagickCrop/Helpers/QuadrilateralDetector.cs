using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using System.IO;
using System.Windows;
using DrawingPoint = System.Drawing.Point;
using DrawingSize = System.Drawing.Size;

namespace MagickCrop.Helpers;

/// <summary>
/// Finds four-sided shapes (pages, cards, screens, boards) in a photo with OpenCV.
/// </summary>
/// <remarks>
/// <para>
/// No single edge or threshold setting holds up across photos: a shadowed side, a pale page on a
/// pale desk, wood grain, a thumb over an edge or a rounded corner each defeat one of them. So the
/// detector runs many cheap passes on a reduced copy of the image and pools what they find: Canny
/// edges at several thresholds, Otsu and local-mean masks, on brightness and on colour saturation,
/// and long straight lines paired into quadrilaterals. A closed shape is reduced to four corners
/// through its convex hull, which recovers a corner that is rounded, folded or covered.
/// </para>
/// <para>
/// Candidates whose corners coincide are merged. They are ranked mostly by how much of every side
/// runs along a real edge in the photo, then by how many passes agree, their size and how square
/// their corners are. The best are refit to the edges at full resolution.
/// </para>
/// </remarks>
public static class QuadrilateralDetector
{
    // Detection runs on a copy whose long side is at most this: enough to place a corner within a
    // few pixels before refinement, small enough that print and surface texture are smoothed away.
    private const int WorkingLongSide = 1024;

    // Duplicate detection: fraction of the image's short side used as the proximity diameter
    private const double DuplicateDiameterFraction = 0.02;

    // Candidates closer than this at every corner (fraction of the short side) are one shape found twice.
    private const double MergeDiameterFraction = 0.025;

    // Confidence weights. Edge evidence dominates: a large shape with no edge under its sides is not a page.
    private const double EdgeWeight = 0.5;
    private const double SizeWeight = 0.2;
    private const double RectangularityWeight = 0.15;
    private const double AgreementWeight = 0.15;

    // A candidate needs this much of its sides on edges to be offered at all.
    private const double MinMeanSideSupport = 0.45;
    private const double MinSideSupport = 0.2;

    // A found shape must cover this much of the quadrilateral made from it (and the reverse).
    private const double MinFill = 0.85;

    // A side lying on the image border has no edge to measure, so it counts as half supported.
    private const double BorderSideSupport = 0.5;

    // How far outside the photo (fraction of the short side) a corner may be. A page whose corner the
    // photo cuts off is still worth straightening; perspective correction fills in the missing tip.
    private const double OffFrameFraction = 0.12;

    // Straight-line pairing: the longest lines considered, and the angles that make sides opposite or adjacent.
    private const int MaxLines = 16;
    private const double MaxOppositeAngle = 40;
    private const double MinAdjacentAngle = 30;

    private static readonly DrawingPoint Anchor = new(-1, -1);

    /// <summary>
    /// Represents a detected quadrilateral with its corner points
    /// </summary>
    public class DetectedQuadrilateral
    {
        public System.Windows.Point TopLeft { get; set; }
        public System.Windows.Point TopRight { get; set; }
        public System.Windows.Point BottomRight { get; set; }
        public System.Windows.Point BottomLeft { get; set; }
        public double Area { get; set; }
        public double Confidence { get; set; }

        /// <summary>
        /// Overrides the generated name in the selector list. Set for quadrilaterals that
        /// did not come from contour detection, such as a user's construction.
        /// </summary>
        public string? Label { get; set; }

        public DetectedQuadrilateral(System.Windows.Point[] points, double area, double confidence)
        {
            if (points.Length != 4)
                throw new ArgumentException("Quadrilateral must have exactly 4 points");

            // Order points: top-left, top-right, bottom-right, bottom-left
            System.Windows.Point[] orderedPoints = OrderPoints(points);
            TopLeft = orderedPoints[0];
            TopRight = orderedPoints[1];
            BottomRight = orderedPoints[2];
            BottomLeft = orderedPoints[3];
            Area = area;
            Confidence = confidence;
        }
    }

    /// <summary>
    /// Result of quadrilateral detection including image dimensions
    /// </summary>
    public class DetectionResult
    {
        public List<DetectedQuadrilateral> Quadrilaterals { get; set; } = [];
        public double ImageWidth { get; set; }
        public double ImageHeight { get; set; }
    }

    /// <summary>
    /// Detects quadrilaterals in the given image
    /// </summary>
    /// <param name="imagePath">Path to the image file</param>
    /// <param name="minArea">Minimum area of quadrilaterals to detect (relative to image size, 0-1)</param>
    /// <param name="maxResults">Maximum number of results to return</param>
    /// <returns>List of detected quadrilaterals, sorted by confidence (highest first)</returns>
    public static List<DetectedQuadrilateral> DetectQuadrilaterals(string imagePath, double minArea = 0.05, int maxResults = 5)
    {
        return DetectQuadrilaterals(imagePath, out _, out _, minArea, maxResults);
    }

    /// <summary>
    /// Detects quadrilaterals in the given image and returns image dimensions
    /// </summary>
    /// <param name="imagePath">Path to the image file</param>
    /// <param name="imageWidth">Output: width of the image</param>
    /// <param name="imageHeight">Output: height of the image</param>
    /// <param name="minArea">Minimum area of quadrilaterals to detect (relative to image size, 0-1)</param>
    /// <param name="maxResults">Maximum number of results to return</param>
    /// <returns>List of detected quadrilaterals, sorted by confidence (highest first)</returns>
    public static List<DetectedQuadrilateral> DetectQuadrilaterals(string imagePath, out double imageWidth, out double imageHeight, double minArea = 0.05, int maxResults = 5)
    {
        DetectionResult result = DetectQuadrilateralsWithDimensions(imagePath, minArea, maxResults);
        imageWidth = result.ImageWidth;
        imageHeight = result.ImageHeight;
        return result.Quadrilaterals;
    }

    /// <summary>
    /// Detects quadrilaterals in the given image and returns result with image dimensions
    /// </summary>
    /// <param name="imagePath">Path to the image file</param>
    /// <param name="minArea">Minimum area of quadrilaterals to detect (relative to image size, 0-1)</param>
    /// <param name="maxResults">Maximum number of results to return</param>
    /// <returns>Detection result including quadrilaterals and image dimensions</returns>
    public static DetectionResult DetectQuadrilateralsWithDimensions(string imagePath, double minArea = 0.05, int maxResults = 5)
    {
        DetectionResult result = new();

        try
        {
            using Mat image = LoadColor(imagePath);
            if (image.IsEmpty)
                return result;

            result.ImageWidth = image.Width;
            result.ImageHeight = image.Height;
            result.Quadrilaterals = Detect(image, minArea, maxResults);
        }
        catch (FileNotFoundException)
        {
            // Image file not found - return empty result
        }
        catch (Exception ex)
        {
            // OpenCV error or other exception - log and return empty result
            System.Diagnostics.Trace.TraceError($"Exception in DetectQuadrilateralsWithDimensions: {ex}");
        }

        return result;
    }

    /// <summary>
    /// Decodes from bytes, because OpenCV's file reader takes a narrow path and fails on non-ASCII
    /// folders. Always three channels, so a grayscale scan or an image with alpha goes the same way.
    /// </summary>
    private static Mat LoadColor(string imagePath)
    {
        byte[] bytes = File.ReadAllBytes(imagePath);
        Mat image = new();
        CvInvoke.Imdecode(bytes, ImreadModes.ColorBgr, image);
        return image;
    }

    private static List<DetectedQuadrilateral> Detect(Mat image, double minArea, int maxResults)
    {
        if (maxResults <= 0)
            return [];

        double reduction = Math.Min(1.0, WorkingLongSide / (double)Math.Max(image.Width, image.Height));
        using Mat small = new();
        if (reduction < 1)
        {
            DrawingSize size = new(
                Math.Max(1, (int)Math.Round(image.Width * reduction)),
                Math.Max(1, (int)Math.Round(image.Height * reduction)));
            CvInvoke.Resize(image, small, size, 0, 0, Inter.Area);
        }
        else
        {
            image.CopyTo(small);
        }

        using WorkingImage work = new(small);
        double minAreaPixels = Math.Max(16, minArea * work.Width * work.Height);

        List<Candidate> candidates = [];
        List<Func<Mat?>> masks = [];
        foreach (Plane plane in work.Planes)
        {
            masks.Add(() => EdgeMask(plane.Smooth, 35, 105, work.CloseKernel));
            masks.Add(() => EdgeMask(plane.Median, 15, 45, work.CloseKernel));
            masks.Add(() => EdgeMask(plane.Median, 35, 105, work.CloseKernel));
            masks.Add(() => EdgeMask(plane.Median, 70, 210, work.CloseKernel));
            masks.Add(() => OtsuMask(plane.Median, inverted: false, work.CloseKernel));
            masks.Add(() => OtsuMask(plane.Median, inverted: true, work.CloseKernel));
            if (plane.IsBrightness)
            {
                masks.Add(() => LocalMask(plane.Median, work.LocalBlock, inverted: false, work.CloseKernel));
                masks.Add(() => LocalMask(plane.Median, work.LocalBlock, inverted: true, work.CloseKernel));
            }
        }

        // Passes are independent: they run side by side, and one that fails costs its own candidates,
        // not the others'. Results are pooled in pass order so ranking ties resolve the same each time.
        var found = new List<Candidate>[masks.Count];
        Parallel.For(0, masks.Count, pass =>
        {
            found[pass] = [];
            try
            {
                using Mat? mask = masks[pass]();
                if (mask is not null)
                    AddContourCandidates(mask, pass, work, minAreaPixels, found[pass]);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Quadrilateral detection pass {pass} failed: {ex.Message}");
            }
        });
        foreach (List<Candidate> passCandidates in found)
            candidates.AddRange(passCandidates);

        try
        {
            AddLineCandidates(work, masks.Count, minAreaPixels, candidates);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Quadrilateral line pass failed: {ex.Message}");
        }

        List<Candidate> ranked = Rank(candidates, work, maxResults);
        if (ranked.Count == 0)
            return [];

        using FullImage full = new(image);
        double scaleX = (double)image.Width / small.Width;
        double scaleY = (double)image.Height / small.Height;
        double reach = 3 * Math.Max(scaleX, scaleY) + 2;
        double duplicate = DuplicateDiameterFraction * Math.Min(image.Width, image.Height);

        List<(Point[] Corners, double Confidence)> results = [];
        foreach (Candidate candidate in ranked)
        {
            // Working pixel i covers full-resolution pixels [i·s, (i+1)·s); map centre to centre.
            Point[] corners = [.. candidate.Corners.Select(p => new Point((p.X + 0.5) * scaleX - 0.5, (p.Y + 0.5) * scaleY - 0.5))];
            corners = Refine(corners, full, reach);

            if (results.Any(r => CornerDistance(r.Corners, corners) < duplicate))
                continue;

            results.Add((corners, candidate.Confidence));
            if (results.Count == maxResults)
                break;
        }

        return [.. results.Select(r => new DetectedQuadrilateral(r.Corners, PolygonArea(r.Corners), r.Confidence))];
    }

    #region Candidate passes

    private static Mat EdgeMask(Mat source, double low, double high, Mat kernel)
    {
        Mat edges = new();
        CvInvoke.Canny(source, edges, low, high);
        // Close small gaps so an outline broken by noise or a soft corner still encloses an area.
        CvInvoke.MorphologyEx(edges, edges, MorphOp.Close, kernel, Anchor, 1, BorderType.Replicate, default);
        return edges;
    }

    private static Mat? OtsuMask(Mat source, bool inverted, Mat kernel)
    {
        Mat mask = new();
        ThresholdType type = (inverted ? ThresholdType.BinaryInv : ThresholdType.Binary) | ThresholdType.Otsu;
        CvInvoke.Threshold(source, mask, 0, 255, type);
        return CleanMask(mask, kernel);
    }

    /// <summary>
    /// Compares each pixel with its neighbourhood instead of one global level, so a page that is
    /// lit on one side and shadowed on the other is still separated from what it lies on.
    /// </summary>
    private static Mat? LocalMask(Mat source, int block, bool inverted, Mat kernel)
    {
        Mat mask = new();
        CvInvoke.AdaptiveThreshold(source, mask, 255, AdaptiveThresholdType.MeanC,
            inverted ? ThresholdType.BinaryInv : ThresholdType.Binary, block, inverted ? 4 : -4);
        return CleanMask(mask, kernel);
    }

    private static Mat? CleanMask(Mat mask, Mat kernel)
    {
        // A mask that is almost all on or all off has no shape in it; its outline is the image frame.
        double on = CvInvoke.CountNonZero(mask) / (double)(mask.Rows * mask.Cols);
        if (on < 0.01 || on > 0.99)
        {
            mask.Dispose();
            return null;
        }

        CvInvoke.MorphologyEx(mask, mask, MorphOp.Open, kernel, Anchor, 1, BorderType.Replicate, default);
        CvInvoke.MorphologyEx(mask, mask, MorphOp.Close, kernel, Anchor, 1, BorderType.Replicate, default);
        return mask;
    }

    private static void AddContourCandidates(Mat mask, int pass, WorkingImage work, double minAreaPixels, List<Candidate> candidates)
    {
        using VectorOfVectorOfPoint contours = new();
        using Mat hierarchy = new();
        CvInvoke.FindContours(mask, contours, hierarchy, RetrType.List, ChainApproxMethod.ChainApproxSimple);

        for (int i = 0; i < contours.Size; i++)
        {
            using VectorOfPoint contour = contours[i];
            if (contour.Size < 4)
                continue;

            System.Drawing.Rectangle bounds = CvInvoke.BoundingRectangle(contour);
            if ((double)bounds.Width * bounds.Height < minAreaPixels)
                continue;

            // The hull fills a bite taken out of the outline by a thumb or a shadow, and closes an
            // outline that is open on one side.
            using VectorOfPoint hull = new();
            CvInvoke.ConvexHull(contour, hull, false, true);
            double hullArea = CvInvoke.ContourArea(hull);
            if (hull.Size < 4 || hullArea < minAreaPixels)
                continue;

            // Only near-collinear points go: a coarser outline loses where a rounded corner meets its
            // straight sides, and the sides then come out turned.
            double perimeter = CvInvoke.ArcLength(hull, true);
            using VectorOfPoint simplified = new();
            CvInvoke.ApproxPolyDP(hull, simplified, 0.003 * perimeter, true);
            DrawingPoint[] outline = (simplified.Size >= 4 ? simplified : hull).ToArray();

            if (ReduceToQuad([.. outline.Select(p => new Point(p.X, p.Y))], work.Reach) is not Point[] quad)
                continue;

            // A page fills its four corners even when one is rounded or cut off; a plate or a mug does not.
            double quadArea = PolygonArea(quad);
            if (Math.Min(hullArea, quadArea) < MinFill * Math.Max(hullArea, quadArea))
                continue;

            TryAddCandidate(quad, pass, work, minAreaPixels, candidates);
        }
    }

    /// <summary>
    /// Reduces a convex polygon to four corners, one cheap step at a time. A step either drops a
    /// corner, losing the triangle it made with its neighbours, or replaces a short side by extending
    /// the sides on either side of it until they meet, gaining the triangle beyond it. The second
    /// restores a corner that is rounded, folded over or cut off by something lying across it, or by
    /// the edge of the photo as long as the restored corner stays within <paramref name="reach"/>.
    /// </summary>
    internal static Point[]? ReduceToQuad(List<Point> polygon, Rect reach)
    {
        while (polygon.Count > 4)
        {
            int count = polygon.Count;
            int best = -1;
            double bestCost = double.MaxValue;
            Point? replacement = null;

            for (int i = 0; i < count; i++)
            {
                Point previous = polygon[(i + count - 1) % count];
                Point current = polygon[i];
                Point next = polygon[(i + 1) % count];
                Point afterNext = polygon[(i + 2) % count];

                double drop = TriangleArea(previous, current, next);
                if (drop < bestCost)
                {
                    bestCost = drop;
                    best = i;
                    replacement = null;
                }

                if (TryIntersect(previous, current, next, afterNext, out Point meet, out double along, out double back)
                    && along >= 1 && back <= 0 && reach.Contains(meet))
                {
                    double grow = TriangleArea(current, meet, next);
                    if (grow < bestCost)
                    {
                        bestCost = grow;
                        best = i;
                        replacement = meet;
                    }
                }
            }

            if (best < 0)
                return null;

            if (replacement is Point meetPoint)
            {
                polygon[best] = meetPoint;
                polygon.RemoveAt((best + 1) % count);
            }
            else
            {
                polygon.RemoveAt(best);
            }
        }

        return polygon.Count == 4 ? [.. polygon] : null;
    }

    /// <summary>
    /// Pairs long straight lines into quadrilaterals. This finds a page whose outline never closes:
    /// pale on a pale desk, crossed by objects, or with corners too soft for an edge to follow.
    /// </summary>
    private static void AddLineCandidates(WorkingImage work, int pass, double minAreaPixels, List<Candidate> candidates)
    {
        using Mat edges = new(work.Height, work.Width, DepthType.Cv8U, 1);
        edges.SetTo(new MCvScalar(0));
        foreach (Plane plane in work.Planes)
        {
            using Mat planeEdges = new();
            CvInvoke.Canny(plane.Median, planeEdges, 30, 90);
            CvInvoke.BitwiseOr(edges, planeEdges, edges);
        }

        double shortSide = work.ShortSide;
        LineSegment2D[] segments = CvInvoke.HoughLinesP(edges, 1, Math.PI / 180,
            (int)Math.Max(15, shortSide * 0.05), shortSide * 0.08, shortSide * 0.015);

        double tolerance = Math.Max(2, 0.006 * Math.Sqrt(work.Width * work.Width + work.Height * work.Height));
        List<LineGroup> groups = [];
        foreach (LineSegment2D segment in segments.OrderByDescending(s => s.Length).Take(400))
        {
            Point start = new(segment.P1.X, segment.P1.Y);
            Point end = new(segment.P2.X, segment.P2.Y);
            LineGroup? group = groups.FirstOrDefault(g => g.Accepts(start, end, tolerance));
            if (group is null)
                groups.Add(new LineGroup(start, end));
            else
                group.Weight += segment.Length;
        }

        List<LineGroup> lines = [.. groups.OrderByDescending(g => g.Weight).Take(MaxLines)];
        List<(int A, int B)> opposites = [];
        for (int a = 0; a < lines.Count; a++)
        {
            for (int b = a + 1; b < lines.Count; b++)
            {
                if (AcuteAngle(lines[a].Direction, lines[b].Direction) <= MaxOppositeAngle
                    && lines[a].DistanceTo(lines[b].Origin) >= 0.1 * shortSide)
                    opposites.Add((a, b));
            }
        }

        List<Candidate> found = [];
        for (int i = 0; i < opposites.Count; i++)
        {
            for (int j = i + 1; j < opposites.Count; j++)
            {
                var (a, b) = opposites[i];
                var (c, d) = opposites[j];
                if (a == c || a == d || b == c || b == d)
                    continue;
                if (AcuteAngle(lines[a].Direction, lines[c].Direction) < MinAdjacentAngle
                    || AcuteAngle(lines[a].Direction, lines[d].Direction) < MinAdjacentAngle
                    || AcuteAngle(lines[b].Direction, lines[c].Direction) < MinAdjacentAngle
                    || AcuteAngle(lines[b].Direction, lines[d].Direction) < MinAdjacentAngle)
                    continue;

                if (!lines[a].TryMeet(lines[c], out Point ac) || !lines[c].TryMeet(lines[b], out Point cb)
                    || !lines[b].TryMeet(lines[d], out Point bd) || !lines[d].TryMeet(lines[a], out Point da))
                    continue;

                List<Candidate> one = [];
                TryAddCandidate([ac, cb, bd, da], pass, work, minAreaPixels, one);
                if (one.Count == 1 && one[0].Score(work, giveUpBelow: 0.3).MeanSupport >= 0.5)
                    found.Add(one[0]);
            }
        }

        // A handful of lines can pair into hundreds of shapes; offer only the best supported.
        candidates.AddRange(found.OrderByDescending(c => c.EdgeScore).Take(24));
    }

    private static void TryAddCandidate(Point[] corners, int pass, WorkingImage work, double minAreaPixels, List<Candidate> candidates)
    {
        Point[] ordered = OrderPoints(corners);
        if (ordered.Any(p => double.IsNaN(p.X) || double.IsNaN(p.Y) || double.IsInfinity(p.X) || double.IsInfinity(p.Y)))
            return;

        if (!ordered.All(work.Reach.Contains) || !IsConvex(ordered))
            return;

        double area = PolygonArea(ordered);
        if (area < minAreaPixels)
            return;

        // Three sides on the border is the frame itself, or a band across the photo.
        int borderSides = 0;
        for (int i = 0; i < 4; i++)
        {
            if (work.OnBorder(ordered[i], ordered[(i + 1) % 4]))
                borderSides++;
        }
        if (borderSides >= 3)
            return;

        candidates.Add(new Candidate(ordered, pass, area));
    }

    #endregion

    #region Ranking

    private static List<Candidate> Rank(List<Candidate> candidates, WorkingImage work, int maxResults)
    {
        foreach (Candidate candidate in candidates)
            candidate.Score(work);

        // Strongest first, so each merged group is represented by its best-fitting member and counts
        // how many independent passes found it. OrderBy is stable, so ties keep pass order.
        double mergeDistance = MergeDiameterFraction * work.ShortSide;
        List<Candidate> merged = [];
        foreach (Candidate candidate in candidates.OrderByDescending(c => c.EdgeScore))
        {
            Candidate? same = merged.FirstOrDefault(m => CornerDistance(m.Corners, candidate.Corners) < mergeDistance);
            if (same is null)
            {
                candidate.Passes.Add(candidate.Pass);
                merged.Add(candidate);
            }
            else
            {
                same.Passes.Add(candidate.Pass);
            }
        }

        double imageArea = (double)work.Width * work.Height;
        foreach (Candidate candidate in merged)
        {
            double size = Math.Sqrt(Math.Min(1, candidate.Area / (0.4 * imageArea)));
            double agreement = Math.Min(1, candidate.Passes.Count / 4.0);
            candidate.Confidence = (EdgeWeight * candidate.EdgeScore) + (SizeWeight * size)
                + (RectangularityWeight * CalculateRectangularityScore(candidate.Corners))
                + (AgreementWeight * agreement);
        }

        // A few spare, since refinement can make two candidates coincide.
        return [.. merged
            .Where(c => c.MeanSupport >= MinMeanSideSupport && c.MinSupport >= MinSideSupport)
            .OrderByDescending(c => c.Confidence)
            .ThenByDescending(c => c.Area)
            .Take(maxResults + 4)];
    }

    /// <summary>
    /// How close the corners are to right angles, 1 for a rectangle. A page photographed at an angle
    /// is rarely within 20° of square, so the falloff is gentle.
    /// </summary>
    private static double CalculateRectangularityScore(Point[] points)
    {
        double totalDeviation = 0;
        for (int i = 0; i < 4; i++)
            totalDeviation += Math.Abs(CalculateAngle(points[i], points[(i + 1) % 4], points[(i + 2) % 4]) - 90.0);

        return Math.Max(0, 1.0 - (totalDeviation / 4.0 / 60.0));
    }

    /// <summary>
    /// Calculate angle between three points in degrees
    /// </summary>
    private static double CalculateAngle(Point p1, Point p2, Point p3)
    {
        double angle1 = Math.Atan2(p1.Y - p2.Y, p1.X - p2.X);
        double angle2 = Math.Atan2(p3.Y - p2.Y, p3.X - p2.X);
        double angleDiff = Math.Abs(angle1 - angle2) * 180.0 / Math.PI;
        return angleDiff > 180 ? 360 - angleDiff : angleDiff;
    }

    #endregion

    #region Refinement

    /// <summary>
    /// Refits each side to the strongest consistent edge near it at full resolution and moves the
    /// corners to where the refitted sides meet. Keeps the original corners if any side cannot be
    /// trusted to have found the same edge.
    /// </summary>
    /// <remarks>
    /// A corner is where the straight sides meet, not the tip of a curled or rounded corner: that is
    /// the point perspective correction needs, since it maps straight lines to straight lines.
    /// </remarks>
    private static Point[] Refine(Point[] corners, FullImage full, double reach)
    {
        var sides = new Line[4];
        for (int i = 0; i < 4; i++)
        {
            Point a = corners[i], b = corners[(i + 1) % 4];
            Vector direction = b - a;
            if (direction.Length < 1)
                return corners;
            direction.Normalize();
            sides[i] = (full.OnBorder(a, b) ? null : FitSide(a, b, full, reach)) ?? new Line(a, direction);
        }

        Point[] refined = new Point[4];
        for (int i = 0; i < 4; i++)
        {
            Line before = sides[(i + 3) % 4], after = sides[i];
            if (!TryIntersect(before.Origin, before.Origin + before.Direction, after.Origin, after.Origin + after.Direction,
                    out refined[i], out _, out _)
                || (refined[i] - corners[i]).Length > 2 * reach
                || !full.Reach.Contains(refined[i]))
                return corners;
        }

        return IsConvex(refined) ? refined : corners;
    }

    private static Line? FitSide(Point a, Point b, FullImage full, double reach)
    {
        Vector along = b - a;
        double length = along.Length;
        if (length < 8)
            return null;
        along /= length;
        Vector normal = new(-along.Y, along.X);

        int radius = (int)Math.Ceiling(reach);
        int samples = Math.Clamp((int)(length / 4), 12, 200);
        double[] profile = new double[2 * radius + 1];
        var rises = new (Point Point, double Offset, double Step)[samples];
        var falls = new (Point Point, double Offset, double Step)[samples];
        double riseTotal = 0, fallTotal = 0;

        // Ends are left out by twice the search distance; nearer a corner the search would find the
        // neighbouring side. Points on a rounded or curled corner fall away as outliers below.
        double margin = Math.Clamp(2 * reach / length, 0.03, 0.25);
        for (int i = 0; i < samples; i++)
        {
            Point p = a + along * (length * (margin + ((1 - (2 * margin)) * (i + 0.5) / samples)));
            for (int o = -radius; o <= radius; o++)
                profile[o + radius] = full.Sample(p + normal * (o + 1)) - full.Sample(p + normal * (o - 1));

            rises[i] = Peak(profile, radius, +1);
            falls[i] = Peak(profile, radius, -1);
            rises[i].Point = p;
            falls[i].Point = p;
            riseTotal += rises[i].Step;
            fallTotal += falls[i].Step;
        }

        // A page edge keeps one polarity (lighter on one side) along its length.
        var chosen = riseTotal >= fallTotal ? rises : falls;
        List<Point> hits = [];
        foreach (var hit in chosen)
        {
            if (hit.Step >= 6)
                hits.Add(hit.Point + normal * hit.Offset);
        }

        return RobustLine(hits, Math.Max(1.0, reach / 4), Math.Max(8, (int)(0.35 * samples)));
    }

    /// <summary>
    /// A line through the points that drops stragglers over three rounds, the tolerance tightening
    /// each round; null when fewer than <paramref name="minimum"/> points remain.
    /// </summary>
    private static Line? RobustLine(List<Point> points, double tolerance, int minimum)
    {
        for (int round = 0; round < 3 && points.Count >= minimum; round++)
        {
            Line line = FitLine(points);
            List<Point> inliers = [.. points.Where(p => Math.Abs(Cross(line.Direction, p - line.Origin)) <= tolerance * (3 - round))];
            if (inliers.Count == points.Count && round > 0)
                return line;
            points = inliers;
        }

        return points.Count >= minimum ? FitLine(points) : null;
    }

    private static (Point Point, double Offset, double Step) Peak(double[] profile, int radius, int sign)
    {
        int best = 0;
        for (int i = 1; i < profile.Length; i++)
        {
            if (sign * profile[i] > sign * profile[best])
                best = i;
        }

        double offset = best - radius;
        if (best > 0 && best < profile.Length - 1)
        {
            double left = sign * profile[best - 1], centre = sign * profile[best], rightValue = sign * profile[best + 1];
            double curvature = left - 2 * centre + rightValue;
            if (curvature < 0)
                offset += 0.5 * (left - rightValue) / curvature;
        }

        return (default, offset, sign * profile[best]);
    }

    private static Line FitLine(List<Point> points)
    {
        double meanX = points.Average(p => p.X), meanY = points.Average(p => p.Y);
        double xx = 0, xy = 0, yy = 0;
        foreach (Point p in points)
        {
            double dx = p.X - meanX, dy = p.Y - meanY;
            xx += dx * dx;
            xy += dx * dy;
            yy += dy * dy;
        }

        double angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
        return new Line(new Point(meanX, meanY), new Vector(Math.Cos(angle), Math.Sin(angle)));
    }

    private readonly record struct Line(Point Origin, Vector Direction);

    #endregion

    #region Geometry

    /// <summary>
    /// Clockwise on screen from the corner nearest the top-left. Sorting by angle around the centre
    /// keeps the outline's order, where labelling by x+y and x−y extremes gives two corners the same
    /// role for a shape turned near 45° and draws a bow tie.
    /// </summary>
    internal static Point[] OrderPoints(Point[] points)
    {
        double centreX = points.Average(p => p.X), centreY = points.Average(p => p.Y);
        Point[] ring = [.. points.OrderBy(p => Math.Atan2(p.Y - centreY, p.X - centreX))];

        int start = 0;
        for (int i = 1; i < ring.Length; i++)
        {
            if (ring[i].X + ring[i].Y < ring[start].X + ring[start].Y)
                start = i;
        }

        return [.. ring.Skip(start), .. ring.Take(start)];
    }

    /// <summary>
    /// Check if quadrilateral is convex
    /// </summary>
    private static bool IsConvex(Point[] points)
    {
        if (points.Length != 4)
            return false;

        // Check cross products to ensure all turns are in the same direction
        bool? firstSign = null;
        for (int i = 0; i < 4; i++)
        {
            double cross = Cross(points[(i + 1) % 4] - points[i], points[(i + 2) % 4] - points[i]);
            if (Math.Abs(cross) < 1e-9)
                return false;

            bool currentSign = cross > 0;
            if (firstSign == null)
                firstSign = currentSign;
            else if (firstSign != currentSign)
                return false;
        }

        return true;
    }

    private static double PolygonArea(Point[] points)
    {
        double twice = 0;
        for (int i = 0; i < points.Length; i++)
            twice += Cross((Vector)points[i], (Vector)points[(i + 1) % points.Length]);
        return Math.Abs(twice) / 2;
    }

    private static double TriangleArea(Point a, Point b, Point c) => Math.Abs(Cross(b - a, c - a)) / 2;

    private static double Cross(Vector a, Vector b) => (a.X * b.Y) - (a.Y * b.X);

    /// <summary>
    /// Where line p1→p2 meets line p3→p4. <paramref name="along"/> is the position on p1→p2 (1 at
    /// p2) and <paramref name="back"/> the position on p3→p4 (0 at p3).
    /// </summary>
    private static bool TryIntersect(Point p1, Point p2, Point p3, Point p4, out Point meet, out double along, out double back)
    {
        Vector r = p2 - p1, s = p4 - p3;
        double denominator = Cross(r, s);
        meet = default;
        along = back = 0;
        if (Math.Abs(denominator) <= 1e-6 * r.Length * s.Length)
            return false;

        Vector q = p3 - p1;
        along = Cross(q, s) / denominator;
        back = Cross(q, r) / denominator;
        meet = p1 + (along * r);
        return true;
    }

    private static double AcuteAngle(Vector a, Vector b) =>
        Math.Acos(Math.Min(1, Math.Abs((a.X * b.X) + (a.Y * b.Y)))) * 180 / Math.PI;

    /// <summary>
    /// The largest distance between matching corners, taking whichever corner of
    /// <paramref name="second"/> lines up with the first corner of <paramref name="first"/>.
    /// </summary>
    private static double CornerDistance(Point[] first, Point[] second)
    {
        double best = double.MaxValue;
        for (int shift = 0; shift < 4; shift++)
        {
            double worst = 0;
            for (int i = 0; i < 4; i++)
                worst = Math.Max(worst, (first[i] - second[(i + shift) % 4]).Length);
            best = Math.Min(best, worst);
        }

        return best;
    }

    private static bool OnBorder(Point a, Point b, double right, double bottom, double tolerance) =>
        (a.X <= tolerance && b.X <= tolerance) || (a.Y <= tolerance && b.Y <= tolerance)
        || (a.X >= right - tolerance && b.X >= right - tolerance) || (a.Y >= bottom - tolerance && b.Y >= bottom - tolerance);

    private static Rect ReachOf(int width, int height)
    {
        double margin = OffFrameFraction * Math.Min(width, height);
        return new Rect(-margin, -margin, width - 1 + (2 * margin), height - 1 + (2 * margin));
    }

    private static int OddAtLeast(double value, int minimum)
    {
        int size = Math.Max(minimum, (int)Math.Round(value));
        return size % 2 == 0 ? size + 1 : size;
    }

    #endregion

    /// <summary>
    /// Scale detected quadrilateral points to fit display dimensions
    /// </summary>
    /// <param name="quad">Detected quadrilateral with coordinates in original image space</param>
    /// <param name="originalWidth">Width of the original image</param>
    /// <param name="originalHeight">Height of the original image</param>
    /// <param name="displayWidth">Width of the display area</param>
    /// <param name="displayHeight">Height of the display area</param>
    /// <returns>New quadrilateral with scaled coordinates</returns>
    public static DetectedQuadrilateral ScaleToDisplay(DetectedQuadrilateral quad, double originalWidth, double originalHeight, double displayWidth, double displayHeight)
    {
        double scaleX = displayWidth / originalWidth;
        double scaleY = displayHeight / originalHeight;

        Point[] scaledPoints =
        [
            new(quad.TopLeft.X * scaleX, quad.TopLeft.Y * scaleY),
            new(quad.TopRight.X * scaleX, quad.TopRight.Y * scaleY),
            new(quad.BottomRight.X * scaleX, quad.BottomRight.Y * scaleY),
            new(quad.BottomLeft.X * scaleX, quad.BottomLeft.Y * scaleY)
        ];

        return new DetectedQuadrilateral(scaledPoints, quad.Area * scaleX * scaleY, quad.Confidence);
    }

    #region Working state

    private sealed class Candidate(Point[] corners, int pass, double area)
    {
        public Point[] Corners { get; } = corners;
        public int Pass { get; } = pass;
        public double Area { get; } = area;
        public HashSet<int> Passes { get; } = [];
        public double MeanSupport { get; private set; }
        public double MinSupport { get; private set; }
        public double EdgeScore { get; private set; }
        public double Confidence { get; set; }
        private bool scored;

        /// <summary>
        /// Measures how much of each side runs along an edge in the photo. The weakest side counts
        /// as much as the average, so three good sides and one through empty desk rank low. With
        /// <paramref name="giveUpBelow"/>, stops at the first side weaker than that and scores zero.
        /// </summary>
        public Candidate Score(WorkingImage work, double giveUpBelow = 0)
        {
            if (scored)
                return this;

            scored = true;
            double total = 0, weakest = 1;
            for (int i = 0; i < 4; i++)
            {
                Point a = Corners[i], b = Corners[(i + 1) % 4];
                double support = work.OnBorder(a, b) ? BorderSideSupport : work.Planes.Max(p => p.Support(a, b));
                if (support < giveUpBelow)
                    return this;

                total += support;
                weakest = Math.Min(weakest, support);
            }

            MeanSupport = total / 4;
            MinSupport = weakest;
            EdgeScore = (0.5 * MeanSupport) + (0.5 * MinSupport);
            return this;
        }
    }

    private sealed class LineGroup
    {
        public LineGroup(Point start, Point end)
        {
            Origin = start + ((end - start) / 2);
            Direction = end - start;
            Weight = Direction.Length;
            Direction.Normalize();
        }

        public Point Origin { get; }
        public Vector Direction { get; }
        public double Weight { get; set; }

        public bool Accepts(Point start, Point end, double tolerance) =>
            AcuteAngle(Direction, end - start) <= 2 && DistanceTo(start) <= tolerance && DistanceTo(end) <= tolerance;

        public double DistanceTo(Point point) => Math.Abs(Cross(Direction, point - Origin));

        public bool TryMeet(LineGroup other, out Point meet) =>
            TryIntersect(Origin, Origin + Direction, other.Origin, other.Origin + other.Direction, out meet, out _, out _);
    }

    private sealed class WorkingImage : IDisposable
    {
        public WorkingImage(Mat color)
        {
            Width = color.Width;
            Height = color.Height;
            ShortSide = Math.Min(Width, Height);
            BorderTolerance = Math.Max(2, 0.01 * ShortSide);
            Reach = ReachOf(Width, Height);
            LocalBlock = OddAtLeast(ShortSide / 8.0, 3);
            int closeSize = OddAtLeast(ShortSide / 150.0, 3);
            CloseKernel = CvInvoke.GetStructuringElement(MorphShapes.Rectangle, new DrawingSize(closeSize, closeSize), Anchor);

            // Large enough to wipe out print and wood grain at this scale, small enough to keep a corner.
            // Larger is markedly slower and finds no more.
            int medianSize = Math.Min(OddAtLeast(ShortSide / 80.0, 3), 9);

            using Mat gray = new();
            CvInvoke.CvtColor(color, gray, ColorConversion.Bgr2Gray);

            // Saturation separates a white page from a desk of the same brightness but some colour.
            using Mat hsv = new();
            CvInvoke.CvtColor(color, hsv, ColorConversion.Bgr2Hsv);
            using Mat saturation = new();
            CvInvoke.ExtractChannel(hsv, saturation, 1);

            Plane? brightness = null, colour = null;
            Parallel.Invoke(
                () => brightness = new Plane(gray, medianSize, isBrightness: true),
                () => colour = new Plane(saturation, medianSize, isBrightness: false));
            Planes.Add(brightness!);

            double minimum = 0, maximum = 0;
            DrawingPoint minimumAt = default, maximumAt = default;
            CvInvoke.MinMaxLoc(colour!.Median, ref minimum, ref maximum, ref minimumAt, ref maximumAt);
            if (maximum >= 40)
                Planes.Add(colour);
            else
                colour.Dispose();
        }

        public int Width { get; }
        public int Height { get; }
        public double ShortSide { get; }
        public double BorderTolerance { get; }

        /// <summary>Where a corner may be: the image and a margin around it.</summary>
        public Rect Reach { get; }
        public int LocalBlock { get; }
        public Mat CloseKernel { get; }
        public List<Plane> Planes { get; } = [];

        public bool OnBorder(Point a, Point b) =>
            QuadrilateralDetector.OnBorder(a, b, Width - 1, Height - 1, BorderTolerance);

        public void Dispose()
        {
            CloseKernel.Dispose();
            foreach (Plane plane in Planes)
                plane.Dispose();
        }
    }

    private sealed class Plane : IDisposable
    {
        private const int SearchRadius = 2;
        private readonly byte[] pixels;
        private readonly int width;
        private readonly int height;
        private readonly double stepThreshold;

        public Plane(Mat source, int medianSize, bool isBrightness)
        {
            IsBrightness = isBrightness;
            width = source.Width;
            height = source.Height;
            Smooth = new Mat();
            CvInvoke.GaussianBlur(source, Smooth, new DrawingSize(5, 5), 0);
            Median = new Mat();
            CvInvoke.MedianBlur(source, Median, medianSize);
            pixels = new byte[width * height];
            Smooth.CopyTo(pixels);
            stepThreshold = EstimateStepThreshold();
        }

        public bool IsBrightness { get; }
        public Mat Smooth { get; }
        public Mat Median { get; }

        /// <summary>
        /// The fraction of a side, ends and any part outside the photo excepted, with a step across
        /// it. A step must clearly outweigh any step the other way and keep one polarity along the
        /// side: texture steps both ways and does not add up to an edge.
        /// </summary>
        public double Support(Point a, Point b)
        {
            Vector along = b - a;
            double length = along.Length;
            if (length < 4)
                return 0;
            along /= length;
            Vector normal = new(-along.Y, along.X);

            int samples = Math.Clamp((int)(length / 3), 8, 120);
            int inside = 0, rising = 0, falling = 0;
            double margin = SearchRadius + 1;
            for (int i = 0; i < samples; i++)
            {
                Point p = a + along * (length * (0.1 + 0.8 * (i + 0.5) / samples));
                if (p.X < margin || p.Y < margin || p.X > width - 1 - margin || p.Y > height - 1 - margin)
                    continue;

                inside++;
                double up = 0, down = 0;
                for (int o = -SearchRadius; o <= SearchRadius; o++)
                {
                    Point centre = p + normal * o;
                    double step = At(centre + normal) - At(centre - normal);
                    up = Math.Max(up, step);
                    down = Math.Max(down, -step);
                }

                if (up >= stepThreshold && up >= 1.5 * down)
                    rising++;
                else if (down >= stepThreshold && down >= 1.5 * up)
                    falling++;
            }

            // Too little of the side is in view to judge it.
            if (inside < Math.Max(4, samples / 4))
                return 0;

            return Math.Max(rising, falling) / (double)inside;
        }

        private double At(Point p)
        {
            int x = Math.Clamp((int)Math.Round(p.X), 0, width - 1);
            int y = Math.Clamp((int)Math.Round(p.Y), 0, height - 1);
            return pixels[(y * width) + x];
        }

        /// <summary>
        /// A step counts as an edge when it clearly exceeds the image's own pixel-to-pixel variation,
        /// so a faint page edge counts on a clean photo and grain does not on a textured one. Both
        /// directions are measured, since grain usually runs one way, and a high percentile is used
        /// because a page can fill most of a photo while the texture is all around it.
        /// </summary>
        private double EstimateStepThreshold()
        {
            int[] histogram = new int[256];
            int count = 0;
            for (int y = 1; y < height - 1; y += 2)
            {
                int row = y * width;
                for (int x = 1; x < width - 1; x += 2)
                {
                    int across = Math.Abs(pixels[row + x + 1] - pixels[row + x - 1]);
                    int down = Math.Abs(pixels[row + width + x] - pixels[row - width + x]);
                    histogram[Math.Max(across, down)]++;
                    count++;
                }
            }

            int level = 0;
            for (int seen = 0; level < 255; level++)
            {
                seen += histogram[level];
                if (seen >= 0.7 * count)
                    break;
            }

            return Math.Clamp((2.0 * level) + 4, 5, 40);
        }

        public void Dispose()
        {
            Smooth.Dispose();
            Median.Dispose();
        }
    }

    /// <summary>
    /// The full-resolution brightness, lightly smoothed, for refitting sides.
    /// </summary>
    private sealed class FullImage : IDisposable
    {
        private readonly byte[] pixels;

        public FullImage(Mat color)
        {
            Width = color.Width;
            Height = color.Height;
            using Mat gray = new();
            CvInvoke.CvtColor(color, gray, ColorConversion.Bgr2Gray);
            CvInvoke.GaussianBlur(gray, gray, new DrawingSize(5, 5), 0);
            pixels = new byte[Width * Height];
            gray.CopyTo(pixels);
            BorderTolerance = Math.Max(2, 0.01 * Math.Min(Width, Height));
            Reach = ReachOf(Width, Height);
        }

        public int Width { get; }
        public int Height { get; }
        public double BorderTolerance { get; }
        public Rect Reach { get; }

        public bool OnBorder(Point a, Point b) =>
            QuadrilateralDetector.OnBorder(a, b, Width - 1, Height - 1, BorderTolerance);

        /// <summary>Bilinear sample, clamped to the image.</summary>
        public double Sample(Point p)
        {
            double x = Math.Clamp(p.X, 0, Width - 1), y = Math.Clamp(p.Y, 0, Height - 1);
            int x0 = Math.Min((int)x, Width - 2 < 0 ? 0 : Width - 2), y0 = Math.Min((int)y, Height - 2 < 0 ? 0 : Height - 2);
            int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
            double fx = x - x0, fy = y - y0;
            double top = pixels[(y0 * Width) + x0] * (1 - fx) + pixels[(y0 * Width) + x1] * fx;
            double bottom = pixels[(y1 * Width) + x0] * (1 - fx) + pixels[(y1 * Width) + x1] * fx;
            return top * (1 - fy) + bottom * fy;
        }

        public void Dispose()
        {
        }
    }

    #endregion
}
