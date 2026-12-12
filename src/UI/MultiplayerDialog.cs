using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Net;

namespace ModularSandbox.UI;

/// <summary>
/// "Mehrspieler" page of the main menu (0.13 layout, see <see cref="MenuBrowser"/>): player name
/// and the list of saved servers (<see cref="GameSettings.Servers"/>) next to the menu buttons.
/// One click selects a server and shows its details (name and address editable in place, last
/// join: world, players, version), Verbinden (also double click or Enter on a row), Entfernen
/// (with confirmation). "Server hinzufügen" and "Direkt verbinden" are buttons of the menu
/// column (<see cref="OpenAddForm"/>, <see cref="OpenDirectForm"/>) and open small forms here.
/// The last joined or selected server is preselected next time.
/// </summary>
/// <remarks>
/// While busy (see <see cref="SetBusy"/>) everything is locked and the menu's "Zurück" reads
/// "Abbrechen"; it (and Esc) still raises <see cref="BackRequested"/>, which should cancel the
/// pending join. Esc first closes an open form or confirmation.
/// </remarks>
public partial class MultiplayerDialog : Control
{
    public event Action<JoinRequest> JoinRequested;
    public event Action BackRequested;

    /// <summary>Focus target outside the panel (the menu's "Zurück"/"Abbrechen" button), set by the menu.</summary>
    public Control BackFocus { get; set; }

    readonly PanelContainer _frame;
    readonly BoxContainer _body;
    readonly PanelContainer _details;
    readonly Label _count;
    readonly LineEdit _name;
    readonly LineEdit _password;
    readonly Control _listArea;
    readonly VBoxContainer _list;
    readonly Label _empty;
    readonly Label _error;
    readonly HBoxContainer _statusRow;
    readonly Label _status;
    readonly List<PanelContainer> _rows = new();
    int _selected = -1;
    bool _busy;
    double _time;
    /// <summary>Index of the saved server being joined (-1 = a direct address).</summary>
    int _joining = -1;

    // details card
    readonly Control _detailContent;
    readonly Label _noSelection;
    readonly Label _dTitle;
    readonly LineEdit _dName;
    readonly LineEdit _dAddress;
    readonly Button _dSave;
    readonly Label _dError;
    readonly Label _dLast, _dWorld, _dPlayers, _dVersion;
    readonly Button _join;
    readonly Button _remove;

    // "Server hinzufügen" / "Bearbeiten" (form)
    readonly Control _form;
    readonly Label _formTitle;
    readonly LineEdit _formName;
    readonly LineEdit _formAddress;
    readonly Label _formError;
    int _editing = -1;

    // "Entfernen" confirmation
    readonly Control _confirm;
    readonly Label _confirmText;
    readonly Button _confirmCancel;

    // "Direkt verbinden"
    readonly Control _directBox;
    readonly LineEdit _directAddress;
    readonly Label _directError;
    /// <summary>Set by <see cref="Fill"/>: <see cref="Submit"/> then joins that address directly.</summary>
    bool _directPending;

    public MultiplayerDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _frame = MenuBrowser.Frame(this, out var content);
        _count = MenuBrowser.Header(content, "Server", out _);

