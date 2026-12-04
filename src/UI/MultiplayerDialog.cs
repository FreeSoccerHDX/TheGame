using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Net;

namespace ModularSandbox.UI;

/// <summary>
/// "Mehrspieler" from the main menu: player name and the list of saved servers
/// (<see cref="GameSettings.Servers"/>). Beitreten (also double click or Enter on a row),
/// Server hinzufügen / Bearbeiten (small form: name and address), Entfernen (with
/// confirmation), Direkt verbinden (an address that is not saved) and Zurück. The last joined
/// or selected server is preselected next time.
/// </summary>
/// <remarks>
/// While busy (see <see cref="SetBusy"/>) everything is locked and "Zurück" reads "Abbrechen";
/// it (and Esc) still raises <see cref="BackRequested"/>, which should cancel the pending join.
/// Esc first closes an open form or confirmation.
/// </remarks>
public partial class MultiplayerDialog : Control
{
    public event Action<JoinRequest> JoinRequested;
    public event Action BackRequested;

    static readonly StyleBoxFlat RowNormal = UiTheme.Box(new Color(0.10f, 0.17f, 0.22f), 6, new Color(1, 1, 1, 0.05f), 1, 16, 9);
    static readonly StyleBoxFlat RowSelected = UiTheme.Box(new Color(0.14f, 0.29f, 0.38f), 6, UiTheme.AccentHover, 2, 16, 9);

    readonly LineEdit _name;
    readonly Control _listArea;
    readonly VBoxContainer _list;
    readonly Label _empty;
    readonly Button _add;
    readonly Button _edit;
    readonly Button _remove;
    readonly Button _direct;
    readonly Button _back;
    readonly Button _join;
    readonly Label _error;
    readonly HBoxContainer _statusRow;
    readonly Label _status;
    readonly List<PanelContainer> _rows = new();
    int _selected = -1;
    bool _busy;
    double _time;

    // "Server hinzufügen" / "Bearbeiten"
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
        var box = UiTheme.CenteredPanel(this, 760, 12);

        box.AddChild(UiTheme.Label("Mehrspieler", 30, UiTheme.Text, bold: true));
        var intro = UiTheme.Label("Tritt einem Server oder der Welt eines Mitspielers bei. Die eigene Welt öffnest du im Pausemenü mit „Für Mitspieler öffnen“.", 15, UiTheme.TextDim);
        intro.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(intro);
        box.AddChild(UiTheme.Spacer(2));

        var nameRow = UiTheme.HBox(18);
        var nameLabel = UiTheme.Label("Spielername", 17, UiTheme.TextDim);
        nameLabel.CustomMinimumSize = new Vector2(140, 0);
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
        box.AddChild(nameRow);

        box.AddChild(UiTheme.Spacer(2));
        var caption = UiTheme.Label("Server", 15, UiTheme.AccentHover, bold: true);
        box.AddChild(caption);

