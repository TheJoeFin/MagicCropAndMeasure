using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MagickCrop;

public partial class EditorSurface
{
    internal event EventHandler? WorkspaceStatusChanged;
    internal event EventHandler? WorkspaceCapabilitiesChanged;
    private bool workspaceFeatureProbeStarted;
    private Point? workspacePointer;
    internal FrameworkElement? WorkspaceNavigator { get; private set; }
    internal bool WorkspaceAllowsOutsideHandles => allowHandlesOutsideImage;
    internal FrameworkElement? WorkspaceMeasurements { get; private set; }
    private readonly TextBlock measurementSummary = new() { Margin = new(8), TextWrapping = TextWrapping.Wrap };
    private UIElement? inspectedMeasurement;

    internal FrameworkElement PrepareWorkspaceOptions()
    {
        DetachFromPanel(BottomBorder);
        AdoptEditorResources(BottomBorder);
        BottomBorder.Visibility = Visibility.Visible;
        BottomBorder.Padding = new Thickness(8);
        LegacyEditorHeader.Visibility = Visibility.Collapsed;
        LegacyToolsHeader.Visibility = Visibility.Collapsed;
        SaveAndOpenDestFolderPanel.Visibility = Visibility.Collapsed;
        ToolCategories.Template = (ControlTemplate)Resources["WorkspaceToolSections"];
        if (MeasureToolsPanel.Parent is GroupBox measurementToolsGroup)
            measurementToolsGroup.Visibility = Visibility.Collapsed;
        foreach (var button in AllToolToggles())
            button.Visibility = Visibility.Collapsed;

        DetachFromPanel(MeasurementButtonPanel);
        AdoptEditorResources(MeasurementButtonPanel);
        HideMeasurementsToggle.Visibility = Visibility.Collapsed;
        CloseMeasurementButton.Visibility = Visibility.Collapsed;
        var measurements = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Children = { measurementSummary, MeasurementButtonPanel } }
        };
        WorkspaceMeasurements = measurements;
        RefreshWorkspaceMeasurementDetails();
        PrepareWorkspaceHistogram();
        PrepareWorkspaceMarkup();
        PrepareWorkspaceNavigator();

        ToolCategories.SelectedItem = MeasureTabItem;
        SetOverlayEditing(measure: true, markup: false, construction: true);
        BottomBorder.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnWorkspaceMouseUp), handledEventsToo: true);
        BottomBorder.AddHandler(Keyboard.PreviewKeyUpEvent, new KeyEventHandler(OnWorkspaceKeyUp), handledEventsToo: true);
        return BottomBorder;
    }

    private void PrepareWorkspaceNavigator()
    {
        CanvasNavigationBar.Visibility = Visibility.Collapsed;
        MainGrid.ContextMenu = null;
        DetachFromPanel(CanvasZoomSlider);
        DetachFromPanel(CanvasZoomText);
        DetachFromPanel(CanvasMiniMap);

        CanvasZoomSlider.ClearValue(WidthProperty);
        CanvasZoomSlider.Margin = new Thickness(0, 4, 0, 8);
        CanvasZoomText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        CanvasZoomText.Margin = new Thickness(0);
        DockPanel.SetDock(CanvasZoomText, Dock.Right);
        var zoomLabel = new TextBlock { Text = "Zoom" };
        zoomLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var zoomHeader = new DockPanel
        {
            Children = { CanvasZoomText, zoomLabel }
        };

        CanvasMiniMap.Margin = new Thickness(0);
        CanvasMiniMap.HorizontalAlignment = HorizontalAlignment.Center;
        CanvasMiniMap.VerticalAlignment = VerticalAlignment.Top;
        WorkspaceNavigator = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(8),
                Children = { zoomHeader, CanvasZoomSlider, CanvasMiniMap }
            }
        };
        showMiniMap = true;
    }

    internal void RefreshWorkspaceHandleBounds() => ApplyAllowOutsideHandles(appSettings.AllowHandlesOutsideImage);

    private static void DetachFromPanel(FrameworkElement element)
    {
        if (element.Parent is Panel panel)
            panel.Children.Remove(element);
    }

    private void AdoptEditorResources(FrameworkElement element)
    {
        element.DataContext = ViewModel;
        NameScope.SetNameScope(element, NameScope.GetNameScope(this));
        element.Resources.MergedDictionaries.Add(Resources);
    }

    internal async Task RunEditorActionAsync(WorkspaceAction action, object source)
    {
        if (await TryRunWorkspaceImageActionAsync(action))
            return;
        if (await TryRunWorkspaceMarkupActionAsync(action))
            return;

        ToggleButton? tool = action switch
        {
            WorkspaceAction.Distance => MeasureDistanceToggle,
            WorkspaceAction.Angle => MeasureAngleToggle,
            WorkspaceAction.Rectangle => RectangleMeasureToggle,
            WorkspaceAction.Circle => CircleMeasureToggle,
            WorkspaceAction.Polygon => PolygonMeasureToggle,
            WorkspaceAction.HorizontalGuide => HorizontalLineRadio,
            WorkspaceAction.VerticalGuide => VerticalLineToggle,
            WorkspaceAction.MeasureInk => DrawingLinesToggle,
            WorkspaceAction.ConstructionEdge => ConstructionEdgeToggle,
            WorkspaceAction.ConstructionPoint => ConstructionPointToggle,
            WorkspaceAction.ConstructionLine => ConstructionLineToggle,
            WorkspaceAction.ConstructionBoundary => ConstructionBoundaryToggle,
            WorkspaceAction.ConstructionFace => ConstructionFaceToggle,
            _ => null
        };
        if (tool is not null)
        {
            bool construction = tool.Tag is string tag && tag.StartsWith("Construction", StringComparison.Ordinal);
            CancelWorkspaceGesture();
            CancelWorkspacePickers();
            DeactivateAllMarkupTools();
            if (!construction)
                CancelWorkspaceTransforms();
            if (!construction || !HasWorkspaceTransform())
                ToolCategories.SelectedItem = MeasureTabItem;
            SetOverlayEditing(measure: true, markup: false, construction: true);
            tool.IsChecked = true;
            return;
        }

        if (IsTransformTool(action))
        {
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            LocalAdjustmentCheckBox.IsChecked = false;
            DeactivateAllMarkupTools();
            UncheckAllBut();
            ToolCategories.SelectedItem = TransformTabItem;
            SetOverlayEditing(measure: false, markup: false, construction: true);
        }
        else if (action is WorkspaceAction.RotateClockwise or WorkspaceAction.RotateCounterclockwise or
            WorkspaceAction.FlipHorizontal or WorkspaceAction.FlipVertical)
        {
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            LocalAdjustmentCheckBox.IsChecked = false;
            FlushDocumentEdits();
        }

        var args = new RoutedEventArgs();
        switch (action)
        {
            case WorkspaceAction.Pan:
                CancelWorkspaceGesture();
                CancelWorkspaceTransforms();
                CancelWorkspacePickers();
                LocalAdjustmentCheckBox.IsChecked = false;
                DeactivateAllMarkupTools();
                UncheckAllBut();
                SetOverlayEditing(measure: true, markup: false, construction: true);
                break;
            case WorkspaceAction.Calibration:
                await SetImageScaleAsync(source);
                break;
            case WorkspaceAction.MeasureOptions:
                ToolCategories.SelectedItem = MeasureTabItem;
                break;
            case WorkspaceAction.HideMeasurements:
                HideMeasurementsToggle.IsChecked = HideMeasurementsToggle.IsChecked != true;
                break;
            case WorkspaceAction.ClearMeasurements:
                CancelWorkspaceTransforms();
                CloseMeasurementButton_Click(source, args);
                FlushDocumentEdits();
                break;
            case WorkspaceAction.Fit:
                CenterAndZoomToFit();
                break;
            case WorkspaceAction.ResetView:
                ResetCanvasNavigation();
                break;
            case WorkspaceAction.ActualSize:
                ShowActualImageSize();
                break;
            case WorkspaceAction.FitTransform:
                FitTransformButton_Click(source, args);
                break;
            case WorkspaceAction.ToggleAllowOutside:
                SetAllowOutsideHandles(!appSettings.AllowHandlesOutsideImage);
                break;
            case WorkspaceAction.Crop:
                ShowCroppingControls();
                await RunCropDetectionAsync();
                break;
            case WorkspaceAction.Resize:
                StretchMenuItem_Click(source, args);
                break;
            case WorkspaceAction.Perspective:
                await BeginPerspectiveAsync(source);
                break;
            case WorkspaceAction.TriFold:
                TriFoldCorrectionMenuItem_Click(source, args);
                break;
            case WorkspaceAction.UnWarp:
                ShowUnWarpControls();
                await RunUnWarpDetectionAsync();
                break;
            case WorkspaceAction.EdgeCorrection:
                EdgeCorrectionMenuItem_Click(source, args);
                break;
            case WorkspaceAction.GridStraighten:
                GridStraightenMenuItem_Click(source, args);
                break;
            case WorkspaceAction.PreciseRotate:
                PreciseRotateMenuItem_Click(source, args);
                break;
            case WorkspaceAction.AspectRatio:
                await ChooseAspectRatioAsync(source);
                break;
            case WorkspaceAction.RotateClockwise:
                await ViewModel.Rotate90CwCommand.ExecuteAsync(null);
                break;
            case WorkspaceAction.RotateCounterclockwise:
                await ViewModel.Rotate90CcwCommand.ExecuteAsync(null);
                break;
            case WorkspaceAction.FlipHorizontal:
                await ViewModel.FlipHorizontalCommand.ExecuteAsync(null);
                break;
            case WorkspaceAction.FlipVertical:
                await ViewModel.FlipVerticalCommand.ExecuteAsync(null);
                break;
            case WorkspaceAction.ResetImage:
                await ResetToOriginalAsync(source);
                break;
        }
    }

    internal static bool IsTransformTool(WorkspaceAction action) => action is WorkspaceAction.Crop or WorkspaceAction.Resize
        or WorkspaceAction.Perspective or WorkspaceAction.TriFold or WorkspaceAction.UnWarp or WorkspaceAction.EdgeCorrection
        or WorkspaceAction.GridStraighten or WorkspaceAction.PreciseRotate;

    internal void RouteWorkspaceKeyDown(object sender, KeyEventArgs e)
    {
        if (!ViewModel.IsBusy)
            FluentWindow_PreviewKeyDown(sender, e);
    }

    private bool CancelWorkspaceToolOnEscape()
    {
        if (markupTextControls.FirstOrDefault(control => control.IsEditing) is { } edit)
        {
            edit.CancelEdit();
            return true;
        }
        bool toolWasActive = HasWorkspaceTransform() || activeCanvasTool != CanvasTool.None || markupEditing ||
            isObjectEraseMode || isWhitePointPickerMode || isBlackPointPickerMode ||
            ThresholdPanel.Visibility == Visibility.Visible || LocalAdjustmentCheckBox.IsChecked == true;
        if (!toolWasActive)
            return false;
        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        CancelWorkspacePickers();
        LocalAdjustmentCheckBox.IsChecked = false;
        DeactivateAllMarkupTools();
        UncheckAllBut();
        SetOverlayEditing(measure: true, markup: false, construction: true);
        ReportWorkspaceViewport();
        return true;
    }

    internal void RouteWorkspaceKeyUp(object sender, KeyEventArgs e)
    {
        FluentWindow_PreviewKeyUp(sender, e);
        QueueDocumentCommit();
    }

    internal bool HasWorkspaceTransform() => CropButtonPanel.Visibility == Visibility.Visible ||
        TransformButtonPanel.Visibility == Visibility.Visible || ResizeButtonsPanel.Visibility == Visibility.Visible ||
        isTriFoldMode || isUnWarpMode || isEdgeCorrectionMode || isGridStraightenMode || isRotateMode;

    private void CancelWorkspaceTransforms()
    {
        HideCroppingControls();
        HideTransformControls();
        if (ResizeButtonsPanel.Visibility == Visibility.Visible)
            HideResizeControls();
        HideTriFoldControls();
        HideUnWarpControls();
        HideEdgeCorrectionControls();
        HideGridStraightenControls();
        HideObjectEraseControls();
        if (isRotateMode)
            ToggleRotateMode(false);
    }

    private void SelectWorkspaceMeasurement(UIElement target)
    {
        if (documentSession is null || target is MarkupShapeControl)
            return;
        inspectedMeasurement = target;
        RefreshWorkspaceMeasurementDetails();
    }

    private void RefreshWorkspaceMeasurementDetails()
    {
        if (inspectedMeasurement is not null && !ShapeCanvas.Children.Contains(inspectedMeasurement))
            inspectedMeasurement = null;
        string selected = inspectedMeasurement switch
        {
            DistanceMeasurementControl control => $"Distance: {control.DistanceTextBlock.Text}",
            AngleMeasurementControl control => $"Angle: {control.AngleTextBlock.Text}",
            RectangleMeasurementControl control => $"Rectangle: {control.RectangleTextBlock.Text}",
            PolygonMeasurementControl control => $"Polygon: {control.PolygonTextBlock.Text}",
            CircleMeasurementControl control => $"Circle: {control.CircleTextBlock.Text}",
            StrokeLengthDisplay control => $"Stroke length: {control.DistanceTextBlock.Text}",
            HorizontalLineControl => "Horizontal guide selected",
            VerticalLineControl => "Vertical guide selected",
            ConstructionOverlayControl => "Construction selected",
            _ => "Select a measurement handle to inspect it."
        };
        int count = measurementTools.Count + angleMeasurementTools.Count + rectangleMeasurementTools.Count +
            circleMeasurementTools.Count + polygonMeasurementTools.Count + verticalLineControls.Count +
            horizontalLineControls.Count + strokeMeasurements.Count;
        measurementSummary.Text = $"{count} measurements and guides\n{selected}";
    }

    internal string WorkspaceViewportStatus => workspacePointer is { } point
        ? $"{point.X:0}, {point.Y:0} px  |  {canvasScale.ScaleX:P0}" : $"{canvasScale.ScaleX:P0}";

    internal string WorkspaceActiveTool => activeCanvasTool switch
    {
        CanvasTool.HorizontalGuide => "Horizontal guide",
        CanvasTool.VerticalGuide => "Vertical guide",
        CanvasTool.Ink => "Freehand length",
        CanvasTool.ConstructionBoundary => "Find boundary point",
        CanvasTool.ConstructionFace => "Select construction faces",
        CanvasTool.ConstructionEdge => "Construction edge",
        CanvasTool.ConstructionLine => "Construction line",
        CanvasTool.ConstructionPoint => "Construction point",
        not CanvasTool.None => activeCanvasTool.ToString(),
        _ when isMarkupPenMode => "Markup pen",
        _ when isMarkupHighlighterMode => "Highlighter",
        _ when isMarkupSelectMode => "Select markup",
        _ when isMarkupTextMode => "Markup text",
        _ when isMarkupShapeMode => $"Markup {activeMarkupShapeType}",
        _ when markupEditing && MarkupCanvas.IsHitTestVisible && MarkupCanvas.EditingMode == InkCanvasEditingMode.EraseByStroke => "Markup eraser",
        _ when CropButtonPanel.Visibility == Visibility.Visible => "Crop",
        _ when ResizeButtonsPanel.Visibility == Visibility.Visible => "Resize",
        _ when isTriFoldMode => "Tri-fold",
        _ when isUnWarpMode => "Un-warp",
        _ when isEdgeCorrectionMode => "Edge correction",
        _ when isGridStraightenMode => "Grid straighten",
        _ when isRotateMode => "Precise rotation",
        _ when TransformButtonPanel.Visibility == Visibility.Visible => "Perspective",
        _ when isObjectEraseMode => "Object erase",
        _ when isWhitePointPickerMode => "White point",
        _ when isBlackPointPickerMode => "Black point",
        _ when LocalAdjustmentCheckBox.IsChecked == true => "Local area",
        _ => "Pan"
    };

    private void ShowActualImageSize()
    {
        if (MainImage.Source is not BitmapSource image || MainImage.ActualWidth <= 0 || MainImage.ActualHeight <= 0)
            return;

        DpiScale dpi = VisualTreeHelper.GetDpi(MainImage);
        Rect bounds = new Rect(MainImage.RenderSize);
        Rect onCanvas = MainImage.TransformToVisual(ShapeCanvas).TransformBounds(bounds);
        StopCanvasTranslateAnimation();
        canvasScale.CenterX = canvasScale.CenterY = 0;
        canvasScale.ScaleX = image.PixelWidth / (bounds.Width * dpi.DpiScaleX);
        canvasScale.ScaleY = image.PixelHeight / (bounds.Height * dpi.DpiScaleY);
        canvasTranslate.X = MainGrid.ActualWidth / 2 - (CanvasOriginOffset + onCanvas.X + bounds.Width / 2) * canvasScale.ScaleX;
        canvasTranslate.Y = MainGrid.ActualHeight / 2 - (CanvasOriginOffset + onCanvas.Y + bounds.Height / 2) * canvasScale.ScaleY;
        UpdateCanvasNavigationUi();
    }

    private void ReportWorkspacePointer(Point point)
    {
        if (documentSession is null || MainImage.Source is not BitmapSource)
            return;
        workspacePointer = ConvertCanvasToImageCoordinates(point);
        ReportWorkspaceViewport();
    }

    private void ReportWorkspaceViewport() => WorkspaceStatusChanged?.Invoke(this, EventArgs.Empty);

    private ContentPresenter GetActionDialogHost(object source) =>
        (source is DependencyObject element ? EditorDialogs.GetHost(element) : null) ?? Presenter;
}
