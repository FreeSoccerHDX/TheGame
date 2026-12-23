using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49 the server has been silent for a while: a banner at the top says so and how long the game still waits, instead of a
/// world that seems to stand still. Vanishes by itself with the next packet.
/// </summary>
public partial class ConnectionBanner : PanelContainer
{
    /// <summary>Seconds of silence until the banner shows (packets come 20 times a second).</summary>
    public const double ShowAfter = 2.0;

    readonly Label _text;
    public string Text => Visible ? _text.Text : "";

    public static ConnectionBanner Find(Control hud) => hud?.GetNodeOrNull<ConnectionBanner>("ConnectionBanner");

    public static ConnectionBanner Ensure(Control hud)
    {
        var b = Find(hud);
        if (b != null) return b;
        b = new ConnectionBanner { Name = "ConnectionBanner", Visible = false };
        hud.AddChild(b);
        return b;
    }

    public ConnectionBanner()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.16f, 0.10f, 0.05f, 0.94f), 8, new Color(UiTheme.Warning, 0.7f), 1, 16, 8), 12, 0.35f));
        _text = UiTheme.Label("", 17, UiTheme.Warning, bold: true);
        AddChild(_text);
    }

    /// <summary>Every frame of a client game.</summary>
    public void Update(double silent, double limit)
    {
        bool on = silent >= ShowAfter;
        if (on)
        {
            string t = SilenceText(silent, limit);
            if (_text.Text != t) _text.Text = t;
        }
        if (Visible != on)
        {
            Visible = on;
            if (on) GetParent().MoveChild(this, -1);
        }
        if (!on) return;
        Size = GetCombinedMinimumSize();
        var hud = GetParent() as Control;
        float top = Mathf.Max(64f, Mathf.Max(AgeProgressBanner.BottomOf(hud), RaidHud.BottomOf(hud)) + 8f);
        Position = new Vector2(Mathf.Round((GetViewportRect().Size.X - Size.X) * 0.5f), top);
    }

    public static float BottomOf(Control hud) => Find(hud) is { Visible: true } b ? b.GetGlobalRect().End.Y : 0f;

    public static string SilenceText(double silent, double limit)
    {
        int left = (int)Math.Ceiling(Math.Max(0, limit - silent));
        return left > 0 ? $"Verbindung gestört – der Server antwortet nicht. Noch {left} s warten …" : "Verbindung gestört – der Server antwortet nicht.";
    }
}
