using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// List of connected players (colour, name, ping) at the top centre, shown by the Hud while
/// "show_players" (Tab) is held. Hidden in single player (not bound). Rebuilds on
/// <see cref="IPlayerDirectory.Changed"/> and refreshes the pings once a second while visible.
/// Does not take mouse input.
/// </summary>
public partial class PlayerList : Control
{
    /// <summary>Distance of the panel from the top edge (below the toast line).</summary>
    const float Top = 58;
    const float PingWidth = 76;
    const double PingInterval = 1.0;

    static readonly StyleBoxFlat RowStyle = UiTheme.Box(new Color(0, 0, 0, 0), 5, null, 0, 10, 5);
    static readonly StyleBoxFlat OwnRowStyle = UiTheme.Box(new Color(UiTheme.AccentHover, 0.13f), 5, new Color(UiTheme.AccentHover, 0.25f), 1, 10, 5);

    sealed class Row
    {
        public PanelContainer Box;
        public StyleBoxFlat Swatch;
        public Label Name;
        public Control HostBadge;
        public Label Ping;
        public int NetId;
        // 0.19 admin panel: role badge and kick/ban buttons (only shown to admins).
        public Control AdminBadge;
        public Button Kick, Ban;
        // 0.30 clans: clan tag and "Einladen".
        public Label Clan;
        public Button Invite;
        public PlayerInfo Info;
    }

    /// <summary>0.30: clan name of a player (null = no own clan).</summary>
    public Func<PlayerInfo, string> ClanOf { get; set; }
    /// <summary>0.30: may the local player invite this player into its clan now?</summary>
    public Func<PlayerInfo, bool> CanInvite { get; set; }
    /// <summary>0.30: sends the invitation (DiplomacyCommand "invite").</summary>
    public Action<PlayerInfo> Invite { get; set; }

    /// <summary>0.19: who has admin rights (ChatBox keeps the authority's AdminStateEvent); null = nobody.</summary>
    public Func<int, bool> IsAdmin { get; set; }
    /// <summary>0.49: slots of the server; null = not known.</summary>
    public Func<int> Slots { get; set; }
    /// <summary>0.49: may the local player use this command ("kick", "ban")? As the server listed them for him.</summary>
    public Func<string, bool> CanUse { get; set; }
    /// <summary>0.19: sends a chat command ("/kick #12") as the local player; the authority checks the rights.</summary>
    public Action<string> SendCommand { get; set; }

    /// <summary>0.19: rebuild on the next frame (admin list changed).</summary>
    public void MarkDirty() => _dirty = true;

    IPlayerDirectory _directory;
    readonly PanelContainer _panel;
    readonly Label _count;
    readonly VBoxContainer _rows;
    readonly Label _empty;
    readonly List<Row> _rowList = new();
    bool _dirty = true;
    double _pingTimer;

    /// <summary>Raised by Bind and Unbind (the Hud shows "Tab Spieler" in the hint bar only while bound).</summary>
    public event Action BoundChanged;

    public bool IsBound => _directory != null;

