using MagickCrop.Controls;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Shapes;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace MagickCrop;

public partial class EditorSurface
{
    private enum OptionContext { None, Construction, Image, Markup }

    private OptionContext workspaceOptionContext;
    private StackPanel workspaceConstructionOptions = null!;
    private StackPanel workspaceImageOptions = null!;
    private StackPanel workspaceMarkupOptions = null!;
    private TextBlock workspaceOptionTitle = null!;
    private TextBlock workspaceOptionHint = null!;
    internal FrameworkElement? WorkspaceOptions { get; private set; }

    private void PrepareWorkspaceOptions()
    {
        workspaceOptionTitle = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 8, 0),
            MaxWidth = 136,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        workspaceOptionHint = new TextBlock
        {
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(workspaceOptionTitle, "ActiveToolTitle");
        AutomationProperties.SetAutomationId(workspaceOptionHint, "ActiveToolHint");
        workspaceOptionHint.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(actions, Dock.Right);
        var scroller = new ScrollViewer
        {
            Content = options,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var strip = new DockPanel { Children = { workspaceOptionTitle, actions, workspaceOptionHint, scroller } };
        AdoptEditorResources(strip);
        strip.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnWorkspaceMouseUp), handledEventsToo: true);
        strip.AddHandler(Keyboard.PreviewKeyUpEvent, new KeyEventHandler(OnWorkspaceKeyUp), handledEventsToo: true);
        WorkspaceOptions = strip;

        // Move the existing inputs, not their state or handlers. The original panels still own mode visibility.
        AddGroup(options, CropButtonPanel,
            CompactButton(DetectCropShapeButton),
            Candidates(CropQuadrilateralSelectorControl),
            Notice(CropDetectInfoText));
        AddActions(CropButtonPanel, ApplyCropButton, CancelCropButton);

