using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.17 events (roadmap stage 43): the event card on the right below the clock. A new event opens the card: title,
/// text, what happened (enemies, stock, weather, buffs) and, for a question of the team, 2–3 answer buttons with their
/// cost (greyed out when the stockpile cannot pay) and the time left before the default answer. Once answered (by any
/// player; the first answer counts) the card shows the decision and the result. Ordinary events close by themselves
/// after a while, open questions stay. "Chronik" lists the last events and the active worker buffs; while the card is
/// closed a small button reopens it (orange while a question waits). Fed only from the session's event store (the
/// authority's in single player, the mirror's on a client). Created by Main.BindWorldEvents as child "Events" of the HUD.
/// </summary>
public partial class EventPanel : Control
{
    const float Width = 400;
    const double AutoHideSeconds = 25;
    const int LogLines = 8;
    /// <summary>0.34: room kept free right of the scrolling content for the scroll bar (the bar never covers text or buttons).</summary>
    const float ScrollRoom = 14;
    /// <summary>0.34: fixed width of the scrolling content (so the text wraps the same with or without the bar: no flicker).</summary>
    const float ContentWidth = Width - 32 - ScrollRoom;

    readonly PanelContainer _card;
    readonly ScrollContainer _cardScroll;
    readonly VBoxContainer _cardCol;
    readonly Button _closeButton;
    readonly Label _tag;
    readonly Label _title;
    readonly Label _text;
    readonly VBoxContainer _effects;
    readonly VBoxContainer _choices;
    readonly Label _deadline;
    readonly Label _decision;
    readonly Button _logToggle;
    readonly VBoxContainer _log;
    readonly Button _badge;
    readonly List<Button> _buttons = new();

    WorldSession _session;
    IGameActions _actions;
    long _shown;
    double _shownFor;
    bool _closed = true;
    bool _logOpen;
    string _builtKey = "";

    /// <summary>The panel of the HUD, created on first use and bound to the session.</summary>
    public static EventPanel Ensure(Control hud, WorldSession session)
    {
        var p = hud.GetNodeOrNull<EventPanel>("Events");
        if (p == null)
        {
            p = new EventPanel { Name = "Events" };
            hud.AddChild(p);
            HudOrder.BelowWindows(hud, p); // 0.34: the inventory and other windows cover the "Ereignisse" button and the card
        }
        p.Bind(session);
        return p;
    }

    public static EventPanel Find(Control hud) => hud?.GetNodeOrNull<EventPanel>("Events");

    /// <summary>Title on the card ("" while closed; tests).</summary>
    public string ShownTitle => _card.Visible ? _title.Text : "";
    /// <summary>Answer buttons on the card and whether they can be pressed (tests).</summary>
    public IReadOnlyList<(string Text, bool Enabled)> ShownChoices => _card.Visible ? _buttons.Select(b => (b.Text, !b.Disabled)).ToList() : new();
    /// <summary>The decision line ("" while open; tests).</summary>
    public string ShownDecision => _card.Visible && _decision.Visible ? _decision.Text : "";
    /// <summary>Lines of the open "Chronik" list (tests).</summary>
    public bool LogOpen => _logOpen; // 0.33 tour: open the chronicle only when it is closed
    public IReadOnlyList<string> ShownLog => _card.Visible && _log.Visible ? _log.GetChildren().OfType<Label>().Select(l => l.Text).ToList() : new();
    public bool BadgeShown => _badge.Visible;
    /// <summary>0.42: the card shows a question to answer: first person frees the mouse for the buttons (Main.PopupNeedsMouse).</summary>
    public bool NeedsMouse => _card.Visible && _buttons.Count > 0 && _session?.WorldEvents?.Get(_shown) is { Open: true };
    public Rect2 CardRect => _card.Visible ? _card.GetGlobalRect() : new Rect2();
    /// <summary>0.31: the "Ereignisse" button (tests: it never overlaps "Untätige Arbeiter").</summary>
    public Rect2 BadgeRect => _badge.Visible ? _badge.GetGlobalRect() : new Rect2();
    /// <summary>0.34 tests: the card's × button, its scroll bar (empty while hidden) and the scrolling content.</summary>
    public Rect2 CloseRect => _card.Visible ? _closeButton.GetGlobalRect() : new Rect2();
    public Rect2 ScrollBarRect => _card.Visible && _cardScroll.GetVScrollBar() is { Visible: true } bar ? bar.GetGlobalRect() : new Rect2();
    public Rect2 ContentRect => _card.Visible ? _cardCol.GetGlobalRect() : new Rect2();

