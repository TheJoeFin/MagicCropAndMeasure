using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Wpf.Ui.Controls;

namespace MagickCrop.Controls;

public enum AppIconKind
{
    Angle,
    UnWarp,
    EdgeCorrection,
}

/// <summary>
/// Icons for tools the Fluent set has no glyph for. They share its 24 unit grid and 1.5 unit
/// stroke, follow <see cref="IconElement.Foreground"/>, and size by font size like a
/// <see cref="SymbolIcon"/>.
/// </summary>
public class AppIcon : IconElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(AppIconKind), typeof(AppIcon),
        new PropertyMetadata(AppIconKind.Angle, static (icon, _) => ((AppIcon)icon).UpdateGeometry()));

    public static readonly DependencyProperty FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner(typeof(AppIcon));

    private Path? path;

    public AppIconKind Kind
    {
        get => (AppIconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    protected override UIElement InitializeChildren()
    {
        path = new Path
        {
            Width = 24,
            Height = 24,
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        path.SetBinding(Shape.StrokeProperty, new Binding(nameof(Foreground)) { Source = this });
        UpdateGeometry();

        Viewbox box = new() { Child = path };
        Binding size = new(nameof(FontSize)) { Source = this };
        box.SetBinding(WidthProperty, size);
        box.SetBinding(HeightProperty, size);
        return box;
    }

    private void UpdateGeometry()
    {
        if (path is null)
            return;

        path.Data = Geometry.Parse(Kind switch
        {
            // Two rays and the arc between them.
            AppIconKind.Angle => "M 16,4 L 4,19.5 L 21,19.5 M 14,19.5 A 10,10 0 0 0 10.1,11.6",
            // A pinched sheet and its grid.
            AppIconKind.UnWarp =>
                "M 3.5,3.5 Q 12,8 20.5,3.5 Q 16,12 20.5,20.5 Q 12,16 3.5,20.5 Q 8,12 3.5,3.5 Z "
                + "M 5.8,12 L 18.2,12 M 12,5.8 L 12,18.2",
            // A page with one wavy edge beside the straight line it should follow.
            AppIconKind.EdgeCorrection =>
                "M 15,3.5 L 5.5,3.5 Q 3.5,3.5 3.5,5.5 L 3.5,18.5 Q 3.5,20.5 5.5,20.5 L 15,20.5 "
                + "C 11,17.5 18,15 15,12 C 12,9 19,6.5 15,3.5 "
                + "M 20.5,3.5 L 20.5,6 M 20.5,10.75 L 20.5,13.25 M 20.5,18 L 20.5,20.5",
            _ => throw new InvalidOperationException($"No geometry for {Kind}."),
        });
    }
}
