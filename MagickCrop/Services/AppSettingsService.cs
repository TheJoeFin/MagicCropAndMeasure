using System.IO;
using System.Text.Json;
using MagickCrop.Models;

namespace MagickCrop.Services;

/// <summary>
/// Small JSON-backed store for application preferences that should survive a restart. Kept alongside
/// the recent-project data in <c>%LocalAppData%\MagickCrop</c>.
/// </summary>
public class AppSettingsService
{
    private const string SettingsFileName = "settings.json";
    private readonly string _settingsPath;

    /// <summary>Whether transform handles may be dragged past the edge of the image.</summary>
    public bool AllowHandlesOutsideImage { get; set; } = true;

    /// <summary>Whether the canvas mini map overlay is shown.</summary>
    public bool ShowMiniMap { get; set; } = true;

    /// <summary>Whether the workspace tool rail is a scrolling list of labelled tools instead of icons alone.</summary>
    public bool ShowToolLabels { get; set; } = true;

    /// <summary>The stable ID of the aspect ratio selected automatically, or <see langword="null"/> to ask each time.</summary>
    public string? DefaultAspectRatioId { get; set; }

    /// <summary>Named custom aspect ratios saved for future transforms.</summary>
    public List<AspectRatioItem> CustomAspectRatios { get; set; } = [];

    /// <summary>IDs of the output ratios chosen most recently, newest first; suggestions favour them.</summary>
    public List<string> RecentAspectRatioIds { get; set; } = [];

    private const int RecentAspectRatioLimit = 6;

    /// <summary>Records an output ratio as chosen, moving it to the front of <see cref="RecentAspectRatioIds"/>.</summary>
    public void RememberAspectRatio(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        RecentAspectRatioIds = [id, .. RecentAspectRatioIds.Where(recent => recent != id).Take(RecentAspectRatioLimit - 1)];
    }

    /// <summary>
    /// Whether perspective correction crops to the corrected outline (and calibrates from a real-world
    /// ratio). Without the crop the result keeps the stretched surroundings, which is rarely wanted.
    /// </summary>
    public bool CropAfterPerspective { get; set; } = true;

    /// <summary>The export choices last confirmed, offered again next time.</summary>
    public ExportPreferences Export { get; set; } = new();

    /// <summary>
    /// Whether the version 2 welcome is still waiting to be dismissed, or <see langword="null"/> before
    /// <see cref="DetectV1Upgrade"/> has decided.
    /// </summary>
    public bool? ShowV2Welcome { get; set; }

    /// <summary>
    /// Decides once whether this profile is upgrading from version 1, and remembers the answer. Version 1
    /// left recent projects and thumbnails but no workspace folder; a new profile has neither.
    /// </summary>
    internal void DetectV1Upgrade()
    {
        if (ShowV2Welcome is not null)
            return;

        string root = Path.GetDirectoryName(_settingsPath)!;
        bool usedVersion1 = File.Exists(Path.Combine(root, "project_index.json"))
            || Directory.Exists(Path.Combine(root, "Projects"))
            || Directory.Exists(Path.Combine(root, "Thumbnails"));
        ShowV2Welcome = usedVersion1 && !Directory.Exists(Path.Combine(root, "Workspace"));
        Save();
    }

    public AppSettingsService() : this(AppProfile.DataRoot)
    {
    }

    internal AppSettingsService(string appDataFolder)
    {
        Directory.CreateDirectory(appDataFolder);
        _settingsPath = Path.Combine(appDataFolder, SettingsFileName);

        Load();
    }

