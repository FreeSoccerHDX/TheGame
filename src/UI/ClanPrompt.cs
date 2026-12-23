using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.30 clans: a small box at the top of the screen when something needs an answer — an invitation for the local
/// player ("Einladung in den Clan „X“": Annehmen / Hier bleiben / Ablehnen) or a join request to the own clan
/// ("Y möchte deinem Clan beitreten": Aufnehmen / Ablehnen). "Später" hides it until something new comes in; the
/// clan window (P) still lists everything. Created by Main.BindDiplomacy as child "ClanPrompt" of the HUD.
/// </summary>
public partial class ClanPrompt : Control, INeedsMouse
{
    readonly PanelContainer _panel;
    readonly VBoxContainer _body;
    WorldSession _session;
    TeamStore _teams;
    bool _dirty = true, _allowed;
    readonly HashSet<string> _dismissed = new();

    /// <summary>Connected players (names).</summary>
    public Func<IReadOnlyList<PlayerInfo>> Players { get; set; }
    /// <summary>Stable player id of the local player.</summary>
    public string LocalPlayerId { get; set; }
    /// <summary>Main: may the box show now (playing, no menu)?</summary>
    public Func<bool> CanShow { get; set; }
    /// <summary>0.42: the box waits for an answer: first person frees the mouse (INeedsMouse).</summary>
    public bool NeedsMouse => Visible && _panel.Visible;
    /// <summary>0.49: players who wait to be let into the world (only for those who may; ChatBox keeps the list).</summary>
    public Func<IReadOnlyList<JoinRequestInfo>> AtTheDoor { get; set; }
    public void Refresh() => _dirty = true;
    /// <summary>The text of the box as shown (tests).</summary>
    public string ShownText { get; private set; } = "";

    public static ClanPrompt Find(Control hud) => hud?.GetNodeOrNull<ClanPrompt>("ClanPrompt");

    public static ClanPrompt Ensure(Control hud, WorldSession session)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new ClanPrompt { Name = "ClanPrompt" };
            hud.AddChild(w);
        }
        w.Bind(session);
        return w;
    }

    public ClanPrompt()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 8, new Color(UiTheme.AccentHover, 0.35f), 1, 14, 10), 12, 0.35f));
        AddChild(_panel);
        _body = UiTheme.VBox(6);
        _panel.AddChild(_body);
    }

    public void Bind(WorldSession session)
    {
        if (_teams != null) _teams.Changed -= MarkDirty;
        _session = session;
        _teams = session?.Teams;
        if (_teams != null) _teams.Changed += MarkDirty;
        _dismissed.Clear();
        _dirty = true;
    }

    void MarkDirty() => _dirty = true;

    public override void _ExitTree()
    {
        if (_teams != null) _teams.Changed -= MarkDirty;
        _teams = null;
    }

    string NameOfPlayer(string id) => Players?.Invoke()?.FirstOrDefault(p => p.PlayerId == id)?.Name ?? "Ein Spieler";

    /// <summary>What needs an answer now: (key, text, buttons).</summary>
    List<(string Key, string Text, List<(string Label, GameCommand Command)> Buttons)> Pending()
    {
        var list = new List<(string, string, List<(string, GameCommand)>)>();
        foreach (var p in AtTheDoor?.Invoke() ?? Array.Empty<JoinRequestInfo>()) // 0.49
            list.Add(($"door:{p.NetId}", $"{p.Name} möchte in deine Welt",
                new List<(string, GameCommand)> { ("Hereinlassen", new ChatCommand($"/allow #{p.NetId}")), ("Abweisen", new ChatCommand($"/deny #{p.NetId}")) }));
        if (_teams == null || string.IsNullOrEmpty(LocalPlayerId)) return list;
        int mine = _teams.TeamOfPlayer(LocalPlayerId);
        foreach (var t in _teams.AllClans().Where(t => t.Id != mine && t.Invites.Contains(LocalPlayerId))) // 0.49: the host's village too
            list.Add(($"invite:{t.Id}", $"Einladung in den Clan „{_teams.NameOf(t.Id)}“",
                new List<(string, GameCommand)>
                {
                    ("Annehmen", new DiplomacyCommand("join", t.Id, Travel: true)),
                    ("Annehmen, hier bleiben", new DiplomacyCommand("join", t.Id)),
                    ("Ablehnen", new DiplomacyCommand("decline-invite", t.Id)),
                }));
        var own = _teams.ClanOf(mine); // 0.49: the host's village too
        if (own != null && TeamRules.CanControl(_teams, LocalPlayerId, mine, mine, ClanRight.Manage))
            foreach (string q in own.Requests)
                list.Add(($"request:{q}", own == _teams.Home ? $"{NameOfPlayer(q)} möchte Mitglied im Dorf werden" : $"{NameOfPlayer(q)} möchte deinem Clan beitreten",
                    new List<(string, GameCommand)>
                    {
                        ("Aufnehmen", new DiplomacyCommand("accept-request", Target: q)),
                        ("Ablehnen", new DiplomacyCommand("decline-request", Target: q)),
                    }));
        return list;
    }

    public override void _Process(double delta)
    {
        using var prof = Profiler.Scope("ui");
        bool allowed = _session?.Actions != null && CanShow?.Invoke() != false;
        if (_dirty || allowed != _allowed)
        {
            _dirty = false;
            _allowed = allowed;
            Rebuild(allowed);
        }
        if (!_panel.Visible) return;
        var size = GetViewportRect().Size;
        _panel.Size = _panel.GetCombinedMinimumSize();
        _panel.Position = new Vector2(Mathf.Round((size.X - _panel.Size.X) * 0.5f), 110f);
    }

    /// <summary>0.49: an invitation that would hand over the own village asks first (ClanMoveAsk49.cs).</summary>
    void Answer(GameCommand command)
    {
        if (command is DiplomacyCommand { Op: "join" } join && _teams?.ClanOf(join.Team) is { } target) ClanMoveAsk.Join(this, _session, LocalPlayerId, target, join);
        else _session?.Actions?.Send(command);
    }

    /// <summary>Tests: presses a button of the box.</summary>
    internal bool PressForTest(string label)
    {
        var b = _body.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => !x.IsQueuedForDeletion() && x.Text == label);
        b?.EmitSignal(BaseButton.SignalName.Pressed);
        return b != null;
    }

    void Rebuild(bool allowed)
    {
        foreach (var c in _body.GetChildren()) c.QueueFree();
        var pending = allowed ? Pending().Where(p => !_dismissed.Contains(p.Key)).ToList() : new();
        var shown = new List<string>();
        foreach (var (key, text, buttons) in pending.Take(3))
        {
            _body.AddChild(UiTheme.Label(text, 16, UiTheme.Text, bold: true));
            shown.Add(text);
            var row = UiTheme.HBox(8);
            _body.AddChild(row);
            foreach (var (label, command) in buttons)
            {
                var b = CraftingStyle.SmallButton(label, 0, 30, 14);
                b.FocusMode = FocusModeEnum.None;
                b.Pressed += () => Answer(command);
                row.AddChild(b);
                shown.Add($"[{label}]");
            }
            var later = CraftingStyle.SmallButton("Später", 0, 30, 14);
            later.FocusMode = FocusModeEnum.None;
            later.Pressed += () => { _dismissed.Add(key); _dirty = true; };
            row.AddChild(later);
            shown.Add("[Später]");
        }
        _panel.Visible = pending.Count > 0;
        ShownText = string.Join("\n", shown);
    }
}
