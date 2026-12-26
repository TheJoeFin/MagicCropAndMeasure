using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace MagickCrop.Controls;

/// <summary>
/// A sketch of the version 1 window whose pieces move into their version 2 places. <see cref="Progress"/>
/// runs from 0 (version 1) to 1 (version 2).
/// </summary>
internal sealed class WorkspaceMorph : Canvas
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(WorkspaceMorph),
        new PropertyMetadata(0.0, (sender, _) => ((WorkspaceMorph)sender).Arrange()));

    private const string Surface = "ControlFillColorSecondaryBrush";
    private const string Line = "ControlStrongFillColorDefaultBrush";
    private const string Accent = "SystemAccentColorPrimaryBrush";
    private const string Paper = "TextFillColorTertiaryBrush";

    private readonly List<(Border Element, Rect From, Rect To, double FromOpacity, double ToOpacity)> parts = [];
    private readonly TextBlock before = Caption("Version 1");
    private readonly TextBlock after = Caption("Version 2");

    public WorkspaceMorph()
    {
        Width = 400;
        Height = 250;
        AutomationProperties.SetName(this,
            "The version 1 sidebar becomes the version 2 menus, tool rail and side panes.");

        // Window and title bar
        Part(new(0, 0, 400, 228), new(0, 0, 400, 228), Surface);
        Part(new(8, 6, 70, 5), new(8, 6, 70, 5), Line);

        // Picture, with the page on it
        Part(new(8, 18, 268, 184), new(34, 52, 260, 156), Surface);
        Part(new(72, 40, 140, 140), new(108, 70, 112, 120), Paper);

        // The sidebar splits into three panes
        Part(new(284, 18, 108, 210), new(300, 36, 92, 44), Surface);
        Part(new(284, 18, 108, 210), new(300, 84, 92, 44), Surface);
        Part(new(284, 18, 108, 210), new(300, 132, 92, 76), Surface);

        // Sidebar tabs become the menu bar
        for (int i = 0; i < 4; i++)
            Part(new(288 + i * 26, 22, 22, 8), new(8 + i * 34, 21, 26, 6), Line);

        // Sidebar buttons become the tool rail
        for (int i = 0; i < 6; i++)
            Part(new(292, 40 + i * 24, 92, 16), new(10, 54 + i * 22, 14, 14), Accent);

        // Save and undo move beside the menus
        for (int i = 0; i < 3; i++)
            Part(new(292 + i * 32, 204, 28, 16), new(156 + i * 18, 18, 12, 12), Accent);

        // The canvas toolbar becomes the status bar
        Part(new(60, 210, 164, 14), new(8, 214, 384, 8), Line);

        // New in version 2: document tabs
        Part(new(34, 36, 56, 12), new(34, 36, 56, 12), Accent, 0, 1);
        Part(new(94, 36, 56, 12), new(94, 36, 56, 12), Line, 0, 1);

        // Pane contents
        foreach (var (y, width) in new[] { (44, 60), (92, 44), (140, 72), (152, 56), (164, 66) })
            Part(new(292, 110, 60, 4), new(308, y, width, 4), Line, 0, 1);

        foreach (var caption in new[] { before, after })
        {
            caption.Width = Width;
            SetTop(caption, 232);
            Children.Add(caption);
        }
        Arrange();
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    /// <summary>Runs the change from the start, or shows the result at once when Windows animations are off.</summary>
    public void Play()
    {
        BeginAnimation(ProgressProperty, null);
        if (!SystemParameters.ClientAreaAnimation)
        {
            Progress = 1;
            return;
        }

        Progress = 0;
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.6))
        {
            // Long enough to take in version 1 first.
            BeginTime = TimeSpan.FromSeconds(1),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private void Part(Rect from, Rect to, string brush, double fromOpacity = 1, double toOpacity = 1)
    {
        var element = new Border { CornerRadius = new(2) };
        element.SetResourceReference(Border.BackgroundProperty, brush);
        // The pale surfaces need an outline to show against a light dialog.
        if (brush == Surface)
        {
            element.BorderThickness = new(1);
            element.SetResourceReference(Border.BorderBrushProperty, Line);
        }
        parts.Add((element, from, to, fromOpacity, toOpacity));
        Children.Add(element);
    }

    private new void Arrange()
    {
        double progress = Progress;
        double Between(double from, double to) => from + (to - from) * progress;

        foreach (var (element, from, to, fromOpacity, toOpacity) in parts)
        {
            SetLeft(element, Between(from.X, to.X));
            SetTop(element, Between(from.Y, to.Y));
            element.Width = Between(from.Width, to.Width);
            element.Height = Between(from.Height, to.Height);
            element.Opacity = Between(fromOpacity, toOpacity);
        }
        before.Opacity = Math.Max(0, 1 - progress * 2);
        after.Opacity = Math.Max(0, progress * 2 - 1);
    }

    private static TextBlock Caption(string text) => new()
    {
        Text = text,
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        TextAlignment = TextAlignment.Center
    };
}
