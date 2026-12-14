using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// The warning of an announced raid below the resource bar: "Überfall aus Osten in 0:48" and the rough size. Fed by
/// <see cref="RaidWarningEvent"/> (GameAuthority.Raids.cs); the time runs with the world clock, so it stands still in a
/// pause. Child "RaidWarning" of the HUD, created by Main.BindFactions.
/// </summary>
public partial class RaidHud : PanelContainer
{
    readonly Label _title, _info;
    IGameActions _actions;
    double _left;

    /// <summary>A raid is announced (tests).</summary>
    public bool Showing => Visible;
    /// <summary>Where the raid comes from (map marker; only while showing).</summary>
    public (double X, double Z) From { get; private set; }
    /// <summary>Title and size line (tests).</summary>
    public string Text => Visible ? $"{_title.Text} / {_info.Text}" : "";

    public static RaidHud Find(Control hud) => hud?.GetNodeOrNull<RaidHud>("RaidWarning");

    public static RaidHud Ensure(Control hud, IGameActions actions)
    {
        var h = Find(hud);
        if (h == null) hud.AddChild(h = new RaidHud { Name = "RaidWarning", Visible = false });
        if (h._actions != null) h._actions.EventReceived -= h.OnEvent;
        h._actions = actions;
        if (actions != null) actions.EventReceived += h.OnEvent;
        h.Visible = false;
        h._left = 0;
        return h;
    }

    public RaidHud()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.20f, 0.06f, 0.05f, 0.93f), 8, UiTheme.Danger, 2, 16, 7), 8, 0.35f));
        var col = UiTheme.VBox(1);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _title = UiTheme.Label("", 19, new Color(1f, 0.83f, 0.72f), bold: true);
        _info = UiTheme.Label("", 15, UiTheme.Text);
        foreach (var l in new[] { _title, _info })
        {
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.MouseFilter = MouseFilterEnum.Ignore;
            col.AddChild(l);
        }
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    string _wind = "";

    void OnEvent(GameEvent e)
    {
        if (e is not RaidWarningEvent w) return;
        _left = w.Seconds;
        _wind = w.Wind;
        From = (w.X, w.Z);
        _info.Text = string.IsNullOrEmpty(w.Size) ? "" : char.ToUpperInvariant(w.Size[0]) + w.Size[1..];
        Visible = w.Seconds > 0;
        Refresh(0);
    }

    void Refresh(double delta)
    {
        if (!Visible) return;
        _left = Math.Max(0, _left - delta);
        int s = (int)Math.Ceiling(_left);
        string text = $"Überfall aus {_wind} in {s / 60}:{s % 60:00}";
        if (_title.Text != text) _title.Text = text;
        Size = Vector2.Zero; // shrink to the text
        var view = GetViewportRect().Size;
        Position = new Vector2((view.X - Size.X) * 0.5f, Mathf.Max(64f, AgeProgressBanner.BottomOf(GetParent() as Control) + 8f));
    }

    /// <summary>Lowest screen y the warning covers (0 while hidden): notices move below it.</summary>
    public static float BottomOf(Control hud) => Find(hud) is { Visible: true } h ? h.GetGlobalRect().End.Y : 0f;

    public override void _Process(double delta)
    {
        if (Visible) Refresh(Running?.Invoke() == false ? 0 : delta);
    }

    /// <summary>False while the world stands still (pause); null = always running.</summary>
    public Func<bool> Running;
}