        // Framed list area (also frames the empty-list hint).
        var frame = new PanelContainer();
        frame.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.03f, 0.065f, 0.09f, 0.55f), 8, new Color(1, 1, 1, 0.05f), 1, 8, 8));
        _listArea = frame;
        box.AddChild(frame);
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 270),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        frame.AddChild(scroll);
        _list = UiTheme.VBox(6);
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_list);
        _empty = UiTheme.Label("Noch keine Server gespeichert – „Server hinzufügen“ oder „Direkt verbinden“.", 16, UiTheme.TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _empty.CustomMinimumSize = new Vector2(0, 120);
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _list.AddChild(_empty);

        var tools = UiTheme.HBox(10);
        _add = ToolButton(tools, "Server hinzufügen", () => OpenForm(-1));
        _edit = ToolButton(tools, "Bearbeiten", () => OpenForm(_selected));
        _remove = ToolButton(tools, "Entfernen", AskRemove);
        _remove.AddThemeColorOverride("font_color", UiTheme.Danger.Lightened(0.25f));
        tools.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _direct = ToolButton(tools, "Direkt verbinden", OpenDirect);
        box.AddChild(tools);

        _error = UiTheme.Label("", 15, UiTheme.Danger.Lightened(0.15f));
        _error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _error.Visible = false;
        box.AddChild(_error);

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
        box.AddChild(_statusRow);

        box.AddChild(UiTheme.Spacer(4));
        var buttons = UiTheme.HBox(12);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        _back = UiTheme.Button("Zurück", 150);
        _back.Pressed += Back;
        buttons.AddChild(_back);
        _join = UiTheme.Button("Beitreten", 220);
        _join.Pressed += JoinSelected;
        buttons.AddChild(_join);
        box.AddChild(buttons);

        // ---- form: add / edit (kept inside this control so it shares the theme)
        _form = Overlay(out var fbox, 560);
        _formTitle = UiTheme.Label("", 26, UiTheme.Text, bold: true);
        fbox.AddChild(_formTitle);
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 12);
        fbox.AddChild(grid);
        _formName = new LineEdit { PlaceholderText = "leer = Adresse", MaxLength = GameSettings.MaxServerNameLength, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _formName.TextSubmitted += _ => SubmitForm();
        _formName.TextChanged += _ => _formError.Visible = false;
        FieldRow(grid, "Name", _formName);
        _formAddress = AddressEdit();
        _formAddress.TextSubmitted += _ => SubmitForm();
        _formAddress.TextChanged += _ => _formError.Visible = false;
        FieldRow(grid, "Adresse", _formAddress);
        grid.AddChild(new Control { MouseFilter = MouseFilterEnum.Ignore });
        grid.AddChild(AddressHint());
        _formError = ErrorLabel();
        fbox.AddChild(_formError);
        fbox.AddChild(DialogButtons("Abbrechen", CloseOverlays, "Speichern", SubmitForm, out _, out _));

        // ---- confirmation: remove
        _confirm = Overlay(out var cbox, 520);
        cbox.AddChild(UiTheme.Label("Server entfernen?", 26, UiTheme.Text, bold: true));
        _confirmText = UiTheme.Label("", 16, UiTheme.TextDim);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        cbox.AddChild(_confirmText);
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
        dbox.AddChild(_directError);
        dbox.AddChild(DialogButtons("Abbrechen", CloseOverlays, "Verbinden", SubmitDirect, out _, out _));
    }

    // ---------------------------------------------------------------- building blocks

    static Button ToolButton(HBoxContainer row, string text, Action action)
    {
        var b = UiTheme.Button(text, 0, 40, 16);
        b.Pressed += action;
        row.AddChild(b);
        return b;
    }

    Control Overlay(out VBoxContainer box, float width)
    {
        var overlay = new Control { Visible = false };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(overlay);
        box = UiTheme.CenteredPanel(overlay, width);
        return overlay;
    }

    static void FieldRow(GridContainer grid, string label, Control field)
    {
        var l = UiTheme.Label(label, 17, UiTheme.TextDim);
        l.CustomMinimumSize = new Vector2(100, 0);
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

    /// <summary>Shows the dialog with name, server list and selection from the settings.</summary>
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
        // A new player first picks a name; otherwise the list (or "Server hinzufügen" when empty).
        if (_name.Text.Trim().Length == 0 || _name.Text == GameSettings.DefaultPlayerName)
        {
            _name.GrabFocus();
            _name.CaretColumn = _name.Text.Length;
        }
        else if (_selected >= 0) _rows[_selected].GrabFocus();
        else _add.GrabFocus();
    }

    /// <summary>While connecting: everything locked and a status line ("Verbinde mit …").</summary>
    public void SetBusy(bool busy, string status = null)
    {
        _busy = busy;
        if (busy) CloseOverlays();
        _name.Editable = !busy;
        _back.Text = busy ? "Abbrechen" : "Zurück";
        _status.Text = status ?? "Verbinde …";
        _statusRow.Visible = busy;
        _status.Modulate = Colors.White;
        _listArea.Modulate = busy ? new Color(1, 1, 1, 0.55f) : Colors.White;
        _time = 0;
        UpdateButtons();
        if (busy)
        {
            HideError();
            if (_back.IsVisibleInTree()) _back.GrabFocus();
        }
    }

    /// <summary>Shows why joining failed; everything enabled again.</summary>
    public void ShowError(string text)
    {
        SetBusy(false);
        _error.Text = string.IsNullOrWhiteSpace(text) ? "Beitreten fehlgeschlagen." : text;
        _error.Visible = true;
        if (_selected >= 0 && _rows[_selected].IsVisibleInTree()) _rows[_selected].GrabFocus();
    }

    /// <summary>Esc: closes an open form or confirmation, else like "Zurück" ("Abbrechen" while busy). True if the dialog was open.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        if (_form.Visible || _confirm.Visible || _directBox.Visible) CloseOverlays();
        else Back();
        return true;
    }

    public bool IsBusy => _busy;

    /// <summary>
    /// A focused text field swallows Esc (ui_cancel) before Main sees it; while the focus is in
    /// one of this dialog's fields, Esc is handled here (form/confirmation first, then back).
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit field && IsAncestorOf(field))
        {
            GetViewport().SetInputAsHandled();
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

    // Test hooks for the automated run.
    internal int SelectedIndex => _selected;
    internal bool OverlayOpen => _form.Visible || _confirm.Visible || _directBox.Visible;
    internal void SelectServer(int index) => Select(index);
    internal void OpenAddForm() => OpenForm(-1);
    internal void OpenEditForm() => OpenForm(_selected);
    internal void FillForm(string name, string address)
    {
        _formName.Text = name;
        _formAddress.Text = address;
    }
    internal void AskRemoveSelected() => AskRemove();
    internal void OpenDirectForm() => OpenDirect();

    // ---------------------------------------------------------------- list

    void Rebuild(int select)
    {
        foreach (var row in _rows) row.QueueFree();
        _rows.Clear();
        var servers = GameSettings.Current.Servers;
        for (int i = 0; i < servers.Count; i++)
        {
            int index = i;
            var row = new PanelContainer { FocusMode = FocusModeEnum.All, MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand };
            row.AddThemeStyleboxOverride("panel", RowNormal);
            var v = UiTheme.VBox(1);
            v.MouseFilter = MouseFilterEnum.Ignore;
            var name = UiTheme.Label(servers[i].Name, 18, UiTheme.Text, bold: true);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(name);
            var address = UiTheme.Label(servers[i].Address, 15, UiTheme.TextDim);
            address.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            address.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(address);
            row.AddChild(v);
            row.FocusEntered += () => Select(index);
            row.GuiInput += e => OnRowInput(row, index, e);
            _list.AddChild(row);
            _rows.Add(row);
        }
        _empty.Visible = servers.Count == 0;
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
        _selected = index >= 0 && index < _rows.Count ? index : -1;
        for (int i = 0; i < _rows.Count; i++) _rows[i].AddThemeStyleboxOverride("panel", i == _selected ? RowSelected : RowNormal);
        if (_selected >= 0) GameSettings.Current.LastServer = _selected;
        UpdateButtons();
    }

    void UpdateButtons()
    {
        bool any = _selected >= 0;
        _join.Disabled = _busy || !any;
        _edit.Disabled = _busy || !any;
        _remove.Disabled = _busy || !any;
        _add.Disabled = _busy || GameSettings.Current.Servers.Count >= GameSettings.MaxServers;
        _add.TooltipText = GameSettings.Current.Servers.Count >= GameSettings.MaxServers ? $"Höchstens {GameSettings.MaxServers} Server." : "";
        _direct.Disabled = _busy;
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
        RaiseJoin(new JoinRequest(host, port, name));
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
        RaiseJoin(new JoinRequest(host, port, name));
    }

    void Back()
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
        else _add.GrabFocus();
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
        else _add.GrabFocus();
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
