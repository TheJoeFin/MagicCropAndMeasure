using System.Globalization;

namespace MagickCrop.Models;

/// <summary>Where a size is listed in the ratio picker.</summary>
public enum AspectRatioGroup
{
    Documents,
    PhotoPrints,
    Whiteboards,
    Cards,
    RatiosAndScreens,
}

/// <summary>A size's name and landscape dimensions in one measuring system. Without units it is only a ratio.</summary>
public sealed record AspectRatioSize(string Title, double Width, double Height, string? Units);

/// <summary>
/// One standard size, listed once with both orientations. The two IDs are the persisted
/// <see cref="AspectRatioItem.Id"/>s, so saved defaults keep resolving.
/// </summary>
public sealed record AspectRatioFamily
{
    public required string Key { get; init; }

    public required AspectRatioGroup Group { get; init; }

    public required string PortraitId { get; init; }

    public required string LandscapeId { get; init; }

    /// <summary>The size where the region uses US Letter, and everywhere when there is no <see cref="Metric"/> version.</summary>
    public required AspectRatioSize Size { get; init; }

    /// <summary>
    /// The size listed in other regions: the same product in metric units, or the local product that
    /// takes its place, such as a 120 × 180 cm board for a 4 × 6 ft one.
    /// </summary>
    public AspectRatioSize? Metric { get; init; }

    /// <summary>A size with no counterpart worth listing outside Letter regions.</summary>
    public bool LetterRegionsOnly { get; init; }

    /// <summary>Whether <see cref="AspectRatioItem.GetStandardAspectRatios"/> writes out its items by hand.</summary>
    internal bool Predefined { get; init; }

    public bool HasOrientation => PortraitId != LandscapeId;

    public AspectRatioSize SizeFor(bool regionUsesLetter) => regionUsesLetter ? Size : Metric ?? Size;

    public string TitleFor(bool regionUsesLetter) => SizeFor(regionUsesLetter).Title;

    public bool IsListed(bool regionUsesLetter) => regionUsesLetter || !LetterRegionsOnly;
}

public static class AspectRatioCatalog
{
    public const string OriginalId = "original";

    public static IReadOnlyList<AspectRatioFamily> Families { get; } =
    [
        Predefined("letter", AspectRatioGroup.Documents, "letter-portrait", "letter-landscape", new("US Letter", 11, 8.5, "in")),
        Sized("legal", AspectRatioGroup.Documents, new("US Legal", 14, 8.5, "in")),
        Sized("tabloid", AspectRatioGroup.Documents, new("Tabloid", 17, 11, "in")),
        Predefined("a4", AspectRatioGroup.Documents, "a4-portrait", "a4-landscape", new("A4", 297, 210, "mm")),
        Sized("a3", AspectRatioGroup.Documents, new("A3", 420, 297, "mm")),
        Sized("a5", AspectRatioGroup.Documents, new("A5", 210, 148, "mm")),

        Sized("print-4x6", AspectRatioGroup.PhotoPrints, new("4 × 6 print", 6, 4, "in"), new("10 × 15 print", 15, 10, "cm")),
        Sized("print-5x7", AspectRatioGroup.PhotoPrints, new("5 × 7 print", 7, 5, "in"), new("13 × 18 print", 18, 13, "cm")),
        Sized("print-8x10", AspectRatioGroup.PhotoPrints, new("8 × 10 print", 10, 8, "in"), new("20 × 25 print", 25, 20, "cm")),
        Sized("print-3.5x5", AspectRatioGroup.PhotoPrints, new("3.5 × 5 print", 5, 3.5, "in"), new("9 × 13 print", 13, 9, "cm")),
        Sized("print-wallet", AspectRatioGroup.PhotoPrints, new("Wallet print", 3.5, 2.5, "in"), new("Wallet print", 9, 6, "cm")),
        // Instant film is measured to the edge of the card, border included.
        Sized("instax-mini", AspectRatioGroup.PhotoPrints, new("Instax Mini", 3.39, 2.13, "in"), new("Instax Mini", 86, 54, "mm")),
        Sized("instax-square", AspectRatioGroup.PhotoPrints, new("Instax Square", 3.39, 2.83, "in"), new("Instax Square", 86, 72, "mm")),
        Sized("instax-wide", AspectRatioGroup.PhotoPrints, new("Instax Wide", 4.25, 3.39, "in"), new("Instax Wide", 108, 86, "mm")),
        Sized("polaroid", AspectRatioGroup.PhotoPrints, new("Polaroid", 4.21, 3.46, "in"), new("Polaroid", 107, 88, "mm")),

        Sized("board-2x3", AspectRatioGroup.Whiteboards, new("2 × 3 ft board", 3, 2, "ft"), new("60 × 90 cm board", 90, 60, "cm")),
        Sized("board-3x4", AspectRatioGroup.Whiteboards, new("3 × 4 ft board", 4, 3, "ft"), new("90 × 120 cm board", 120, 90, "cm")),
        Sized("board-4x6", AspectRatioGroup.Whiteboards, new("4 × 6 ft board", 6, 4, "ft"), new("120 × 180 cm board", 180, 120, "cm")),
        Sized("board-4x8", AspectRatioGroup.Whiteboards, new("4 × 8 ft board", 8, 4, "ft"), new("120 × 240 cm board", 240, 120, "cm")),
        Sized("flip-chart", AspectRatioGroup.Whiteboards, new("Flip chart pad", 34, 27, "in"), new("Flip chart pad", 98, 65, "cm")),

        // ISO/IEC 7810 ID-1, the size of bank cards and most ID cards.
        Sized("id-card", AspectRatioGroup.Cards, new("Credit or ID card", 3.37, 2.125, "in"), new("Credit or ID card", 85.6, 53.98, "mm")),
        Sized("business-card", AspectRatioGroup.Cards, new("Business card", 3.5, 2, "in"), new("Business card", 85, 55, "mm")),
        Sized("index-3x5", AspectRatioGroup.Cards, new("3 × 5 index card", 5, 3, "in"), new("A7 index card", 105, 74, "mm")),
        Sized("index-4x6", AspectRatioGroup.Cards, new("4 × 6 index card", 6, 4, "in"), new("A6 index card", 148, 105, "mm")),
        Sized("index-5x8", AspectRatioGroup.Cards, new("5 × 8 index card", 8, 5, "in")) with { LetterRegionsOnly = true },
        Predefined("us-bill", AspectRatioGroup.Cards, "us-bill-portrait", "us-bill-landscape", new("US dollar bill", 6.14, 2.61, "in")),

        Predefined("square", AspectRatioGroup.RatiosAndScreens, "square", "square", new("Square", 1, 1, null)),
        Predefined("photo-3x2", AspectRatioGroup.RatiosAndScreens, "photo-portrait-2x3", "photo-landscape-3x2", new("35 mm photo", 3, 2, null)),
        Predefined("classic-4x3", AspectRatioGroup.RatiosAndScreens, "classic-portrait-3x4", "classic-landscape-4x3", new("Phone photo", 4, 3, null)),
        Predefined("widescreen-16x9", AspectRatioGroup.RatiosAndScreens, "widescreen-portrait-9x16", "widescreen-landscape-16x9", new("Widescreen", 16, 9, null)),
        Sized("screen-16x10", AspectRatioGroup.RatiosAndScreens, new("Laptop screen", 16, 10, null)),
        Predefined(OriginalId, AspectRatioGroup.RatiosAndScreens, OriginalId, OriginalId, new("Original image", 0, 0, null)),
    ];

