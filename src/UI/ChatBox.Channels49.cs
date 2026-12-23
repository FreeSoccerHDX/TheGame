using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.49 chat: a switch "Alle / Clan" left of the line (also Tab in a plain line), whispers ("/w Name Text"), and while the
// line is open the whole history in a scroll area (wheel, bar) instead of the last twelve lines.
public partial class ChatBox
{
    const string PlaceholderAll = "An alle – Tab: nur an den Clan, / für Befehle";
    const string PlaceholderClan = "Nur an den Clan – Tab: an alle, / für Befehle";
    const float ChannelWidth = 76, OpenHeight = 300;
    static readonly Color ClanColor = new(0.55f, 0.90f, 0.75f), WhisperColor = new(0.85f, 0.70f, 0.98f);

    Button _channel;
    bool _follow = true;
    double _maxScroll = -1, _endScroll;

    /// <summary>Plain lines go only to the own clan.</summary>
    public bool ClanChannel { get; private set; }

    /// <summary>Players who wait to be let in, as the server told those who may (empty for everybody else).</summary>
    public IReadOnlyList<JoinRequestInfo> JoinRequests { get; private set; } = Array.Empty<JoinRequestInfo>();
    public Action JoinRequestsChanged { get; set; }

    static string ChannelTag(ChatKind kind) => kind == ChatKind.Clan ? "Clan" : "Flüstern";

    ScrollContainer MakeScroll()
    {
        var s = new ScrollContainer
        {
            Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        return s;
    }

    /// <summary>Every frame while the line is open: at the end the view follows new lines; whoever scrolled up stays there.</summary>
    void FollowEnd()
    {
        if (!_input.Visible)
        {
            _maxScroll = -1;
            return;
        }
        var bar = _scroll.GetVScrollBar();
        double end = Math.Max(0, bar.MaxValue - bar.Page);
        if (bar.MaxValue == _maxScroll && end == _endScroll) _follow = bar.Value >= end - 4;
        else if (_follow) bar.Value = end;
        (_maxScroll, _endScroll) = (bar.MaxValue, end);
    }

    Control MakeInputRow()
    {
        var row = UiTheme.HBox(6);
        row.MouseFilter = MouseFilterEnum.Ignore;
        _channel = UiTheme.Button("Alle", ChannelWidth, 34, 15);
        _channel.Name = "Channel";
        _channel.FocusMode = FocusModeEnum.None;
        _channel.Visible = false;
        _channel.TooltipText = "Wer deine Nachricht liest: alle oder nur dein Clan.\nTab wechselt auch. „/w Name Text“ flüstert einem Spieler.";
        _channel.Pressed += ToggleChannel;
        row.AddChild(_channel);
        row.AddChild(_input);
        return row;
    }

    public void ToggleChannel()
    {
        ClanChannel = !ClanChannel;
        ShowChannel();
        if (_input.Visible) _input.GrabFocus();
    }

    void ShowChannel()
    {
        _channel.Visible = _input.Visible;
        _channel.Text = ClanChannel ? "Clan" : "Alle";
        _channel.AddThemeColorOverride("font_color", ClanChannel ? ClanColor : UiTheme.Text);
        _input.PlaceholderText = ClanChannel ? PlaceholderClan : PlaceholderAll;
    }

    void ResetChannels()
    {
        ClanChannel = false;
        SetJoinRequests(null);
    }

    void SetJoinRequests(JoinRequestsEvent e)
    {
        JoinRequests = e?.Waiting ?? new List<JoinRequestInfo>();
        JoinRequestsChanged?.Invoke();
    }

    /// <summary>The lines on screen: while typing all of them, else the newest for a while.</summary>
    List<Line> Shown() => _input.Visible ? _history.ToList() : _history.Where(l => _now - l.Time < ShowSeconds).TakeLast(ShownLines).ToList();

    /// <summary>The scroll area: closed it is as high as its lines, open as high as there is room for.</summary>
    void FitScroll(float lines, float room)
    {
        bool open = _input.Visible;
        var mode = open ? ScrollContainer.ScrollMode.Auto : ScrollContainer.ScrollMode.Disabled;
        if (_scroll.VerticalScrollMode != mode)
        {
            _scroll.VerticalScrollMode = mode;
            _scroll.MouseFilter = open ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        }
        var size = open ? new Vector2(Width - 20, Mathf.Clamp(Mathf.Min(lines, OpenHeight), 24, Mathf.Max(60, room))) : Vector2.Zero;
        if (_scroll.CustomMinimumSize != size) _scroll.CustomMinimumSize = size;
    }

    // Tests.
    internal string HistoryText => string.Join("\n", _history.Select(l => $"{l.Name}: {l.Text}"));
    internal void TestEvent(GameEvent e) => OnEvent(e);
    internal (int Lines, float Content, float View, int At) ScrollState => (_lines.GetChildCount(), _lines.Size.Y, _scroll.Size.Y, _scroll.ScrollVertical);
    internal void ScrollForTest(int to) => _scroll.ScrollVertical = to;
}
