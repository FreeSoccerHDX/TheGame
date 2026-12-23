using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.49 the server list shows the present: every saved server is asked for its state when the page opens and every 20 s
// (ServerProbe49.cs), and open worlds of the same network appear below the list by themselves (LanFinder49.cs).
// The version line follows the rule of the join itself (JoinFit), not the version number.
public partial class MultiplayerDialog
{
    const double AskAgain = 20;

    /// <summary>Port of the call into the local network (0 = no call) and where it goes (tests: 127.0.0.1).</summary>
    public int LanPort { get; set; }
    public string LanTarget { get; set; } = "255.255.255.255";

    readonly Dictionary<string, ServerProbe.Answer> _answers = new();
    readonly HashSet<string> _asked = new();
    readonly List<(string Host, int Port)> _lan = new();
    ServerProbe _probe;
    LanFinder _finder;
    VBoxContainer _lanBox;
    double _askIn;

    static string KeyOf(string host, int port) => JoinPassword.Key(host, port);

    static bool AddressOf(SavedServer s, out string host, out int port) => JoinAddress.TryParse(s.Address, NetConst.DefaultPort, out host, out port, out _);

    ServerProbe.Answer? AnswerOf(SavedServer s) => AddressOf(s, out string host, out int port) && _answers.TryGetValue(KeyOf(host, port), out var a) ? a : null;

    void StartAsking()
    {
        if (_probe == null)
        {
            _probe = new ServerProbe { Name = "Probe" };
            AddChild(_probe);
            _probe.Answered += OnAnswer;
            _finder = new LanFinder { Name = "LanFinder" };
            AddChild(_finder);
            _finder.Found += OnLanFound;
            VisibilityChanged += () =>
            {
                if (Visible) return;
                _probe.Stop();
                _finder.Stop();
            };
        }
        _answers.Clear();
        _lan.Clear();
        ShowLan();
        for (int i = 0; i < _rows.Count; i++) ShowRowState(i);
        if (_selected >= 0) ShowState();
        AskServers();
    }

    void AskServers()
    {
        _askIn = AskAgain;
        var list = new List<(string, int)>(_lan);
        foreach (var s in GameSettings.Current.Servers)
            if (AddressOf(s, out string host, out int port)) list.Add((host, port));
        foreach (var (host, port) in list) _asked.Add(KeyOf(host, port));
        _probe.Query(list);
        if (LanPort > 0) _finder.Call(LanPort, LanTarget);
    }

    /// <summary>Not while connecting: the server counts open connections per address.</summary>
    void TickStatus(double delta)
    {
        if (_probe == null || !IsVisibleInTree()) return;
        if (_busy)
        {
            _probe.Stop();
            return;
        }
        _askIn -= delta;
        if (_askIn <= 0) AskServers();
    }

    void OnAnswer(ServerProbe.Answer a)
    {
        string key = KeyOf(a.Host, a.Port);
        _answers[key] = a;
        _asked.Remove(key);
        for (int i = 0; i < _rows.Count && i < GameSettings.Current.Servers.Count; i++) ShowRowState(i);
        ShowLan();
        if (_selected >= 0 && AddressOf(GameSettings.Current.Servers[_selected], out string host, out int port) && KeyOf(host, port) == key) ShowState();
    }

    static Fit FitOf(StatusMsg s) => JoinFit.Check(SaveSystem.GameVersion(), NetConst.ProtocolVersion, World.WorldGenerator.Version, JoinFit.LocalData, s.GameVersion, s.Protocol, s.Generator, s.Data);

    static string PlayersText(StatusMsg s) => $"{s.Players} von {s.MaxPlayers} Spielern";

    void ShowRowState(int i)
    {
        var s = GameSettings.Current.Servers[i];
        if (_rows[i].FindChild("NoteLabel", true, false) is not Label note) return;
        var a = AnswerOf(s);
        (string text, Color color) = a switch
        {
            null => ("wird gefragt …", UiTheme.TextDim),
            { Status: null } => ("nicht erreichbar", UiTheme.TextDim),
            { Status: { } st } when !FitOf(st).Ok => ("andere Version", UiTheme.Warning),
            { Status: { } st } => ($"online · {PlayersText(st)} · {a.Value.PingMs} ms", UiTheme.Positive),
        };
        note.Text = text;
        note.AddThemeColorOverride("font_color", color);
    }

