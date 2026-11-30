using System.Windows;

namespace MagickCrop.Workspace;

public static class WorkspaceRail
{
    public static readonly DependencyProperty PrimaryActionProperty = DependencyProperty.RegisterAttached(
        "PrimaryAction", typeof(string), typeof(WorkspaceRail));

    public static string? GetPrimaryAction(DependencyObject target) => (string?)target.GetValue(PrimaryActionProperty);

    public static void SetPrimaryAction(DependencyObject target, string? value) => target.SetValue(PrimaryActionProperty, value);
}
