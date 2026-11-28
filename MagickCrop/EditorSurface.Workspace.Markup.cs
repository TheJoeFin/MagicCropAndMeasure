using MagickCrop.Controls;
using MagickCrop.Workspace;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MagickCrop;

public partial class EditorSurface
{
    private MarkupTextControl? workspaceMarkupTextDraft;

    private void PrepareWorkspaceMarkup()
    {
        if (MarkupToolsPanel.Parent is GroupBox drawingTools)
            drawingTools.Visibility = Visibility.Collapsed;
        if (MarkupShapeToolsPanel.Parent is GroupBox shapeTools)
            shapeTools.Visibility = Visibility.Collapsed;
        CleanWhiteboardButton.Visibility = Visibility.Collapsed;
        FillHollowStrokesButton.Visibility = Visibility.Collapsed;
        ConvertToInkButton.Visibility = Visibility.Collapsed;
        ClearMarkupButton.Visibility = Visibility.Collapsed;
        HideMarkupToggle.Visibility = Visibility.Collapsed;
    }

    internal static bool NeedsMarkupOptions(WorkspaceAction action) => action is WorkspaceAction.MarkupStyle or
        WorkspaceAction.MarkupSelect or WorkspaceAction.MarkupSelectAll or WorkspaceAction.MarkupPen or
        WorkspaceAction.MarkupHighlighter or WorkspaceAction.MarkupEraser or WorkspaceAction.MarkupLine or
        WorkspaceAction.MarkupArrow or WorkspaceAction.MarkupRectangle or WorkspaceAction.MarkupEllipse or WorkspaceAction.MarkupText;

    private async Task<bool> TryRunWorkspaceMarkupActionAsync(WorkspaceAction action)
    {
        ToggleButton? tool = action switch
        {
            WorkspaceAction.MarkupSelect or WorkspaceAction.MarkupSelectAll => MarkupSelectToggle,
            WorkspaceAction.MarkupPen => MarkupPenToggle,
            WorkspaceAction.MarkupHighlighter => MarkupHighlighterToggle,
            WorkspaceAction.MarkupEraser => MarkupEraserToggle,
            WorkspaceAction.MarkupLine => MarkupLineToggle,
            WorkspaceAction.MarkupArrow => MarkupArrowToggle,
            WorkspaceAction.MarkupRectangle => MarkupRectangleToggle,
            WorkspaceAction.MarkupEllipse => MarkupEllipseToggle,
            WorkspaceAction.MarkupText => MarkupTextToggle,
            _ => null
        };
        if (tool is not null)
        {
            CommitPendingMarkupTextEdit();
            CancelWorkspaceGesture();
            CancelWorkspaceTransforms();
            CancelWorkspacePickers();
            UncheckAllBut();
            ToolCategories.SelectedItem = MarkupTabItem;
            HideMarkupToggle.IsChecked = false;
            SetOverlayEditing(measure: false, markup: true, construction: false);
            tool.IsChecked = true;
            if (action == WorkspaceAction.MarkupSelectAll)
                ApplyMarkupGroupSelection(new(MarkupCanvas.Strokes), [.. markupShapeControls], [.. markupTextControls]);
            return true;
        }

        switch (action)
        {
            case WorkspaceAction.MarkupStyle:
                ToolCategories.SelectedItem = MarkupTabItem;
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
                await RunWorkspaceWhiteboardAsync(FillHollowStrokesAsync, "Filling strokes...");
                break;
            case WorkspaceAction.ConvertToInk:
                await RunWorkspaceWhiteboardAsync(ConvertToInkAsync, "Converting to ink...");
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
