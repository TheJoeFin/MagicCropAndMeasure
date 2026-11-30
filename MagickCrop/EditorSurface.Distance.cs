using MagickCrop.Controls;
using MagickCrop.Models.MeasurementControls;
using System.Windows;

namespace MagickCrop;

public partial class EditorSurface
{
    private DistanceMeasurementControl? distanceDraft;

    private DistanceMeasurementControl CreateDistanceControl(DistanceMeasurementControlDto? dto = null)
    {
        var control = new DistanceMeasurementControl
        {
            ScaleFactor = ScaleInput.Value ?? 1.0,
            Units = MeasurementUnits.Text,
            Visibility = HideMeasurementsToggle.IsChecked == true ? Visibility.Collapsed : Visibility.Visible,
            IsDragGizmoVisible = measurementEditing,
            IsHitTestVisible = measurementEditing
        };
        if (dto is not null)
            control.FromDto(dto);
        return control;
    }

    private void AddDistanceControl(DistanceMeasurementControl control)
    {
        control.MeasurementPointMouseDown += MeasurementPoint_MouseDown;
        control.SetRealWorldLengthRequested += MeasurementControl_SetRealWorldLengthRequested;
        control.RemoveControlRequested += DistanceMeasurementControl_RemoveControlRequested;
        measurementTools.Add(control);
        if (!ShapeCanvas.Children.Contains(control))
            ShapeCanvas.Children.Add(control);
    }

    private void BeginDistancePlacement(Point origin)
    {
        var draft = CreateDistanceControl();
        draft.IsHitTestVisible = false;
        draft.MovePoint(0, origin);
        draft.MovePoint(1, origin);
        distanceDraft = draft;
        ShapeCanvas.Children.Add(draft);
        isCreatingMeasurement = true;
        draggingMode = DraggingMode.CreatingMeasurement;
        if (!CapturePointer(ShapeCanvas))
        {
            CancelMeasurementPlacement();
            return;
        }
        ShowPixelZoom(origin);
    }

    private bool CommitDistancePlacement(Point end)
    {
        if (distanceDraft is not { } draft)
            return false;

        distanceDraft = null;
        draft.MovePoint(1, end);
        draft.IsHitTestVisible = measurementEditing;
        AddDistanceControl(draft);
        isCreatingMeasurement = false;
        draggingMode = DraggingMode.None;
        ShapeCanvas.ReleaseMouseCapture();
        return true;
    }

    private void CancelDistancePlacement() => RemoveDraft(ref distanceDraft);
}
