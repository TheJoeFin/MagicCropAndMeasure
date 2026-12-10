using MagickCrop.Controls;
using MagickCrop.Helpers;
using MagickCrop.Models;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Automation;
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
    private readonly TextBlock measurementSummary = new()
    {
        TextWrapping = TextWrapping.Wrap,
        ToolTip = "Select a measurement handle to inspect its value"
    };
    private readonly TextBlock measurementDetails = new() { TextWrapping = TextWrapping.Wrap };
    private UIElement? inspectedMeasurement;

    internal void PrepareWorkspaceViews()
    {
        DetachFromPanel(BottomBorder);
        PrepareWorkspaceMeasurements();
        RefreshWorkspaceMeasurementDetails();
        PrepareWorkspaceHistogram();
        PrepareWorkspaceNavigator();
        PrepareWorkspaceOptions();

        SetOverlayEditing(measure: true, markup: false, construction: true);
    }

    private void PrepareWorkspaceMeasurements()
    {
        DetachFromPanel(SetImageScaleButton);
        DetachFromPanel(ScaleInput);
        DetachFromPanel(MeasurementUnits);

        SetImageScaleButton.Width = 28;
        SetImageScaleButton.Height = 26;
        SetImageScaleButton.MinWidth = SetImageScaleButton.MinHeight = 0;
        SetImageScaleButton.Margin = SetImageScaleButton.Padding = new Thickness(0);
        SetImageScaleButton.Content = null;
        SetImageScaleButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Transparent;
        AutomationProperties.SetName(SetImageScaleButton, "Set image scale");
        DockPanel.SetDock(SetImageScaleButton, Dock.Right);

        var title = new TextBlock { Text = "Calibration", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var calibrationHeader = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { SetImageScaleButton, title } };
        var fields = new Grid();
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        AddField(ScaleInput, "Scale (unit/px)", 0, new Thickness(0, 0, 4, 0));
        AddField(MeasurementUnits, "Unit", 1, new Thickness(4, 0, 0, 0));

        var body = new StackPanel
        {
            Margin = new Thickness(6),
            Children = { measurementSummary, measurementDetails, calibrationHeader, fields }
        };
        AutomationProperties.SetAutomationId(measurementSummary, "MeasurementSummary");
        measurementDetails.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        AdoptEditorResources(body);
        WorkspaceMeasurements = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };

        void AddField(Control input, string label, int column, Thickness margin)
        {
            input.ClearValue(WidthProperty);
            input.MinWidth = 0;
            input.Margin = new Thickness(0);
            input.HorizontalAlignment = HorizontalAlignment.Stretch;
            var caption = new Label { Content = label, Target = input, FontSize = 11, Padding = new Thickness(0, 0, 0, 2) };
            caption.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
            var field = new StackPanel { Margin = margin, Children = { caption, input } };
            Grid.SetColumn(field, column);
            fields.Children.Add(field);
        }
    }

    private void PrepareWorkspaceNavigator()
    {
        CanvasNavigationBar.Visibility = Visibility.Collapsed;
        MainGrid.ContextMenu = null;
        MainGrid.ClearValue(BackgroundProperty);
        MainGrid.Style = (Style)Resources["WorkspaceCanvas"];
        DetachFromPanel(CanvasZoomSlider);
        DetachFromPanel(CanvasZoomText);
        DetachFromPanel(CanvasMiniMap);

        CanvasZoomSlider.ClearValue(WidthProperty);
        CanvasZoomSlider.Margin = new Thickness(6, 0, 6, 0);
        CanvasZoomSlider.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(CanvasZoomSlider, "Zoom");
        CanvasZoomText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        CanvasZoomText.Margin = new Thickness(0);
        CanvasZoomText.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(CanvasZoomText, Dock.Right);
        var zoomIcon = new Wpf.Ui.Controls.SymbolIcon
        {
            Symbol = Wpf.Ui.Controls.SymbolRegular.ZoomIn24,
            FontSize = 15,
            ToolTip = "Zoom",
            VerticalAlignment = VerticalAlignment.Center
        };
        var zoomHeader = new DockPanel
        {
            MinHeight = 24,
            Children = { CanvasZoomText, zoomIcon, CanvasZoomSlider }
        };

        CanvasMiniMap.UseDockedLayout();
        CanvasMiniMap.Margin = new Thickness(0, 5, 0, 0);
        CanvasMiniMap.HorizontalAlignment = HorizontalAlignment.Center;
        CanvasMiniMap.VerticalAlignment = VerticalAlignment.Top;
        WorkspaceNavigator = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(6),
                Children = { zoomHeader, CanvasMiniMap }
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

    // The Apply button of the transform or image tool that is open, whatever canvas tool is also active.
    private ButtonBase? WorkspaceApplyButton =>
        (ActiveTransformTool != CanvasTool.None ? ActiveTransformTool : ActiveImageTool) switch
        {
            CanvasTool.Crop => ApplyCropButton,
            CanvasTool.Perspective => ApplyTransformButton,
            CanvasTool.Resize => ApplyResizeButton,
            CanvasTool.EdgeExtension => ApplyEdgeExtensionButton,
            CanvasTool.TriFold => ApplyTriFoldButton,
            CanvasTool.UnWarp => ApplyUnWarpButton,
            CanvasTool.EdgeCorrection => ApplyEdgeCorrectionButton,
            CanvasTool.GridStraighten => ApplyGridStraightenButton,
            CanvasTool.PreciseRotate => ApplyRotationButton,
            CanvasTool.ObjectErase => ApplyObjectEraseButton,
            CanvasTool.WhiteboardMove => ApplyWhiteboardMoveButton,
            CanvasTool.Threshold => ApplyThresholdButton,
            _ => null
        };

    /// <summary>Whether Enter has a visible, enabled Apply to press.</summary>
    internal bool CanApplyWorkspaceTool => !ViewModel.IsBusy && !HasOpenEditorDialog &&
        WorkspaceApplyButton is { IsEnabled: true, IsVisible: true };

    /// <summary>A dialog shown in the editor's own host covers the canvas and owns the keyboard.</summary>
    internal bool HasOpenEditorDialog => Presenter.Content is not null;

    internal async Task RunEditorActionAsync(WorkspaceAction action, object source)
    {
        if (action == WorkspaceAction.ApplyTool)
        {
            if (CanApplyWorkspaceTool)
                WorkspaceApplyButton!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            return;
        }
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
            ShowWorkspaceOptions(construction ? OptionContext.Construction : OptionContext.None);
            SetOverlayEditing(measure: true, markup: false, construction: true);
            UncheckAllBut(tool);
            return;
        }

        if (IsTransformTool(action))
        {
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            SetLocalArea(false);
            DeactivateAllMarkupTools();
            UncheckAllBut();
            ShowWorkspaceOptions(OptionContext.None);
            SetOverlayEditing(measure: false, markup: false, construction: true);
        }
        else if (action is WorkspaceAction.RotateClockwise or WorkspaceAction.RotateCounterclockwise or
            WorkspaceAction.FlipHorizontal or WorkspaceAction.FlipVertical)
        {
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            SetLocalArea(false);
            FlushDocumentEdits();
        }

        var args = new RoutedEventArgs();
        switch (action)
        {
            case WorkspaceAction.Pan:
                CancelWorkspaceGesture();
                CancelWorkspaceTransforms();
                CancelWorkspacePickers();
                SetLocalArea(false);
                DeactivateAllMarkupTools();
                UncheckAllBut();
                ShowWorkspaceOptions(OptionContext.None);
                SetOverlayEditing(measure: true, markup: false, construction: true);
                break;
            case WorkspaceAction.Calibration:
                await SetImageScaleAsync(source);
                break;
            case WorkspaceAction.MeasureOptions:
                ShowWorkspaceOptions(OptionContext.Construction);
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
                BeginResize();
                break;
            case WorkspaceAction.EdgeExtension:
                ShowEdgeExtensionControls();
                break;
            case WorkspaceAction.Perspective:
                await BeginPerspectiveAsync(source);
                break;
            case WorkspaceAction.TriFold:
                ShowTriFoldControls();
                break;
            case WorkspaceAction.UnWarp:
                ShowUnWarpControls();
                await RunUnWarpDetectionAsync();
                break;
            case WorkspaceAction.EdgeCorrection:
                ShowEdgeCorrectionControls();
                break;
            case WorkspaceAction.GridStraighten:
                ShowGridStraightenControls();
                break;
            case WorkspaceAction.PreciseRotate:
                BeginPreciseRotation();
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

    private static bool IsTransformTool(WorkspaceAction action) => action is WorkspaceAction.Crop or WorkspaceAction.Resize
        or WorkspaceAction.EdgeExtension or WorkspaceAction.Perspective or WorkspaceAction.TriFold or WorkspaceAction.UnWarp or WorkspaceAction.EdgeCorrection
        or WorkspaceAction.GridStraighten or WorkspaceAction.PreciseRotate;

    internal void RouteWorkspaceKeyDown(object sender, KeyEventArgs e)
    {
        if (!ViewModel.IsBusy)
            FluentWindow_PreviewKeyDown(sender, e);
    }

    internal bool CancelWorkspaceToolOnEscape()
    {
        if (markupTextControls.FirstOrDefault(control => control.IsEditing) is { } edit)
        {
            edit.CancelEdit();
            return true;
        }
        bool toolWasActive = ActiveTool != CanvasTool.None || markupEditing || workspaceOptionContext != OptionContext.None;
        if (!toolWasActive)
            return false;
        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        CancelWorkspacePickers();
        SetLocalArea(false);
        DeactivateAllMarkupTools();
        UncheckAllBut();
        ShowWorkspaceOptions(OptionContext.None);
        SetOverlayEditing(measure: true, markup: false, construction: true);
        ReportWorkspaceViewport();
        return true;
    }

    internal void RouteWorkspaceKeyUp(object sender, KeyEventArgs e)
    {
        FluentWindow_PreviewKeyUp(sender, e);
        OnWorkspaceKeyUp(sender, e);
    }

    internal bool HasWorkspaceTransform() => ActiveTransformTool != CanvasTool.None;

    private void CancelWorkspaceTransforms()
    {
        HideCroppingControls();
        HideTransformControls();
        if (geometryTool == CanvasTool.Resize)
            HideResizeControls();
        HideEdgeExtensionControls();
        HideTriFoldControls();
        HideUnWarpControls();
        HideEdgeCorrectionControls();
        HideGridStraightenControls();
        HideObjectEraseControls();
        HideWhiteboardMoveControls();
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
        string? selected = inspectedMeasurement switch
        {
            DistanceMeasurementControl control => $"Distance: {control.DistanceTextBlock.Text}",
            AngleMeasurementControl control => $"Angle: {control.AngleTextBlock.Text}",
            RectangleMeasurementControl control => $"Rectangle: {control.RectangleTextBlock.Text}",
            PolygonMeasurementControl control => $"Polygon: {control.PolygonTextBlock.Text}",
            CircleMeasurementControl control => $"Circle: {control.CircleTextBlock.Text}",
            StrokeLengthDisplay control => $"Stroke length: {control.DistanceTextBlock.Text}",
            HorizontalLineControl => "Horizontal guide",
            VerticalLineControl => "Vertical guide",
            ConstructionOverlayControl => "Construction",
            _ => null
        };
        int measures = measurementTools.Count + angleMeasurementTools.Count + rectangleMeasurementTools.Count +
            circleMeasurementTools.Count + polygonMeasurementTools.Count + strokeMeasurements.Count;
        int guides = verticalLineControls.Count + horizontalLineControls.Count;
        string measureCount = $"{measures} {(measures == 1 ? "measurement" : "measurements")}";
        string guideCount = $"{guides} {(guides == 1 ? "guide" : "guides")}";
        measurementSummary.Text = (measures, guides) switch
        {
            (0, 0) => "No measurements or guides",
            (0, _) => guideCount,
            (_, 0) => measureCount,
            _ => $"{measureCount}, {guideCount}"
        };
        measurementDetails.Text = selected;
        measurementDetails.Visibility = selected is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal string WorkspaceViewportStatus => workspacePointer is { } point
        ? $"{point.X:0}, {point.Y:0} px  |  {canvasScale.ScaleX:P0}" : $"{canvasScale.ScaleX:P0}";

    internal (WorkspaceAction Action, string Label) WorkspaceActiveTool => DescribeTool(ActiveTool);

    // The rail names its tiles with the labels the status bar shows, which tell measure and markup tools apart.
    internal static string? ToolLabel(WorkspaceAction action) => Enum.GetValues<CanvasTool>().Select(DescribeTool)
        .Where(tool => tool.Action == action).Select(tool => tool.Label).FirstOrDefault();

    private static (WorkspaceAction Action, string Label) DescribeTool(CanvasTool tool) => tool switch
    {
        CanvasTool.Distance => (WorkspaceAction.Distance, "Distance"),
        CanvasTool.Angle => (WorkspaceAction.Angle, "Angle"),
        CanvasTool.Rectangle => (WorkspaceAction.Rectangle, "Rectangle"),
        CanvasTool.Polygon => (WorkspaceAction.Polygon, "Polygon"),
        CanvasTool.Circle => (WorkspaceAction.Circle, "Circle"),
        CanvasTool.HorizontalGuide => (WorkspaceAction.HorizontalGuide, "Horizontal guide"),
        CanvasTool.VerticalGuide => (WorkspaceAction.VerticalGuide, "Vertical guide"),
        CanvasTool.Ink => (WorkspaceAction.MeasureInk, "Freehand length"),
        CanvasTool.ConstructionBoundary => (WorkspaceAction.ConstructionBoundary, "Find boundary point"),
        CanvasTool.ConstructionFace => (WorkspaceAction.ConstructionFace, "Select construction faces"),
        CanvasTool.ConstructionEdge => (WorkspaceAction.ConstructionEdge, "Construction edge"),
        CanvasTool.ConstructionLine => (WorkspaceAction.ConstructionLine, "Construction line"),
        CanvasTool.ConstructionPoint => (WorkspaceAction.ConstructionPoint, "Construction point"),
        CanvasTool.MarkupPen => (WorkspaceAction.MarkupPen, "Markup pen"),
        CanvasTool.MarkupHighlighter => (WorkspaceAction.MarkupHighlighter, "Highlighter"),
        CanvasTool.MarkupSelect => (WorkspaceAction.MarkupSelect, "Select markup"),
        CanvasTool.MarkupText => (WorkspaceAction.MarkupText, "Markup text"),
        CanvasTool.MarkupLine => (WorkspaceAction.MarkupLine, "Markup line"),
        CanvasTool.MarkupArrow => (WorkspaceAction.MarkupArrow, "Markup arrow"),
        CanvasTool.MarkupRectangle => (WorkspaceAction.MarkupRectangle, "Markup rectangle"),
        CanvasTool.MarkupEllipse => (WorkspaceAction.MarkupEllipse, "Markup ellipse"),
        CanvasTool.MarkupEraser => (WorkspaceAction.MarkupEraser, "Markup eraser"),
        CanvasTool.MarkupEyedropper => (WorkspaceAction.MarkupEyedropper, "Pick markup color"),
        CanvasTool.Crop => (WorkspaceAction.Crop, "Crop"),
        CanvasTool.Resize => (WorkspaceAction.Resize, "Resize"),
        CanvasTool.EdgeExtension => (WorkspaceAction.EdgeExtension, EdgeExtensionTitle),
        CanvasTool.TriFold => (WorkspaceAction.TriFold, "Tri-fold"),
        CanvasTool.UnWarp => (WorkspaceAction.UnWarp, "Un-warp"),
        CanvasTool.EdgeCorrection => (WorkspaceAction.EdgeCorrection, "Edge correction"),
        CanvasTool.GridStraighten => (WorkspaceAction.GridStraighten, "Grid straighten"),
        CanvasTool.PreciseRotate => (WorkspaceAction.PreciseRotate, "Precise rotation"),
        CanvasTool.Perspective => (WorkspaceAction.Perspective, "Perspective"),
        CanvasTool.ObjectErase => (WorkspaceAction.ObjectErase, "Object erase"),
        CanvasTool.WhiteboardMove => (WorkspaceAction.WhiteboardMove, "Move board content"),
        CanvasTool.WhitePicker => (WorkspaceAction.WhitePicker, "White point"),
        CanvasTool.BlackPicker => (WorkspaceAction.BlackPicker, "Black point"),
        CanvasTool.Threshold => (WorkspaceAction.Threshold, "Threshold"),
        CanvasTool.LocalArea => (WorkspaceAction.LocalArea, "Local area"),
        _ => (WorkspaceAction.Pan, "Pan")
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
