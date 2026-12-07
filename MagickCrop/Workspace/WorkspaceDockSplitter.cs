using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Layout;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace MagickCrop.Workspace;

internal static class WorkspaceDockSplitter
{
    private static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(WorkspaceDockSplitter), new PropertyMetadata(false));

    private static readonly DependencyProperty DragProperty = DependencyProperty.RegisterAttached(
        "Drag", typeof(ResizeDrag), typeof(WorkspaceDockSplitter));

    static WorkspaceDockSplitter()
    {
        // Class handlers run before AvalonDock's handlers. Its separate preview HWND can be
        // closed reentrantly during Show when a stylus-promoted press starts the drag.
        EventManager.RegisterClassHandler(typeof(LayoutGridResizerControl), Thumb.DragStartedEvent, new DragStartedEventHandler(OnDragStarted));
        EventManager.RegisterClassHandler(typeof(LayoutGridResizerControl), Thumb.DragDeltaEvent, new DragDeltaEventHandler(OnDragDelta));
        EventManager.RegisterClassHandler(typeof(LayoutGridResizerControl), Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnDragCompleted));
    }

    internal static void Enable(DockingManager dock) => dock.SetValue(EnabledProperty, true);

    private static (Grid Grid, bool Columns)? GetWorkspaceGrid(LayoutGridResizerControl splitter) =>
        splitter.Parent is Grid grid && grid is ILayoutControl { Model: ILayoutOrientableGroup group } &&
        group.Root?.Manager is DockingManager dock && (bool)dock.GetValue(EnabledProperty)
            ? (grid, group.Orientation == Orientation.Horizontal)
            : null;

    private static void OnDragStarted(object sender, DragStartedEventArgs e)
    {
        if (e.OriginalSource is not LayoutGridResizerControl splitter || splitter != sender ||
            GetWorkspaceGrid(splitter) is not (var grid, var columns))
            return;

        e.Handled = true;
        ClearDrag(splitter);
        int index = grid.Children.IndexOf(splitter);
        if (index < 1 || GetPane(grid, grid.Children[index - 1], columns) is not { } before)
            return;

        // A hidden pane and its splitter occupy zero space; resize the next visible pane.
        for (int i = index + 1; i < grid.Children.Count; i++)
        {
            if (GetPane(grid, grid.Children[i], columns) is not { } after)
                continue;

            var preview = ResizePreview.Attach(splitter, columns);
            splitter.SetValue(DragProperty, new ResizeDrag(grid, columns, before, after, preview));
            splitter.Unloaded += OnUnloaded;
            break;
        }
    }

    private static void OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (e.OriginalSource is not LayoutGridResizerControl splitter || splitter != sender)
            return;

        if (splitter.GetValue(DragProperty) is ResizeDrag drag)
        {
            e.Handled = true;
            drag.Move(e.HorizontalChange, e.VerticalChange);
        }
        else if (GetWorkspaceGrid(splitter) is not null)
            e.Handled = true;
    }

    private static void OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (e.OriginalSource is not LayoutGridResizerControl splitter || splitter != sender)
            return;

        var drag = ClearDrag(splitter);
        if (drag is null && GetWorkspaceGrid(splitter) is null)
            return;

        e.Handled = true;
        if (drag is not null && !e.Canceled && splitter.IsLoaded && splitter.Parent == drag.Grid)
            drag.Commit();
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e) => ClearDrag((LayoutGridResizerControl)sender);

    private static ResizeDrag? ClearDrag(LayoutGridResizerControl splitter)
    {
        if (splitter.GetValue(DragProperty) is not ResizeDrag drag)
            return null;

        splitter.Unloaded -= OnUnloaded;
        splitter.ClearValue(DragProperty);
        drag.RemovePreview();
        return drag;
    }

    private static Pane? GetPane(Grid grid, UIElement element, bool columns)
    {
        if (element is not ILayoutControl layout)
            return null;

        var (size, minimum) = columns
            ? (grid.ColumnDefinitions[Grid.GetColumn(element)].ActualWidth, grid.ColumnDefinitions[Grid.GetColumn(element)].MinWidth)
            : (grid.RowDefinitions[Grid.GetRow(element)].ActualHeight, grid.RowDefinitions[Grid.GetRow(element)].MinHeight);
        if (size <= 0)
            return null;

        return layout.Model switch
        {
            LayoutPanel panel => CreatePane(panel),
            LayoutAnchorablePane pane => CreatePane(pane),
            LayoutAnchorablePaneGroup group => CreatePane(group),
            LayoutDocumentPane pane => CreatePane(pane),
            LayoutDocumentPaneGroup group => CreatePane(group),
            _ => null
        };

        Pane CreatePane<T>(LayoutPositionableGroup<T> model) where T : class, ILayoutElement
        {
            GridLength original = columns ? model.DockWidth : model.DockHeight;
            return new(size, minimum, delta =>
            {
                double resized = size + delta;
                var length = original.IsStar
                    ? new GridLength(original.Value * (resized / size), GridUnitType.Star)
                    : new GridLength(resized);
                if (columns)
                    model.DockWidth = length;
                else
                    model.DockHeight = length;
            });
        }
    }

    private sealed record Pane(double Size, double Minimum, Action<double> Resize);

    private sealed class ResizeDrag(Grid grid, bool columns, Pane before, Pane after, ResizePreview? preview)
    {
        private double delta;
        internal Grid Grid { get; } = grid;

        internal void Move(double horizontal, double vertical)
        {
            delta = Math.Clamp(columns ? horizontal : vertical,
                -Math.Max(0, before.Size - before.Minimum), Math.Max(0, after.Size - after.Minimum));
            preview?.Move(delta);
        }

        internal void RemovePreview() => preview?.Remove();

        internal void Commit()
        {
            if (delta == 0)
                return;
            before.Resize(delta);
            after.Resize(-delta);
        }
    }

    private sealed class ResizePreview(LayoutGridResizerControl splitter, bool columns, AdornerLayer layer) : Adorner(splitter)
    {
        private double delta;

        internal static ResizePreview? Attach(LayoutGridResizerControl splitter, bool columns)
        {
            if (AdornerLayer.GetAdornerLayer(splitter) is not { } layer)
                return null;

            var preview = new ResizePreview(splitter, columns, layer)
            {
                IsHitTestVisible = false,
                Opacity = splitter.OpacityWhileDragging
            };
            layer.Add(preview);
            return preview;
        }

        internal void Move(double offset)
        {
            delta = offset;
            InvalidateVisual();
        }

        internal void Remove() => layer.Remove(this);

        protected override void OnRender(DrawingContext drawingContext) =>
            drawingContext.DrawRectangle(splitter.BackgroundWhileDragging, null,
                new Rect(columns ? delta : 0, columns ? 0 : delta, ActualWidth, ActualHeight));
    }
}