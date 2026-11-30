using MagickCrop.Helpers;
using MagickCrop.Models;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Image = System.Windows.Controls.Image;

namespace MagickCrop.Controls;

public enum AspectRatioDefaultChoice
{
    KeepCurrent,
    UseSelected,
    AskEveryTime,
}

/// <summary>The perspective corners a ratio will be applied to, and what they were placed on.</summary>
/// <param name="Corners">Top-left, top-right, bottom-right and bottom-left, in display units.</param>
/// <param name="DisplaySize">The displayed image the corners are measured against.</param>
/// <param name="PixelsPerUnit">Image pixels per display unit, to report the output size.</param>
/// <param name="Image">The displayed image, drawn behind the outline.</param>
public sealed record PerspectiveOutline(
    IReadOnlyList<Point> Corners,
    Size DisplaySize,
    double PixelsPerUnit,
    ImageSource? Image);

public enum AspectRatioRowKind
{
    /// <summary>A group's heading, which opens and closes the group.</summary>
    Header,
    Suggested,
    Measured,
    Standard,
    Saved,
    Custom,
}

/// <summary>One row of the ratio list. A standard size is listed once; the dialog's orientation picks its ID.</summary>
public sealed class AspectRatioRow : INotifyPropertyChanged
{
    private string _title = string.Empty;
    private string _detail = string.Empty;
    private bool _isShown = true;
    private bool _isExpanded = true;

    internal AspectRatioRow(AspectRatioRowKind kind, string group, SymbolRegular symbol, AspectRatioItem? item = null)
    {
        Kind = kind;
        Group = group;
        Symbol = symbol;
        Item = item;
        if (kind == AspectRatioRowKind.Header)
            _title = group;
    }

    public AspectRatioRowKind Kind { get; }

    public bool IsHeader => Kind == AspectRatioRowKind.Header;

    public string Group { get; }

    public SymbolRegular Symbol { get; }

    /// <summary>The ratio, in either orientation. Null for headers and the measured and custom rows.</summary>
    public AspectRatioItem? Item { get; }

    public bool CanDelete => Kind == AspectRatioRowKind.Saved;

    public string Title
    {
        get => _title;
        internal set => Set(ref _title, value);
    }

    public string Detail
    {
        get => _detail;
        internal set => Set(ref _detail, value);
    }

    /// <summary>False while the row's group is closed. Headers are always shown.</summary>
    public bool IsShown
    {
        get => _isShown;
        internal set => Set(ref _isShown, value);
    }

