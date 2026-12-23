using LocalExile.Client.Sdk.Engine;

namespace StashAffinities.Client;

/// <summary>Keeps clicks on the editor from what is behind it. The overlay holds back a press on its windows but lets the release
/// through, and the game picks an item up on the release. A release whose press the game never got is held back too; all others
/// have to reach it, or it would take the button for still held.</summary>
/// <param name="covered">Whether the editor keeps clicks and the mouse is the overlay's.</param>
/// <param name="isDown">Whether a button is held, as far as the game was told.</param>
public sealed class MouseGuard(Func<bool> covered, Func<MouseButton, bool> isDown)
{
    readonly HashSet<MouseButton> _pressed = [];

    public void On(MouseEventArgs e)
    {
        // A press held back by another mod has no release here.
        if (e.Kind == InputEventKind.Move && _pressed.Count > 0) _pressed.RemoveWhere(b => !isDown(b));
        if (e.Button == MouseButton.None) return;
        if (e.Kind == InputEventKind.Down) _pressed.Add(e.Button);
        else if (e.Kind == InputEventKind.Up && !_pressed.Remove(e.Button) && covered()) e.Handled = true;
    }
}