        var nameRow = UiTheme.HBox(14);
        var nameLabel = UiTheme.Label("Spielername", 16, UiTheme.TextDim);
        nameLabel.VerticalAlignment = VerticalAlignment.Center;
        nameRow.AddChild(nameLabel);
        _name = new LineEdit
        {
            PlaceholderText = "So sehen dich die anderen",
            MaxLength = GameSettings.MaxPlayerNameLength,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _name.TextSubmitted += _ => JoinSelected();
        _name.TextChanged += _ => HideError();
        nameRow.AddChild(_name);
        // 0.19: join password of servers that have one (server.json "password"); not stored.
        _password = new LineEdit { PlaceholderText = "Passwort (falls nötig)", Secret = true, MaxLength = 64, CustomMinimumSize = new Vector2(220, 0) };
        _password.TextSubmitted += _ => JoinSelected();
        nameRow.AddChild(_password);
        content.AddChild(nameRow);

        _body = MenuBrowser.Body(content, out _list, out _empty,
            "Noch keine Server gespeichert – „Server hinzufügen“ oder „Direkt verbinden“.", out _details, out var d);
        _listArea = _list;

        _error = UiTheme.Label("", 15, UiTheme.Danger.Lightened(0.15f));
        _error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _error.Visible = false;
        content.AddChild(UiDialogs.Scroll(_error, 0.2f)); // 0.38: a long error scrolls instead of pushing the buttons off

        _statusRow = UiTheme.HBox(10);
        _statusRow.Visible = false;
        var bar = new ProgressBar
        {
            Indeterminate = true,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(90, 8),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _statusRow.AddChild(bar);
        _status = UiTheme.Label("", 15, UiTheme.Text);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _statusRow.AddChild(_status);
        content.AddChild(_statusRow);

        // ---- details card
        _noSelection = UiTheme.Label("", 16, UiTheme.TextDim);
        _noSelection.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noSelection.HorizontalAlignment = HorizontalAlignment.Center;
        _noSelection.VerticalAlignment = VerticalAlignment.Center;
        _noSelection.CustomMinimumSize = new Vector2(0, 80);
        d.AddChild(_noSelection);
        var dc = UiTheme.VBox(10);
        dc.SizeFlagsVertical = SizeFlags.ExpandFill;
        _detailContent = dc;
        d.AddChild(dc);
        _dTitle = UiTheme.Label("", 23, UiTheme.Text, bold: true);
        _dTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _dTitle.ClipText = true;
        dc.AddChild(_dTitle);

        // Editable name and address, then what was seen at the last join; wraps on narrow panels.
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 24);
        flow.AddThemeConstantOverride("v_separation", 10);
        dc.AddChild(flow);
        var editBox = UiTheme.VBox(8);
        editBox.CustomMinimumSize = new Vector2(380, 0);
        editBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        flow.AddChild(editBox);
        var edit = new GridContainer { Columns = 2 };
        edit.AddThemeConstantOverride("h_separation", 14);
        edit.AddThemeConstantOverride("v_separation", 8);
        editBox.AddChild(edit);
        _dName = new LineEdit { PlaceholderText = "leer = Adresse", MaxLength = GameSettings.MaxServerNameLength, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _dName.TextChanged += _ => DetailsEdited();
        _dName.TextSubmitted += _ => SaveDetails();
        FieldRow(edit, "Name", _dName, 15);
        _dAddress = AddressEdit();
        _dAddress.TextChanged += _ => DetailsEdited();
        _dAddress.TextSubmitted += _ => SaveDetails();
        FieldRow(edit, "Adresse", _dAddress, 15);
        var saveRow = UiTheme.HBox(8);
        saveRow.Alignment = BoxContainer.AlignmentMode.End;
        _dError = ErrorLabel();
        _dError.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        saveRow.AddChild(_dError);
        _dSave = MenuBrowser.Small("Änderungen speichern", SaveDetails);
        saveRow.AddChild(_dSave);
        editBox.AddChild(saveRow);

        var grid = MenuBrowser.InfoGrid();
        grid.CustomMinimumSize = new Vector2(300, 0);
        grid.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        flow.AddChild(grid);
        _dLast = MenuBrowser.Info(grid, "Zuletzt verbunden");
        _dWorld = MenuBrowser.Info(grid, "Welt");
        _dPlayers = MenuBrowser.Info(grid, "Spieler");
        _dVersion = MenuBrowser.Info(grid, "Version");

        var actions = UiTheme.HBox(10);
        _remove = MenuBrowser.Danger("Entfernen");
        _remove.Pressed += AskRemove;
        actions.AddChild(_remove);
        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _join = MenuBrowser.Primary("Verbinden");
        _join.Pressed += JoinSelected;
        actions.AddChild(_join);
        dc.AddChild(actions);

        // ---- form: add / edit (kept inside this control so it shares the theme)
        _form = Overlay(out var fbox, 560);
        _formTitle = UiTheme.Label("", 26, UiTheme.Text, bold: true);
        fbox.AddChild(_formTitle);
        var fgrid = new GridContainer { Columns = 2 };
        fgrid.AddThemeConstantOverride("h_separation", 18);
        fgrid.AddThemeConstantOverride("v_separation", 12);
        fbox.AddChild(fgrid);
        _formName = new LineEdit { PlaceholderText = "leer = Adresse", MaxLength = GameSettings.MaxServerNameLength, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _formName.TextSubmitted += _ => SubmitForm();
        _formName.TextChanged += _ => _formError.Visible = false;
        FieldRow(fgrid, "Name", _formName);
        _formAddress = AddressEdit();
        _formAddress.TextSubmitted += _ => SubmitForm();
        _formAddress.TextChanged += _ => _formError.Visible = false;
        FieldRow(fgrid, "Adresse", _formAddress);
        fgrid.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore });
        fgrid.AddChild(AddressHint());
        _formError = ErrorLabel();
        fbox.AddChild(UiDialogs.Scroll(_formError, 0.25f)); // 0.38
        fbox.AddChild(DialogButtons("Abbrechen", CloseOverlays, "Speichern", SubmitForm, out _, out _));

        // ---- confirmation: remove
        _confirm = Overlay(out var cbox, 520);
        cbox.AddChild(UiTheme.Label("Server entfernen?", 26, UiTheme.Text, bold: true));
        _confirmText = UiTheme.Label("", 16, UiTheme.TextDim);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        cbox.AddChild(UiDialogs.ScrollText(_confirmText)); // 0.38
        cbox.AddChild(DialogButtons("Abbrechen", CloseOverlays, "Entfernen", ConfirmRemove, out var yes, out _confirmCancel));
        yes.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Danger.Darkened(0.25f), 6));
        yes.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger, 6));

        // ---- direct connect
        _directBox = Overlay(out var dbox, 560);
        dbox.AddChild(UiTheme.Label("Direkt verbinden", 26, UiTheme.Text, bold: true));
        var dintro = UiTheme.Label("Einmal verbinden, ohne den Server in die Liste aufzunehmen.", 15, UiTheme.TextDim);
        dintro.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        dbox.AddChild(dintro);
        var dgrid = new GridContainer { Columns = 2 };
        dgrid.AddThemeConstantOverride("h_separation", 18);
        dgrid.AddThemeConstantOverride("v_separation", 12);
        dbox.AddChild(dgrid);
        _directAddress = AddressEdit();
        _directAddress.TextSubmitted += _ => SubmitDirect();
        _directAddress.TextChanged += _ => _directError.Visible = false;
        FieldRow(dgrid, "Adresse", _directAddress);
        dgrid.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore });
        dgrid.AddChild(AddressHint());
        _directError = ErrorLabel();
        dbox.AddChild(UiDialogs.Scroll(_directError, 0.25f)); // 0.38
        dbox.AddChild(DialogButtons("Abbrechen", CloseOverlays, "Verbinden", SubmitDirect, out _, out _));
    }

    // ---------------------------------------------------------------- building blocks

    Control Overlay(out VBoxContainer box, float width)
    {
        var overlay = new Control { Visible = false };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(overlay);
        box = UiTheme.CenteredPanel(overlay, width);
        return overlay;
    }

    static void FieldRow(GridContainer grid, string label, Control field, int size = 17)
    {
        var l = UiTheme.Label(label, size, UiTheme.TextDim);
        l.CustomMinimumSize = new Vector2(size < 17 ? 70 : 100, 0);
        l.VerticalAlignment = VerticalAlignment.Center;
        grid.AddChild(l);
        grid.AddChild(field);
    }

    static LineEdit AddressEdit() => new()
    {
        PlaceholderText = "z. B. 192.168.0.12",
        MaxLength = GameSettings.MaxJoinAddressLength,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
    };

    static Label AddressHint()
    {
        var hint = UiTheme.Label($"IP-Adresse oder Rechnername, z. B. 192.168.0.12 oder 192.168.0.12:{NetConst.DefaultPort} (ohne Port: {NetConst.DefaultPort}).", 14, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return hint;
    }

    static Label ErrorLabel()
    {
        var l = UiTheme.Label("", 15, UiTheme.Danger.Lightened(0.15f));
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.Visible = false;
        return l;
    }

    static HBoxContainer DialogButtons(string cancel, Action onCancel, string ok, Action onOk, out Button okButton, out Button cancelButton)
    {
        var row = UiTheme.HBox(12);
        row.Alignment = BoxContainer.AlignmentMode.End;
        var c = UiTheme.Button(cancel, 150);
        c.Pressed += onCancel;
        row.AddChild(c);
        cancelButton = c;
        okButton = UiTheme.Button(ok, 190);
        okButton.Pressed += onOk;
        row.AddChild(okButton);
        return row;
    }

    // ---------------------------------------------------------------- public API

    /// <summary>Called by the menu every frame while shown: frame rect in menu coordinates.</summary>
    public void Place(Rect2 rect) => MenuBrowser.Place(_frame, _body, _details, rect);

    /// <summary>Shows the page with name, server list and selection from the settings.</summary>
    public void Open()
    {
        var s = GameSettings.Current;
        _name.Text = s.PlayerName ?? "";
        _directAddress.Text = s.LastJoinAddress ?? "";
        _directPending = false;
        CloseOverlays();
        SetBusy(false);
        HideError();
        Rebuild(s.LastServer >= 0 ? s.LastServer : 0);
        Visible = true;
        FocusStart();
    }

    /// <summary>A new player first picks a name; otherwise the selected server.</summary>
    public void FocusStart()
    {
        if (!IsVisibleInTree()) return;
        if (_name.Text.Trim().Length == 0 || _name.Text == GameSettings.DefaultPlayerName)
        {
            _name.GrabFocus();
            _name.CaretColumn = _name.Text.Length;
        }
        else if (_selected >= 0) _rows[_selected].GrabFocus();
        else _name.GrabFocus();
    }

    /// <summary>While connecting: everything locked and a status line ("Verbinde mit …").</summary>
    public void SetBusy(bool busy, string status = null)
    {
        _busy = busy;
        if (busy) CloseOverlays();
        _name.Editable = !busy;
        _dName.Editable = !busy;
        _dAddress.Editable = !busy;
        _status.Text = status ?? "Verbinde …";
        _statusRow.Visible = busy;
        _status.Modulate = Colors.White;
        _listArea.Modulate = busy ? new Color(1, 1, 1, 0.55f) : Colors.White;
        _time = 0;
        UpdateButtons();
        if (busy)
        {
            HideError();
            if (BackFocus != null && BackFocus.IsVisibleInTree()) BackFocus.GrabFocus();
        }
    }

    /// <summary>Shows why joining failed; everything enabled again.</summary>
    public void ShowError(string text)
    {
        SetBusy(false);
        _joining = -1;
        _error.Text = string.IsNullOrWhiteSpace(text) ? "Beitreten fehlgeschlagen." : text;
        _error.Visible = true;
        if (_selected >= 0 && _rows[_selected].IsVisibleInTree()) _rows[_selected].GrabFocus();
    }

    /// <summary>
    /// After a successful join of a saved server: remembers when, the world, the server's version
    /// and the player count for the details card (saved with the settings).
    /// </summary>
    public void RememberJoin(string world, string version, int players)
    {
        var servers = GameSettings.Current.Servers;
        int i = _joining;
        _joining = -1;
        if (i < 0 || i >= servers.Count) return;
        servers[i].LastJoinedUtc = DateTime.UtcNow;
        servers[i].LastWorld = string.IsNullOrWhiteSpace(world) ? null : world.Trim();
        servers[i].LastVersion = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        servers[i].LastPlayers = players > 0 ? players : null;
        GameSettings.Current.Save();
    }

    /// <summary>Esc: closes an open form or confirmation, else like "Zurück" ("Abbrechen" while busy). True if the page was open.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        if (_form.Visible || _confirm.Visible || _directBox.Visible) CloseOverlays();
        else Back();
        return true;
    }

    public bool IsBusy => _busy;

    /// <summary>"Server hinzufügen" possible (not busy, list not full).</summary>
    public bool CanAdd => !_busy && GameSettings.Current.Servers.Count < GameSettings.MaxServers;

    /// <summary>The menu's "Zurück" ("Abbrechen" while connecting).</summary>
    public void Back()
    {
        if (!_busy)
        {
            // Keep a changed name and the selection even without joining.
            string name = GameSettings.CleanPlayerName(_name.Text);
            if (name.Length > 0) GameSettings.Current.PlayerName = name;
            GameSettings.Current.Save();
        }
        RaiseBack();
    }

    /// <summary>
    /// A focused text field swallows Esc (ui_cancel) before Main sees it; while the focus is in
    /// one of this page's fields, Esc is handled here (form/confirmation first, then back).
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || !e.IsActionPressed("ui_cancel")) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit field && IsAncestorOf(field))
        {
            GetViewport().SetInputAsHandled();
            if ((field == _dName || field == _dAddress) && !OverlayOpen)
            {
                ShowDetails(); // undo the edit, back to the list
                if (_selected >= 0) _rows[_selected].GrabFocus();
                return;
            }
            HandleCancel();
        }
    }

    /// <summary>Test hook: sets the player name and a direct address; <see cref="Submit"/> then joins it without saving.</summary>
    public void Fill(string name, string address)
    {
        _name.Text = name;
        _directAddress.Text = address;
        _directPending = true;
    }

    /// <summary>"Beitreten": the selected server, or the address of an open "Direkt verbinden" (or of <see cref="Fill"/>).</summary>
    public void Submit()
    {
        if (_directBox.Visible || _directPending) SubmitDirect();
        else JoinSelected();
    }

    /// <summary>"Server hinzufügen" (menu button).</summary>
    public void OpenAddForm() => OpenForm(-1);

    /// <summary>"Direkt verbinden" (menu button).</summary>
    public void OpenDirectForm() => OpenDirect();

    // Test hooks for the automated run.
    internal int SelectedIndex => _selected;
    internal int RowCount => _rows.Count;
    internal bool OverlayOpen => _form.Visible || _confirm.Visible || _directBox.Visible;
    internal bool DetailsShown => _detailContent.Visible;
    internal string DetailTitle => _dTitle.Text;
    internal string DetailText => $"{_dName.Text} | {_dAddress.Text} | {_dLast.Text} | {_dWorld.Text} | {_dPlayers.Text} | {_dVersion.Text}";
    internal string RowTitle(int i) => (_rows[i].FindChild("TitleLabel", true, false) as Label)?.Text ?? "";
    internal void SelectServer(int index) => Select(index);
    internal void OpenEditForm() => OpenForm(_selected);
    internal void FillForm(string name, string address)
    {
        _formName.Text = name;
        _formAddress.Text = address;
    }
    internal void FillDetails(string name, string address)
    {
        _dName.Text = name;
        _dAddress.Text = address;
        DetailsEdited();
    }
    internal void AskRemoveSelected() => AskRemove();

    // ---------------------------------------------------------------- list

    void Rebuild(int select)
    {
        foreach (var row in _rows) row.QueueFree();
        _rows.Clear();
        var servers = GameSettings.Current.Servers;
        for (int i = 0; i < servers.Count; i++)
        {
            int index = i;
            var s = servers[i];
            string note = s.LastJoinedUtc is DateTime t ? MenuBrowser.When(t) : "noch nie verbunden";
            string detail = s.Address + (s.LastWorld != null ? $" · Welt „{s.LastWorld}“" : "") + (s.LastPlayers is int p ? $" · {p} Spieler" : "");
            var row = MenuBrowser.Row(s.Name, note, detail, out var title, out _);
            row.Name = "Server_" + i;
            title.Name = "TitleLabel";
            row.FocusEntered += () => Select(index);
            row.GuiInput += e => OnRowInput(row, index, e);
            _list.AddChild(row);
            _rows.Add(row);
        }
        _empty.Visible = servers.Count == 0;
        _count.Text = servers.Count == 0 ? "" : servers.Count == 1 ? "1 Server" : $"{servers.Count} Server";
        _selected = -1;
        Select(servers.Count == 0 ? -1 : Math.Clamp(select, 0, servers.Count - 1));
    }

    void OnRowInput(PanelContainer row, int index, InputEvent e)
    {
        if (_busy) return;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb)
        {
            Select(index);
            if (mb.DoubleClick) JoinSelected();
            row.AcceptEvent();
        }
        else if (e.IsActionPressed("ui_accept"))
        {
            Select(index);
            JoinSelected();
            row.AcceptEvent();
        }
    }

    void Select(int index)
    {
        if (_busy && index != _selected) return;
        // Rows and settings can briefly disagree while an entry is removed (focus moves before the rebuild).
        _selected = index >= 0 && index < _rows.Count && index < GameSettings.Current.Servers.Count ? index : -1;
        for (int i = 0; i < _rows.Count; i++) MenuBrowser.Highlight(_rows[i], i == _selected);
        if (_selected >= 0) GameSettings.Current.LastServer = _selected;
        ShowDetails();
        UpdateButtons();
    }

    void ShowDetails()
    {
        bool any = _selected >= 0;
        _detailContent.Visible = any;
        _noSelection.Visible = !any;
        _noSelection.Text = _rows.Count == 0
            ? "Füge links mit „Server hinzufügen“ einen Server hinzu oder verbinde dich direkt mit einer Adresse."
            : "Wähle einen Server aus, um Details zu sehen.";
        _dError.Visible = false;
        if (!any) return;
        var s = GameSettings.Current.Servers[_selected];
        _dTitle.Text = s.Name;
        _dTitle.TooltipText = s.Name;
        _dName.Text = s.Name;
        _dAddress.Text = s.Address;
        _dLast.Text = s.LastJoinedUtc is DateTime t ? MenuBrowser.When(t) : "noch nie";
        _dWorld.Text = s.LastWorld ?? "–";
        _dPlayers.Text = s.LastPlayers is int p ? $"{p} beim letzten Besuch" : "–";
        string mine = SaveSystem.GameVersion();
        if (s.LastVersion == null)
        {
            _dVersion.Text = "unbekannt";
            _dVersion.RemoveThemeColorOverride("font_color");
        }
        else if (s.LastVersion == mine)
        {
            _dVersion.Text = $"{s.LastVersion} – passt";
            _dVersion.AddThemeColorOverride("font_color", UiTheme.Positive);
        }
        else
        {
            _dVersion.Text = $"{s.LastVersion} – du hast {mine}";
            _dVersion.AddThemeColorOverride("font_color", UiTheme.Warning);
        }
        _dVersion.TooltipText = "Version des Servers beim letzten Beitritt; Server und Spieler brauchen dieselbe Version.";
        UpdateButtons();
    }

    void DetailsEdited()
    {
        _dError.Visible = false;
        UpdateButtons();
    }

    bool DetailsChanged()
    {
        if (_selected < 0) return false;
        var s = GameSettings.Current.Servers[_selected];
        string name = GameSettings.CleanServerName(_dName.Text);
        if (name.Length == 0) name = GameSettings.CleanServerName(_dAddress.Text.Trim());
        return name != s.Name || _dAddress.Text.Trim() != s.Address;
    }

    /// <summary>"Änderungen speichern" in the details card: validates the address, changes the entry and saves.</summary>
    internal void SaveDetails()
    {
        if (_busy || _selected < 0) return;
        string address = _dAddress.Text.Trim();
        if (!JoinAddress.TryParse(address, NetConst.DefaultPort, out _, out _, out string error))
        {
            ShowOverlayError(_dError, error, _dAddress);
            return;
        }
        if (!DetailsChanged()) return;
        string name = GameSettings.CleanServerName(_dName.Text);
        if (name.Length == 0) name = GameSettings.CleanServerName(address);
        var s = GameSettings.Current;
        var entry = s.Servers[_selected];
        if (entry.Address != address)
        {
            // Another server: what was seen at the old address no longer applies.
            entry.LastJoinedUtc = null;
            entry.LastWorld = null;
            entry.LastVersion = null;
            entry.LastPlayers = null;
        }
        entry.Name = name;
        entry.Address = address;
        int index = _selected;
        s.Save();
        Rebuild(index);
        _rows[index].GrabFocus();
    }

    void UpdateButtons()
    {
        bool any = _selected >= 0;
        _join.Disabled = _busy || !any;
        _remove.Disabled = _busy || !any;
        _dSave.Disabled = _busy || !DetailsChanged();
    }

    // ---------------------------------------------------------------- joining

    /// <summary>Validated player name (saved to the settings), or null with an error shown.</summary>
    string TakePlayerName()
    {
        string name = GameSettings.CleanPlayerName(_name.Text);
        if (name.Length == 0)
        {
            ShowFieldError("Bitte einen Spielernamen eingeben.", _name);
            return null;
        }
        _name.Text = name;
        GameSettings.Current.PlayerName = name;
        return name;
    }

    void JoinSelected()
    {
        if (_busy || !Visible) return;
        if (_selected < 0)
        {
            _error.Text = GameSettings.Current.Servers.Count == 0
                ? "Noch keine Server gespeichert – „Server hinzufügen“ oder „Direkt verbinden“."
                : "Bitte einen Server auswählen.";
            _error.Visible = true;
            return;
        }
        string name = TakePlayerName();
        if (name == null) return;
        var server = GameSettings.Current.Servers[_selected];
        if (!JoinAddress.TryParse(server.Address, NetConst.DefaultPort, out string host, out int port, out string error))
        {
            _error.Text = $"„{server.Name}“: {error}";
            _error.Visible = true;
            return;
        }
        GameSettings.Current.LastServer = _selected;
        GameSettings.Current.Save(); // also keeps the new PlayerId, so the server finds this player again
        HideError();
        _joining = _selected;
        RaiseJoin(new JoinRequest(host, port, name, _password.Text));
    }

    void SubmitDirect()
    {
        if (_busy || !Visible) return;
        string typed = _directAddress.Text.Trim();
        if (!JoinAddress.TryParse(typed, NetConst.DefaultPort, out string host, out int port, out string error))
        {
            if (_directBox.Visible) ShowOverlayError(_directError, error, _directAddress);
            else
            {
                _error.Text = error;
                _error.Visible = true;
            }
            return;
        }
        CloseOverlays();
        _directPending = false;
        string name = TakePlayerName();
        if (name == null) return;
        GameSettings.Current.LastJoinAddress = typed;
        GameSettings.Current.Save();
        HideError();
        // A direct address that is in the list still updates that entry's details.
        _joining = GameSettings.Current.Servers.FindIndex(s => string.Equals(s.Address, typed, StringComparison.OrdinalIgnoreCase));
        RaiseJoin(new JoinRequest(host, port, name, _password.Text));
    }

    // ---------------------------------------------------------------- add / edit / remove / direct

    void OpenForm(int index)
    {
        if (_busy) return;
        var servers = GameSettings.Current.Servers;
        if (index >= servers.Count) return;
        if (index < 0 && servers.Count >= GameSettings.MaxServers) return;
        _editing = index;
        _formTitle.Text = index < 0 ? "Server hinzufügen" : "Server bearbeiten";
        _formName.Text = index < 0 ? "" : servers[index].Name;
        _formAddress.Text = index < 0 ? "" : servers[index].Address;
        _formError.Visible = false;
        _form.Visible = true;
        var first = index < 0 ? _formAddress : _formName;
        first.GrabFocus();
        first.CaretColumn = first.Text.Length;
    }

    /// <summary>"Speichern" of the form: validates the address, adds or changes the entry and saves.</summary>
    internal void SubmitForm()
    {
        if (!_form.Visible) return;
        string address = _formAddress.Text.Trim();
        if (!JoinAddress.TryParse(address, NetConst.DefaultPort, out _, out _, out string error))
        {
            ShowOverlayError(_formError, error, _formAddress);
            return;
        }
        string name = GameSettings.CleanServerName(_formName.Text);
        if (name.Length == 0) name = GameSettings.CleanServerName(address);
        var s = GameSettings.Current;
        int index = _editing;
        if (index >= 0 && index < s.Servers.Count)
        {
            s.Servers[index].Name = name;
            s.Servers[index].Address = address;
        }
        else
        {
            s.Servers.Add(new SavedServer { Name = name, Address = address });
            index = s.Servers.Count - 1;
        }
        s.LastServer = index;
        s.Save();
        CloseOverlays();
        Rebuild(index);
        _rows[index].GrabFocus();
    }

    void AskRemove()
    {
        if (_busy || _selected < 0) return;
        var server = GameSettings.Current.Servers[_selected];
        _confirmText.Text = $"„{server.Name}“ ({server.Address}) wird aus der Liste entfernt.";
        _confirm.Visible = true;
        _confirmCancel.GrabFocus(); // "Abbrechen" first: Enter does not delete by accident
    }

    /// <summary>"Entfernen" in the confirmation.</summary>
    internal void ConfirmRemove()
    {
        var s = GameSettings.Current;
        if (!_confirm.Visible || _selected < 0 || _selected >= s.Servers.Count) return;
        int index = _selected;
        s.Servers.RemoveAt(index);
        int next = Math.Min(index, s.Servers.Count - 1);
        s.LastServer = next;
        s.Save();
        CloseOverlays();
        Rebuild(next);
        if (next >= 0) _rows[next].GrabFocus();
        else FocusStart();
    }

    void OpenDirect()
    {
        if (_busy) return;
        if (_directAddress.Text.Trim().Length == 0) _directAddress.Text = GameSettings.Current.LastJoinAddress ?? "";
        _directError.Visible = false;
        _directBox.Visible = true;
        _directAddress.GrabFocus();
        _directAddress.CaretColumn = _directAddress.Text.Length;
    }

    void CloseOverlays()
    {
        bool any = _form.Visible || _confirm.Visible || _directBox.Visible;
        _form.Visible = false;
        _confirm.Visible = false;
        _directBox.Visible = false;
        if (!any || !IsVisibleInTree()) return;
        if (_selected >= 0) _rows[_selected].GrabFocus();
        else FocusStart();
    }

    // ---------------------------------------------------------------- errors, status

    void ShowFieldError(string text, LineEdit field)
    {
        _error.Text = text;
        _error.Visible = true;
        if (!field.IsVisibleInTree()) return;
        field.GrabFocus();
        field.CaretColumn = field.Text.Length;
    }

    static void ShowOverlayError(Label label, string text, LineEdit field)
    {
        label.Text = text;
        label.Visible = true;
        if (!field.IsVisibleInTree()) return;
        field.GrabFocus();
        field.CaretColumn = field.Text.Length;
    }

    void HideError() => _error.Visible = false;

    public override void _Process(double delta)
    {
        if (!_busy || !Visible) return;
        // Gentle pulse of the status line while waiting.
        _time += delta;
        _status.Modulate = new Color(1, 1, 1, 0.7f + 0.3f * Mathf.Cos((float)_time * 4f));
    }

    void RaiseJoin(JoinRequest r) => JoinRequested?.Invoke(r);
    void RaiseBack() => BackRequested?.Invoke();
}
