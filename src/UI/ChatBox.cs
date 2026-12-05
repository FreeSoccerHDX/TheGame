using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Net;

namespace ModularSandbox.UI;

/// <summary>
/// 0.19 (roadmap stage 48): chat at the bottom left. "chat" (Enter) opens the input line; Enter sends,
/// Esc closes. Lines starting with '/' are admin commands (checked by the authority, GameAuthority.Admin.cs).
/// Shows <see cref="ChatEvent"/>s (player lines, replies, refusals, server messages) for a while, all of
/// them while the input is open. Also keeps the admin list (<see cref="AdminStateEvent"/>) for the
/// Tab player list. Works in single player too (commands like /time, /backup).
/// </summary>
public partial class ChatBox : Control
{
    const int MaxLines = 60;
    const int ShownLines = 9;
    const double ShowSeconds = 12;
    const float Width = 560;

    sealed record Line(string Name, string Text, ChatKind Kind, int FromNetId, double Time);

    readonly VBoxContainer _lines;
    readonly LineEdit _input;
    readonly PanelContainer _back;
    readonly List<Line> _history = new();
    readonly List<string> _sent = new();
    int _sentIndex = -1;
    IGameActions _actions;
    double _now;
    bool _dirty;

    /// <summary>The input line opened (true) or closed (false); Main stops the hero's movement while typing.</summary>
    public event Action<bool> InputToggled;
    /// <summary>The admin list changed (the player list rebuilds).</summary>
    public event Action AdminsChanged;

    /// <summary>Net ids with admin rights as the authority reported them.</summary>
    public IReadOnlyCollection<int> Admins => _admins;
    readonly HashSet<int> _admins = new();

    public bool IsOpen => _input.Visible;
    public bool LocalIsAdmin => _actions != null && _admins.Contains(_actions.LocalNetId);
    public bool IsAdmin(int netId) => _admins.Contains(netId);

