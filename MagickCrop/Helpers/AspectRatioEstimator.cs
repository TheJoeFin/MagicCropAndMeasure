using MagickCrop.Models;
using System.Windows;

namespace MagickCrop.Helpers;

/// <summary>
/// Estimates the real shape of a rectangle photographed at an angle from its four image corners, and
/// picks the listed size it most likely is.
/// </summary>
public static class AspectRatioEstimator
{
    // Plausible focal lengths as a multiple of the image's longer side: from an ultra-wide phone lens to a
    // long zoom. The focal length is solved from the two vanishing points of the outline's sides. When a
    // pair of sides is parallel in the photo (tilted one way only, or seen straight on) there is no such
    // point and the solve returns noise, so a phone's main camera, about 26 mm equivalent, is assumed.
    private const double MinFocal = 0.3;
    private const double MaxFocal = 4;
    private const double TypicalFocal = 0.8;

    /// <summary>How far, as a log ratio, a listed size may be from the estimate and still be suggested (about 8%).</summary>
    public const double MatchTolerance = 0.08;

    // Corners placed by hand put the estimate within a few percent, which cannot tell US Letter from 4:3 or,
    // near the midpoint, from A4. A familiar size therefore wins unless another is clearly closer: by more
    // than this many log units.
    /// <summary>Preference for a size the user picked recently or keeps as the default.</summary>
    public const double RecentPreference = 0.06;

    /// <summary>Preference for the paper size of the user's region.</summary>
    public const double RegionalPaperPreference = 0.04;

    /// <summary>Preference for another size of a kind the user has used, such as a 4 × 6 print after a 5 × 7.</summary>
    public const double UsedKindPreference = 0.02;

    /// <summary>
    /// Handicap for a physical size the user has not used. With cropping on, a size also sets the measurement
    /// scale, so between equally close shapes a plain ratio, which sets none, is the safer guess.
    /// </summary>
    public const double UnfamiliarSizePenalty = 0.01;

    private const double TieMargin = 0.002;

