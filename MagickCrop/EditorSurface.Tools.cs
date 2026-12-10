using System.Windows;
using System.Windows.Controls.Primitives;

namespace MagickCrop;

public partial class EditorSurface
{
    private enum CanvasTool
    {
        None, Distance, Angle, Rectangle, Polygon, Circle, HorizontalGuide, VerticalGuide, Ink,
        ConstructionEdge, ConstructionPoint, ConstructionLine, ConstructionBoundary, ConstructionFace,
        Crop, Resize, EdgeExtension, Perspective, TriFold, UnWarp, EdgeCorrection, GridStraighten, PreciseRotate,
        ObjectErase, Threshold, LocalArea, WhitePicker, BlackPicker, WhiteboardMove,
        MarkupSelect, MarkupPen, MarkupHighlighter, MarkupEraser, MarkupEyedropper, MarkupLine, MarkupArrow,
        MarkupRectangle, MarkupEllipse, MarkupText
    }

    private CanvasTool activeCanvasTool;
    private CanvasTool geometryTool;
    private bool thresholdActive;
    private bool localAreaActive;
    private CanvasTool markupTool;

    private CanvasTool ActiveTransformTool => geometryTool switch
    {
        CanvasTool.Crop or CanvasTool.Resize => geometryTool,
        _ when isTriFoldMode => CanvasTool.TriFold,
        _ when isUnWarpMode => CanvasTool.UnWarp,
        _ when isEdgeCorrectionMode => CanvasTool.EdgeCorrection,
        _ when isGridStraightenMode => CanvasTool.GridStraighten,
        _ when isRotateMode => CanvasTool.PreciseRotate,
        _ => geometryTool
    };

    private CanvasTool ActiveImageTool =>
        isObjectEraseMode ? CanvasTool.ObjectErase :
        isWhitePointPickerMode ? CanvasTool.WhitePicker :
        isBlackPointPickerMode ? CanvasTool.BlackPicker :
        isWhiteboardMoveMode ? CanvasTool.WhiteboardMove :
        thresholdActive ? CanvasTool.Threshold :
        localAreaActive ? CanvasTool.LocalArea : CanvasTool.None;

    private CanvasTool ActiveTool =>
        activeCanvasTool != CanvasTool.None ? activeCanvasTool :
        markupTool != CanvasTool.None && (markupTool != CanvasTool.MarkupEraser || markupEditing) ? markupTool :
        ActiveTransformTool is { } transform && transform != CanvasTool.None ? transform : ActiveImageTool;

    private bool measurementEditing;
    private bool markupEditing;
    private bool constructionEditing;

    private CanvasTool ToolFor(ToggleButton? button) => button switch
    {
        null => CanvasTool.None,
        _ when button == MeasureDistanceToggle => CanvasTool.Distance,
        _ when button == MeasureAngleToggle => CanvasTool.Angle,
        _ when button == RectangleMeasureToggle => CanvasTool.Rectangle,
        _ when button == PolygonMeasureToggle => CanvasTool.Polygon,
        _ when button == CircleMeasureToggle => CanvasTool.Circle,
        _ when button == HorizontalLineRadio => CanvasTool.HorizontalGuide,
        _ when button == VerticalLineToggle => CanvasTool.VerticalGuide,
        _ when button == DrawingLinesToggle => CanvasTool.Ink,
        { Tag: ConstructionEdgeTag } => CanvasTool.ConstructionEdge,
        { Tag: ConstructionPointTag } => CanvasTool.ConstructionPoint,
        { Tag: ConstructionLineTag } => CanvasTool.ConstructionLine,
        { Tag: ConstructionBoundaryTag } => CanvasTool.ConstructionBoundary,
        { Tag: ConstructionFaceTag } => CanvasTool.ConstructionFace,
        _ => CanvasTool.None
    };

    private void SelectCanvasTool(CanvasTool tool)
    {
        if (activeCanvasTool != tool)
        {
            CancelMeasurementPlacement();
            CancelConstructionGesture();
            activeCanvasTool = tool;
        }

        SyncConstructionToolState();
    }

    private void CancelMeasurementPlacement()
    {
        bool hadDraft = isCreatingMeasurement || isPlacingAngleMeasurement
            || isPlacingRectangleMeasurement || isPlacingCircleMeasurement || isPlacingPolygonMeasurement;
        CancelDistancePlacement();
        RemoveDraft(ref activeAnglePlacementControl);
        RemoveDraft(ref activeRectanglePlacementControl);
        RemoveDraft(ref activeCirclePlacementControl);
        RemoveDraft(ref activePolygonPlacementControl);
        isPlacingAngleMeasurement = false;
        isPlacingRectangleMeasurement = false;
        isPlacingCircleMeasurement = false;
        isPlacingPolygonMeasurement = false;
        anglePlacementStep = AnglePlacementStep.None;
        if (!hadDraft)
            return;

        isCreatingMeasurement = false;
        draggingMode = DraggingMode.None;
        ShapeCanvas.ReleaseMouseCapture();
    }

    private void RemoveDraft<T>(ref T? draft) where T : UIElement
    {
        if (draft is not null)
            ShapeCanvas.Children.Remove(draft);
        draft = null;
    }

    private void SetOverlayEditing(bool measure, bool markup, bool construction)
    {
        measurementEditing = measure;
        markupEditing = markup;
        constructionEditing = construction;
        SetMeasurementDragGizmosVisibility(measure);
        SetMarkupDragGizmosVisibility(markup);
        foreach (var control in constructionControls)
        {
            control.IsHitTestVisible = construction;
            control.IsDragGizmoVisible = construction;
        }
    }
}
