using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// 0.19 (roadmap stage 48): chat at the bottom left. "chat" (Enter) opens the input line; Enter sends,
/// Esc closes. Lines starting with '/' are admin commands (checked by the authority, ChatDesk.cs).
/// Shows <see cref="ChatEvent"/>s (player lines, replies, refusals, server messages) for a while, all of
/// them while the input is open. Also keeps the admin list (<see cref="AdminStateEvent"/>) for the
/// Tab player list. Works in single player too (commands like /time, /backup).
/// 0.31: completion (Tab cycles, Shift+Tab back; popup above the line with the usage of the typed command) from the
/// commands the server allows this player (<see cref="CommandListEvent"/>); rich lines (<see cref="ChatPart"/>):
/// colours, hover text with highlight, clicks (link with confirmation, run, suggest, copy, run as server) with a click
/// sound and a short floating confirmation ("Kopiert"). Clicks work while the chat line is open.
/// 0.49 (HudLayout49.cs): stands above the hero's bars, the panel of the selection and the build menu, ends below the
/// warnings (older lines make room), is only as wide as its text, and lies below every window unless the player types.
/// 0.54: closed it shows the last five lines, narrow enough to leave the middle free; typing opens it in full width.
/// </summary>
public partial class ChatBox : Control
{
    const int MaxLines = 60;
    const int ShownLines = 5;
    const double ShowSeconds = 12;
    /// <summary>Width while typing, closed, and closed beside a panel in the middle; height of the closed lines (long ones wrap).</summary>
    const float Width = 560, Closed = 380, Narrow = 340, ClosedHeight = 150, LeftEdge = 18, Separation = 2;
    const int PopupRows = 8;

    sealed record Line(string Name, string Text, ChatKind Kind, int FromNetId, double Time, List<ChatPart> Parts);

    readonly VBoxContainer _lines;
    readonly ScrollContainer _scroll; // 0.49: the whole history while typing (ChatBox.Channels49.cs)
    readonly LineEdit _input;
    readonly PanelContainer _back;
    readonly PanelContainer _popup;
    readonly VBoxContainer _popupRows;
    readonly PanelContainer _tooltip;
    readonly Label _tooltipText;
    readonly PanelContainer _confirm;
    readonly Label _confirmText;
    readonly List<Line> _history = new();
    readonly List<string> _sent = new();
    int _sentIndex = -1;
    IGameActions _actions;
    double _now;
    bool _dirty;

    // completion state
    List<CommandInfo> _commands = new();
    List<string> _perms = new();
    List<string> _groups = new();
    Dictionary<string, List<string>> _values = new();
    List<Suggestion> _suggestions = new();
    int _selected = -1;
    string _cycleBase;
    string _applied;
    bool _popupDirty;

    // rich lines
    Line _hoverLine;
    int _hoverPart = -1;
    string _pendingUrl;

    /// <summary>The input line opened (true) or closed (false); Main stops the hero's movement while typing.</summary>
    public event Action<bool> InputToggled;
    /// <summary>The admin list changed (the player list rebuilds).</summary>
    public event Action AdminsChanged;
    /// <summary>0.31: names of the connected players (completion of player arguments); set by Main.</summary>
    public Func<IEnumerable<string>> PlayerNames { get; set; }

    /// <summary>Net ids with admin rights as the authority reported them.</summary>
    public IReadOnlyCollection<int> Admins => _admins;
    readonly HashSet<int> _admins = new();

    public bool IsOpen => _input.Visible;
    public bool LocalIsAdmin => _actions != null && _admins.Contains(_actions.LocalNetId);
    public bool IsAdmin(int netId) => _admins.Contains(netId);
    /// <summary>0.31: the commands this player may use (as the server sent them).</summary>
    public IReadOnlyList<CommandInfo> Commands => _commands;
    /// <summary>0.31: true when the server lists the command (name or alias) for this player.</summary>
    public bool CanUse(string command) => ChatCompletion.Find(_commands, command) != null;
    /// <summary>0.31: own permission patterns and groups as the server sent them.</summary>
    public IReadOnlyList<string> Permissions => _perms;
    public IReadOnlyList<string> Groups => _groups;

