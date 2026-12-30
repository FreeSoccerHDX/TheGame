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
/// 0.17 events (roadmap stage 43): the only place that tells of a world event (rule: HudLayout49.cs), in the right column
/// below the minimap. 0.54: a new event is a notice at the top centre (HudNotices); a question also keeps a line with its
/// title and the time left here until it is answered. A click opens the
/// card: title, text, what happened (enemies, stock, weather, buffs) and, for a question of the team, 2–3 answer buttons with their
/// cost (greyed out when the stockpile cannot pay) and the time left before the default answer. Once answered (by any
/// player; the first answer counts) the card shows the decision and the result. Without a question
/// the line is the small button "Ereignisse". "Chronik" lists the last
/// events and the active worker buffs. The card folds to its line when soldiers are selected or a raid comes (the fight
/// needs the room); in first person, where no line can be clicked, a question opens the card by itself. Fed only from the session's event store (the
/// authority's in single player, the mirror's on a client). Created by Main.BindWorldEvents as child "Events" of the HUD.
/// </summary>
public partial class EventPanel : Control, INeedsMouse
{
    const float Width = 400;
    /// <summary>Seconds an ordinary event counts as new, and an opened card without a question the mouse is not over.</summary>
    const double LineSeconds = 9, CardSeconds = 25;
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
    bool _expanded, _fight;
    long _openedInFirstPerson;
    /// <summary>Test hook: scripted runs never capture the mouse; true = it would be captured now.</summary>
    internal Func<bool> CapturedTest;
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