        var ratioName = new TextBlock { MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis };
        ratioName.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = AspectRatioSelectionName });
        CompactButton(AspectRatioPickerButton, SymbolRegular.RatioOneToOne24,
            "Choose an output ratio before applying perspective correction", ratioName);
        AspectRatioTransformPreview.Width = 66;
        AspectRatioTransformPreview.Height = 26;
        AspectRatioTransformPreview.Polygon.SetResourceReference(Shape.StrokeProperty, "TextFillColorPrimaryBrush");
        AspectRatioTransformPreview.RectanglePoly.SetResourceReference(Shape.StrokeProperty, "TextFillColorPrimaryBrush");
        AddGroup(options, TransformButtonPanel,
            AspectRatioPickerButton, AspectRatioTransformPreview,
            CompactButton(DetectShapeButton), Candidates(QuadrilateralSelectorControl),
            AlsoCropAndScaleCheckBox, Notice(TransformDetectInfoText));
        AddActions(TransformButtonPanel, ApplyTransformButton, CancelTransformButton);

        AddActions(TriFoldButtonPanel, ApplyTriFoldButton, CancelTriFoldButton);

        var localUnWarp = AddGroup(null, UnWarpActionButtons, LocalUnWarpCheckBox);
        AddGroup(options, UnWarpButtonPanel,
            CompactButton(DetectUnWarpShapeButton), Candidates(UnWarpQuadrilateralSelectorControl),
            localUnWarp, Notice(UnWarpDetectInfoText));
        AddGroup(actions, UnWarpButtonPanel, AddGroup(null, UnWarpActionButtons, Apply(ApplyUnWarpButton)),
            Cancel(CancelUnWarpButton));

        AddGroup(options, EdgeCorrectionButtonPanel, Notice(EdgeCorrectionPointCountText),
            CompactButton(UndoEdgePointButton), CompactButton(ClearEdgePointsButton));
        AddActions(EdgeCorrectionButtonPanel, ApplyEdgeCorrectionButton, CancelEdgeCorrectionButton);

        AddGroup(options, GridStraightenButtonPanel, Caption("Grid"),
            CompactInput(GridStraightenRowsBox, 66, "Grid rows"),
            Caption("x"), CompactInput(GridStraightenColsBox, 66, "Grid columns"),
            CompactButton(ResetGridButton));
        AddActions(GridStraightenButtonPanel, ApplyGridStraightenButton, CancelGridStraightenButton);

        AddGroup(options, ObjectEraseButtonPanel,
            Caption("Brush"), CompactSlider(EraseBrushSizeSlider, "Erase brush size"),
            CompactButton(ClearEraseMaskButton));
        AddActions(ObjectEraseButtonPanel, ApplyObjectEraseButton, CancelObjectEraseButton);

        AddGroup(options, WhiteboardMoveButtonPanel,
            WhiteboardMoveProgressRing, Notice(WhiteboardMoveStatusText));
        AddActions(WhiteboardMoveButtonPanel, ApplyWhiteboardMoveButton, CancelWhiteboardMoveButton);

        var overlayOptions = new StackPanel();
        DetachFromPanel(ResizeScaleMeasurementsCheckBox);
        DetachFromPanel(ResizeScaleMarkupsCheckBox);
        overlayOptions.Children.Add(ResizeScaleMeasurementsCheckBox);
        overlayOptions.Children.Add(ResizeScaleMarkupsCheckBox);
        AddGroup(options, ResizeButtonsPanel,
            CompactToggle(PixelModeToggle, 30, "Resize in pixels"),
            CompactToggle(PercentageModeToggle, 30, "Resize by percentage"),
            Caption("W"), CompactInput(WidthTextBox, 76, "New width"),
            CompactToggle(AspectRatioLockToggle, 26, "Lock aspect ratio"),
            Caption("H"), CompactInput(HeightTextBox, 76, "New height"),
            OptionFlyout("Scale overlays", overlayOptions, SymbolRegular.Layer24));
        AddActions(ResizeButtonsPanel, ApplyResizeButton, CancelResizeButton);

        AddGroup(options, EdgeExtensionButtonPanel, Caption("Left"),
            CompactInput(EdgeExtensionLeftBox, 60, "Left extension in pixels"), Caption("Top"),
            CompactInput(EdgeExtensionTopBox, 60, "Top extension in pixels"), Caption("Right"),
            CompactInput(EdgeExtensionRightBox, 60, "Right extension in pixels"), Caption("Bottom"),
            CompactInput(EdgeExtensionBottomBox, 60, "Bottom extension in pixels"));
        AddActions(EdgeExtensionButtonPanel, ApplyEdgeExtensionButton, CancelEdgeExtensionButton);

        AddGroup(options, RotateControlsPanel,
            CompactInput(RotateAngleNumberBox, 78, "Rotation angle in degrees"),
            CompactSlider(RotateAngleSlider, "Rotation angle"),
            CompactToggle(FreeRotateToggle, 26, "Drag to rotate freely", SymbolRegular.HandDraw24),
            CompactButton(ResetRotationButton, SymbolRegular.ArrowReset24, "Reset rotation"));
        AddActions(RotateControlsPanel, ApplyRotationButton, CancelRotationButton);

        AddGroup(options, ThresholdPanel,
            CompactSlider(ThresholdSlider, "Threshold value"), Notice(ThresholdValueLabel));
        AddActions(ThresholdPanel, ApplyThresholdButton, CancelThresholdButton);

        AddGroup(options, DrawingOptionsPanel,
            Caption("Stroke"), CompactSlider(StrokeThicknessSlider, "Measurement stroke thickness"));

        ApplyConstructionToUnWarpButton.Icon = new AppIcon { Kind = AppIconKind.UnWarp };
        workspaceConstructionOptions = AddGroup(options, null,
            CompactButton(ApplyConstructionToTransformButton, SymbolRegular.SelectObjectSkewEdit24),
            CompactButton(ApplyConstructionToCropButton, SymbolRegular.Crop24),
            CompactButton(ApplyConstructionToUnWarpButton),
            CompactButton(ApplyConstructionToPolygonButton, SymbolRegular.ShapeIntersect24),
            CompactButton(ClearConstructionButton, SymbolRegular.Delete24),
            ConstructionBoundaryProgressRing);
        workspaceImageOptions = AddGroup(options, null, LocalAdjustmentCheckBox);

        MarkupColorPalette.Columns = MarkupColorPalette.Children.Count;
        MarkupColorPalette.Rows = 1;
        foreach (var swatch in MarkupColorPalette.Children.OfType<ToggleButton>())
        {
            swatch.Width = swatch.Height = 18;
            swatch.MinWidth = swatch.MinHeight = 0;
            swatch.Margin = new Thickness(1);
            swatch.Padding = new Thickness(0);
            AutomationProperties.SetName(swatch, $"{swatch.ToolTip}");
        }
        workspaceMarkupOptions = AddGroup(options, null, MarkupColorPalette,
            CompactButton(MarkupEyedropperButton, SymbolRegular.Eyedropper24, "Pick a markup color from the image"),
            Caption("Size"), CompactSlider(MarkupSizeSlider, "Markup size"));

        ShowWorkspaceOptions(OptionContext.None);
        UpdateWorkspaceInput();

        void AddActions(UIElement owner, Button apply, Button cancel) =>
            AddGroup(actions, owner, Apply(apply), Cancel(cancel));
    }

    private void ShowWorkspaceOptions(OptionContext context)
    {
        workspaceOptionContext = context;
        workspaceConstructionOptions.Visibility = context == OptionContext.Construction ? Visibility.Visible : Visibility.Collapsed;
        workspaceImageOptions.Visibility = context == OptionContext.Image ? Visibility.Visible : Visibility.Collapsed;
        workspaceMarkupOptions.Visibility = context == OptionContext.Markup ? Visibility.Visible : Visibility.Collapsed;
        UpdateWorkspaceOptionTitle(WorkspaceActiveTool);
    }

    internal void UpdateWorkspaceOptionTitle((WorkspaceAction Action, string Label) tool)
    {
        string title = tool.Action == WorkspaceAction.Pan ? workspaceOptionContext switch
        {
            OptionContext.Construction => "Construction",
            OptionContext.Image => "Image options",
            OptionContext.Markup => "Markup style",
            _ => tool.Label
        } : tool.Label;
        if (workspaceOptionTitle.Text == title)
            return;

        workspaceOptionTitle.Text = title;
        string? hint = tool.Action switch
        {
            WorkspaceAction.Distance => "Drag between two points. Click a label to set its real length.",
            WorkspaceAction.Angle => "Drag the first leg, then click to place the second.",
            WorkspaceAction.Polygon => "Click each vertex; right-click to finish.",
            WorkspaceAction.Crop => "Frame the crop, press Enter.",
            WorkspaceAction.Perspective => "Check corners, press Enter.",
            WorkspaceAction.TriFold => "Place the four corner markers and four fold markers.",
            WorkspaceAction.UnWarp => "Place the corners, then drag the green midpoint handles to match the curved edges.",
            WorkspaceAction.EdgeCorrection => "Click near a wavy edge to add points that snap to the edge.",
            WorkspaceAction.EdgeExtension => "Drag the handles outward, or type pixels for each side.",
            WorkspaceAction.GridStraighten => "Drag the grid intersections onto features, then apply to straighten.",
            WorkspaceAction.ObjectErase => "Paint over the objects to remove, then apply.",
            WorkspaceAction.WhiteboardMove => "Draw around the content, drag the cutout, then apply to rebuild the source background.",
            _ => null
        };
        workspaceOptionTitle.ToolTip = hint ?? title;
        workspaceOptionHint.Text = hint;
        workspaceOptionHint.ToolTip = hint;
        workspaceOptionHint.MaxWidth = tool.Action is WorkspaceAction.Angle or WorkspaceAction.Distance or WorkspaceAction.Polygon
            ? double.PositiveInfinity : 158;
        workspaceOptionHint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(workspaceOptionHint, hint ?? "");
    }

    private static StackPanel AddGroup(Panel? host, UIElement? owner, params FrameworkElement[] elements)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (owner is not null)
            group.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = owner });

        foreach (var element in elements)
        {
            DetachFromPanel(element);
            element.Margin = new Thickness(0, 0, 4, 0);
            element.VerticalAlignment = VerticalAlignment.Center;
            group.Children.Add(element);
        }
        host?.Children.Add(group);
        return group;
    }

    private static Button CompactButton(Button button, SymbolRegular? symbol = null, string? tooltip = null,
        object? content = null, bool primary = false)
    {
        button.Width = content is null ? 26 : double.NaN;
        button.Height = 26;
        button.MinWidth = button.MinHeight = 0;
        button.ClearValue(ForegroundProperty);
        button.Padding = content is null ? new Thickness(0) : new Thickness(5, 0, 5, 0);
        button.Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Transparent;
        button.Content = content;
        if (symbol is { } glyph)
            button.Icon = new SymbolIcon(glyph) { FontSize = 15 };
        else if (button.Icon is SymbolIcon icon)
            icon.FontSize = 15;
        else if (button.Icon is AppIcon drawn)
            drawn.FontSize = 15;
        if (tooltip is not null)
            button.ToolTip = tooltip;
        AutomationProperties.SetName(button, $"{button.ToolTip}");
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }

    private static Button Apply(Button button) => WithKey(
        CompactButton(button, SymbolRegular.Checkmark24, button.ToolTip as string ?? "Apply", "Apply", primary: true), "Enter");

    private static Button Cancel(Button button) => WithKey(
        CompactButton(button, SymbolRegular.Dismiss24, button.ToolTip as string ?? "Cancel"), "Esc");

    // The tooltip advertises the key; the accessible name stays the action and the key is exposed separately.
    private static Button WithKey(Button button, string key)
    {
        AutomationProperties.SetAcceleratorKey(button, key);
        button.ToolTip = $"{button.ToolTip} ({key})";
        return button;
    }

    private static Control CompactInput(Control control, double width, string label)
    {
        control.Width = width;
        control.Height = 26;
        control.MinHeight = control.MinWidth = 0;
        control.Padding = new Thickness(4, 1, 4, 1);
        if (control is NumberBox number)
        {
            // At strip widths the inline spin buttons and clear button leave no room for the
            // value itself, so the box showed nothing and a click on it hit a spin button.
            number.SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden;
            number.ClearButtonEnabled = false;
        }
        AutomationProperties.SetName(control, label);
        return control;
    }

    private static ToggleButton CompactToggle(ToggleButton button, double width, string label, SymbolRegular? icon = null)
    {
        CompactInput(button, width, label);
        button.Padding = new Thickness(0);
        if (icon is { } glyph)
            button.Content = new SymbolIcon(glyph) { FontSize = 15 };
        return button;
    }

    private static Slider CompactSlider(Slider slider, string label)
    {
        slider.Width = 94;
        AutomationProperties.SetName(slider, label);
        return slider;
    }

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 11 };

    private static TextBlock Notice(TextBlock text)
    {
        text.ClearValue(WidthProperty);
        text.MaxWidth = 160;
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = text });
        return text;
    }

    private FrameworkElement Candidates(FrameworkElement selector)
    {
        selector.Margin = new Thickness(0);
        selector.MaxWidth = 240;
        selector.MaxHeight = 280;
        var flyout = OptionFlyout("Candidates", selector, onClosed: RemoveHoverHighlight);
        flyout.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = selector });
        return flyout;
    }

    private static Grid OptionFlyout(string name, FrameworkElement content, SymbolRegular? icon = null, Action? onClosed = null)
    {
        DetachFromPanel(content);
        var toggle = new ToggleButton
        {
            Content = icon is { } glyph ? new SymbolIcon(glyph) { FontSize = 15 } : $"{name} \u25BE",
            ToolTip = name,
            Height = 26,
            MinWidth = 26,
            MinHeight = 0,
            Padding = icon is null ? new Thickness(5, 0, 5, 0) : new Thickness(0)
        };
        AutomationProperties.SetName(toggle, name);

        var frame = new Border
        {
            Child = content,
            Padding = new Thickness(6),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3)
        };
        frame.SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        KeyboardNavigation.SetTabNavigation(frame, KeyboardNavigationMode.Cycle);
        var popup = new Popup
        {
            Child = frame,
            Placement = PlacementMode.Bottom,
            PlacementTarget = toggle,
            StaysOpen = false,
            AllowsTransparency = true
        };
        popup.SetBinding(Popup.IsOpenProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = toggle, Mode = BindingMode.TwoWay });
        popup.Opened += (_, _) => frame.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        if (onClosed is not null)
            popup.Closed += (_, _) => onClosed();
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            toggle.IsChecked = false;
            toggle.Focus();
            e.Handled = true;
        };
        toggle.IsVisibleChanged += (_, _) => { if (!toggle.IsVisible) toggle.IsChecked = false; };
        toggle.IsEnabledChanged += (_, _) => { if (!toggle.IsEnabled) toggle.IsChecked = false; };
        toggle.Unloaded += (_, _) => toggle.IsChecked = false;
        return new Grid { Children = { toggle, popup } };
    }
}
