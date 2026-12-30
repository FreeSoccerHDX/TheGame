using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Small HUD badge (0.13) while the free camera is on: "Freie Kamera (Z) · WASD bewegt die Kamera · Z/H zurück zum Helden",
/// with the current key bindings. Created by Main.BindMap as child "FreeCamera" of the HUD.
/// </summary>
public partial class FreeCameraBadge : PanelContainer
{
    readonly Label _label;
    WorldView _world;

    public static FreeCameraBadge Ensure(Control hud, WorldView world)
    {
        var b = hud.GetNodeOrNull<FreeCameraBadge>("FreeCamera");
        if (b == null)
        {
            b = new FreeCameraBadge { Name = "FreeCamera", Visible = false };
            hud.AddChild(b);
            hud.MoveChild(b, 0); // 0.40: behind the windows (far buildings open theirs in the free camera; it covered title and X)
        }
        b._world = world;
        return b;
    }

    public FreeCameraBadge()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.DisabledFill with { A = 0.88f }), 8, UiTheme.Warning with { A = 0.7f }, 1, 14, 6));
        _label = UiTheme.Label("", 15, UiTheme.Text);
        _label.MouseFilter = MouseFilterEnum.Ignore;
        _label.HorizontalAlignment = HorizontalAlignment.Center; // 0.34: two lines
        AddChild(_label);
    }

    /// <summary>The badge text with the current bindings (tests read it).</summary>
    public string Text => _label.Text;

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        var rig = _world != null && IsInstanceValid(_world) ? _world.Rig : null;
        bool on = rig != null && rig.FreeMode;
        if (Visible != on) Visible = on;
        if (!on) return;
        string free = InputSetup.DescribeAction("cam_free", 0, shortForm: true);
        string hero = InputSetup.DescribeAction("cam_to_hero", 0, shortForm: true);
        string back = string.Join("/", new[] { free, hero }.Where(k => k.Length > 0));
        bool units = _world.Units?.Commanded.Units == true;
        string command = InputSetup.DescribeAction("command", 0, shortForm: true);
        string hero2 = units ? $"{command}: Befehl an die Auswahl · Klick auf den Helden oder Esc: wieder der Held" : $"{command}: Befehl an deinen Helden";
        string wide = rig.WideFree ? $" · {Gnomeworks.Game.WideCameraRules.TextBadge}" : ""; // 0.47 "Vogelschau"
        string text = $"Freie Kamera ({free}){wide} · {Gnomeworks.Game.KeyText.Resolve("{key:move}")} bewegt die Kamera · {back}: zurück zum Helden\n{hero2}";
        if (_label.Text != text) _label.Text = text;
        var size = GetViewportRect().Size;
        Size = GetCombinedMinimumSize();
        Position = new Vector2((size.X - Size.X) * 0.5f, Mathf.Max(64f, AgeProgressBanner.BottomOf(GetParent() as Control) + 8f)); // 0.15: below a running age advance
    }
}