    public ChatBox()
    {
        SetAnchorsPreset(LayoutPreset.BottomLeft);
        GrowVertical = GrowDirection.Begin;
        OffsetLeft = LeftEdge;
        OffsetRight = LeftEdge + Width;
        OffsetTop = OffsetBottom = -HudLayoutRules.FeedBottom;
        MouseFilter = MouseFilterEnum.Ignore;

        var box = UiTheme.VBox(4);
        box.MouseFilter = MouseFilterEnum.Ignore;
        box.SetAnchorsPreset(LayoutPreset.BottomWide);
        box.GrowVertical = GrowDirection.Begin;
        AddChild(box);

        _back = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _back.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Field with { A = 0f }, 6, null, 0, 10, 6));
        box.AddChild(_back);
        _lines = UiTheme.VBox((int)Separation);
        _lines.MouseFilter = MouseFilterEnum.Ignore;
        _scroll = MakeScroll();
        _back.AddChild(_scroll);
        _scroll.AddChild(_lines);

        // 0.31 completion popup (above the input line).
        _popup = new PanelContainer { Visible = false, MouseFilter = MouseFilterEnum.Stop, CustomMinimumSize = new Vector2(Width, 0) };
        _popup.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Well with { A = 0.96f }), 6, new Color(UiTheme.AccentHover, 0.45f), 1, 8, 6));
        _popupRows = UiTheme.VBox(1);
        _popup.AddChild(_popupRows);
        box.AddChild(_popup);

        _input = new LineEdit
        {
            PlaceholderText = PlaceholderAll,
            MaxLength = AdminCommands.MaxChatLength,
            CustomMinimumSize = new Vector2(Width - ChannelWidth - 6, 34),
            Visible = false,
            ContextMenuEnabled = false,
        };
        _input.AddThemeStyleboxOverride("normal", UiTheme.Box((UiTheme.Field with { A = 0.92f }), 6, new Color(UiTheme.AccentHover, 0.6f), 1, 10, 4));
        _input.AddThemeStyleboxOverride("focus", UiTheme.Box((UiTheme.Field with { A = 0.92f }), 6, UiTheme.AccentHover, 1, 10, 4));
        _input.TextSubmitted += Submit;
        _input.TextChanged += OnTextChanged;
        box.AddChild(MakeInputRow());

        // Hover text of rich parts (multi-line, follows the mouse).
        _tooltip = new PanelContainer { Visible = false, TopLevel = true, MouseFilter = MouseFilterEnum.Ignore, ZIndex = 50 };
        _tooltip.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Tooltip, 6, new Color(UiTheme.AccentHover, 0.5f), 1, 10, 7)));
        _tooltipText = UiTheme.Label("", 15, UiTheme.Text);
        _tooltip.AddChild(_tooltipText);
        AddChild(_tooltip);

        // Confirmation before a link is opened.
        _confirm = new PanelContainer { Visible = false, TopLevel = true, MouseFilter = MouseFilterEnum.Stop, ZIndex = 60, CustomMinimumSize = new Vector2(460, 0) };
        _confirm.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 8, UiTheme.AccentHover, 1, 18, 14)));
        var cv = UiTheme.VBox(10);
        _confirm.AddChild(cv);
        cv.AddChild(UiTheme.Label("Link öffnen?", 20, UiTheme.Warning, bold: true));
        _confirmText = UiTheme.Label("", 15, UiTheme.AccentHover).Raw(); // 0.49: the address exactly as it is
        _confirmText.AutowrapMode = TextServer.AutowrapMode.Arbitrary; // long URLs break anywhere
        _confirmText.CustomMinimumSize = new Vector2(420, 0);
        cv.AddChild(_confirmText);
        cv.AddChild(UiTheme.Label("Der Link kommt aus dem Chat. Öffne ihn nur,\nwenn du der Quelle vertraust.", 15, UiTheme.TextDim));
        var buttons = UiTheme.HBox(10);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        var yes = UiTheme.Button("Im Browser öffnen", 0, 38, 16);
        yes.Pressed += ConfirmUrl;
        var no = UiTheme.Button("Abbrechen", 0, 38, 16);
        no.Pressed += CancelUrl;
        buttons.AddChild(no);
        buttons.AddChild(yes);
        cv.AddChild(buttons);
        AddChild(_confirm);
    }

    /// <summary>Listens to the chat events of the running game (single player, host or client); null = none.</summary>
    public void Bind(IGameActions actions)
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = actions;
        if (_actions != null) _actions.EventReceived += OnEvent;
        _history.Clear();
        _admins.Clear();
        _commands = new();
        _perms = new();
        _groups = new();
        _values = new();
        ResetChannels();
        Close();
        _dirty = true;
        AdminsChanged?.Invoke();
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
    }

    void OnEvent(GameEvent e)
    {
        switch (e)
        {
            case ChatEvent c:
                Add(c.Name, c.Kind is ChatKind.Player or ChatKind.Clan or ChatKind.Whisper ? c.Text : KeyText.Resolve(c.Text), c.Kind, c.FromNetId, c.Parts);
                break;
            case AdminStateEvent a:
                _admins.Clear();
                foreach (int id in a.Admins ?? new List<int>()) _admins.Add(id);
                AdminsChanged?.Invoke();
                break;
            case JoinRequestsEvent j: // 0.49
                SetJoinRequests(j);
                break;
            case CommandListEvent l: // 0.31
                _commands = l.Commands ?? new();
                _perms = l.Permissions ?? new();
                _groups = l.Groups ?? new();
                _values = l.Values ?? new();
                _popupDirty = true;
                break;
        }
    }

    /// <summary>Adds a line (also used for local hints).</summary>
    public void Add(string name, string text, ChatKind kind, int fromNetId = 0, List<ChatPart> parts = null)
    {
        if (string.IsNullOrEmpty(text) && (parts == null || parts.Count == 0)) return;
        var clean = parts == null ? null : ChatParts.Clean(parts, allowServerRun: true);
        _history.Add(new Line(name ?? "", string.IsNullOrEmpty(text) ? ChatParts.PlainText(clean) : text, kind, fromNetId, _now, clean is { Count: > 0 } ? clean : null));
        if (_history.Count > MaxLines) _history.RemoveAt(0);
        _dirty = true;
    }

    /// <summary>Opens the input line (optionally with text, e.g. "/").</summary>
    public void Open(string text = "")
    {
        if (_actions == null) return;
        bool was = _input.Visible;
        _input.Text = text;
        _input.Visible = true;
        ShowChannel();
        _follow = true;
        _input.GrabFocus();
        _input.CaretColumn = text.Length;
        _sentIndex = -1;
        ResetCycle();
        _popupDirty = true;
        _dirty = true;
        if (!was) GetParent()?.MoveChild(this, -1); // while typing over the windows
        if (!was) InputToggled?.Invoke(true);
    }

    public void Close()
    {
        if (!_input.Visible) return;
        _input.ReleaseFocus();
        _input.Visible = false;
        ShowChannel();
        _input.Text = "";
        _popup.Visible = false;
        _tooltip.Visible = false;
        _hoverLine = null;
        _testMouse = null;
        _dirty = true;
        HudOrder.BelowWindows(GetParent() as Control, this);
        InputToggled?.Invoke(false);
    }

    /// <summary>0.49: rectangle of the shown lines and the input line (empty = nothing shown).</summary>
    public Rect2 ShownRect
    {
        get
        {
            if (!IsVisibleInTree()) return new Rect2();
            Rect2? r = _back.Visible ? _back.GetGlobalRect() : null;
            if (_input.Visible) r = r?.Merge(_input.GetGlobalRect()) ?? _input.GetGlobalRect();
            return r ?? new Rect2();
        }
    }

    /// <summary>0.49: height the warnings above leave to the chat: its lines, at most three, and the input line.</summary>
    public float Reserve => !IsVisibleInTree() ? 0f : (_wanted > 0 ? Mathf.Min(_wanted, 84f) : 0f) + (_input.Visible ? 38f : 0f);
    float _wanted, _wrap = Closed;

    /// <summary>0.49: the place (HudLayout) and as many of the newest lines as fit under the warnings.</summary>
    void LayOut()
    {
        float height = GetViewportRect().Size.Y;
        // Beside a panel in the middle the lines wrap narrower.
        float wide = _input.Visible ? Width : Closed;
        float floor = HudLayout.Floor(LeftEdge, LeftEdge + wide, HudLayoutRules.FeedBottom), narrow = HudLayout.Floor(LeftEdge, LeftEdge + Narrow, HudLayoutRules.FeedBottom);
        bool ask = GetParent()?.GetNodeOrNull<CaveHud>("CaveHud") is { } cave && cave.PromptRect.Size.X > 0 && cave.PromptRect.Position.X < LeftEdge + wide; // 0.54: beside the way out of a cave too
        float wrap = (ask || narrow > floor + 1f) && !_input.Visible ? Narrow : wide;
        if (wrap == Narrow) floor = narrow;
        if (wrap != _wrap)
        {
            _wrap = wrap;
            _dirty = true;
        }
        if (!Mathf.IsEqualApprox(OffsetBottom, floor - height)) OffsetTop = OffsetBottom = floor - height;
        float top = HudLayout.WarningsBottom;
        if (GetParent()?.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { Visible: true } age && age.PanelRect.Position.X < LeftEdge + _wrap)
            top = Mathf.Max(top, age.PanelRect.End.Y); // 0.49: many lines stay below the announcement
        float room = floor - top - HudLayoutRules.Gap - 12f - (_input.Visible ? 38f : 0f);
        _wanted = 12f;
        float used = 0f;
        bool full = false, any = false;
        for (int i = _lines.GetChildCount() - 1; i >= 0; i--)
        {
            if (_lines.GetChild(i) is not Control c || c.IsQueuedForDeletion()) continue;
            float h = c.GetCombinedMinimumSize().Y + Separation;
            _wanted += h;
            any = true;
            if (_input.Visible) // 0.49: all of them, in the scroll area
            {
                c.Visible = true;
                used += h;
                continue;
            }
            full |= used + h > room || (used > 0 && used + h > ClosedHeight); // the newest line always
            if (c.Visible == full) c.Visible = !full;
            if (!full) used += h;
        }
        if (!any) _wanted = 0; // lines without room keep asking for it
        if (_back.Visible != used > 0) _back.Visible = used > 0;
        FitScroll(used, room);
    }

    /// <summary>Width of a line in one row (at most the chat's).</summary>
    float NaturalWidth(RichTextLabel label, Line l)
    {
        var font = label.GetThemeFont("bold_font"); // never narrower than what is drawn
        float w = 0f;
        foreach (var row in ((l.Kind is ChatKind.Player ? l.Name + ": " : l.Kind is ChatKind.Clan or ChatKind.Whisper ? $"[{L.T(ChannelTag(l.Kind))}] {l.Name}: " : l.Kind is ChatKind.Server or ChatKind.Motd ? $"[{(string.IsNullOrEmpty(l.Name) ? "Server" : l.Name)}] " : "") + TextOf(l)).Split('\n'))
            w = Mathf.Max(w, font.GetStringSize(row, HorizontalAlignment.Left, -1, 16).X);
        return Mathf.Min(_wrap - 24, Mathf.Ceil(w) + 8f);
    }

    /// <summary>0.33: a line the local game handles itself (true = not sent to the server).</summary>
    public Func<string, bool> LocalCommand { get; set; }

    /// <summary>Sends a chat line or command as the local player (also tests and the admin buttons of the player list).</summary>
    public void Send(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || _actions == null) return;
        _sent.Add(text);
        if (_sent.Count > 30) _sent.RemoveAt(0);
        if (LocalCommand?.Invoke(text) == true) return; // 0.33: handled in this game (e.g. "/waypoint" opens the list)
        _actions.Send(new ChatCommand(text, ClanChannel && !text.StartsWith('/'))); // 0.49
    }

    void Submit(string text)
    {
        // Enter with a suggestion picked by Tab but no space typed yet still sends the line as shown.
        Send(text);
        Close();
    }

    // ---------------------------------------------------------------- completion

    void OnTextChanged(string text)
    {
        if (text != _applied) ResetCycle();
        _popupDirty = true;
    }

    void ResetCycle()
    {
        _cycleBase = null;
        _applied = null;
        _selected = -1;
    }

    IEnumerable<string> Values(string key) => key switch
    {
        Completers.Player => PlayerNames?.Invoke() ?? Enumerable.Empty<string>(),
        Completers.Item => ItemDatabase.All.Select(i => i.Id.StartsWith("item.") ? i.Id[5..] : i.Id).OrderBy(s => s, StringComparer.Ordinal),
        Completers.Weather => Completers.WeatherKeys,
        Completers.Time => Completers.Times,
        Completers.Command => _commands.Select(c => c.Name),
        _ => _values.TryGetValue(key, out var v) ? v : Enumerable.Empty<string>(),
    };

    /// <summary>Tab: the next (or previous) suggestion for the text typed before the first Tab.</summary>
    void Cycle(bool back)
    {
        if (_cycleBase == null)
        {
            _cycleBase = _input.Text;
            _suggestions = ChatCompletion.Complete(_cycleBase, _commands, Values);
            _selected = -1;
        }
        if (_suggestions.Count == 0 && !_input.Text.StartsWith('/')) // 0.49: Tab in a plain line changes who reads it
        {
            ResetCycle();
            ToggleChannel();
            return;
        }
        if (_suggestions.Count == 0)
        {
            AudioManager.Play(Sfx.Denied, -8f);
            return;
        }
        _selected = back ? (_selected <= 0 ? _suggestions.Count - 1 : _selected - 1) : (_selected + 1) % _suggestions.Count;
        Apply(_suggestions[_selected]);
    }

    void Apply(Suggestion s)
    {
        _applied = s.Line;
        _input.Text = s.Line;
        _input.CaretColumn = s.Line.Length;
        _popupDirty = true;
    }

    void RefreshPopup()
    {
        _popupDirty = false;
        foreach (var c in _popupRows.GetChildren()) c.QueueFree();
        string text = _input.Text;
        if (!_input.Visible || !text.StartsWith("/"))
        {
            _popup.Visible = false;
            return;
        }
        // While cycling, the list stays the one of the text before the first Tab.
        if (_cycleBase == null) _suggestions = ChatCompletion.Complete(text, _commands, Values);
        var current = ChatCompletion.Current(text, _commands);
        int rows = 0;
        if (current != null)
        {
            _popupRows.AddChild(Rich($"[color=#{UiTheme.Warning.ToHtml(false)}]{Escape(current.Usage)}[/color] [color=#{UiTheme.TextDim.ToHtml(false)}]– {Escape(current.Description)}[/color]", 15));
            rows++;
        }
        if (_commands.Count == 0)
        {
            _popupRows.AddChild(Rich($"[color=#{UiTheme.TextDim.ToHtml(false)}]Keine Befehle bekannt.[/color]", 15));
            rows++;
        }
        int first = _selected >= PopupRows ? _selected - PopupRows + 1 : 0;
        for (int i = first; i < _suggestions.Count && i < first + PopupRows; i++)
        {
            var s = _suggestions[i];
            bool sel = i == _selected;
            var row = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand };
            row.AddThemeStyleboxOverride("panel", UiTheme.Box(sel ? new Color(UiTheme.Accent, 0.55f) : new Color(0, 0, 0, 0), 4, null, 0, 6, 1));
            string detail = string.IsNullOrEmpty(s.Detail) ? "" : $"  [color=#{UiTheme.TextDim.ToHtml(false)}]{Escape(s.Detail)}[/color]";
            row.AddChild(Rich($"[b]{Escape(s.Label)}[/b]{detail}", 15));
            var pick = s;
            row.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                {
                    AudioManager.Play(Sfx.UiClick);
                    ResetCycle();
                    Apply(pick);
                    _input.GrabFocus();
                }
            };
            row.MouseEntered += () => row.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(UiTheme.Accent, sel ? 0.65f : 0.3f), 4, null, 0, 6, 1));
            row.MouseExited += () => row.AddThemeStyleboxOverride("panel", UiTheme.Box(sel ? new Color(UiTheme.Accent, 0.55f) : new Color(0, 0, 0, 0), 4, null, 0, 6, 1));
            _popupRows.AddChild(row);
            rows++;
        }
        if (_suggestions.Count > PopupRows)
        {
            _popupRows.AddChild(Rich($"[color=#{UiTheme.TextDim.ToHtml(false)}]{_suggestions.Count} Vorschläge – Tab / Umschalt+Tab blättert[/color]", 14));
            rows++;
        }
        else if (_suggestions.Count > 0 && _selected < 0)
        {
            _popupRows.AddChild(Rich($"[color=#{UiTheme.TextDim.ToHtml(false)}]Tab übernimmt den ersten Vorschlag[/color]", 14));
            rows++;
        }
        _popup.Visible = rows > 0;
    }

    static RichTextLabel Rich(string bbcode, int size)
    {
        var l = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(Width - 24, 0),
            Text = bbcode,
        };
        l.AddThemeFontSizeOverride("normal_font_size", size);
        l.AddThemeFontSizeOverride("bold_font_size", size);
        return l;
    }

    // Test hooks (tour step "backups"/"chatcmds", mp group "admin").
    internal string LastLineText => _history.Count == 0 ? "" : _history[^1].Text;
    internal IEnumerable<string> LineTexts => _history.Select(l => $"{l.Kind}:{l.Name}: {l.Text}");
    internal IReadOnlyList<Suggestion> Suggestions => _suggestions;
    internal string InputText => _input.Text;
    internal bool PopupVisible => _popup.Visible;
    internal bool UrlConfirmOpen => _confirm.Visible;
    internal string LastFeedback { get; private set; } = "";
    internal string LastCopied { get; private set; } = "";
    /// <summary>Tests: copy clicks only remember the text (the tour must not overwrite the machine's clipboard).</summary>
    internal bool NoClipboard { get; set; }

    /// <summary>Tests: types text into the open line (as if typed) and refreshes the popup.</summary>
    internal void TypeForTest(string text)
    {
        _input.Text = text;
        _input.CaretColumn = text.Length;
        OnTextChanged(text);
        RefreshPopup();
    }

    /// <summary>Tests: one Tab (Shift+Tab when <paramref name="back"/>).</summary>
    internal void TabForTest(bool back = false)
    {
        Cycle(back);
        RefreshPopup();
    }

    /// <summary>Tests: the newest line whose plain text contains <paramref name="lineText"/>, part with text <paramref name="partText"/>.</summary>
    (Line Line, int Part) FindPart(string lineText, string partText)
    {
        for (int i = _history.Count - 1; i >= 0; i--)
        {
            var l = _history[i];
            if (l.Parts == null || !l.Text.Contains(lineText)) continue;
            int p = l.Parts.FindIndex(x => x.Text.Contains(partText));
            if (p >= 0) return (l, p);
        }
        return (null, -1);
    }

    /// <summary>Tests: hovers a part (highlight and hover text) where it is drawn (about); false when not found.</summary>
    internal bool HoverForTest(string lineText, string partText)
    {
        var (l, p) = FindPart(lineText, partText);
        if (l == null) return false;
        var label = LabelOf(l);
        var at = label?.GetGlobalRect().Position ?? Vector2.Zero;
        if (label != null)
        {
            var font = label.GetThemeFont("normal_font");
            string before = (l.Kind == ChatKind.Server ? "[Server] " : "") + ChatParts.PlainText(l.Parts.Take(p));
            at += new Vector2(font.GetStringSize(before, HorizontalAlignment.Left, -1, 16).X + 12, 10);
        }
        Hover(l, p, at);
        _testMouse = at;
        return true;
    }

    Vector2? _testMouse;

    /// <summary>Tests: clicks a part (as the mouse would); false when not found.</summary>
    internal bool ClickForTest(string lineText, string partText)
    {
        var (l, p) = FindPart(lineText, partText);
        if (l == null) return false;
        Click(l.Parts[p], _testMouse ?? GetViewport().GetMousePosition(), LabelOf(l));
        return true;
    }

    /// <summary>Tests: answers the link question.</summary>
    internal void AnswerUrlForTest(bool open)
    {
        if (open) ConfirmUrl();
        else CancelUrl();
    }

    // ---------------------------------------------------------------- input

    public override void _UnhandledInput(InputEvent e)
    {
        if (_actions == null || !IsVisibleInTree() || _input.Visible) return;
        if (e.IsActionPressed("chat"))
        {
            Open();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Input(InputEvent e)
    {
        if (_confirm.Visible && e.IsActionPressed("ui_cancel"))
        {
            CancelUrl();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!_input.Visible || !_input.HasFocus()) return;
        if (e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Tab } tab)
        {
            Cycle(tab.ShiftPressed);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Up or Key.Down } k && _sent.Count > 0)
        {
            // Earlier lines with the arrow keys.
            _sentIndex = k.Keycode == Key.Up ? (_sentIndex < 0 ? _sent.Count - 1 : Math.Max(0, _sentIndex - 1)) : (_sentIndex < 0 ? -1 : _sentIndex + 1);
            if (_sentIndex >= _sent.Count) _sentIndex = -1;
            _input.Text = _sentIndex < 0 ? "" : _sent[_sentIndex];
            _input.CaretColumn = _input.Text.Length;
            ResetCycle();
            _popupDirty = true;
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        _now += delta;
        // Lines fade after a while unless the input is open.
        bool open = _input.Visible;
        var shown = Shown();
        if (_dirty || _lines.GetChildCount() != shown.Count || (shown.Count > 0 && !open && _now - shown[0].Time > ShowSeconds - 0.05))
        {
            _dirty = false;
            Rebuild(shown);
        }
        LayOut();
        FollowEnd(); // 0.49
        if (_popupDirty) RefreshPopup();
        if (!open)
        {
            for (int i = 0; i < shown.Count && i < _lines.GetChildCount(); i++)
            {
                double age = _now - shown[i].Time;
                ((Control)_lines.GetChild(i)).Modulate = new Color(1, 1, 1, (float)Math.Clamp((ShowSeconds - age) / 1.5, 0, 1));
            }
        }
        if (_tooltip.Visible) PlaceTooltip(_testMouse ?? GetViewport().GetMousePosition());
        if (_confirm.Visible)
        {
            var vp = GetViewportRect().Size;
            _confirm.Position = (vp - _confirm.Size) / 2;
        }
    }

    void Rebuild(List<Line> shown)
    {
        foreach (var c in _lines.GetChildren())
        {
            _lines.RemoveChild(c);
            c.QueueFree();
        }
        bool open = _input.Visible;
        _back.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.03f, 0.06f, 0.08f, open && shown.Count > 0 ? 0.78f : shown.Count > 0 ? 0.45f : 0f), 6, null, 0, 10, 6));
        foreach (var l in shown)
        {
            var label = new RichTextLabel
            {
                BbcodeEnabled = true,
                FitContent = true,
                ScrollActive = false,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                // Rich parts react to the mouse only while the chat line is open (the game keeps the mouse otherwise).
                MouseFilter = open && l.Parts != null ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore,
                MetaUnderlined = false,
            }.Raw(); // 0.49: Format translates what the game says, never what players write
            label.AddThemeFontSizeOverride("normal_font_size", 16);
            label.AddThemeFontSizeOverride("bold_font_size", 16);
            label.AddThemeFontSizeOverride("italics_font_size", 16);
            label.AddThemeFontOverride("bold_font", UiTheme.Bold);
            label.CustomMinimumSize = new Vector2(open ? Width - 24 : NaturalWidth(label, l), 0);
            label.Text = Format(l, _hoverLine == l ? _hoverPart : -1);
            if (l.Parts != null)
            {
                var line = l;
                label.MetaHoverStarted += meta => Hover(line, MetaIndex(meta), GetViewport().GetMousePosition());
                label.MetaHoverEnded += meta => Unhover(line);
                label.MetaClicked += meta =>
                {
                    int i = MetaIndex(meta);
                    if (i >= 0 && i < line.Parts.Count) Click(line.Parts[i], GetViewport().GetMousePosition(), label);
                };
            }
            _lines.AddChild(label);
        }
    }

    /// <summary>Wraps each line of <paramref name="text"/> at word boundaries to at most <paramref name="width"/> characters.</summary>
    static string Wrap(string text, int width)
    {
        var lines = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            string line = "";
            foreach (var word in raw.Split(' '))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = line.Length == 0 ? word : line + " " + word;
            }
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    static int MetaIndex(Variant meta) => int.TryParse(meta.AsString(), out int i) ? i : -1;

    RichTextLabel LabelOf(Line l)
    {
        var shown = Shown();
        int i = shown.IndexOf(l);
        return i >= 0 && i < _lines.GetChildCount() ? _lines.GetChild(i) as RichTextLabel : null;
    }

    void Hover(Line l, int part, Vector2 at)
    {
        if (l?.Parts == null || part < 0 || part >= l.Parts.Count) return;
        _hoverLine = l;
        _hoverPart = part;
        if (LabelOf(l) is { } label) label.Text = Format(l, part);
        var p = l.Parts[part];
        string hint = ChatParts.ClickHint(p);
        string text = p.Hover ?? "";
        if (hint != null && (p.Hover == null || !p.Hover.StartsWith("Klicken"))) text = text.Length > 0 ? text + "\n" + hint : hint;
        if (text.Length == 0)
        {
            _tooltip.Visible = false;
            return;
        }
        // Multi-line, at most ~46 characters per line (no screen-wide single lines).
        _tooltipText.Raw().Text = Wrap(L.T(text), 46);
        _tooltip.Visible = true;
        _tooltip.Size = Vector2.Zero;
        _tooltip.ResetSize();
        PlaceTooltip(at);
    }

    void Unhover(Line l)
    {
        _testMouse = null;
        if (_hoverLine != l) return;
        _hoverLine = null;
        _hoverPart = -1;
        if (LabelOf(l) is { } label) label.Text = Format(l, -1);
        _tooltip.Visible = false;
    }

    void PlaceTooltip(Vector2 at)
    {
        var vp = GetViewportRect().Size;
        var size = _tooltip.GetCombinedMinimumSize();
        var pos = at + new Vector2(14, -size.Y - 10);
        pos.X = Math.Clamp(pos.X, 4, Math.Max(4, vp.X - size.X - 4));
        pos.Y = Math.Clamp(pos.Y, 4, Math.Max(4, vp.Y - size.Y - 4));
        _tooltip.Position = pos;
    }

    void Click(ChatPart p, Vector2 at, Control flash = null)
    {
        if (p == null || p.Click == ChatClick.None) return;
        AudioManager.Play(Sfx.UiClick);
        _tooltip.Visible = false;
        string feedback;
        switch (p.Click)
        {
            case ChatClick.OpenUrl when ChatParts.IsSafeUrl(p.Value):
                _pendingUrl = p.Value;
                _confirmText.Text = p.Value;
                _confirm.Visible = true;
                _confirm.ResetSize();
                feedback = "Link …";
                break;
            case ChatClick.Run:
                Send(p.Value);
                feedback = "Ausgeführt";
                break;
            case ChatClick.Suggest:
                Open(p.Value);
                feedback = "In der Chatzeile";
                break;
            case ChatClick.Copy:
                LastCopied = p.Value ?? "";
                if (!NoClipboard) DisplayServer.ClipboardSet(LastCopied);
                feedback = "Kopiert";
                break;
            case ChatClick.RunAsServer:
                _actions?.Send(new ChatClickCommand(p.Value));
                feedback = "Ausgeführt";
                break;
            default:
                return;
        }
        LastFeedback = feedback;
        ShowFeedback(feedback, at);
        if (flash != null)
        {
            var tw = flash.CreateTween();
            flash.Modulate = new Color(1.6f, 1.6f, 1.3f);
            tw.TweenProperty(flash, "modulate", Colors.White, 0.35);
        }
    }

    /// <summary>A short floating confirmation at the mouse ("Kopiert ✓") that rises and fades.</summary>
    void ShowFeedback(string text, Vector2 at)
    {
        var l = UiTheme.Label(text + " ✓", 15, UiTheme.Positive, bold: true);
        UiTheme.Outlined(l, 4, new Color(0, 0, 0, 0.8f));
        l.TopLevel = true;
        l.ZIndex = 55;
        l.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(l);
        l.Position = at + new Vector2(10, -28);
        l.Scale = new Vector2(0.8f, 0.8f);
        var tw = l.CreateTween().SetParallel();
        tw.TweenProperty(l, "scale", Vector2.One, 0.15).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(l, "position", l.Position + new Vector2(0, -26), 0.9).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(l, "modulate:a", 0f, 0.5).SetDelay(0.45);
        tw.Chain().TweenCallback(Callable.From(l.QueueFree));
    }

    void ConfirmUrl()
    {
        string url = _pendingUrl;
        _pendingUrl = null;
        _confirm.Visible = false;
        if (!ChatParts.IsSafeUrl(url)) return;
        AudioManager.Play(Sfx.UiClick);
        // Headless runs do not start a browser.
        if (DisplayServer.GetName() != "headless") OS.ShellOpen(url);
        LastFeedback = "Link geöffnet";
    }

    void CancelUrl()
    {
        _pendingUrl = null;
        _confirm.Visible = false;
        LastFeedback = "Link abgebrochen";
    }

    // ---------------------------------------------------------------- formatting

    static string Format(Line l, int hover)
    {
        string kindColour = l.Kind switch
        {
            ChatKind.Player => UiTheme.Text.ToHtml(false),
            ChatKind.Error => UiTheme.Danger.Lightened(0.3f).ToHtml(false),
            ChatKind.System => UiTheme.Positive.ToHtml(false),
            ChatKind.Clan => ClanColor.ToHtml(false), // 0.49
            ChatKind.Whisper => WhisperColor.ToHtml(false),
            _ => UiTheme.Warning.ToHtml(false),
        };
        string prefix = l.Kind switch
        {
            ChatKind.Player => $"[b][color=#{UiTheme.AccentHover.ToHtml(false)}]{Escape(l.Name)}:[/color][/b] ",
            ChatKind.Clan or ChatKind.Whisper => $"[color=#{kindColour}][lb]{L.T(ChannelTag(l.Kind))}] [b]{Escape(l.Name)}:[/b][/color] ", // 0.49
            ChatKind.Server or ChatKind.Motd => $"[color=#{kindColour}][b][lb]{(l.FromNetId == 0 ? (string.IsNullOrEmpty(l.Name) ? "Server" : Escape(l.Name)) : "Server")}][/b][/color] ",
            _ => "",
        };
        if (l.Parts == null)
        {
            string text = Escape(TextOf(l));
            return l.Kind == ChatKind.Player ? prefix + text : $"{prefix}[color=#{kindColour}]{text}[/color]";
        }
        var sb = new System.Text.StringBuilder(prefix);
        for (int i = 0; i < l.Parts.Count; i++)
        {
            var p = l.Parts[i];
            bool active = p.Click != ChatClick.None || p.Hover != null;
            var colour = p.Color != null ? new Color(p.Color) : new Color(kindColour);
            if (i == hover) colour = colour.Lightened(0.35f);
            string body = Escape(Written(l) ? p.Text : L.T(p.Text));
            if (p.Bold) body = $"[b]{body}[/b]";
            if (p.Italic) body = $"[i]{body}[/i]";
            if (p.Click != ChatClick.None) body = $"[u]{body}[/u]";
            body = $"[color=#{colour.ToHtml(false)}]{body}[/color]";
            if (i == hover) body = $"[bgcolor=#ffffff26]{body}[/bgcolor]";
            if (active) body = $"[url={i}]{body}[/url]";
            sb.Append(body);
        }
        return sb.ToString();
    }

    /// <summary>0.49: a line somebody wrote (a player, the owner of the server): shown as written.</summary>
    static bool Written(Line l) => l.Kind is ChatKind.Player or ChatKind.Clan or ChatKind.Whisper or ChatKind.Motd;

    static string TextOf(Line l) => Written(l) ? l.Text : L.T(l.Text);

    static string Escape(string text) => (text ?? "").Replace("[", "[lb]");
}