    private void Load()
    {
        if (!File.Exists(_settingsPath))
            return;

        try
        {
            SettingsDto? saved = JsonSerializer.Deserialize<SettingsDto>(File.ReadAllText(_settingsPath));
            if (saved is null)
                return;

            AllowHandlesOutsideImage = saved.AllowHandlesOutsideImage;
            ShowMiniMap = saved.ShowMiniMap;
            ShowToolLabels = saved.ShowToolLabels;
            DefaultAspectRatioId = string.IsNullOrWhiteSpace(saved.DefaultAspectRatioId)
                ? null
                : saved.DefaultAspectRatioId;
            CustomAspectRatios = saved.CustomAspectRatios?
                .Where(AspectRatioItem.IsValidCustom)
                .GroupBy(item => item.Id, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList() ?? [];
            RecentAspectRatioIds = saved.RecentAspectRatioIds?
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .Take(RecentAspectRatioLimit)
                .ToList() ?? [];
            CropAfterPerspective = saved.CropAfterPerspective;
            Export = saved.Export?.Normalized() ?? new();
            ShowV2Welcome = saved.ShowV2Welcome;
        }
        catch (Exception)
        {
            // Corrupt or unreadable settings just fall back to the defaults.
        }
    }

    public void Save()
    {
        try
        {
            SettingsDto dto = new()
            {
                AllowHandlesOutsideImage = AllowHandlesOutsideImage,
                ShowMiniMap = ShowMiniMap,
                ShowToolLabels = ShowToolLabels,
                DefaultAspectRatioId = DefaultAspectRatioId,
                CustomAspectRatios = CustomAspectRatios,
                RecentAspectRatioIds = RecentAspectRatioIds,
                CropAfterPerspective = CropAfterPerspective,
                Export = Export,
                ShowV2Welcome = ShowV2Welcome,
            };

            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(dto));
        }
        catch (Exception)
        {
            // Preferences are not worth interrupting the user over.
        }
    }

    private sealed class SettingsDto
    {
        public bool AllowHandlesOutsideImage { get; set; } = true;
        public bool ShowMiniMap { get; set; } = true;
        public bool ShowToolLabels { get; set; } = true;
        public string? DefaultAspectRatioId { get; set; }
        public List<AspectRatioItem>? CustomAspectRatios { get; set; }
        // Older settings files lack these; the defaults apply to them.
        public List<string>? RecentAspectRatioIds { get; set; }
        public bool CropAfterPerspective { get; set; } = true;
        public ExportPreferences? Export { get; set; }
        public bool? ShowV2Welcome { get; set; }
    }
}

/// <summary>Remembered export dialog choices. Size is per image, so it is not kept.</summary>
public sealed class ExportPreferences
{
    public string Format { get; set; } = nameof(ImageMagick.MagickFormat.Png);
    public int Quality { get; set; } = 90;
    public bool IncludeMarkup { get; set; }
    public bool IncludeMeasurements { get; set; }

    internal ImageMagick.MagickFormat MagickFormat =>
        Enum.TryParse(Format, out ImageMagick.MagickFormat format) ? format : ImageMagick.MagickFormat.Png;

    internal ExportPreferences Normalized() => new()
    {
        Format = MagickFormat.ToString(),
        Quality = Math.Clamp(Quality, 1, 100),
        IncludeMarkup = IncludeMarkup,
        IncludeMeasurements = IncludeMeasurements
    };

    /// <summary>
    /// The choices to offer for one document. A remembered layer is offered only when the document has
    /// that layer, because including any layer re-renders the image instead of writing its raster.
    /// </summary>
    internal ExportPreferences ForDocument(bool hasMarkup, bool hasMeasurements) => new()
    {
        Format = Format,
        Quality = Quality,
        IncludeMarkup = IncludeMarkup && hasMarkup,
        IncludeMeasurements = IncludeMeasurements && hasMeasurements
    };

    /// <summary>What to remember after an export. A layer the document lacked keeps its earlier choice.</summary>
    internal ExportPreferences After(ExportPreferences chosen, bool hasMarkup, bool hasMeasurements) => new()
    {
        Format = chosen.Format,
        Quality = chosen.Quality,
        IncludeMarkup = hasMarkup ? chosen.IncludeMarkup : IncludeMarkup,
        IncludeMeasurements = hasMeasurements ? chosen.IncludeMeasurements : IncludeMeasurements
    };
}
