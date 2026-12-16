using System.Windows;
using System.Windows.Automation;

namespace MagickCrop.Workspace;

public static class WorkspaceRail
{
    public static readonly DependencyProperty PrimaryActionProperty = DependencyProperty.RegisterAttached(
        "PrimaryAction", typeof(string), typeof(WorkspaceRail));

    public static string? GetPrimaryAction(DependencyObject target) => (string?)target.GetValue(PrimaryActionProperty);

    public static void SetPrimaryAction(DependencyObject target, string? value) => target.SetValue(PrimaryActionProperty, value);

    // Set on the rail's host; every rail item, including tiles built in code, inherits it.
    public static readonly DependencyProperty ShowsLabelsProperty = DependencyProperty.RegisterAttached(
        "ShowsLabels", typeof(bool), typeof(WorkspaceRail),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetShowsLabels(DependencyObject target) => (bool)target.GetValue(ShowsLabelsProperty);

    public static void SetShowsLabels(DependencyObject target, bool value) => target.SetValue(ShowsLabelsProperty, value);

    // A rail separator with a heading names the tools below it, and is shown only while the rail shows labels.
    // The heading is also the separator's accessible name; the tiles' own names carry their group.
    public static readonly DependencyProperty HeadingProperty = DependencyProperty.RegisterAttached(
        "Heading", typeof(string), typeof(WorkspaceRail),
        new PropertyMetadata(null, (target, e) => AutomationProperties.SetName(target, (string?)e.NewValue ?? "")));

    public static string? GetHeading(DependencyObject target) => (string?)target.GetValue(HeadingProperty);

    public static void SetHeading(DependencyObject target, string? value) => target.SetValue(HeadingProperty, value);
}
