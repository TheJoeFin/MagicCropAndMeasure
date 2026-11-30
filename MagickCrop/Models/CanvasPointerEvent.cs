using System.Windows;
using System.Windows.Input;

namespace MagickCrop;

/// <summary>
/// A pointer event as the editor's gesture logic reads it: where it happened, which button
/// changed, the button and modifier state at that moment, and whether a handler consumed it.
/// </summary>
/// <remarks>
/// The WPF handlers wrap the routed event together with the live <see cref="Mouse"/> and
/// <see cref="Keyboard"/> state. Component tests construct one directly, so a gesture can be
/// replayed with exact coordinates and button state rather than synthesised OS input.
/// </remarks>
internal sealed class CanvasPointerEvent(
    Func<IInputElement, Point> position,
    MouseButtonState leftButton,
    MouseButtonState middleButton,
    MouseButton? changedButton = null,
    ModifierKeys modifiers = ModifierKeys.None,
    object? originalSource = null)
{
    public MouseButtonState LeftButton { get; } = leftButton;

    public MouseButtonState MiddleButton { get; } = middleButton;

    /// <summary>The button that was pressed or released, or null for a move.</summary>
    public MouseButton? ChangedButton { get; } = changedButton;

    public ModifierKeys Modifiers { get; } = modifiers;

    public object? OriginalSource { get; } = originalSource;

    public bool Handled { get; set; }

    public Point GetPosition(IInputElement relativeTo) => position(relativeTo);

    internal static CanvasPointerEvent FromInput(MouseEventArgs e) => new(
        e.GetPosition,
        Mouse.LeftButton,
        Mouse.MiddleButton,
        (e as MouseButtonEventArgs)?.ChangedButton,
        Keyboard.Modifiers,
        e.OriginalSource)
    {
        Handled = e.Handled
    };
}