    // Regions that use US Letter rather than ISO A-series paper.
    private static readonly HashSet<string> LetterRegions =
        new(["US", "CA", "MX", "PH", "CL", "CO", "VE", "CR", "GT", "DO", "PA", "PR", "SV", "NI", "BZ"],
            StringComparer.OrdinalIgnoreCase);

    private static AspectRatioFamily Predefined(
        string key, AspectRatioGroup group, string portraitId, string landscapeId, AspectRatioSize size) => new()
        {
            Key = key,
            Group = group,
            PortraitId = portraitId,
            LandscapeId = landscapeId,
            Size = size,
            Predefined = true,
        };

    private static AspectRatioFamily Sized(string key, AspectRatioGroup group, AspectRatioSize size, AspectRatioSize? metric = null) => new()
    {
        Key = key,
        Group = group,
        PortraitId = $"{key}-portrait",
        LandscapeId = $"{key}-landscape",
        Size = size,
        Metric = metric,
    };

    /// <summary>Both orientations of each size not written out by hand, as the region lists it.</summary>
    internal static IEnumerable<AspectRatioItem> CreateItems(bool regionUsesLetter)
    {
        foreach (AspectRatioFamily family in Families.Where(family => !family.Predefined && family.IsListed(regionUsesLetter)))
        {
            AspectRatioSize size = family.SizeFor(regionUsesLetter);
            foreach (bool portrait in new[] { true, false })
            {
                double width = portrait ? size.Height : size.Width;
                double height = portrait ? size.Width : size.Height;
                yield return new AspectRatioItem
                {
                    Id = portrait ? family.PortraitId : family.LandscapeId,
                    Name = size.Title,
                    Text = $"{size.Title}, {(portrait ? "portrait" : "landscape")}",
                    ToolTip = $"{Format(width)} wide by {Format(height)} high {size.Units}".TrimEnd(),
                    Symbol = family.Group switch
                    {
                        AspectRatioGroup.Documents => "Document24",
                        AspectRatioGroup.Whiteboards => "Whiteboard24",
                        AspectRatioGroup.Cards => "ContactCard24",
                        _ => "Image24",
                    },
                    RatioValue = height / width,
                    AspectRatioEnum = AspectRatio.Preset,
                    RealWorldWidth = size.Units is null ? null : width,
                    RealWorldHeight = size.Units is null ? null : height,
                    RealWorldUnits = size.Units,
                };
            }
        }
    }