    /// <summary>For a header, whether its group is open.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        internal set => Set(ref _isExpanded, value);
    }

    /// <summary>For a header, how many sizes its group lists.</summary>
    internal int Count { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The accessible name. List items otherwise read the type name aloud.</summary>
    public override string ToString() => IsHeader
        ? $"{Title}, {(IsExpanded ? "expanded" : "collapsed")}, {Count} {(Count == 1 ? "size" : "sizes")}"
        : string.IsNullOrEmpty(Detail) ? Title : $"{Title}, {Detail}";

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>
/// Chooses the output shape for perspective correction. Shows the outline being corrected beside the
/// result, suggests a size from the outline's measured shape, and lists each standard size once with the
/// orientation following the outline.
/// </summary>
public partial class AspectRatioPicker : UserControl
{
    private const string SuggestedGroup = "Suggested for your outline";
    private const string SavedGroup = "My sizes";
    /// <summary>The ID of a ratio measured from one photo's outline; it is never saved or remembered.</summary>
    internal const string MeasuredId = "measured-outline";

    private readonly List<AspectRatioItem> _standardRatios;
    private readonly ObservableCollection<AspectRatioItem> _savedRatios;
    private readonly ObservableCollection<AspectRatioRow> _rows = [];
    private readonly HashSet<string> _expandedGroups = [SuggestedGroup, GroupName(AspectRatioGroup.Documents), SavedGroup];
    private readonly string? _defaultRatioId;
    private readonly double? _originalRatio;
    private readonly PerspectiveOutline? _outline;
    private readonly double? _estimate;
    private readonly bool? _outlinePortrait;
    private readonly bool _usesLetter;
    private readonly bool _cropAndScale;
    private readonly string _customId = $"custom-{Guid.NewGuid():N}";
    private bool _portrait = true;
    private bool _updating;
    private bool _defaultTouched;
    private bool _customEdited;

    /// <param name="cropAndScale">Whether applying also crops and sets the scale from a size's real dimensions.</param>
    public AspectRatioPicker(
        IEnumerable<AspectRatioItem> standardRatios,
        IEnumerable<AspectRatioItem> savedRatios,
        AspectRatioItem? selectedRatio,
        string? defaultRatioId,
        double? originalRatio,
        PerspectiveOutline? outline = null,
        IReadOnlyCollection<string>? recentRatioIds = null,
        bool? regionUsesLetter = null,
        bool cropAndScale = true)
    {
        InitializeComponent();

        _standardRatios = standardRatios.Select(item => item with { }).ToList();
        _savedRatios = new ObservableCollection<AspectRatioItem>(savedRatios.Select(item => item with { }));
        _defaultRatioId = defaultRatioId;
        _originalRatio = originalRatio is double ratio && double.IsFinite(ratio) && ratio > 0 ? ratio : null;
        _outline = outline;
        _estimate = outline is null ? null : AspectRatioEstimator.EstimateHeightOverWidth(outline.Corners, outline.DisplaySize);
        _outlinePortrait = AspectRatioCatalog.ClearOrientation(_estimate);
        _usesLetter = regionUsesLetter ?? AspectRatioCatalog.CurrentRegionUsesLetter();
        _cropAndScale = cropAndScale;

        List<string> preferred = [.. recentRatioIds ?? []];
        if (defaultRatioId is not null)
            preferred.Add(defaultRatioId);
        AspectRatioItem? match = _estimate is double estimate
            ? AspectRatioEstimator.SuggestMatch(estimate, _standardRatios.Concat(_savedRatios), preferred, _usesLetter)
            : null;

        BuildRows(match);
        RatioList.ItemsSource = _rows;
        // Kinds of size the user works with start open.
        foreach (string id in preferred)
            if (AspectRatioCatalog.FamilyOf(id) is { } family)
                _expandedGroups.Add(GroupName(family.Group));
        SetCustomValues(4, 3);
        CustomUnitsInput.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(CustomInput_TextChanged));
        // The editable box updates its text after the selection changes.
        CustomUnitsInput.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (SelectedRow?.Kind == AspectRatioRowKind.Custom)
                Refresh();
        }, DispatcherPriority.Input);

        // An existing choice keeps its orientation, so reopening shows what will be applied; otherwise the
        // outline decides.
        bool? selectedPortrait = selectedRatio is null ? null : AspectRatioCatalog.ClearOrientation(selectedRatio.RatioValue);
        _portrait = selectedPortrait ?? _outlinePortrait ?? true;

        AspectRatioRow? initial = selectedRatio is null ? null : RowFor(selectedRatio);
        initial ??= _rows.FirstOrDefault(row => row.Kind == AspectRatioRowKind.Suggested);
        if (initial is null && _estimate is null && recentRatioIds?.FirstOrDefault() is string recent)
            initial = _rows.FirstOrDefault(row => row.Item?.Id is string id
                && AspectRatioCatalog.FamilyKey(id) == AspectRatioCatalog.FamilyKey(recent));

        if (initial is not null)
            _expandedGroups.Add(initial.Group);
        ApplyExpansion();
        _updating = true;
        RatioList.SelectedItem = initial;
        _updating = false;

        DrawSource();
        Refresh();
        // The dialog's own initial focus usually reaches the selected row through the list; this also
        // covers a selection that has not been scrolled into view yet.
        Loaded += (_, _) => Dispatcher.BeginInvoke(FocusSelection, DispatcherPriority.Input);
    }

    public event EventHandler? SelectedRatioChanged;

    /// <summary>Raised on a double-click or Enter in the list, when there is a ratio to use.</summary>
    public event EventHandler? AcceptRequested;

    /// <summary>The ratio to apply, in the chosen orientation, or null until a valid one is chosen.</summary>
    public AspectRatioItem? SelectedRatio { get; private set; }

    /// <summary>The saved sizes, including a custom size being saved by this choice.</summary>
    public IReadOnlyList<AspectRatioItem> SavedRatios
    {
        get
        {
            List<AspectRatioItem> saved = [.. _savedRatios.Select(item => item with { })];
            if (IsSavingCustom && SelectedRatio is { } custom)
                saved.Add(custom with { });
            return saved;
        }
    }

    public AspectRatioDefaultChoice DefaultChoice
    {
        get
        {
            if (DefaultCheckBox.IsEnabled && DefaultCheckBox.IsChecked == true && SelectedRatio is not null)
                return AspectRatioDefaultChoice.UseSelected;

            if (DefaultCheckBox.IsChecked != true && IsCurrentDefault(SelectedRatio))
                return AspectRatioDefaultChoice.AskEveryTime;

            return AspectRatioDefaultChoice.KeepCurrent;
        }
    }

    internal IReadOnlyList<AspectRatioRow> Rows => _rows;

    private AspectRatioRow? SelectedRow => RatioList.SelectedItem as AspectRatioRow;

    private bool IsSavingCustom =>
        SelectedRow?.Kind == AspectRatioRowKind.Custom && SaveCustomRatioCheckBox.IsChecked == true;

    private static string GroupName(AspectRatioGroup group) => group switch
    {
        AspectRatioGroup.Documents => "Documents",
        AspectRatioGroup.PhotoPrints => "Photo prints",
        AspectRatioGroup.Whiteboards => "Whiteboards",
        AspectRatioGroup.Cards => "Cards",
        _ => "Ratios and screens",
    };

    private static SymbolRegular RowSymbol(AspectRatioFamily family) => family.Key switch
    {
        "us-bill" => SymbolRegular.Money24,
        "id-card" => SymbolRegular.Payment24,
        "index-3x5" or "index-4x6" or "index-5x8" => SymbolRegular.Note24,
        "square" => SymbolRegular.RatioOneToOne24,
        "photo-3x2" => SymbolRegular.Camera24,
        "classic-4x3" => SymbolRegular.Phone24,
        "widescreen-16x9" => SymbolRegular.Tv24,
        "screen-16x10" => SymbolRegular.Laptop24,
        AspectRatioCatalog.OriginalId => SymbolRegular.ImageMultiple24,
        _ => family.Group switch
        {
            AspectRatioGroup.Documents => SymbolRegular.Document24,
            AspectRatioGroup.Whiteboards => SymbolRegular.Whiteboard24,
            AspectRatioGroup.Cards => SymbolRegular.ContactCard24,
            _ => SymbolRegular.Image24,
        },
    };

    private void BuildRows(AspectRatioItem? match)
    {
        if (_estimate is not null)
        {
            AddHeader(SuggestedGroup);
            if (match is not null)
                _rows.Add(new AspectRatioRow(AspectRatioRowKind.Suggested, SuggestedGroup, SymbolRegular.Sparkle24, match));
            _rows.Add(new AspectRatioRow(AspectRatioRowKind.Measured, SuggestedGroup, SymbolRegular.Ruler24));
        }

        foreach (AspectRatioGroup group in Enum.GetValues<AspectRatioGroup>())
        {
            // The region's paper series leads; the catalogue order is kept within each series.
            IEnumerable<AspectRatioFamily> families = AspectRatioCatalog.Families
                .Where(family => family.Group == group)
                .OrderBy(family => group == AspectRatioGroup.Documents
                    && (family.Size.Units == "in") != _usesLetter ? 1 : 0);
            List<AspectRatioRow> rows = [];
            foreach (AspectRatioFamily family in families)
            {
                if (_standardRatios.FirstOrDefault(item => item.Id == family.PortraitId || item.Id == family.LandscapeId) is { } item)
                    rows.Add(new AspectRatioRow(AspectRatioRowKind.Standard, GroupName(group), RowSymbol(family), item));
            }

            // A standard ratio the catalogue does not describe still gets a row.
            if (group == AspectRatioGroup.RatiosAndScreens)
                rows.AddRange(_standardRatios
                    .Where(item => AspectRatioCatalog.FamilyOf(item.Id) is null)
                    .Select(item => new AspectRatioRow(AspectRatioRowKind.Standard, GroupName(group), SymbolRegular.Image24, item)));

            if (rows.Count == 0)
                continue;
            AddHeader(GroupName(group));
            foreach (AspectRatioRow row in rows)
                _rows.Add(row);
        }

        AddHeader(SavedGroup);
        foreach (AspectRatioItem item in _savedRatios)
            _rows.Add(new AspectRatioRow(AspectRatioRowKind.Saved, SavedGroup, SymbolRegular.Bookmark24, item));
        _rows.Add(new AspectRatioRow(AspectRatioRowKind.Custom, SavedGroup, SymbolRegular.Edit24));

        void AddHeader(string group) => _rows.Add(new AspectRatioRow(AspectRatioRowKind.Header, group, SymbolRegular.ChevronDown16));
    }

    /// <summary>Shows the rows of open groups and updates the headers.</summary>
    private void ApplyExpansion()
    {
        foreach (AspectRatioRow row in _rows)
        {
            bool open = _expandedGroups.Contains(row.Group);
            if (row.IsHeader)
            {
                row.Count = _rows.Count(listed => listed.Group == row.Group && !listed.IsHeader);
                row.IsExpanded = open;
                row.Detail = open ? string.Empty : row.Count.ToString(CultureInfo.CurrentCulture);
            }
            else
            {
                row.IsShown = open;
            }
        }
    }

    private void SetExpanded(string group, bool expanded)
    {
        if (expanded ? !_expandedGroups.Add(group) : !_expandedGroups.Remove(group))
            return;
        ApplyExpansion();
    }

    /// <summary>Opens the row's group and selects it, as a click would.</summary>
    internal void SelectRow(AspectRatioRow row)
    {
        SetExpanded(row.Group, true);
        RatioList.SelectedItem = row;
        RatioList.ScrollIntoView(row);
    }

    /// <summary>The row that produces <paramref name="item"/>, loading a custom ratio into the custom inputs.</summary>
    private AspectRatioRow? RowFor(AspectRatioItem item)
    {
        if (item.Id == MeasuredId && _estimate is not null)
            return _rows.First(row => row.Kind == AspectRatioRowKind.Measured);

        string family = AspectRatioCatalog.FamilyKey(item.Id);
        AspectRatioRow? listed = _rows.FirstOrDefault(row =>
            row.Kind is AspectRatioRowKind.Suggested or AspectRatioRowKind.Standard or AspectRatioRowKind.Saved
            && row.Item is not null && AspectRatioCatalog.FamilyKey(row.Item.Id) == family);
        if (listed is not null)
            return listed;

        if (!double.IsFinite(item.RatioValue) || item.RatioValue <= 0)
            return null;

        // An unsaved custom choice: show its dimensions again.
        double width = item.RealWorldWidth ?? 1;
        double height = item.RealWorldHeight ?? item.RatioValue;
        SetCustomValues(width, height);
        CustomUnitsInput.Text = item.RealWorldUnits ?? string.Empty;
        _customEdited = true;
        return _rows.First(row => row.Kind == AspectRatioRowKind.Custom);
    }

    private void Refresh()
    {
        AspectRatioRow? row = SelectedRow;
        string? problem = null;
        // A custom size still previews while its name is missing; it just cannot be used yet.
        AspectRatioItem? selection = row?.Kind switch
        {
            null => null,
            AspectRatioRowKind.Custom => ReadCustom(out problem),
            AspectRatioRowKind.Measured => MeasuredRatio(),
            _ => AspectRatioCatalog.Oriented(row.Item!, _portrait, _standardRatios) with { },
        };
        SelectedRatio = problem is null ? selection : null;

        _updating = true;
        try
        {
            RefreshRowText();

            bool custom = row?.Kind == AspectRatioRowKind.Custom;
            CustomPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            CustomNameInput.Visibility = SaveCustomRatioCheckBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ValidationMessage.Text = problem;
            ValidationMessage.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;

            PortraitOption.IsChecked = _portrait;
            LandscapeOption.IsChecked = !_portrait;
            OrientationPanel.IsEnabled = selection is not null
                && selection.AspectRatioEnum != AspectRatio.Original
                && AspectRatioCatalog.HasOrientation(selection.RatioValue);

            UpdateDetails(row, selection);
            UpdateOrientationWarning(selection);
            UpdateDefault(row, SelectedRatio);
            DrawResult(selection);
        }
        finally
        {
            _updating = false;
        }

        SelectedRatioChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshRowText()
    {
        foreach (AspectRatioRow row in _rows)
        {
            switch (row.Kind)
            {
                case AspectRatioRowKind.Header:
                    break;
                case AspectRatioRowKind.Measured:
                    row.Title = "As measured";
                    row.Detail = $"≈ {AspectRatioCatalog.Ratio(OrientedEstimate())}";
                    break;
                case AspectRatioRowKind.Custom:
                    row.Title = "Custom size…";
                    row.Detail = string.Empty;
                    break;
                default:
                    AspectRatioItem item = row.Item!;
                    row.Title = Title(item);
                    row.Detail = item.AspectRatioEnum == AspectRatio.Original
                        ? _originalRatio is double original ? AspectRatioCatalog.Ratio(original) : string.Empty
                        : AspectRatioCatalog.Dimensions(AspectRatioCatalog.Oriented(item, _portrait, _standardRatios));
                    break;
            }
        }
    }

    private void UpdateDetails(AspectRatioRow? row, AspectRatioItem? selection)
    {
        if (selection is null)
        {
            SelectedRatioTitle.Text = row?.Kind == AspectRatioRowKind.Custom ? "Custom size" : "No ratio selected";
            SelectedRatioDescription.Text = row?.Kind == AspectRatioRowKind.Custom
                ? "Enter the width and height of what you outlined."
                : "Pick the size of what you outlined.";
        }
        else
        {
            bool orientable = OrientationPanel.IsEnabled;
            string title = row?.Kind switch
            {
                AspectRatioRowKind.Measured => "As measured",
                AspectRatioRowKind.Custom => selection.Text,
                _ => Title(selection),
            };
            SelectedRatioTitle.Text = orientable ? $"{title} · {(_portrait ? "Portrait" : "Landscape")}" : title;

            string shape = selection.AspectRatioEnum == AspectRatio.Original
                ? $"Same shape as the photo, {AspectRatioCatalog.Ratio(EffectiveRatio(selection))}"
                : AspectRatioCatalog.Dimensions(selection);
            SelectedRatioDescription.Text = OutputPixels(selection) is (int width, int height)
                ? $"{shape} · about {width:N0} × {height:N0} px"
                : shape;
        }

        if (_estimate is double estimate)
        {
            string note = $"Your outline measures about {AspectRatioCatalog.Ratio(estimate)}.";
            if (selection is not null && row?.Kind != AspectRatioRowKind.Measured)
            {
                double difference = Math.Abs(Math.Log(LongOverShort(EffectiveRatio(selection)) / LongOverShort(estimate)));
                if (difference > AspectRatioEstimator.MatchTolerance)
                    note += $" This size is {Math.Exp(difference) - 1:P0} different.";
            }
            MeasuredNote.Text = note;
            MeasuredNote.Visibility = Visibility.Visible;
        }

        // With cropping on, a real size calibrates every later measurement, so say whether this one does.
        ScaleNote.Visibility = selection is null ? Visibility.Collapsed : Visibility.Visible;
        ScaleNote.Text = selection?.RealWorldUnits is not { Length: > 0 } units
            ? "Shape only: the measurement scale stays as it is."
            : _cropAndScale
                ? $"Also sets the measurement scale, in {UnitName(units)}."
                : $"Turn on Crop & set scale to also measure in {UnitName(units)}.";

        AutomationProperties.SetHelpText(ResultPreview, $"{SelectedRatioTitle.Text}. {SelectedRatioDescription.Text}");
    }

    private void UpdateOrientationWarning(AspectRatioItem? selection)
    {
        bool? result = selection is null ? null : AspectRatioCatalog.ClearOrientation(EffectiveRatio(selection));
        if (_outlinePortrait is not bool outline || result is not bool resultPortrait || outline == resultPortrait)
        {
            OrientationWarning.Visibility = Visibility.Collapsed;
            return;
        }

        OrientationWarningText.Text = outline
            ? "Your outline is taller than it is wide. A landscape result will distort it."
            : "Your outline is wider than it is tall. A portrait result will distort it.";
        SwitchOrientationButton.Content = outline ? "Use portrait" : "Use landscape";
        SwitchOrientationButton.Visibility = OrientationPanel.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        OrientationWarning.Visibility = Visibility.Visible;
    }

    private void UpdateDefault(AspectRatioRow? row, AspectRatioItem? selection)
    {
        bool persistable = selection is not null
            && (row?.Kind is AspectRatioRowKind.Suggested or AspectRatioRowKind.Standard or AspectRatioRowKind.Saved
                || IsSavingCustom);
        DefaultCheckBox.IsEnabled = persistable;
        if (!persistable)
            DefaultCheckBox.IsChecked = false;
        else if (!_defaultTouched)
            DefaultCheckBox.IsChecked = IsCurrentDefault(selection);

        DefaultCheckBox.ToolTip = persistable ? null
            : row?.Kind == AspectRatioRowKind.Measured ? "A measured shape belongs to one photo, so it cannot be the default."
            : row?.Kind == AspectRatioRowKind.Custom ? "Save the custom size to use it by default."
            : null;
        ToolTipService.SetShowOnDisabled(DefaultCheckBox, true);

        AspectRatioItem? currentDefault = _standardRatios.Concat(_savedRatios)
            .FirstOrDefault(item => item.Id == _defaultRatioId);
        CurrentDefaultText.Text = currentDefault is null
            ? "No default: you choose each time you correct perspective."
            : $"Current default: {Title(currentDefault)}. It turns to match each outline.";
    }

    private bool IsCurrentDefault(AspectRatioItem? item) =>
        item is not null && _defaultRatioId is not null
        && _standardRatios.Concat(_savedRatios).Any(saved => saved.Id == _defaultRatioId)
        && AspectRatioCatalog.FamilyKey(item.Id) == AspectRatioCatalog.FamilyKey(_defaultRatioId);

    private static string UnitName(string units) => units switch
    {
        "in" => "inches",
        "ft" => "feet",
        "mm" => "millimeters",
        "cm" => "centimeters",
        _ => units,
    };

    private string Title(AspectRatioItem item) => AspectRatioCatalog.FamilyOf(item.Id)?.TitleFor(_usesLetter) ?? item.Text;

    private double EffectiveRatio(AspectRatioItem item) =>
        item.AspectRatioEnum == AspectRatio.Original && _originalRatio is double original ? original : item.RatioValue;

    private static double LongOverShort(double ratio) => ratio >= 1 ? ratio : 1 / ratio;

    private double OrientedEstimate()
    {
        double estimate = _estimate ?? 1;
        return AspectRatioCatalog.HasOrientation(estimate) && (estimate > 1) != _portrait ? 1 / estimate : estimate;
    }

    private AspectRatioItem MeasuredRatio()
    {
        double ratio = OrientedEstimate();
        return new AspectRatioItem
        {
            Id = MeasuredId,
            Name = "Measured outline",
            Text = "Measured outline",
            ToolTip = $"{AspectRatioCatalog.Ratio(ratio)}, measured from the corners",
            Symbol = "Ruler24",
            RatioValue = ratio,
            AspectRatioEnum = AspectRatio.Custom,
        };
    }

    /// <summary>The size of the corrected image, worked out the way the correction does.</summary>
    private (int Width, int Height)? OutputPixels(AspectRatioItem selection)
    {
        if (_outline is not { Corners.Count: 4 } outline || !(outline.PixelsPerUnit > 0))
            return null;

        double width = (outline.Corners.Max(point => point.X) - outline.Corners.Min(point => point.X)) * outline.PixelsPerUnit;
        double height = width * EffectiveRatio(selection);
        return double.IsFinite(width) && double.IsFinite(height) && width >= 1 && height >= 1
            ? ((int)width, (int)height)
            : null;
    }

    /// <summary>The custom size, or null without usable dimensions. A problem blocks using it.</summary>
    private AspectRatioItem? ReadCustom(out string? problem)
    {
        problem = null;
        if (!TryReadNumber(CustomWidthInput, out double width) || !TryReadNumber(CustomHeightInput, out double height))
        {
            problem = "Enter a width and height greater than zero.";
            return null;
        }

        string name = CustomNameInput.Text?.Trim() ?? string.Empty;
        if (SaveCustomRatioCheckBox.IsChecked == true)
        {
            if (name.Length == 0)
                problem = "Name the size to save it.";
            else if (_savedRatios.Any(item => string.Equals(item.Text, name, StringComparison.OrdinalIgnoreCase)))
                problem = "You already have a saved size with that name.";
        }

        if (name.Length == 0)
            name = $"Custom {width:0.##}:{height:0.##}";

        return AspectRatioItem.CreateCustom(name, width, height, CustomUnitsInput.Text) with { Id = _customId };
    }

    // The box commits Value only on Enter or focus loss; reading the text lets the preview follow typing.
    private static bool TryReadNumber(NumberBox box, out double value) =>
        double.TryParse(box.Text?.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value)
        && double.IsFinite(value) && value > 0;

    private void SetCustomValues(double width, double height)
    {
        bool updating = _updating;
        _updating = true;
        CustomWidthInput.Value = width;
        CustomWidthInput.Text = width.ToString("0.####", CultureInfo.CurrentCulture);
        CustomHeightInput.Value = height;
        CustomHeightInput.Text = height.ToString("0.####", CultureInfo.CurrentCulture);
        _updating = updating;
    }

    private void SwapCustomValues()
    {
        if (TryReadNumber(CustomWidthInput, out double width) && TryReadNumber(CustomHeightInput, out double height))
            SetCustomValues(height, width);
    }

    private void RatioList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating)
            return;

        // Arrowing onto a heading moves focus there; the chosen size stays chosen.
        if (SelectedRow is { IsHeader: true })
        {
            _updating = true;
            RatioList.SelectedItem = e.RemovedItems.OfType<AspectRatioRow>().FirstOrDefault(row => !row.IsHeader);
            _updating = false;
            return;
        }

        // The starting size follows the outline until the user types their own.
        if (SelectedRow?.Kind == AspectRatioRowKind.Custom && !_customEdited
            && TryReadNumber(CustomWidthInput, out double width) && TryReadNumber(CustomHeightInput, out double height)
            && (height > width) != _portrait)
            SwapCustomValues();

        Refresh();
    }

    private AspectRatioRow? RowAt(object source) =>
        source is DependencyObject element
        && ItemsControl.ContainerFromElement(RatioList, element) is ListBoxItem { DataContext: AspectRatioRow row }
            ? row
            : null;

    private void RatioList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is not { IsHeader: true } header)
            return;

        // A heading opens or closes its group instead of being chosen.
        SetExpanded(header.Group, !header.IsExpanded);
        (RatioList.ItemContainerGenerator.ContainerFromItem(header) as ListBoxItem)?.Focus();
        e.Handled = true;
    }

    private void RatioList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || RowAt(e.OriginalSource) is null or { IsHeader: true })
            return;

        RequestAccept();
        e.Handled = true;
    }

    private void RatioList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // A focused button in a row, such as Delete, handles its own keys.
        if (e.OriginalSource is ButtonBase)
            return;

        if (RowAt(e.OriginalSource) is { IsHeader: true } header)
        {
            bool? expand = e.Key switch
            {
                Key.Enter or Key.Space => !header.IsExpanded,
                Key.Right => true,
                Key.Left => false,
                _ => null,
            };
            if (expand is bool open)
            {
                SetExpanded(header.Group, open);
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Enter && SelectedRatio is not null)
        {
            RequestAccept();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && SelectedRow is { Kind: AspectRatioRowKind.Saved } row)
        {
            DeleteSavedRow(row);
            e.Handled = true;
        }
    }

    private void RequestAccept()
    {
        if (SelectedRatio is not null && SelectedRow?.Kind != AspectRatioRowKind.Custom)
            AcceptRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Orientation_Checked(object sender, RoutedEventArgs e)
    {
        if (_updating)
            return;

        bool portrait = ReferenceEquals(sender, PortraitOption);
        if (portrait == _portrait)
            return;

        _portrait = portrait;
        if (SelectedRow?.Kind == AspectRatioRowKind.Custom)
            SwapCustomValues();
        Refresh();
    }

    private void SwitchOrientationButton_Click(object sender, RoutedEventArgs e)
    {
        if (_outlinePortrait is bool portrait)
            (portrait ? PortraitOption : LandscapeOption).IsChecked = true;
    }

    private void CustomInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || !IsInitialized)
            return;

        // The number boxes also rewrite their text when they format a value; only typing is an edit.
        bool typed = sender is UIElement { IsKeyboardFocusWithin: true };
        if (typed && (ReferenceEquals(sender, CustomWidthInput) || ReferenceEquals(sender, CustomHeightInput)))
        {
            _customEdited = true;
            if (TryReadNumber(CustomWidthInput, out double width) && TryReadNumber(CustomHeightInput, out double height)
                && width != height)
                _portrait = height > width;
        }

        if (SelectedRow?.Kind == AspectRatioRowKind.Custom)
            Refresh();
    }

    private void SwapCustomButton_Click(object sender, RoutedEventArgs e)
    {
        _customEdited = true;
        SwapCustomValues();
        if (TryReadNumber(CustomWidthInput, out double width) && TryReadNumber(CustomHeightInput, out double height)
            && width != height)
            _portrait = height > width;
        Refresh();
    }

    private void SaveCustomRatio_Changed(object sender, RoutedEventArgs e)
    {
        if (_updating || !IsInitialized)
            return;

        Refresh();
        if (SaveCustomRatioCheckBox.IsChecked == true)
            CustomNameInput.Focus();
    }

    private void DefaultCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_updating)
            _defaultTouched = true;
    }

    private void DeleteSavedRow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AspectRatioRow { Kind: AspectRatioRowKind.Saved } row)
            DeleteSavedRow(row);
        e.Handled = true;
    }

    private void DeleteSavedRow(AspectRatioRow row)
    {
        AspectRatioItem item = row.Item!;
        bool selected = _rows.Where(listed => listed.Item?.Id == item.Id).Contains(SelectedRow);
        _savedRatios.Remove(item);
        foreach (AspectRatioRow listed in _rows.Where(listed => listed.Item?.Id == item.Id).ToList())
            _rows.Remove(listed);

        if (selected)
        {
            _updating = true;
            RatioList.SelectedItem = null;
            _updating = false;
        }
        ApplyExpansion();
        Refresh();
    }

    private void FocusSelection()
    {
        object? target = RatioList.SelectedItem ?? _rows.FirstOrDefault();
        if (target is null)
            return;

        RatioList.ScrollIntoView(target);
        RatioList.UpdateLayout();
        if (RatioList.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem container)
            container.Focus();
    }

    /// <summary>Draws the outline over the part of the image it covers, dimming the rest.</summary>
    private void DrawSource()
    {
        SourcePreview.Children.Clear();
        if (_outline is not { Corners.Count: 4 } outline
            || outline.Corners.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
        {
            // Without corners there is nothing to compare, so only the result is shown.
            SourcePreview.Visibility = PreviewArrow.Visibility = SourceCaption.Visibility = Visibility.Collapsed;
            foreach (UIElement element in new UIElement[] { ResultPreview, ResultCaption })
            {
                Grid.SetColumn(element, 0);
                Grid.SetColumnSpan(element, 3);
            }
            return;
        }

        Rect bounds = new(outline.Corners[0], outline.Corners[0]);
        foreach (Point corner in outline.Corners)
            bounds.Union(corner);
        double margin = Math.Max(bounds.Width, bounds.Height) * 0.08;
        bounds.Inflate(margin, margin);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        double scale = Math.Min(SourcePreview.Width / bounds.Width, SourcePreview.Height / bounds.Height);
        Vector offset = new(
            ((SourcePreview.Width - (bounds.Width * scale)) / 2) - (bounds.X * scale),
            ((SourcePreview.Height - (bounds.Height * scale)) / 2) - (bounds.Y * scale));
        Point[] corners = outline.Corners.Select(point => new Point((point.X * scale) + offset.X, (point.Y * scale) + offset.Y)).ToArray();

        bool hasImage = outline.Image is not null && outline.DisplaySize.Width > 0 && outline.DisplaySize.Height > 0;
        if (hasImage)
        {
            var image = new Image
            {
                Source = outline.Image,
                Width = outline.DisplaySize.Width * scale,
                Height = outline.DisplaySize.Height * scale,
                Stretch = Stretch.Fill,
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(image, offset.X);
            Canvas.SetTop(image, offset.Y);
            SourcePreview.Children.Add(image);

            var outside = new System.Windows.Shapes.Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
                Data = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    new RectangleGeometry(new Rect(0, 0, SourcePreview.Width, SourcePreview.Height)),
                    Ring(corners)),
                IsHitTestVisible = false,
            };
            SourcePreview.Children.Add(outside);

            // A dark halo keeps the light outline visible over a bright page.
            SourcePreview.Children.Add(new Polygon
            {
                Points = new PointCollection(corners),
                Stroke = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)),
                StrokeThickness = 3.5,
                StrokeLineJoin = PenLineJoin.Round,
            });
        }

        var ring = new Polygon
        {
            Points = new PointCollection(corners),
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
        };
        if (hasImage)
            ring.Stroke = Brushes.White;
        else
            ring.SetResourceReference(Shape.StrokeProperty, "TextFillColorPrimaryBrush");
        SourcePreview.Children.Add(ring);
        SourcePreview.Children.Add(TopEdge(corners[0], corners[1]));
    }

    private void DrawResult(AspectRatioItem? selection)
    {
        ResultPreview.Children.Clear();
        double ratio = selection is null ? double.NaN : EffectiveRatio(selection);
        if (!double.IsFinite(ratio) || ratio <= 0)
        {
            var placeholder = new Rectangle
            {
                Width = ResultPreview.Height - 24,
                Height = ResultPreview.Height - 24,
                StrokeThickness = 1.5,
                StrokeDashArray = [3, 3],
                RadiusX = 4,
                RadiusY = 4,
            };
            placeholder.SetResourceReference(Shape.StrokeProperty, "TextFillColorTertiaryBrush");
            Canvas.SetLeft(placeholder, (ResultPreview.Width - placeholder.Width) / 2);
            Canvas.SetTop(placeholder, 12);
            ResultPreview.Children.Add(placeholder);
            return;
        }

        double maxWidth = ResultPreview.Width - 8;
        double maxHeight = ResultPreview.Height - 8;
        double width = maxWidth;
        double height = width * ratio;
        if (height > maxHeight)
        {
            height = maxHeight;
            width = height / ratio;
        }

        double left = (ResultPreview.Width - width) / 2;
        double top = (ResultPreview.Height - height) / 2;
        var page = new Rectangle { Width = width, Height = height, StrokeThickness = 1.5 };
        page.SetResourceReference(Shape.FillProperty, "SubtleFillColorSecondaryBrush");
        page.SetResourceReference(Shape.StrokeProperty, "TextFillColorPrimaryBrush");
        Canvas.SetLeft(page, left);
        Canvas.SetTop(page, top);
        ResultPreview.Children.Add(page);
        ResultPreview.Children.Add(TopEdge(new Point(left, top), new Point(left + width, top)));
    }

    private static Line TopEdge(Point start, Point end)
    {
        var edge = new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = end.X,
            Y2 = end.Y,
            StrokeThickness = 3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        edge.SetResourceReference(Shape.StrokeProperty, "SystemAccentColorPrimaryBrush");
        return edge;
    }

    private static PathGeometry Ring(IReadOnlyList<Point> points)
    {
        var figure = new PathFigure { StartPoint = points[0], IsClosed = true };
        foreach (Point point in points.Skip(1))
            figure.Segments.Add(new LineSegment(point, isStroked: true));
        return new PathGeometry([figure]);
    }
}
