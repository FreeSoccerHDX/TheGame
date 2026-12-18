using System;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44: keeps the clan's threat line the server sends (<see cref="ThreatEvent"/>, GameAuthority.Threat44.cs) for the town
/// centre window, also while that window is closed. Child "ThreatWatch" of the HUD, created by Main.BindFactions.
/// </summary>
public partial class ThreatWatch44 : Node
{
    IGameActions _actions;

    /// <summary>"Bedrohung: mittel (Bewohner)" as last sent by the server ("" = nothing yet).</summary>
    public string Text { get; private set; } = "";
    /// <summary>Threat events received (tests).</summary>
    public int Received { get; private set; }
    public event Action Changed;

    public static ThreatWatch44 Find(Node hud) => hud?.GetNodeOrNull<ThreatWatch44>("ThreatWatch");

    public static ThreatWatch44 Ensure(Node hud, IGameActions actions)
    {
        var w = Find(hud);
        if (w == null) hud.AddChild(w = new ThreatWatch44 { Name = "ThreatWatch" });
        if (w._actions != null) w._actions.EventReceived -= w.OnEvent;
        w._actions = actions;
        if (actions != null) actions.EventReceived += w.OnEvent;
        w.Text = "";
        w.Received = 0;
        return w;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    void OnEvent(GameEvent e)
    {
        if (e is not ThreatEvent t) return;
        Received++;
        if (Text == (t.Text ?? "")) return;
        Text = t.Text ?? "";
        Changed?.Invoke();
    }
}
