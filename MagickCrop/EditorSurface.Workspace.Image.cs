using CommunityToolkit.Mvvm.Input;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace MagickCrop;

public partial class EditorSurface
{
    internal FrameworkElement? WorkspaceHistogram { get; private set; }
    internal bool WorkspaceSupportsObjectErase => ObjectEraseMenuItem.Visibility == Visibility.Visible;

    private void PrepareWorkspaceHistogram()
    {
        DetachFromPanel(EditHistogram);
        AdoptEditorResources(EditHistogram);
        AutomationProperties.SetName(EditHistogram, "RGB histogram");
        var rasterSize = new TextBlock { Margin = new(0, 4, 0, 4) };
        rasterSize.SetBinding(TextBlock.TextProperty, new Binding(nameof(ViewModel.ActualImageSize))
        {
            Source = ViewModel,
            StringFormat = "Raster: {0} px"
        });
        WorkspaceHistogram = new StackPanel
        {
            Margin = new(8),
            Children = { rasterSize, EditHistogram }
        };
    }

    internal static bool NeedsImageOptions(WorkspaceAction action) => action is WorkspaceAction.ImageOptions or
        WorkspaceAction.Threshold or WorkspaceAction.LocalArea or WorkspaceAction.WhitePicker or WorkspaceAction.BlackPicker
        or WorkspaceAction.ObjectErase;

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

        ToolCategories.SelectedItem = EditImageTabItem;
        if (action == WorkspaceAction.ImageOptions)
            return true;

        bool enableLocalArea = LocalAdjustmentCheckBox.IsChecked != true;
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
                LocalAdjustmentCheckBox.IsChecked = enableLocalArea;
                break;
            case WorkspaceAction.WhitePicker:
                WhitePointPickerToggle.IsChecked = true;
                break;
            case WorkspaceAction.BlackPicker:
                BlackPointPickerToggle.IsChecked = true;
                break;
            case WorkspaceAction.ObjectErase:
                ObjectEraseMenuItem_Click(this, new RoutedEventArgs());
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
