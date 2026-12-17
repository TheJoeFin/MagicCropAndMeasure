using MagickCrop.Controls;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace MagickCrop.Helpers;

/// <summary>
/// Shows a <see cref="ColorSwatchPicker"/> in a modal dialog, using the same
/// DialogHost = Presenter pattern already established for this app's other dialogs
/// (e.g. the "Change Thickness" dialog on the guide-line controls).
/// </summary>
public static class ColorPickerDialog
{
    public static async Task<Color?> PickColorAsync(MainWindow owner, Color currentColor, string title = "Change Color")
        => await PickColorAsync(owner.Presenter, currentColor, title);

    internal static async Task<Color?> PickColorAsync(DependencyObject source, Color currentColor, string title)
        => EditorDialogs.GetHost(source) is { } host ? await PickColorAsync(host, currentColor, title) : null;

    private static async Task<Color?> PickColorAsync(ContentPresenter presenter, Color currentColor, string title)
    {
        ColorSwatchPicker picker = new() { SelectedColor = currentColor };

        ContentDialog dialog = new()
        {
            Title = title,
            Content = picker,
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
#pragma warning disable CS0618 // Editors host dialogs in a ContentPresenter; ContentDialogHost allows only one per window.
            DialogHost = presenter
#pragma warning restore CS0618
        };

        ContentDialogResult result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? picker.SelectedColor : null;
    }
}
