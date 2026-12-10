using MagickCrop.Controls;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Controls;

namespace MagickCrop;

public partial class EditorSurface
{
    private MarkupTextControl? workspaceMarkupTextDraft;

    private async Task<bool> TryRunWorkspaceMarkupActionAsync(WorkspaceAction action)
    {
        CanvasTool tool = action switch
        {
            WorkspaceAction.MarkupSelect or WorkspaceAction.MarkupSelectAll => CanvasTool.MarkupSelect,
            WorkspaceAction.MarkupPen => CanvasTool.MarkupPen,
            WorkspaceAction.MarkupHighlighter => CanvasTool.MarkupHighlighter,
            WorkspaceAction.MarkupEraser => CanvasTool.MarkupEraser,
            WorkspaceAction.MarkupEyedropper => CanvasTool.MarkupEyedropper,
            WorkspaceAction.MarkupLine => CanvasTool.MarkupLine,
            WorkspaceAction.MarkupArrow => CanvasTool.MarkupArrow,
            WorkspaceAction.MarkupRectangle => CanvasTool.MarkupRectangle,
            WorkspaceAction.MarkupEllipse => CanvasTool.MarkupEllipse,
            WorkspaceAction.MarkupText => CanvasTool.MarkupText,
            _ => CanvasTool.None
        };
        if (tool != CanvasTool.None)
        {
            CommitPendingMarkupTextEdit();
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            UncheckAllBut();
            ShowWorkspaceOptions(OptionContext.Markup);
            HideMarkupToggle.IsChecked = false;
            SetOverlayEditing(measure: false, markup: true, construction: false);
            ActivateMarkupTool(tool);
            if (action == WorkspaceAction.MarkupSelectAll)
                ApplyMarkupGroupSelection(new(MarkupCanvas.Strokes), [.. markupShapeControls], [.. markupTextControls]);
            return true;
        }

        switch (action)
        {
            case WorkspaceAction.MarkupStyle:
                ShowWorkspaceOptions(OptionContext.Markup);
                break;
            case WorkspaceAction.MarkupDelete:
                CommitPendingMarkupTextEdit();
                DeleteSelectedMarkup();
                break;
            case WorkspaceAction.HideMarkup:
                CommitPendingMarkupTextEdit();
                bool hide = HideMarkupToggle.IsChecked != true;
                if (hide && markupEditing)
                    CancelWorkspaceToolOnEscape();
                HideMarkupToggle.IsChecked = hide;
                break;
            case WorkspaceAction.ClearMarkup:
                CommitPendingMarkupTextEdit();
                CancelWorkspaceGesture();
                CancelWorkspaceTransforms();
                ClearMarkupGroupSelection();
                ClearMarkupButton_Click(this, new RoutedEventArgs());
                break;
            case WorkspaceAction.CleanWhiteboard:
                await RunWorkspaceWhiteboardAsync(CleanWhiteboardAsync, "Cleaning whiteboard...");
                break;
            case WorkspaceAction.FillHollowStrokes:
                await RunWorkspaceWhiteboardAsync(FillHollowStrokesAsync, "Repairing tiny stroke gaps...");
                break;
            case WorkspaceAction.ConvertToInk:
                await ConvertToInkAsync();
                break;
            default:
                return false;
        }
        FlushDocumentEdits();
        return true;
    }

    private async Task RunWorkspaceWhiteboardAsync(Func<Task> operation, string description)
    {
        CommitPendingMarkupTextEdit();
        CancelWorkspaceGesture();
        CancelWorkspaceTransforms();
        FlushDocumentEdits();
        SetUiForLongTask(description);
        try
        {
            await operation();
        }
        finally
        {
            SetUiForCompletedTask();
        }
    }
}
