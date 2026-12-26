using System.Windows.Input;

namespace MagickCrop.Workspace;

internal static class WorkspaceShortcuts
{
    /// <param name="buttonFocused">A focused button keeps Enter, which presses it.</param>
    internal static WorkspaceAction? Find(Key key, ModifierKeys modifiers, bool editingText, bool menuOpen,
        bool buttonFocused = false)
    {
        if (editingText || menuOpen)
            return null;

        return (modifiers, key) switch
        {
            (ModifierKeys.None, Key.Enter) => buttonFocused ? null : WorkspaceAction.ApplyTool,
            (ModifierKeys.None, Key.F1) => WorkspaceAction.HowToGuides,
            (ModifierKeys.Control, Key.O) => WorkspaceAction.Open,
            (ModifierKeys.Control, Key.V) => WorkspaceAction.Paste,
            (ModifierKeys.Control, Key.S) => WorkspaceAction.Save,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => WorkspaceAction.SaveAs,
            (ModifierKeys.Control, Key.E) => WorkspaceAction.Export,
            (ModifierKeys.Control, Key.Z) => WorkspaceAction.Undo,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => WorkspaceAction.Redo,
            (ModifierKeys.Control, Key.Y) => WorkspaceAction.Redo,
            (ModifierKeys.Control, Key.W) => WorkspaceAction.Close,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.W) => WorkspaceAction.CloseAll,
            (ModifierKeys.Control, Key.D0 or Key.NumPad0) => WorkspaceAction.Fit,
            (ModifierKeys.Control, Key.D1 or Key.NumPad1) => WorkspaceAction.ActualSize,
            (ModifierKeys.None, Key.H) => WorkspaceAction.Pan,
            (ModifierKeys.None, Key.D) => WorkspaceAction.Distance,
            (ModifierKeys.None, Key.A) => WorkspaceAction.Angle,
            (ModifierKeys.None, Key.R) => WorkspaceAction.Rectangle,
            (ModifierKeys.None, Key.C) => WorkspaceAction.Crop,
            (ModifierKeys.None, Key.P) => WorkspaceAction.MarkupPen,
            (ModifierKeys.None, Key.T) => WorkspaceAction.MarkupText,
            (ModifierKeys.None, Key.V) => WorkspaceAction.MarkupSelect,
            _ => null
        };
    }
}