    /// <summary>State and version lines of the details card.</summary>
    void ShowState()
    {
        var s = GameSettings.Current.Servers[_selected];
        var a = AnswerOf(s);
        var st = a?.Status;
        void Set(Label l, string text, Color? color = null)
        {
            l.Text = text;
            if (color is { } c) l.AddThemeColorOverride("font_color", c);
            else l.RemoveThemeColorOverride("font_color");
        }
        if (st == null)
        {
            Set(_dState, a == null ? "wird gefragt …" : "nicht erreichbar", a == null ? null : UiTheme.Warning);
            Set(_dAccess, "–");
            Set(_dWorld, s.LastWorld ?? "–");
            Set(_dPlayers, s.LastPlayers is int p ? $"{p} beim letzten Besuch" : "–");
            Set(_dVersion, s.LastVersion == null ? "unbekannt" : $"{s.LastVersion} beim letzten Besuch");
            _dVersion.TooltipText = "";
            return;
        }
        var fit = FitOf(st);
        Set(_dState, $"online · {a.Value.PingMs} ms", UiTheme.Positive);
        Set(_dAccess, (st.Access, st.Password) switch
        {
            (ServerAccess.Ask, true) => "Passwort, Host bestätigt",
            (ServerAccess.Ask, false) => "Host bestätigt",
            (ServerAccess.List, _) => "nur Zugelassene",
            (_, true) => "mit Passwort",
            _ => "offen für alle",
        });
        Set(_dWorld, st.World);
        Set(_dPlayers, PlayersText(st), st.Players >= st.MaxPlayers ? UiTheme.Warning : null);
        Set(_dVersion, fit.Kind switch
        {
            FitKind.Ok => $"{st.GameVersion} – passt",
            FitKind.ClientOlder => $"{st.GameVersion} – dein Spiel ist älter",
            FitKind.HostOlder => $"{st.GameVersion} – der Host muss aktualisieren",
            _ => $"{st.GameVersion} – andere Spieldaten",
        }, fit.Ok ? UiTheme.Positive : UiTheme.Warning);
        _dVersion.TooltipText = fit.Text ?? "";
    }

    void OnLanFound(string host, int port)
    {
        if (_lan.Contains((host, port))) return;
        _lan.Add((host, port));
        _probe.Query(new[] { (host, port) });
    }

    /// <summary>Worlds of the same network that answered and are not in the list yet, each with "Verbinden".</summary>
    void ShowLan()
    {
        if (_lanBox == null)
        {
            _lanBox = UiTheme.VBox(6);
            _lanBox.Name = "Lan";
            _list.GetParent().AddChild(_lanBox);
        }
        if (_lanBox.GetParent() != _list) _lanBox.Reparent(_list);
        _list.MoveChild(_lanBox, -1);
        foreach (var c in _lanBox.GetChildren())
        {
            _lanBox.RemoveChild(c);
            c.QueueFree();
        }
        var saved = GameSettings.Current.Servers.Select(s => AddressOf(s, out string h, out int p) ? KeyOf(h, p) : "").ToHashSet();
        foreach (var (host, port) in _lan)
        {
            if (saved.Contains(KeyOf(host, port)) || !_answers.TryGetValue(KeyOf(host, port), out var a) || a.Status is not { } st) continue;
            if (_lanBox.GetChildCount() == 0) _lanBox.AddChild(UiTheme.Label("Im selben Netz gefunden", 15, UiTheme.AccentHover, bold: true));
            var row = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeStyleboxOverride("panel", MenuBrowser.RowNormal);
            var h = UiTheme.HBox(10);
            row.AddChild(h);
            var v = UiTheme.VBox(2);
            v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(v);
            var title = UiTheme.Label(st.World, 18, UiTheme.Text, bold: true);
            title.ClipText = true;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            v.AddChild(title);
            v.AddChild(UiTheme.Label($"{JoinAddress.Format(host, port)} · {PlayersText(st)}", 14, UiTheme.TextDim));
            string address = JoinAddress.Format(host, port);
            var join = MenuBrowser.Small("Verbinden", () => JoinLan(address));
            join.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(join);
            _lanBox.AddChild(row);
        }
        _lanBox.Visible = _lanBox.GetChildCount() > 0;
        if (GameSettings.Current.Servers.Count == 0) _empty.Visible = !_lanBox.Visible;
    }

    void JoinLan(string address)
    {
        if (_busy) return;
        _directAddress.Text = address;
        SubmitDirect();
    }

    // Tests.
    internal string LanText => _lanBox is not { Visible: true } ? "" : string.Join(" | ", _lanBox.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text));
    internal string StateText => _dState.Text;
    internal string RowNote(int i) => (_rows[i].FindChild("NoteLabel", true, false) as Label)?.Text ?? "";
}
