using System.Linq;
using Godot;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

/// <summary>
/// 0.38.1: clicks in a cave with a scaled UI. With a UI scale other than 1 a click with the captured mouse was sent to the
/// crosshair again and again until the game died (stack overflow). The step clicks with every mouse button at several
/// scales and checks that each click arrives once, at the crosshair, and that a right click does not make the hero walk.
/// </summary>
public partial class Main
{
    sealed partial class ClickProbe : Node
    {
        public int Seen;
        public Vector2 Last;

        public override void _UnhandledInput(InputEvent e)
        {
            if (e is not InputEventMouseButton mb) return;
            Seen++;
            Last = mb.Position;
        }
    }

    async System.Threading.Tasks.Task TourCaveClicks(PlayerCharacter p)
    {
        var window = GetWindow();
        bool ok = true;
        var notes = new System.Collections.Generic.List<string>();
        _caveFirstPerson.AimTest = true;
        try
        {
            foreach (float scale in new[] { 1f, 0.8f, 1.25f, 1.5f })
            {
                UiScale.TestFactor = scale;
                UiScale.Refresh();
                await Frames(2);
                bool scaled = Mathf.IsEqualApprox(window.ContentScaleFactor, scale);
                p.ClearTarget();
                var centre = GetViewport().GetVisibleRect().Size * 0.5f;
                int forwarded0 = _caveFirstPerson.ClicksForwarded, clicks = 0;
                bool arrived = true;
                int seen = 0;
                // Only the right button reaches the world here (a left click could hit a monster or the chest).
                foreach (var button in new[] { MouseButton.Right, MouseButton.Middle })
                foreach (bool pressed in new[] { true, false })
                {
                    // The hero's own handler consumes "move_to", so the probe listens in front of him (last child first).
                    var probe = new ClickProbe();
                    GetTree().Root.AddChild(probe);
                    var e = new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Position = new Vector2(220f, 160f), GlobalPosition = new Vector2(220f, 160f) };
                    GetViewport().PushInput(e);
                    clicks++;
                    seen += probe.Seen;
                    arrived &= probe.Seen <= 1 && (probe.Seen == 0 || probe.Last.DistanceTo(centre) < 1.5f);
                    probe.QueueFree();
                }
                await Frames(2);
                int forwarded = _caveFirstPerson.ClicksForwarded - forwarded0;
                bool stays = !p.HasTarget;
                ok &= scaled && forwarded == clicks && seen > 0 && arrived && stays;
                notes.Add($"x{window.ContentScaleFactor:0.00}: {forwarded}/{clicks} seen {seen} once {arrived} stays {stays}");
            }
        }
        finally
        {
            _caveFirstPerson.AimTest = false;
            UiScale.TestFactor = null;
            UiScale.Refresh();
            p.ClearTarget();
        }
        await Frames(2);
        GD.Print($"[auto] cavefp: clicks at UI scales go to the crosshair once, right click does not walk: {string.Join(", ", notes)} in cave {p.InCave} ok={ok && p.InCave}");
    }
}
