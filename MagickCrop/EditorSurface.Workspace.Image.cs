using CommunityToolkit.Mvvm.Input;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace MagickCrop;

public partial class EditorSurface
{
    internal FrameworkElement? WorkspaceHistogram { get; private set; }
    internal bool WorkspaceSupportsObjectErase { get; private set; }

    private void SetWorkspaceObjectEraseSupport(bool supported)
    {
        WorkspaceSupportsObjectErase = supported;
        WorkspaceCapabilitiesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PrepareWorkspaceHistogram()
    {
        DetachFromPanel(EditHistogram);
        AdoptEditorResources(EditHistogram);
        EditHistogram.UseDockedLayout();
        AutomationProperties.SetName(EditHistogram, "RGB histogram");
        WorkspaceHistogram = new Border
        {
            Padding = new Thickness(6),
            VerticalAlignment = VerticalAlignment.Top,
            Child = EditHistogram
        };
    }

    private static bool NeedsImageOptions(WorkspaceAction action) => action is WorkspaceAction.ImageOptions or
        WorkspaceAction.Threshold or WorkspaceAction.LocalArea or WorkspaceAction.WhitePicker or WorkspaceAction.BlackPicker
        or WorkspaceAction.ObjectErase or WorkspaceAction.WhiteboardMove;

    private async Task<bool> TryRunWorkspaceImageActionAsync(WorkspaceAction action)
    {
        IAsyncRelayCommand? adjustment = action switch
        {
            WorkspaceAction.AutoContrast => ViewModel.ApplyAutoContrastCommand,
            WorkspaceAction.BlackThreshold => ViewModel.ApplyBlackPointCommand,
            WorkspaceAction.WhiteThreshold => ViewModel.ApplyWhitePointCommand,
            WorkspaceAction.Grayscale => ViewModel.ApplyGrayscaleCommand,
            WorkspaceAction.Invert => ViewModel.ApplyInvertCommand,
            WorkspaceAction.WhiteBalance => ViewModel.ApplyWhiteBalanceCommand,
            WorkspaceAction.AutoLevels => ViewModel.ApplyAutoLevelsCommand,
            WorkspaceAction.AutoGamma => ViewModel.ApplyAutoGammaCommand,
            WorkspaceAction.Blur => ViewModel.ApplyBlurCommand,
            WorkspaceAction.Despeckle => ViewModel.ApplyDespeckleCommand,
            WorkspaceAction.FindEdges => ViewModel.ApplyFindEdgesCommand,
            _ => null
        };
        if (adjustment is not null)
        {
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            FlushDocumentEdits();
            if (adjustment.CanExecute(null))
                await adjustment.ExecuteAsync(null);
            FlushDocumentEdits();
            return true;
        }

        if (action == WorkspaceAction.LensCorrection)
        {
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            FlushDocumentEdits();
            ViewModel.ShowLensCorrectionCommand.Execute(null);
            FlushDocumentEdits();
            return true;
        }
        if (!NeedsImageOptions(action))
            return false;

        ShowWorkspaceOptions(OptionContext.Image);
        if (action == WorkspaceAction.ImageOptions)
            return true;

        bool enableLocalArea = !localAreaActive;
        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        CancelWorkspacePickers();
        DeactivateAllMarkupTools();
        UncheckAllBut();
        SetOverlayEditing(measure: false, markup: false, construction: false);
        switch (action)
        {
            case WorkspaceAction.Threshold:
                ShowThresholdControls();
                break;
            case WorkspaceAction.LocalArea:
                SetLocalArea(enableLocalArea);
                break;
            case WorkspaceAction.WhitePicker:
                BeginPointPicker(white: true);
                break;
            case WorkspaceAction.BlackPicker:
                BeginPointPicker(white: false);
                break;
            case WorkspaceAction.ObjectErase:
                BeginObjectErase();
                break;
            case WorkspaceAction.WhiteboardMove:
                BeginWhiteboardMove();
                break;
        }
        return true;
    }

    private void CancelWorkspacePickers()
    {
        WhitePointPickerToggle.IsChecked = false;
        BlackPointPickerToggle.IsChecked = false;
        HideThresholdControls();
    }
}