    public ChatBox()
    {
        SetAnchorsPreset(LayoutPreset.BottomLeft);
        GrowVertical = GrowDirection.Begin;
        OffsetLeft = 18;
        OffsetRight = 18 + Width;
        OffsetTop = OffsetBottom = -236; // above the hero's level bar and the vitals (bottom left)
        MouseFilter = MouseFilterEnum.Ignore;

        var box = UiTheme.VBox(4);
        box.MouseFilter = MouseFilterEnum.Ignore;
        box.SetAnchorsPreset(LayoutPreset.BottomWide);
        box.GrowVertical = GrowDirection.Begin;
        AddChild(box);

        _back = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(Width, 0) };
        _back.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.03f, 0.06f, 0.08f, 0.0f), 6, null, 0, 10, 6));
        box.AddChild(_back);
        _lines = UiTheme.VBox(2);
        _lines.MouseFilter = MouseFilterEnum.Ignore;
        _back.AddChild(_lines);

        _input = new LineEdit
        {
            PlaceholderText = "Nachricht an alle – oder /hilfe für Befehle",
            MaxLength = AdminCommands.MaxChatLength,
            CustomMinimumSize = new Vector2(Width, 34),
            Visible = false,
            ContextMenuEnabled = false,
        };
        _input.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.03f, 0.07f, 0.09f, 0.92f), 6, new Color(UiTheme.AccentHover, 0.6f), 1, 10, 4));
        _input.AddThemeStyleboxOverride("focus", UiTheme.Box(new Color(0.03f, 0.07f, 0.09f, 0.92f), 6, UiTheme.AccentHover, 1, 10, 4));
        _input.TextSubmitted += Submit;
        box.AddChild(_input);
    }

    /// <summary>Listens to the chat events of the running game (single player, host or client); null = none.</summary>
    public void Bind(IGameActions actions)
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = actions;
        if (_actions != null) _actions.EventReceived += OnEvent;
        _history.Clear();
        _admins.Clear();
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
                Add(c.Name, c.Text, c.Kind, c.FromNetId);
                break;
            case AdminStateEvent a:
                _admins.Clear();
                foreach (int id in a.Admins ?? new List<int>()) _admins.Add(id);
                AdminsChanged?.Invoke();
                break;
        }
    }

    /// <summary>Adds a line (also used for local hints).</summary>
    public void Add(string name, string text, ChatKind kind, int fromNetId = 0)
    {
        if (string.IsNullOrEmpty(text)) return;
        _history.Add(new Line(name ?? "", text, kind, fromNetId, _now));
        if (_history.Count > MaxLines) _history.RemoveAt(0);
        _dirty = true;
    }

    /// <summary>Opens the input line (optionally with text, e.g. "/").</summary>
    public void Open(string text = "")
    {
        if (_actions == null) return;
        _input.Text = text;
        _input.Visible = true;
        _input.GrabFocus();
        _input.CaretColumn = text.Length;
        _sentIndex = -1;
        _dirty = true;
        InputToggled?.Invoke(true);
    }

    public void Close()
    {
        if (!_input.Visible) return;
        _input.ReleaseFocus();
        _input.Visible = false;
        _input.Text = "";
        _dirty = true;
        InputToggled?.Invoke(false);
    }

    /// <summary>Sends a chat line or command as the local player (also tests and the admin buttons of the player list).</summary>
    public void Send(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || _actions == null) return;
        _sent.Add(text);
        if (_sent.Count > 30) _sent.RemoveAt(0);
        _actions.Send(new ChatCommand(text));
    }

    void Submit(string text)
    {
        Send(text);
        Close();
    }

    // Test hooks (tour step "backups", mp group "admin").
    internal string LastLineText => _history.Count == 0 ? "" : _history[^1].Text;
    internal IEnumerable<string> LineTexts => _history.Select(l => $"{l.Kind}:{l.Name}: {l.Text}");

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
        if (!_input.Visible || !_input.HasFocus()) return;
        if (e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventKey { Pressed: true, Keycode: Key.Up or Key.Down } k && _sent.Count > 0)
        {
            // Earlier lines with the arrow keys.
            _sentIndex = k.Keycode == Key.Up ? (_sentIndex < 0 ? _sent.Count - 1 : Math.Max(0, _sentIndex - 1)) : (_sentIndex < 0 ? -1 : _sentIndex + 1);
            if (_sentIndex >= _sent.Count) _sentIndex = -1;
            _input.Text = _sentIndex < 0 ? "" : _sent[_sentIndex];
            _input.CaretColumn = _input.Text.Length;
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        _now += delta;
        // Lines fade after a while unless the input is open.
        bool open = _input.Visible;
        var shown = _history.Where(l => open || _now - l.Time < ShowSeconds).TakeLast(open ? ShownLines + 3 : ShownLines).ToList();
        if (_dirty || _lines.GetChildCount() != shown.Count || (shown.Count > 0 && !open && _now - shown[0].Time > ShowSeconds - 0.05))
        {
            _dirty = false;
            Rebuild(shown);
        }
        if (!open)
        {
            for (int i = 0; i < shown.Count && i < _lines.GetChildCount(); i++)
            {
                double age = _now - shown[i].Time;
                ((Control)_lines.GetChild(i)).Modulate = new Color(1, 1, 1, (float)Math.Clamp((ShowSeconds - age) / 1.5, 0, 1));
            }
        }
    }

    void Rebuild(List<Line> shown)
    {
        foreach (var c in _lines.GetChildren()) c.QueueFree();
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
                MouseFilter = MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(Width - 24, 0),
            };
            label.AddThemeFontSizeOverride("normal_font_size", 16);
            label.AddThemeFontSizeOverride("bold_font_size", 16);
            label.Text = Format(l);
            _lines.AddChild(label);
        }
    }

    static string Format(Line l)
    {
        string text = Escape(l.Text);
        switch (l.Kind)
        {
            case ChatKind.Player:
            {
                string colour = UiTheme.AccentHover.ToHtml(false);
                return $"[b][color=#{colour}]{Escape(l.Name)}:[/color][/b] {text}";
            }
            case ChatKind.Error:
                return $"[color=#{UiTheme.Danger.Lightened(0.3f).ToHtml(false)}]{text}[/color]";
            case ChatKind.System:
                return $"[color=#{UiTheme.Positive.ToHtml(false)}]{text}[/color]";
            default: // Server, Motd
                return $"[color=#{UiTheme.Warning.ToHtml(false)}][b][lb]Server][/b] {text}[/color]";
        }
    }

    static string Escape(string text) => (text ?? "").Replace("[", "[lb]");
}