    /// <summary>Title of the event told now, on its line or on the card ("" = none; tests).</summary>
    public string ShownTitle => _card.Visible ? _title.Text : _badge.Visible && Live(Current) ? Current.Title ?? "" : "";
    /// <summary>0.49: text of the line (or of the small button "Ereignisse"; "" while the card is open; tests).</summary>
    public string LineText => _badge.Visible ? _badge.Text : "";
    /// <summary>0.49: the question is told as a line, the card is folded (tests).</summary>
    public bool LineShown => _badge.Visible && Current is { Open: true };
    /// <summary>Answer buttons on the card and whether they can be pressed (tests).</summary>
    public IReadOnlyList<(string Text, bool Enabled)> ShownChoices => _card.Visible ? _buttons.Select(b => (b.Text, !b.Disabled)).ToList() : new();
    /// <summary>The decision line ("" while open; tests).</summary>
    public string ShownDecision => _card.Visible && _decision.Visible ? _decision.Text : "";
    /// <summary>Lines of the open "Chronik" list (tests).</summary>
    public bool LogOpen => _logOpen; // 0.33 tour: open the chronicle only when it is closed
    public IReadOnlyList<string> ShownLog => _card.Visible && _log.Visible ? _log.GetChildren().OfType<Label>().Select(l => l.Text).ToList() : new();
    public bool BadgeShown => _badge.Visible;
    /// <summary>0.42: the card shows a question to answer: first person frees the mouse for the buttons (INeedsMouse).</summary>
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
        _card.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box((UiTheme.Well with { A = 0.94f }), 10, UiTheme.Warning with { A = 0.7f }, 2, 16, 12), 10, 0.35f));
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

        _tag = HudText.Fit(UiTheme.Label("", 14, UiTheme.TextDim, bold: true), 14);
        _tag.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_tag);
        var close = _closeButton = UiTheme.Button("×", 30, 26, 16);
        close.TooltipText = "Zuklappen";
        close.Pressed += Fold;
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
        _deadline.MouseFilter = MouseFilterEnum.Pass;
        _deadline.TooltipText = "Die erste Antwort im Clan zählt.";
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
        _badge.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _badge.Pressed += Expand;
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
        _expanded = false;
        _openedInFirstPerson = 0;
        _told.Clear();
        _card.Visible = false;
        _builtKey = "";
        if (_session?.WorldEvents != null) _session.WorldEvents.Changed += OnChanged;
    }

    public override void _ExitTree()
    {
        if (_session?.WorldEvents != null) _session.WorldEvents.Changed -= OnChanged;
    }

    EventEntry Current => _session?.WorldEvents?.Get(_shown) is { } e && EventRules.Of(e, Team) ? e : null; // else: the player changed the clan

    /// <summary>The event is told on the line: a question until it is answered, an ordinary event for a few seconds.</summary>
    bool Live(EventEntry e) => e != null && (e.Open || _shownFor < LineSeconds);

    /// <summary>Simulated clock of the events (a client counts on from the last sync).</summary>
    double Now => _session.WorldEvents.Data.Clock + (_actions?.IsAuthority == true ? 0 : Math.Min(60, (DateTime.UtcNow - _session.WorldEvents.ClockSynced).TotalSeconds));

    static string Left(EventEntry e, double now)
    {
        double left = Math.Max(0, e.Deadline - now);
        return $"{(int)(left / 60)}:{(int)(left % 60):00}";
    }

    /// <summary>The store changed: a new or changed entry shows on the line (an open question is never pushed aside by an ordinary event). Sound: Main.OnWorldEventMessage.</summary>
    void OnChanged(EventEntry e)
    {
        if (e == null || !EventRules.Of(e, Team)) return; // 0.33: another clan's event
        Tell(e);
        var store = _session?.WorldEvents;
        var open = store?.OpenQuestionOf(Team);
        if (open != null && open.Id != e.Id && _shown == open.Id) return; // keep the question in front
        _shown = e.Id;
        _shownFor = 0;
        _builtKey = "";
    }

    readonly HashSet<(long, double, bool)> _told = new();
    /// <summary>Events older than this (event clock) are no news: a joining player gets the whole log.</summary>
    const double NewsSeconds = 60;

    /// <summary>0.54: a new event, or a decision somebody else made, as a notice at the top centre; a click opens the card.</summary>
    void Tell(EventEntry e)
    {
        if (!_told.Add((e.Id, e.Time, e.Open)) || !Visible || (_expanded && _shown == e.Id)) return;
        bool decided = !e.Open && e.Choices is { Count: > 0 };
        if (decided ? e.ChosenBy == (_actions?.LocalNetId ?? -1) : Now - e.Time > NewsSeconds) return;
        string text = decided && e.Chosen >= 0 && e.Chosen < e.Choices.Count ? $"{e.Title}: {e.Choices[e.Chosen]}" : e.Title;
        long id = e.Id;
        HudNotices.Ensure(GetParent() as Control).Show($"event|{text}", text, NoticeSymbol.Event, e.Open ? "Klicken: Antworten zeigen" : "Klicken: lesen, was geschah", () => Open(id));
    }

    /// <summary>0.49: opens the card with the event of the line, else the open question or the last event.</summary>
    public void Expand()
    {
        var store = _session?.WorldEvents;
        Open(store?.OpenQuestionOf(Team)?.Id ?? (Live(Current) ? _shown : store?.LogOf(Team).LastOrDefault()?.Id ?? 0));
    }

    /// <summary>0.49: the card folds: a question stays as its line, an ordinary event was read.</summary>
    public void Fold()
    {
        _expanded = false;
        _card.Visible = false;
        if (Current is not { Open: true }) _shownFor = LineSeconds;
    }

    /// <summary>Shows an entry on the card (0 = nothing).</summary>
    public void Open(long id)
    {
        if (id == 0 || _session?.WorldEvents?.Get(id) == null) return;
        _shown = id;
        _shownFor = 0;
        _expanded = true;
        _builtKey = "";
    }

    /// <summary>"Chronik": opens or closes the list of the last events.</summary>
    public void ToggleLog()
    {
        _logOpen = !_logOpen;
        _builtKey = "";
        if (_logOpen && !_expanded) Expand();
    }

    /// <summary>Presses an answer button (tests use it like a click); false when it is not there or greyed out.</summary>
    public bool PressChoice(int index)
    {
        if (!_card.Visible && Current is { Open: true } e) // 0.49: open the card first
        {
            Expand();
            Fill(e);
            _card.Visible = true;
        }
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
        var screen = GetViewportRect().Size;
        float top = HudColumn.EventsTop;
        float right = screen.X - HudLayoutRules.RightEdge;
        var question = store.OpenQuestionOf(Team);
        if (!_expanded && question != null) _shown = question.Id; // the line always tells of the waiting question
        var e = Current;
        // The fight needs the room: fold once when it begins (the player may open the card again).
        bool fight = HudLayout.SoldiersSelected || HudLayout.RaidShown;
        if (fight && !_fight && _expanded) Fold();
        _fight = fight;
        // First person has no pointer for the line: the question opens itself once and frees the mouse (NeedsMouse).
        if (e is { Open: true } && !_expanded && (Input.MouseMode == Input.MouseModeEnum.Captured || CapturedTest?.Invoke() == true) && _openedInFirstPerson != e.Id)
        {
            _openedInFirstPerson = e.Id;
            Open(e.Id);
        }
        if (_expanded && _card.Visible && _card.GetGlobalRect().HasPoint(GetGlobalMousePosition())) _shownFor = 0; // being read
        else _shownFor += delta;
        if (_expanded && (e == null || (!e.Open && !_logOpen && _shownFor > CardSeconds))) Fold();
        if (_expanded) Fill(e);
        _card.Visible = _expanded;
        _badge.Visible = !_expanded;
        if (_badge.Visible) FillLine(e, count);

        if (_card.Visible)
        {
            var content = _cardCol.GetCombinedMinimumSize();
            // 0.49: down to the feed's newest row, or to the panel of the selection or the build menu below the card.
            float room = HudLayoutRules.CardRoom(top, HudLayout.Floor(right - Width, right, HudLayoutRules.FeedBottom));
            float max = Mathf.Max(room, HudLayoutRules.MinCard) - 24 - 6 - _closeButton.GetCombinedMinimumSize().Y; // the card's margins and the head (0.34)
            float h = Math.Min(content.Y, max);
            var want = new Vector2(Width - 32, h);
            if (_cardScroll.CustomMinimumSize.DistanceTo(want) > 0.5f) _cardScroll.CustomMinimumSize = want;
        }
        _card.Size = new Vector2(Width, 0);
        _card.Position = new Vector2(right - Width, top);
        _badge.Size = Vector2.Zero;
        _badge.Position = new Vector2(right - _badge.Size.X, top);
        HudColumn.ReportEvents(_card.Visible ? _card.Position.Y + _card.Size.Y : _badge.Visible ? _badge.Position.Y + _badge.Size.Y : 0,
            _card.Visible ? _card.Position.X : _badge.Visible ? _badge.Position.X : 0); // 0.33: the profiler may go beside it
    }

    static readonly StyleBox QuestionStyle = UiTheme.Box(UiTheme.Well with { A = 0.94f }, 6, UiTheme.Warning with { A = 0.8f }, 1, 14, 6);
    static readonly StyleBox QuestionHover = UiTheme.Box(UiTheme.RowHover with { A = 0.97f }, 6, UiTheme.Warning, 1, 14, 6);
    bool _questionStyle;
    float _lineMost;

    /// <summary>0.49: the line: "Händler am Tor · 2:41 ▾" (question), else the small button "Ereignisse (4)".</summary>
    void FillLine(EventEntry e, int count)
    {
        bool open = e is { Open: true };
        string text = open ? $"{e.Title} · {Left(e, Now)} ▾" : $"Ereignisse ({count})";
        float most = Mathf.Clamp(HudLayout.FreeRight(HudColumn.EventsTop, HudColumn.EventsTop + 34f), 120f, Width);
        if (_badge.Text != text || most != _lineMost)
        {
            _badge.Text = text;
            _lineMost = most;
            _badge.TooltipText = open ? "Klicken: Antworten zeigen" : "Letzte Ereignisse und Chronik";
            float natural = _badge.GetThemeFont("font").GetStringSize(L.T(text), HorizontalAlignment.Left, -1, _badge.GetThemeFontSize("font_size")).X + 32;
            _badge.CustomMinimumSize = new Vector2(Mathf.Min(Mathf.Ceil(natural), most), 34); // a trimming button has no width of its own
        }
        if (_questionStyle == open) return;
        _questionStyle = open;
        if (open)
        {
            _badge.AddThemeStyleboxOverride("normal", QuestionStyle);
            _badge.AddThemeStyleboxOverride("hover", QuestionHover);
            _badge.AddThemeStyleboxOverride("pressed", QuestionHover);
        }
        else foreach (var s in new[] { "normal", "hover", "pressed" }) _badge.RemoveThemeStyleboxOverride(s);
        _badge.AddThemeColorOverride("font_color", open ? UiTheme.Warning : UiTheme.Text);
        _badge.AddThemeColorOverride("font_hover_color", open ? UiTheme.Warning : UiTheme.Text);
    }

    void Fill(EventEntry e)
    {
        var store = _session.WorldEvents;
        double now = Now;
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
                    b.TooltipText = cost.Length == 0 ? "Kostenlos" : def == null || i >= def.Choices.Count ? $"Kosten: {cost}"
                        : "Kosten:\n" + UiTables.Rich(TableRules.CostRows(EventRules.Price(def.Choices[i]), from.Have));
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
                string who = e.ChosenBy == 0 ? "Zeit abgelaufen" : e.ChosenBy == (_actions?.LocalNetId ?? -1) ? "von dir" : "vom Clan";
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
            int pick = def == null ? -1 : EventRules.DefaultChoice(def);
            string fallback = pick >= 0 && e.Choices != null && pick < e.Choices.Count ? e.Choices[pick] : "";
            _deadline.Text = $"Noch {Left(e, now)}, sonst „{fallback}“";
            _deadline.Visible = true;
        }
        else _deadline.Visible = false;
    }
}
