using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>What the host chose for the open world (server.json, the world's settings, the options).</summary>
public sealed class HostChoices
{
    public int Port = NetConst.DefaultPort;
    public string Password = "";
    public int Slots = NetConst.MaxPlayers;
    public bool NewMembers;
    public string Access = ServerAccess.Open;
    public bool Pvp;
    /// <summary>Open this world again whenever it is loaded.</summary>
    public bool Reopen;
    /// <summary>The address players from the internet type (a public address or a DynDNS name), as the host entered it.</summary>
    public string PublicAddress = "";

    public HostChoices Clone() => (HostChoices)MemberwiseClone();
}

/// <summary>
/// 0.49 "Für Mitspieler öffnen" of the pause menu: how others get in (same network, internet: each address with "Kopieren",
/// the UDP port and the firewall) and the settings of the open world. Before the world is open the button "Öffnen" starts
/// it; afterwards every change counts at once and "Für Mitspieler schließen" ends it.
/// </summary>
public partial class HostDialog : Control
{
    public event Action<HostChoices> OpenRequested;
    public event Action<HostChoices> Changed;
    public event Action CloseWorldRequested;
    public event Action Closed;

    /// <summary>Addresses of this machine in the local network, without port.</summary>
    public Func<IReadOnlyList<string>> LocalAddresses { get; set; }
    /// <summary>Guests that a closing would disconnect.</summary>
    public Func<int> Guests { get; set; }
    /// <summary>Tests: copy only remembers the text (the machine's clipboard stays).</summary>
    public bool NoClipboard { get; set; }
    public string LastCopied { get; private set; } = "";

    readonly Label _title, _intro, _lanHint, _netSteps, _error, _accessHint, _membersHint;
    readonly VBoxContainer _lanRows;
    readonly LineEdit _public, _password;
    readonly Button _copyPublic, _open, _stop, _done;
    readonly SpinBox _port, _slots;
    readonly OptionButton _newPlayers, _access;
    readonly CheckBox _pvp, _reopen;
    readonly Control _portRow;
    HostChoices _choices = new();
    bool _running, _filling, _stopAsked;

    public bool Running => _running;
    public Button OpenButton => _open;
    public Button StopButton => _stop;
    public Button DoneButton => _done;
    /// <summary>All texts shown now (tests).</summary>
    public string ShownText => string.Join("\n", FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text));

    public HostDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;
        var box = UiTheme.CenteredPanel(this, 760, 12);
        _title = UiTheme.Label("", 26, UiTheme.Text, bold: true);
        box.AddChild(_title);

        var body = UiTheme.VBox(12);
        box.AddChild(UiDialogs.Scroll(body, 0.72f));
        _intro = Wrapped("", 15, UiTheme.TextDim);
        body.AddChild(_intro);

        // ---- how others get in
        body.AddChild(Caption("Im selben Netz"));
        _lanRows = UiTheme.VBox(6);
        body.AddChild(_lanRows);
        _lanHint = Wrapped("", 14, UiTheme.TextDim);
        body.AddChild(_lanHint);

        body.AddChild(Caption("Übers Internet"));
        var pub = UiTheme.HBox(8);
        _public = new LineEdit { Name = "PublicAddress", PlaceholderText = "Deine Internetadresse, z. B. 203.0.113.7", MaxLength = 200, CustomMinimumSize = new Vector2(0, 38), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _public.TextChanged += _ => Edited();
        pub.AddChild(_public);
        _copyPublic = CopyButton(() => PublicText());
        _copyPublic.Name = "CopyPublic";
        pub.AddChild(_copyPublic);
        body.AddChild(pub);
        _netSteps = Wrapped("", 14, UiTheme.TextDim);
        body.AddChild(_netSteps);

        // ---- settings
        body.AddChild(Caption("Einstellungen"));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 10);
        body.AddChild(grid);
        _password = new LineEdit { Name = "Password", PlaceholderText = "leer = kein Passwort", MaxLength = 64, CustomMinimumSize = new Vector2(0, 36) };
        _password.TextChanged += _ => Edited();
        Field(grid, "Passwort", _password);
        _slots = Spin(1, 64);
        _slots.Name = "Slots";
        Field(grid, "Plätze (mit dir)", _slots);
        _newPlayers = new OptionButton { Name = "NewPlayers", CustomMinimumSize = new Vector2(0, 36) };
        _newPlayers.AddItem("Gäste");
        _newPlayers.AddItem("Mitglieder");
        _newPlayers.ItemSelected += _ => Edited();
        Field(grid, "Neue Spieler sind", _newPlayers);
        _membersHint = Hint(grid);
        _access = new OptionButton { Name = "Access", CustomMinimumSize = new Vector2(0, 36) };
        foreach (string name in ServerAccess.Names) _access.AddItem(name);
        _access.ItemSelected += _ => Edited();
        Field(grid, "Beitreten darf", _access);
        _accessHint = Hint(grid);
        _port = Spin(GameSettings.MinHostPort, GameSettings.MaxHostPort);
        _port.Name = "Port";
        _portRow = Field(grid, "UDP-Port", _port);
        _pvp = Check("Clans im Krieg können sich gegenseitig schaden (PvP)");
        body.AddChild(_pvp);
        _reopen = Check("Diese Welt beim Laden wieder für Mitspieler öffnen");
        body.AddChild(_reopen);

        _error = Wrapped("", 15, UiTheme.Danger.Lightened(0.25f));
        _error.Visible = false;
        box.AddChild(_error);
        var buttons = UiTheme.HBox(12);
        box.AddChild(buttons);
        _stop = ConfirmPanel.Danger(UiTheme.Button("", 0, 44, 17));
        _stop.Pressed += AskStop;
        buttons.AddChild(_stop);
        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _done = UiTheme.Button("", 150, 44, 17);
        _done.Pressed += Close;
        buttons.AddChild(_done);
        _open = MenuBrowser.Primary("Öffnen", 190);
        _open.Pressed += () => OpenRequested?.Invoke(Read());
        buttons.AddChild(_open);
    }

    // ---------------------------------------------------------------- building blocks

    static Label Wrapped(string text, int size, Color color)
    {
        var l = UiTheme.Label(text, size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    static Label Caption(string text) => UiTheme.Label(text, 18, UiTheme.AccentHover, bold: true);

    static Label Field(GridContainer grid, string label, Control field)
    {
        var l = UiTheme.Label(label, 16, UiTheme.Text);
        l.CustomMinimumSize = new Vector2(170, 0);
        l.VerticalAlignment = VerticalAlignment.Center;
        grid.AddChild(l);
        field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        grid.AddChild(field);
        return l;
    }

    static Label Hint(GridContainer grid)
    {
        grid.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore });
        var l = Wrapped("", 14, UiTheme.TextDim);
        grid.AddChild(l);
        return l;
    }

    SpinBox Spin(int min, int max)
    {
        var s = new SpinBox { MinValue = min, MaxValue = max, Step = 1, Rounded = true, CustomMinimumSize = new Vector2(150, 36) };
        s.ValueChanged += _ => Edited();
        return s;
    }

    CheckBox Check(string text)
    {
        var c = new CheckBox { Text = text, MouseDefaultCursorShape = CursorShape.PointingHand };
        c.AddThemeFontSizeOverride("font_size", 16);
        c.Toggled += _ => Edited();
        return c;
    }

    Button CopyButton(Func<string> text)
    {
        var b = UiTheme.Button("Kopieren", 120, 38, 15);
        b.Pressed += () =>
        {
            string t = text();
            if (string.IsNullOrEmpty(t)) return;
            LastCopied = t;
            if (!NoClipboard) DisplayServer.ClipboardSet(t);
            b.Text = "Kopiert ✓";
            GetTree().CreateTimer(1.6).Timeout += () => { if (IsInstanceValid(b)) b.Text = "Kopieren"; };
        };
        return b;
    }

    // ---------------------------------------------------------------- content

    int PortNow => _running ? _choices.Port : (int)_port.Value;

    string PublicText() => _public.Text.Trim() is { Length: > 0 } a ? WithPort(a) : "";

    string WithPort(string address) => JoinAddress.TryParse(address, PortNow, out string host, out int port, out _) ? JoinAddress.Format(host, port) : address;

    public void Open(HostChoices choices, bool running)
    {
        Fill(choices, running);
        Visible = true;
        (running ? _done : _open).GrabFocus();
    }

    /// <summary>Shows these settings (also after opening or closing the world while the dialog stays).</summary>
    public void Fill(HostChoices choices, bool running)
    {
        _filling = true;
        _choices = choices.Clone();
        _running = running;
        _stopAsked = false;
        _port.Value = choices.Port;
        _password.Text = choices.Password;
        _slots.Value = choices.Slots;
        _newPlayers.Select(choices.NewMembers ? 1 : 0);
        _access.Select(Math.Max(0, Array.IndexOf(ServerAccess.Keys, ServerAccess.Clean(choices.Access))));
        _pvp.ButtonPressed = choices.Pvp;
        _reopen.ButtonPressed = choices.Reopen;
        _public.Text = choices.PublicAddress;
        _error.Visible = false;
        _filling = false;
        _title.Text = running ? "Deine Welt ist offen" : "Für Mitspieler öffnen";
        _intro.Text = running
            ? "Mitspieler wählen im Hauptmenü „Mehrspieler“, dann „Server hinzufügen“, und geben eine dieser Adressen ein."
            : "Deine Welt läuft weiter auf deinem Rechner. Solange du spielst, können andere beitreten.";
        _port.Editable = !running;
        _open.Visible = !running;
        _stop.Visible = running;
        _stop.Text = "Für Mitspieler schließen";
        _done.Text = running ? "Fertig" : "Abbrechen";
        Update();
    }

    public void ShowError(string text)
    {
        _error.Text = text ?? "";
        _error.Visible = _error.Text.Length > 0;
    }

    HostChoices Read() => new()
    {
        Port = PortNow, Password = _password.Text.Trim(), Slots = (int)_slots.Value, NewMembers = _newPlayers.Selected == 1,
        Access = ServerAccess.Keys[Math.Max(0, _access.Selected)], Pvp = _pvp.ButtonPressed, Reopen = _reopen.ButtonPressed, PublicAddress = _public.Text.Trim(),
    };

    void Edited()
    {
        if (_filling) return;
        _choices = Read();
        Update();
        if (_running) Changed?.Invoke(_choices.Clone());
    }

    void Update()
    {
        foreach (var c in _lanRows.GetChildren())
        {
            _lanRows.RemoveChild(c);
            c.QueueFree();
        }
        var local = LocalAddresses?.Invoke() ?? Array.Empty<string>();
        foreach (string a in local)
        {
            string text = JoinAddress.Format(a, PortNow);
            var row = UiTheme.HBox(8);
            var l = UiTheme.Label(text, 19, UiTheme.Text, bold: true);
            l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            l.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(l);
            row.AddChild(CopyButton(() => text));
            _lanRows.AddChild(row);
        }
        _lanHint.Text = local.Count == 0 ? "Dieser Rechner ist gerade mit keinem Netz verbunden."
            : local.Count == 1 ? "Für Mitspieler im selben WLAN oder Kabelnetz. Bei ihnen erscheint deine Welt auch von selbst in der Serverliste."
            : "Für Mitspieler im selben WLAN oder Kabelnetz. Klappt die erste Adresse nicht, probiert die nächste. Bei ihnen erscheint deine Welt auch von selbst in der Serverliste.";
        string pc = local.Count > 0 ? $" ({local[0]})" : "";
        _netSteps.Text = $"1. Gib in deinem Router den UDP-Port {PortNow} für diesen Rechner{pc} frei. Das Spiel ändert deinen Router nie selbst.\n"
            + "2. Trage oben deine Internetadresse ein. Sie steht auf der Übersichtsseite deines Routers.\n"
            + "3. Fragt die Windows-Firewall nach Gnomeworks, erlaube den Zugriff. Ohne Freigabe kommt niemand herein.";
        _copyPublic.Disabled = PublicText().Length == 0;
        _membersHint.Text = _choices.NewMembers
            ? "Mitglieder dürfen im Dorf alles: bauen, abreißen, forschen, Vorräte ausgeben."
            : "Gäste helfen mit, aber abreißen, forschen und Vorräte ausgeben dürfen nur Mitglieder. Aufnehmen kannst du sie im Clanfenster.";
        _accessHint.Text = _choices.Access switch
        {
            ServerAccess.Ask => "Wer neu ist, wartet, bis du ihn hereinlässt. Danach kommt er immer herein.",
            ServerAccess.List => "Neue Spieler werden abgewiesen. Zugelassen sind alle, die du schon einmal hereingelassen hast oder die gerade mitspielen.",
            _ => _choices.Password.Length > 0 ? "Jeder, der das Passwort kennt." : "Jeder, der die Adresse kennt.",
        };
    }

    void AskStop()
    {
        int guests = Guests?.Invoke() ?? 0;
        if (guests > 0 && !_stopAsked)
        {
            _stopAsked = true;
            _stop.Text = guests == 1 ? "Wirklich? 1 Mitspieler wird getrennt" : $"Wirklich? {guests} Mitspieler werden getrennt";
            return;
        }
        CloseWorldRequested?.Invoke();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || !e.IsActionPressed("ui_cancel")) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
