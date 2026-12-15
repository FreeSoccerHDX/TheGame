using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// 0.42 typing into any text field (clan name, waypoint name, chat, search …) is not game input: while an editable
/// LineEdit or TextEdit has the keyboard focus, the polled movement keys (WASD, sprint, camera keys) read as released,
/// so the hero and the camera stand still. A click outside the field (into the world) gives the focus back to the game.
/// </summary>
public partial class TextFocus : Node
{
    static ulong _frame = ulong.MaxValue;
    static bool _typing;

    /// <summary>An editable text field has the keyboard focus (worked out once per frame).</summary>
    public static bool Typing
    {
        get
        {
            ulong f = Engine.GetProcessFrames();
            if (f == _frame) return _typing;
            _frame = f;
            var owner = (Engine.GetMainLoop() as SceneTree)?.Root?.GuiGetFocusOwner();
            _typing = owner is LineEdit { Editable: true } or TextEdit { Editable: true } && owner.IsVisibleInTree();
            return _typing;
        }
    }

    /// <summary>Input.GetVector, zero while typing.</summary>
    public static Vector2 Vector(string left, string right, string up, string down) =>
        Typing ? Vector2.Zero : Input.GetVector(left, right, up, down);

    /// <summary>Input.GetAxis, zero while typing.</summary>
    public static float Axis(string negative, string positive) => Typing ? 0f : Input.GetAxis(negative, positive);

    /// <summary>Input.IsActionPressed, false while typing.</summary>
    public static bool Pressed(string action) => !Typing && Input.IsActionPressed(action);

    /// <summary>A mouse press outside the focused text field takes the focus away from it (the field keeps its text).</summary>
    public override void _Input(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        var owner = GetViewport()?.GuiGetFocusOwner();
        if (owner is not (LineEdit or TextEdit)) return;
        if (owner.GetGlobalRect().HasPoint(mb.Position)) return;
        for (Node n = owner; n != null; n = n.GetParent())
            if (n is ChatBox) return; // the chat line closes by itself (Enter, Esc)
        owner.ReleaseFocus();
        _frame = ulong.MaxValue;
    }
}
