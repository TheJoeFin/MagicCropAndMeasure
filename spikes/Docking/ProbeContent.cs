using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MagickCrop.DockingSpike;

internal sealed record SpikeDocument(string Title)
{
    internal Guid Id { get; } = Guid.NewGuid();
    internal int ProbeCount { get; set; }
}

internal sealed class DocumentTab
{
    internal SpikeDocument Session { get; }
    public string Title => Session.Title;
    public FrameworkElement View { get; }

    internal DocumentTab(SpikeDocument session)
    {
        Session = session;
        var text = new TextBox
        {
            Text = $"Disposable notes for {Title}",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 100,
        };
        AutomationProperties.SetName(text, $"Notes for {Title}");
        View = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock
                {
                    Text = $"{Title} | Session {Session.Id.ToString("N")[..8]}",
                    Margin = new Thickness(0, 0, 0, 8),
                },
                text,
            },
        };
    }
}

internal sealed record PaneSlot(string Id, string Title, ICommand Probe, ICommand PickFile, ICommand NextDocument);

internal sealed class ProbeCommand(Action<object?> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute(parameter);
}

public sealed class RibbonCommandSource : DependencyObject
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(SpikeWindow), typeof(RibbonCommandSource));

    public SpikeWindow? Shell
    {
        get => (SpikeWindow?)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }
}

public sealed class EditorHost : Decorator
{
    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(
        nameof(View), typeof(FrameworkElement), typeof(EditorHost),
        new PropertyMetadata(null, (owner, _) =>
        {
            var host = (EditorHost)owner;
            if (host.IsLoaded)
                host.AttachView();
        }));

    public FrameworkElement? View
    {
        get => (FrameworkElement?)GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    public EditorHost()
    {
        Loaded += (_, _) => AttachView();
        Unloaded += (_, _) => Child = null;
    }

    private void AttachView()
    {
        if (View is { } view && VisualTreeHelper.GetParent(view) is EditorHost previous && previous != this)
            previous.Child = null;
        Child = View;
    }
}