    public EventPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _card = new PanelContainer { Visible = false };
        _card.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.06f, 0.10f, 0.13f, 0.94f), 10, UiTheme.Warning with { A = 0.7f }, 2, 16, 12), 10, 0.35f));
        _card.CustomMinimumSize = new Vector2(Width, 0);
        AddChild(_card);
        // 0.33: the card's content scrolls when it would be higher than the room left (HudColumn.EventsMaxHeight).
        // 0.34: the head (tag and ×) stays above the scrolling part, and the content has a fixed width with room for
        // the scroll bar: the × no longer sits on the bar, and the bar no longer flickers on and off.
        var outer = UiTheme.VBox(6);
        _card.AddChild(outer);
        var head = UiTheme.HBox(8);
        outer.AddChild(head);
        _cardScroll = new ScrollContainer { Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        outer.AddChild(_cardScroll);
        var col = _cardCol = UiTheme.VBox(6);
        col.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        col.CustomMinimumSize = new Vector2(ContentWidth, 0);
        _cardScroll.AddChild(col);

        _tag = UiTheme.Label("", 13, UiTheme.TextDim, bold: true);
        _tag.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_tag);
        var close = _closeButton = UiTheme.Button("×", 30, 26, 16);
        close.TooltipText = "Schließen";
        close.Pressed += () =>
        {
            _closed = true;
            _card.Visible = false;
        };
        head.AddChild(close);

        _title = UiTheme.Label("", 22, UiTheme.Warning, bold: true);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_title);
        _text = UiTheme.Label("", 16, UiTheme.Text);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.CustomMinimumSize = new Vector2(ContentWidth, 0);
        col.AddChild(_text);
        _effects = UiTheme.VBox(2);
        col.AddChild(_effects);
        _choices = UiTheme.VBox(6);
        col.AddChild(_choices);
        _deadline = UiTheme.Label("", 14, UiTheme.TextDim);
        _deadline.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_deadline);
        _decision = UiTheme.Label("", 15, UiTheme.Positive);
        _decision.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _decision.CustomMinimumSize = new Vector2(ContentWidth, 0);
        col.AddChild(_decision);

        _logToggle = UiTheme.Button("Chronik ▾", 0, 30, 14);
        _logToggle.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _logToggle.Pressed += ToggleLog;
        col.AddChild(_logToggle);
        _log = UiTheme.VBox(2);
        _log.Visible = false;
        col.AddChild(_log);

        _badge = UiTheme.Button("Ereignisse", 0, 34, 15);
        _badge.Visible = false;
        _badge.Pressed += () => Open(_session?.WorldEvents?.OpenQuestionOf(Team)?.Id ?? _session?.WorldEvents?.LogOf(Team).LastOrDefault()?.Id ?? 0);
        AddChild(_badge);
    }

    /// <summary>0.33: the local player's team: the card shows only its events (every clan has its own).</summary>
    static int Team => VillageRules.LocalTeam;

    public void Bind(WorldSession session)
    {
        if (_session?.WorldEvents != null) _session.WorldEvents.Changed -= OnChanged;
        _session = session;
        _actions = session?.Actions;
        _shown = 0;
        _closed = true;
        _card.Visible = false;
        _builtKey = "";
        if (_session?.WorldEvents != null) _session.WorldEvents.Changed += OnChanged;
    }

    public override void _ExitTree()
    {
        if (_session?.WorldEvents != null) _session.WorldEvents.Changed -= OnChanged;
    }

    /// <summary>The store changed: a new or changed entry opens the card (an open question is never pushed aside by an ordinary event).</summary>
    void OnChanged(EventEntry e)
    {
        if (e == null || !EventRules.Of(e, Team)) return; // 0.33: another clan's event
        var store = _session?.WorldEvents;
        var open = store?.OpenQuestionOf(Team);
        bool isNew = e.Id > _shown;
        if (open != null && open.Id != e.Id && _shown == open.Id && !_closed) return; // keep the question in front
        if (isNew)
        {
            AudioManager.Play(e.Open ? Sfx.CraftDone : Sfx.UiClick);
        }
        Open(e.Id);
    }

    /// <summary>Shows an entry on the card (0 = nothing).</summary>
    public void Open(long id)
    {
        if (id == 0 || _session?.WorldEvents?.Get(id) == null) return;
        _shown = id;
        _shownFor = 0;
        _closed = false;
        _builtKey = "";
    }

    /// <summary>"Chronik": opens or closes the list of the last events.</summary>
    public void ToggleLog()
    {
        _logOpen = !_logOpen;
        _builtKey = "";
    }

    /// <summary>Presses an answer button (tests use it like a click); false when it is not there or greyed out.</summary>
    public bool PressChoice(int index)
    {
        if (!_card.Visible || index < 0 || index >= _buttons.Count || _buttons[index].Disabled) return false;
        _buttons[index].EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    public override void _Process(double delta)
    {
        var store = _session?.WorldEvents;
        int count = store?.LogOf(Team).Count() ?? 0; // 0.33: the own team's events only
        if (store == null || count == 0)
        {
            _card.Visible = _badge.Visible = false;
            HudColumn.ReportEvents(0);
            return;
        }
        var e = store.Get(_shown);
        if (e != null && !EventRules.Of(e, Team)) e = null; // the player changed the clan
        if (e == null || _closed)
        {
            _card.Visible = false;
        }
        else
        {
            _shownFor += delta;
            if (!e.Open && !_logOpen && _shownFor > AutoHideSeconds)
            {
                _closed = true;
                _card.Visible = false;
            }
            else
            {
                Fill(e);
                _card.Visible = true;
            }
        }
        var question = store.OpenQuestionOf(Team);
        _badge.Visible = !_card.Visible;
        _badge.Text = question != null ? "Ereignis: Entscheidung offen!" : $"Ereignisse ({count})";
        _badge.AddThemeColorOverride("font_color", question != null ? UiTheme.Warning : UiTheme.Text);

        var screen = GetViewportRect().Size;
        float top = HudColumn.EventsTop; // 0.31: below "Untätige Arbeiter", never over it (HudColumn.cs)
        if (_card.Visible)
        {
            var content = _cardCol.GetCombinedMinimumSize();
            float max = HudColumn.EventsMaxHeight(screen.Y) - 24 - 6 - _closeButton.GetCombinedMinimumSize().Y; // the card's margins and the head (0.34)
            float h = Math.Min(content.Y, max);
            var want = new Vector2(Width - 32, h);
            if (_cardScroll.CustomMinimumSize.DistanceTo(want) > 0.5f) _cardScroll.CustomMinimumSize = want;
        }
        _card.Size = new Vector2(Width, 0);
        _card.Position = new Vector2(screen.X - Width - 20, top);
        _badge.Size = Vector2.Zero;
        _badge.Position = new Vector2(screen.X - _badge.Size.X - 20, top);
        HudColumn.ReportEvents(_card.Visible ? _card.Position.Y + _card.Size.Y : _badge.Visible ? _badge.Position.Y + _badge.Size.Y : 0,
            _card.Visible ? _card.Position.X : _badge.Visible ? _badge.Position.X : 0); // 0.33: the profiler may go beside it
    }

    void Fill(EventEntry e)
    {
        var store = _session.WorldEvents;
        double now = store.Data.Clock + (_actions?.IsAuthority == true ? 0 : Math.Min(60, (DateTime.UtcNow - store.ClockSynced).TotalSeconds));
        var def = EventDatabase.Get(e.Event);
        int team = EventRules.TeamOf(e.Team); // 0.33: the event's team (= the local team)
        var from = PaySource.Of(_session.Village, team, _session.Inventory); // 0.39: stockpile, then the own backpack
        Func<string, int> stock = from.Have;
        var log = store.LogOf(team).ToList();
        var buffs = store.BuffsOf(team).ToList();
        // Rebuild the rows only when something shown changed (not every frame).
        string key = $"{e.Id}|{e.Chosen}|{e.Effects.Count}|{_logOpen}|{log.Count}|{buffs.Count}|{team}|"
                     + string.Join(",", def?.Choices.Select(c => EventRules.Affordable(c, stock)) ?? Enumerable.Empty<bool>());
        if (key != _builtKey)
        {
            _builtKey = key;
            var season = SeasonRules.Name(SeasonRules.SeasonOf(e.Day, _session.Clock?.SeasonDays ?? SeasonRules.DefaultSeasonDays)); // 0.19: the world's calendar
            _tag.Text = $"EREIGNIS · TAG {e.Day} · {season.ToUpperInvariant()}";
            _title.Text = e.Title ?? "";
            _text.Text = e.Text ?? "";
            foreach (var c in _effects.GetChildren()) c.QueueFree();
            foreach (var line in e.Effects)
            {
                var color = line.StartsWith("−") || line.Contains(" −") ? UiTheme.Danger.Lightened(0.25f) : line.StartsWith("+") || line.Contains(" +") ? UiTheme.Positive : UiTheme.TextDim;
                var l = UiTheme.Label("• " + line, 14, color);
                l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _effects.AddChild(l);
            }
            foreach (var b in _buttons) b.QueueFree();
            _buttons.Clear();
            if (e.Open && e.Choices != null)
            {
                for (int i = 0; i < e.Choices.Count; i++)
                {
                    string cost = e.Costs != null && i < e.Costs.Count ? e.Costs[i] : "";
                    var b = UiTheme.Button(e.Choices[i], ContentWidth, 40, 16);
                    b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    bool ok = def == null || i >= def.Choices.Count || EventRules.Affordable(def.Choices[i], stock);
                    b.Disabled = !ok;
                    b.TooltipText = cost.Length == 0 ? "Kostenlos" : ok ? $"Kosten: {cost}\n({PayRules.TextSources})" : $"Kosten: {cost}\n{PayRules.Missing(EventRules.Price(def.Choices[i]), from)}";
                    if (cost.Length > 0) b.Text = $"{e.Choices[i]}  –  {cost}";
                    int index = i;
                    long entry = e.Id;
                    b.Pressed += () =>
                    {
                        AudioManager.Play(Sfx.UiClick);
                        _actions?.Send(new EventChoiceCommand(entry, index));
                    };
                    _choices.AddChild(b);
                    _buttons.Add(b);
                }
            }
            _decision.Visible = e.Choices is { Count: > 0 } && !e.Open;
            if (_decision.Visible)
            {
                string who = e.ChosenBy == 0 ? "Zeit abgelaufen" : e.ChosenBy == (_actions?.LocalNetId ?? -1) ? "von dir" : "vom Team";
                string chosen = e.Chosen >= 0 && e.Chosen < e.Choices.Count ? e.Choices[e.Chosen] : "";
                _decision.Text = $"Entschieden ({who}): {chosen}\n{e.Result}";
            }
            _logToggle.Text = _logOpen ? "Chronik ▴" : $"Chronik ({log.Count}) ▾";
            foreach (var c in _log.GetChildren()) c.QueueFree();
            _log.Visible = _logOpen;
            if (_logOpen)
            {
                foreach (var b in buffs.Where(b => b.Until > now))
                    _log.AddChild(UiTheme.Label(EventRules.BuffText(b, now), 14, b.Percent >= 0 ? UiTheme.Positive : UiTheme.Danger.Lightened(0.25f)));
                foreach (var x in Enumerable.Reverse(log).Take(LogLines))
                {
                    string state = x.Open ? " – Entscheidung offen" : "";
                    var l = UiTheme.Label($"Tag {x.Day} · {x.Title}{state}", 14, x.Id == e.Id ? UiTheme.Text : UiTheme.TextDim);
                    _log.AddChild(l);
                }
            }
        }
        if (e.Open)
        {
            double left = Math.Max(0, e.Deadline - now);
            int pick = def == null ? -1 : EventRules.DefaultChoice(def);
            string fallback = pick >= 0 && e.Choices != null && pick < e.Choices.Count ? e.Choices[pick] : "";
            _deadline.Text = $"Das Team entscheidet – die erste Antwort zählt. Noch {(int)(left / 60)}:{(int)(left % 60):00}, sonst „{fallback}“.";
            _deadline.Visible = true;
        }
        else _deadline.Visible = false;
    }
}
