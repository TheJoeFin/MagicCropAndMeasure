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

    internal FrameworkElement PrepareWorkspaceOptions()
    {
        DetachFromPanel(BottomBorder);
        AdoptEditorResources(BottomBorder);
        BottomBorder.Visibility = Visibility.Visible;
        BottomBorder.Padding = new Thickness(6);
        BottomPane.RowDefinitions[0].Height = GridLength.Auto;
        if (LegacyOptionsScroll.Content is UIElement optionsBody && LegacyOptionsScroll.Parent is Grid optionsGrid)
        {
            LegacyOptionsScroll.Content = null;
            optionsGrid.Children.Remove(LegacyOptionsScroll);
            Grid.SetRow(optionsBody, 1);
            optionsGrid.Children.Add(optionsBody);
        }
        BottomBorder.Child = null;
        BottomBorder.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = BottomPane };
        LegacyEditorHeader.Visibility = Visibility.Collapsed;
        LegacyToolsHeader.Visibility = Visibility.Collapsed;
        LegacyMeasurementHint.Visibility = Visibility.Collapsed;
        SaveAndOpenDestFolderPanel.Visibility = Visibility.Collapsed;
        ToolCategories.Template = (ControlTemplate)Resources["WorkspaceToolSections"];
        foreach (var section in new[] { TransformTabItem, EditImageTabItem })
        {
            if (section.Content is Panel options)
                foreach (var command in options.Children.OfType<FrameworkElement>()
                    .Where(item => item is MenuItem or Separator).ToArray())
                    options.Children.Remove(command);
        }
        if (WhitePointPickerToggle.Parent is Panel pickers && pickers.Parent is GroupBox pickerGroup)
            pickerGroup.Visibility = Visibility.Collapsed;
        if (MeasureToolsPanel.Parent is GroupBox measurementToolsGroup)
            measurementToolsGroup.Visibility = Visibility.Collapsed;
        foreach (var button in AllToolToggles())
            button.Visibility = Visibility.Collapsed;

        MeasurementButtonPanel.Visibility = Visibility.Collapsed;
        PrepareWorkspaceMeasurements();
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

    private void PrepareWorkspaceMeasurements()
    {
        DetachFromPanel(SetImageScaleButton);
        DetachFromPanel(ScaleInput);
        DetachFromPanel(MeasurementUnits);
        DetachFromPanel(DrawingOptionsPanel);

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
            Children = { measurementSummary, measurementDetails, calibrationHeader, fields, DrawingOptionsPanel }
        };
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

    internal (WorkspaceAction Action, string Label) WorkspaceActiveTool => activeCanvasTool switch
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
        _ when isMarkupPenMode => (WorkspaceAction.MarkupPen, "Markup pen"),
        _ when isMarkupHighlighterMode => (WorkspaceAction.MarkupHighlighter, "Highlighter"),
        _ when isMarkupSelectMode => (WorkspaceAction.MarkupSelect, "Select markup"),
        _ when isMarkupTextMode => (WorkspaceAction.MarkupText, "Markup text"),
        _ when isMarkupShapeMode && activeMarkupShapeType == MarkupShapeType.Line => (WorkspaceAction.MarkupLine, "Markup line"),
        _ when isMarkupShapeMode && activeMarkupShapeType == MarkupShapeType.Arrow => (WorkspaceAction.MarkupArrow, "Markup arrow"),
        _ when isMarkupShapeMode && activeMarkupShapeType == MarkupShapeType.Rectangle => (WorkspaceAction.MarkupRectangle, "Markup rectangle"),
        _ when isMarkupShapeMode && activeMarkupShapeType == MarkupShapeType.Ellipse => (WorkspaceAction.MarkupEllipse, "Markup ellipse"),
        _ when markupEditing && MarkupCanvas.IsHitTestVisible && MarkupCanvas.EditingMode == InkCanvasEditingMode.EraseByStroke
            => (WorkspaceAction.MarkupEraser, "Markup eraser"),
        _ when CropButtonPanel.Visibility == Visibility.Visible => (WorkspaceAction.Crop, "Crop"),
        _ when ResizeButtonsPanel.Visibility == Visibility.Visible => (WorkspaceAction.Resize, "Resize"),
        _ when isTriFoldMode => (WorkspaceAction.TriFold, "Tri-fold"),
        _ when isUnWarpMode => (WorkspaceAction.UnWarp, "Un-warp"),
        _ when isEdgeCorrectionMode => (WorkspaceAction.EdgeCorrection, "Edge correction"),
        _ when isGridStraightenMode => (WorkspaceAction.GridStraighten, "Grid straighten"),
        _ when isRotateMode => (WorkspaceAction.PreciseRotate, "Precise rotation"),
        _ when TransformButtonPanel.Visibility == Visibility.Visible => (WorkspaceAction.Perspective, "Perspective"),
        _ when isObjectEraseMode => (WorkspaceAction.ObjectErase, "Object erase"),
        _ when isWhitePointPickerMode => (WorkspaceAction.WhitePicker, "White point"),
        _ when isBlackPointPickerMode => (WorkspaceAction.BlackPicker, "Black point"),
        _ when LocalAdjustmentCheckBox.IsChecked == true => (WorkspaceAction.LocalArea, "Local area"),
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