    public static AspectRatioFamily? FamilyOf(string? id) =>
        id is null ? null : Families.FirstOrDefault(family => family.PortraitId == id || family.LandscapeId == id);

    /// <summary>The same key for both orientations of a standard size; a saved ratio is its own family.</summary>
    public static string FamilyKey(string id) => FamilyOf(id)?.Key ?? id;

    public static bool RegionUsesLetter(string? twoLetterRegion) =>
        twoLetterRegion is not null && LetterRegions.Contains(twoLetterRegion);

    public static bool CurrentRegionUsesLetter()
    {
        try
        {
            return RegionUsesLetter(RegionInfo.CurrentRegion.TwoLetterISORegionName);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The paper size used where the user lives.</summary>
    public static string RegionalPaperKey(bool regionUsesLetter) => regionUsesLetter ? "letter" : "a4";

    /// <summary>Whether a height-over-width ratio is far enough from square to have an orientation.</summary>
    public static bool HasOrientation(double heightOverWidth) =>
        double.IsFinite(heightOverWidth) && heightOverWidth > 0 && Math.Abs(Math.Log(heightOverWidth)) > 0.01;

    /// <summary>
    /// True for portrait and false for landscape, or null within about 8% of square, where a measured
    /// outline is too close to call.
    /// </summary>
    public static bool? ClearOrientation(double? heightOverWidth) =>
        heightOverWidth is double ratio && double.IsFinite(ratio) && ratio > 0 && Math.Abs(Math.Log(ratio)) > 0.08
            ? ratio > 1
            : null;

    /// <summary>
    /// The item turned to the requested orientation. Standard sizes switch to their stored sibling so the
    /// ID stays one that resolves; saved and custom ratios keep their ID with the dimensions swapped.
    /// </summary>
    public static AspectRatioItem Oriented(AspectRatioItem item, bool portrait, IEnumerable<AspectRatioItem> standardRatios)
    {
        if (item.AspectRatioEnum == AspectRatio.Original || !HasOrientation(item.RatioValue)
            || (item.RatioValue > 1) == portrait)
            return item;

        if (FamilyOf(item.Id) is { HasOrientation: true } family)
        {
            string id = portrait ? family.PortraitId : family.LandscapeId;
            if (standardRatios.FirstOrDefault(ratio => ratio.Id == id) is { } sibling)
                return sibling with { };
        }

        return Rotated(item);
    }

    private static AspectRatioItem Rotated(AspectRatioItem item)
    {
        double? width = item.RealWorldHeight;
        double? height = item.RealWorldWidth;
        string toolTip = width is double w && height is double h
            ? $"{Format(w)} wide by {Format(h)} high {item.RealWorldUnits}".TrimEnd()
            : item.ToolTip;
        if (width is null && TryParseWideByHigh(item.ToolTip, out string wide, out string high))
            toolTip = $"{high} wide by {wide} high";

        return item with
        {
            RatioValue = 1 / item.RatioValue,
            RealWorldWidth = width,
            RealWorldHeight = height,
            ToolTip = toolTip,
        };
    }

    /// <summary>Short dimensions for a list row or caption, such as "8.5 × 11 in" or "3:2".</summary>
    public static string Dimensions(AspectRatioItem item)
    {
        if (item.RealWorldWidth is double width && item.RealWorldHeight is double height)
            return $"{Format(width)} × {Format(height)} {item.RealWorldUnits}".TrimEnd();

        if (FamilyOf(item.Id)?.Size is { Units: null, Width: > 0 } size)
        {
            bool portrait = item.RatioValue > 1;
            double w = portrait ? size.Height : size.Width;
            double h = portrait ? size.Width : size.Height;
            return $"{Format(w)}:{Format(h)}";
        }

        if (TryParseWideByHigh(item.ToolTip, out string wide, out string high))
            return $"{wide}:{high}";

        return Ratio(item.RatioValue);
    }

    /// <summary>A height-over-width ratio written width first, such as "1 : 1.29".</summary>
    public static string Ratio(double heightOverWidth) =>
        heightOverWidth >= 1
            ? $"1 : {heightOverWidth.ToString("0.##", CultureInfo.CurrentCulture)}"
            : $"{(1 / heightOverWidth).ToString("0.##", CultureInfo.CurrentCulture)} : 1";

    private static string Format(double value) => value.ToString("0.###", CultureInfo.CurrentCulture);

    private static bool TryParseWideByHigh(string text, out string wide, out string high)
    {
        wide = high = string.Empty;
        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 || parts[1] != "wide" || parts[2] != "by" || parts[4] != "high")
            return false;
        wide = parts[0];
        high = parts[3];
        return true;
    }
}