    public PlayerList()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(540, 0) };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.88f), 8, new Color(1, 1, 1, 0.08f), 1, 14, 12), 12, 0.35f));
        _panel.SetAnchorsPreset(LayoutPreset.CenterTop);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.OffsetTop = Top;
        AddChild(_panel);

        var box = UiTheme.VBox(6);
        box.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(box);

        var head = UiTheme.HBox(10);
        head.MouseFilter = MouseFilterEnum.Ignore;
        box.AddChild(head);
        var title = UiTheme.Label("Spielerliste", 17, UiTheme.Text, bold: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        _count = UiTheme.Label("", 15, UiTheme.TextDim);
        _count.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(_count);

        box.AddChild(new ColorRect { Color = new Color(1, 1, 1, 0.08f), CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore });

        _rows = UiTheme.VBox(2);
        _rows.MouseFilter = MouseFilterEnum.Ignore;
        box.AddChild(_rows);
        _empty = UiTheme.Label("Noch keine Spieler verbunden.", 15, UiTheme.TextDim);
        box.AddChild(_empty);
    }

    /// <summary>Shows the players of <paramref name="directory"/> (null = <see cref="Unbind"/>).</summary>
    public void Bind(IPlayerDirectory directory)
    {
        if (directory == null)
        {
            Unbind();
            return;
        }
        if (ReferenceEquals(directory, _directory)) return;
        Detach();
        _directory = directory;
        if (IsInsideTree()) _directory.Changed += OnChanged;
        _dirty = true;
        BoundChanged?.Invoke();
    }

    public void Unbind()
    {
        bool was = _directory != null;
        Detach();
        _directory = null;
        Visible = false;
        Clear();
        if (was) BoundChanged?.Invoke();
    }

    void Detach()
    {
        if (_directory != null && IsInsideTree()) _directory.Changed -= OnChanged;
    }

    public override void _EnterTree()
    {
        if (_directory != null) _directory.Changed += OnChanged;
        _dirty = true;
    }

    public override void _ExitTree()
    {
        if (_directory != null) _directory.Changed -= OnChanged;
    }

    void OnChanged() => _dirty = true;

    public override void _Notification(int what)
    {
        // Fresh names and pings the moment the list appears.
        if (what == NotificationVisibilityChanged && Visible) _dirty = true;
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (_directory == null || !IsVisibleInTree()) return;
        _pingTimer -= delta;
        if (_dirty) Rebuild();
        else if (_pingTimer <= 0) UpdatePings();
    }

    /// <summary>Rebuilds the rows from the directory now (normally done on demand while visible).</summary>
    public void Refresh()
    {
        if (_directory != null) Rebuild();
    }

    void Rebuild()
    {
        _dirty = false;
        var players = _directory.Players ?? (IReadOnlyList<PlayerInfo>)Array.Empty<PlayerInfo>();
        while (_rowList.Count < players.Count) _rowList.Add(NewRow());
        while (_rowList.Count > players.Count)
        {
            var last = _rowList[^1];
            _rowList.RemoveAt(_rowList.Count - 1);
            last.Box.QueueFree();
        }

        int local = _directory.LocalNetId;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            var row = _rowList[i];
            row.NetId = p.NetId;
            var (r, g, b) = PlayerPalette.Rgb(p.ColorIndex);
            row.Swatch.BgColor = new Color(r, g, b);
            bool me = p.NetId == local;
            string name = string.IsNullOrWhiteSpace(p.Name) ? $"Spieler {p.NetId}" : p.Name;
            row.Name.Raw().Text = me ? name + L.T(" (du)") : name;
            row.Name.AddThemeColorOverride("font_color", me ? Colors.White : UiTheme.Text);
            row.Box.AddThemeStyleboxOverride("panel", me ? OwnRowStyle : RowStyle);
            row.HostBadge.Visible = p.NetId == NetConst.HostNetId;
            // 0.19: admin badge and, for admins, kick/ban on the other guests' rows.
            row.AdminBadge.Visible = IsAdmin?.Invoke(p.NetId) == true && p.NetId != NetConst.HostNetId;
            bool canAct = !me && p.NetId != NetConst.HostNetId && SendCommand != null; // 0.49: by right, moderators too
            row.Kick.Visible = canAct && CanUse?.Invoke("kick") == true;
            row.Ban.Visible = canAct && CanUse?.Invoke("ban") == true;
            row.Info = p;
            string clan = ClanOf?.Invoke(p);
            row.Clan.Text = clan == null ? "" : $"[{clan}]";
            row.Clan.Visible = clan != null;
            row.Invite.Visible = !me && Invite != null && CanInvite?.Invoke(p) == true;
        }
        _count.Text = $"{players.Count} / {Slots?.Invoke() ?? NetConst.MaxPlayers}";
        _empty.Visible = players.Count == 0;
        UpdatePings();
    }

    void UpdatePings()
    {
        _pingTimer = PingInterval;
        int local = _directory.LocalNetId;
        foreach (var row in _rowList)
        {
            int ms = _directory.PingMs(row.NetId);
            // The host's own row has no network delay; unknown pings show a dash.
            bool ownHostRow = row.NetId == local && local == NetConst.HostNetId;
            row.Ping.Text = ownHostRow || ms < 0 ? "–" : $"{ms} ms";
            row.Ping.AddThemeColorOverride("font_color", ownHostRow || ms < 0 ? UiTheme.TextDim : PingColor(ms));
        }
    }

    static Color PingColor(int ms) => ms < 80 ? UiTheme.Positive : ms < 200 ? UiTheme.Text : UiTheme.Warning;

    Row NewRow()
    {
        var row = new Row { Box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore } };
        row.Box.AddThemeStyleboxOverride("panel", RowStyle);
        var h = UiTheme.HBox(10);
        h.MouseFilter = MouseFilterEnum.Ignore;
        row.Box.AddChild(h);

        row.Swatch = UiTheme.Box(Colors.White, 3, new Color(1, 1, 1, 0.35f), 1, 0, 0);
        var swatch = new Panel { CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        swatch.AddThemeStyleboxOverride("panel", row.Swatch);
        h.AddChild(swatch);

        row.Name = UiTheme.Label("", 17, UiTheme.Text);
        row.Name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.Name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.Name.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(row.Name);

        row.Clan = UiTheme.Label("", 14, UiTheme.AccentHover);
        row.Clan.VerticalAlignment = VerticalAlignment.Center;
        row.Clan.Visible = false;
        h.AddChild(row.Clan);
        row.Invite = UiTheme.Button("In Clan einladen", 0, 28, 14);
        row.Invite.Visible = false;
        row.Invite.FocusMode = FocusModeEnum.None;
        row.Invite.TooltipText = "Lädt den Spieler in deinen Clan ein; er kann annehmen oder ablehnen.";
        row.Invite.Pressed += () =>
        {
            if (row.Info != null) Invite?.Invoke(row.Info);
            row.Invite.Visible = false;
        };
        h.AddChild(row.Invite);

        var badge = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter, Visible = false };
        badge.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 4, new Color(UiTheme.AccentHover, 0.5f), 1, 7, 1));
        badge.AddChild(UiTheme.Label("Host", 13, UiTheme.Text, bold: true));
        h.AddChild(badge);
        row.HostBadge = badge;

        var admin = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter, Visible = false };
        admin.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(UiTheme.Warning, 0.22f), 4, new Color(UiTheme.Warning, 0.55f), 1, 7, 1));
        admin.AddChild(UiTheme.Label("Admin", 13, UiTheme.Text, bold: true));
        h.AddChild(admin);
        row.AdminBadge = admin;

        row.Kick = UiTheme.Button("Kicken", 0, 28, 14);
        row.Kick.Visible = false;
        row.Kick.FocusMode = FocusModeEnum.None;
        row.Kick.TooltipText = "Entfernt den Spieler aus der Welt. Er kann wieder beitreten.";
        row.Kick.Pressed += () => SendCommand?.Invoke($"/kick #{row.NetId}");
        h.AddChild(row.Kick);
        row.Ban = UiTheme.Button("Sperren", 0, 28, 14);
        row.Ban.Visible = false;
        row.Ban.FocusMode = FocusModeEnum.None;
        row.Ban.TooltipText = "Sperrt den Spieler dauerhaft. Aufheben mit /unban.";
        row.Ban.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Danger.Darkened(0.35f), 6, null, 0, 10, 2));
        row.Ban.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger, 6, null, 0, 10, 2));
        row.Ban.Pressed += () => AskBan(row.Info);
        h.AddChild(row.Ban);

        row.Ping = UiTheme.Label("", 15, UiTheme.TextDim);
        row.Ping.CustomMinimumSize = new Vector2(PingWidth, 0);
        row.Ping.HorizontalAlignment = HorizontalAlignment.Right;
        row.Ping.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(row.Ping);

        _rows.AddChild(row.Box);
        return row;
    }

    /// <summary>0.49: what a ban can do and what not, before it happens.</summary>
    void AskBan(PlayerInfo p)
    {
        if (p == null) return;
        ConfirmPanel.Ask(this, $"{p.Name} sperren?",
            $"{p.Name} wird entfernt und kommt mit dieser Kennung nicht wieder herein. Aufheben kannst du das mit /unban.\n\n"
            + "Eine Sperre hält niemanden auf, der das Spiel neu einrichtet: Er bekommt dann eine neue Kennung. "
            + $"„/ban {p.Name} --ip“ sperrt zusätzlich seine Internetadresse für 24 Stunden. Sicher ist nur ein Passwort oder die Einstellung „Beitreten darf: Nur nach meiner Bestätigung“.",
            "Sperren", () => SendCommand?.Invoke($"/ban #{p.NetId}"));
    }

    /// <summary>Tests: the buttons of a player's row that show now.</summary>
    internal string ButtonsOf(int netId) => _rowList.Find(r => r.NetId == netId) is { } r
        ? string.Join(",", new[] { r.Kick, r.Ban, r.Invite }.Where(b => b.Visible).Select(b => b.Text)) : null;
    internal string CountText => _count.Text;
    internal void PressBan(int netId) => AskBan(_rowList.Find(r => r.NetId == netId)?.Info);

    void Clear()
    {
        foreach (var row in _rowList) row.Box.QueueFree();
        _rowList.Clear();
        _count.Text = "";
        _empty.Visible = true;
        _dirty = true;
    }
}
