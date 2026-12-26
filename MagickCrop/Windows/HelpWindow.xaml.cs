using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;

namespace MagickCrop.Windows;

/// <summary>How-to guides that stay open beside the workspace.</summary>
public partial class HelpWindow : FluentWindow
{
    public HelpWindow()
    {
        InitializeComponent();
        Topics.ItemsSource = HelpTopic.All;
        Topics.SelectedIndex = 0;
    }

    private void Topics_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Topics.SelectedItem is not HelpTopic topic)
            return;

        TopicContent.Children.Clear();
        AddText(topic.Title, 22, FontWeights.SemiBold, new(0), AutomationHeadingLevel.Level1);
        AddText(topic.Summary, 14, FontWeights.Normal, new(0, 4, 0, 0));
        foreach (var section in topic.Sections)
        {
            AddText(section.Heading, 15, FontWeights.SemiBold, new(0, 16, 0, 2), AutomationHeadingLevel.Level2);
            foreach (string point in section.Points)
            {
                var row = new DockPanel { Margin = new(0, 4, 0, 0) };
                var bullet = new TextBlock { Text = "•", Width = 14 };
                DockPanel.SetDock(bullet, Dock.Left);
                row.Children.Add(bullet);
                row.Children.Add(new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap });
                TopicContent.Children.Add(row);
            }
        }
        TopicScroller.ScrollToTop();
    }

    private void AddText(string text, double size, FontWeight weight, Thickness margin,
        AutomationHeadingLevel heading = AutomationHeadingLevel.None)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            Margin = margin,
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetHeadingLevel(block, heading);
        TopicContent.Children.Add(block);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
            Close();
    }
}