    /// <summary>
    /// The height over width of the rectangle whose image corners are given, in the order top-left,
    /// top-right, bottom-right, bottom-left. Uses the single-view method of Zhang and He ("Whiteboard
    /// scanning and image enhancement", 2007), assuming square pixels and the lens centre at the middle of
    /// <paramref name="imageSize"/>. Null when the corners do not outline a convex region.
    /// </summary>
    public static double? EstimateHeightOverWidth(IReadOnlyList<Point> corners, Size imageSize)
    {
        if (corners is not { Count: 4 } || imageSize.Width <= 0 || imageSize.Height <= 0
            || corners.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y))
            || !ConstructionSolver.IsConvexRing(corners))
            return null;

        // Normalized so the lens centre is the origin and the longer side is 1, which keeps the solve well
        // conditioned and makes the focal-length bounds independent of resolution.
        double scale = Math.Max(imageSize.Width, imageSize.Height);
        if (GeometryMathHelper.PolygonArea(corners) < scale * scale * 1e-6)
            return null;

        Vector3 Normalize(Point point) => new(
            (point.X - (imageSize.Width / 2)) / scale,
            (point.Y - (imageSize.Height / 2)) / scale,
            1);

        Vector3 m1 = Normalize(corners[0]); // top-left
        Vector3 m2 = Normalize(corners[1]); // top-right
        Vector3 m3 = Normalize(corners[3]); // bottom-left
        Vector3 m4 = Normalize(corners[2]); // bottom-right

        double k2 = Dot(Cross(m1, m4), m3) / Dot(Cross(m2, m4), m3);
        double k3 = Dot(Cross(m1, m4), m2) / Dot(Cross(m3, m4), m2);
        if (!double.IsFinite(k2) || !double.IsFinite(k3) || k2 <= 0 || k3 <= 0)
            return null;

        // Image-space directions of the top and left edges, up to the unknown focal length.
        Vector3 n2 = (k2 * m2) - m1;
        Vector3 n3 = (k3 * m3) - m1;

        double planar2 = (n2.X * n2.X) + (n2.Y * n2.Y);
        double planar3 = (n3.X * n3.X) + (n3.Y * n3.Y);

        // Each n is the direction to a vanishing point; a small Z puts that point far off, with the sides
        // close to parallel. Beyond about 20 image widths the focal length below is 0/0 rather than a solve.
        const double parallel = 0.05;
        double focal = TypicalFocal;
        if (Math.Abs(n2.Z) > parallel * Math.Sqrt(planar2) && Math.Abs(n3.Z) > parallel * Math.Sqrt(planar3))
        {
            double focalSquared = -((n2.X * n3.X) + (n2.Y * n3.Y)) / (n2.Z * n3.Z);
            if (focalSquared is >= MinFocal * MinFocal and <= MaxFocal * MaxFocal)
                focal = Math.Sqrt(focalSquared);
        }

        double widthSquared = (planar2 / (focal * focal)) + (n2.Z * n2.Z);
        double heightSquared = (planar3 / (focal * focal)) + (n3.Z * n3.Z);
        double ratio = Math.Sqrt(heightSquared / widthSquared);

        return double.IsFinite(ratio) && ratio is > 0.05 and < 20 ? ratio : null;
    }

    /// <summary>
    /// The listed size the outline most likely is, in either orientation, or null when none is close.
    /// Sizes the user picked recently, and their region's paper, are preferred over a slightly closer
    /// size: someone working in US Letter is not offered A4 for a page a few percent off. Prints, boards
    /// and cards share shapes with each other and with plain ratios, so they are only offered to someone
    /// who has used that kind of size.
    /// </summary>
    public static AspectRatioItem? SuggestMatch(
        double estimatedHeightOverWidth,
        IEnumerable<AspectRatioItem> candidates,
        IReadOnlyCollection<string> recentRatioIds,
        bool regionUsesLetter)
    {
        if (!double.IsFinite(estimatedHeightOverWidth) || estimatedHeightOverWidth <= 0)
            return null;

        HashSet<string> recentFamilies = recentRatioIds
            .Select(AspectRatioCatalog.FamilyKey)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<AspectRatioGroup> usedGroups = recentRatioIds
            .Select(id => AspectRatioCatalog.FamilyOf(id)?.Group)
            .OfType<AspectRatioGroup>()
            .ToHashSet();
        string regionalPaper = AspectRatioCatalog.RegionalPaperKey(regionUsesLetter);
        double estimate = LongOverShort(estimatedHeightOverWidth);

        AspectRatioItem? best = null;
        double bestScore = double.PositiveInfinity;
        foreach (AspectRatioItem candidate in candidates)
        {
            if (candidate.AspectRatioEnum == AspectRatio.Original
                || !double.IsFinite(candidate.RatioValue) || candidate.RatioValue <= 0)
                continue;

            AspectRatioFamily? listed = AspectRatioCatalog.FamilyOf(candidate.Id);
            if (listed is { Group: not (AspectRatioGroup.Documents or AspectRatioGroup.RatiosAndScreens) }
                && !usedGroups.Contains(listed.Group))
                continue;

            double error = Math.Abs(Math.Log(estimate / LongOverShort(candidate.RatioValue)));
            if (error > MatchTolerance)
                continue;

            string family = AspectRatioCatalog.FamilyKey(candidate.Id);
            double preference = recentFamilies.Contains(family) ? RecentPreference
                : family == regionalPaper ? RegionalPaperPreference
                : listed is not null && usedGroups.Contains(listed.Group) ? UsedKindPreference
                : listed is not null && candidate.RealWorldUnits is not null ? -UnfamiliarSizePenalty
                : 0;

            // A near tie keeps the earlier, more common size: A4 over A3, whose shape differs by 0.01%.
            double score = error - preference;
            if (score < bestScore - TieMargin)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return best;
    }

    private static double LongOverShort(double ratio) => ratio >= 1 ? ratio : 1 / ratio;

    private readonly record struct Vector3(double X, double Y, double Z)
    {
        public static Vector3 operator *(double scale, Vector3 v) => new(scale * v.X, scale * v.Y, scale * v.Z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }

    private static Vector3 Cross(Vector3 a, Vector3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
