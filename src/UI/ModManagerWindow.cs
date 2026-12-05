using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.18 (roadmap stage 44) mod manager: every installed mod with name, version, author, status
/// (aktiv / deaktiviert / Fehler), a switch and ▲▼ to change the order; the selected mod's details,
/// dependency tree and messages (with file and line); "Mod-Ordner öffnen". Edits a selection of one
/// scope: the default profile, a saved world (mods.json) or the world being created. The status is
/// resolved live; nothing loads until a world starts. Opened from the main menu ("Mods") and the
/// "Neue Welt" dialog.
/// </summary>
public partial class ModManagerWindow : Control
{
    /// <summary>Raised when the window closes (applied or cancelled).</summary>
    public event Action Closed;

    readonly Label _scopeHint;
    readonly OptionButton _scope;
    readonly VBoxContainer _rows;
    readonly Label _order;
    readonly Label _detailTitle;
    readonly Label _detailInfo;
    readonly Label _detailDescription;
    readonly VBoxContainer _tree;
    readonly VBoxContainer _messages;
    readonly Label _footer;
    readonly Button _apply;

    ModSelection _selection = new();
    ModSelection _original = new();
    ModResolution _resolution = new();
    string _selected;
    Action<ModSelection> _onApply;
    List<SaveInfo> _worlds = new();
    bool _fixedScope;

    /// <summary>The selection being edited and its live resolution (tests).</summary>
    public ModSelection Selection => _selection;
    public ModResolution Resolution => _resolution;
    public string SelectedId => _selected;
    public int RowCount => _rows.GetChildCount();
    public string ScopeText => _fixedScope ? "Neue Welt" : _scope.Selected >= 0 ? _scope.GetItemText(_scope.Selected) : "";
    public string OrderText => _order.Text;
    public string DetailText => $"{_detailTitle.Text} | {_detailInfo.Text} | {_detailDescription.Text}";
    public string TreeText => string.Join(" / ", _tree.GetChildren().OfType<Label>().Select(l => l.Text.Trim()));
    public string MessagesText => string.Join(" / ", _messages.GetChildren().OfType<Label>().Select(l => l.Text));
    public bool HasOpenFolderButton { get; }

    public ModManagerWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
        var box = UiTheme.CenteredPanel(this, 1180, 12);

        var head = UiTheme.HBox(16);
        var title = UiTheme.Label("Mod-Manager", 30, UiTheme.Text, bold: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(UiTheme.Label("Gilt für", 16, UiTheme.TextDim));
        _scope = new OptionButton { Name = "Scope", CustomMinimumSize = new Vector2(360, 0), FocusMode = FocusModeEnum.None };
        _scope.AddThemeFontSizeOverride("font_size", 16);
        _scope.ItemSelected += i => LoadScope((int)i);
        head.AddChild(_scope);
        box.AddChild(head);

        _scopeHint = UiTheme.Label("", 14, UiTheme.TextDim);
        _scopeHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_scopeHint);

        var body = UiTheme.HBox(18);
        body.CustomMinimumSize = new Vector2(0, 500);
        box.AddChild(body);

        // ---- left: list of mods
        var left = UiTheme.VBox(8);
        left.CustomMinimumSize = new Vector2(560, 0);
        body.AddChild(left);
        var listScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        left.AddChild(listScroll);
        _rows = UiTheme.VBox(6);
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        listScroll.AddChild(_rows);
        _order = UiTheme.Label("", 14, UiTheme.TextDim);
        _order.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _order.CustomMinimumSize = new Vector2(560, 0);
        left.AddChild(_order);

        // ---- right: details of the selected mod
        var detailPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        detailPanel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.RowBg, 8, new Color(1, 1, 1, 0.06f), 1, 18, 14));
        body.AddChild(detailPanel);
        var detailScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        detailPanel.AddChild(detailScroll);
        var detail = UiTheme.VBox(8);
        detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        detailScroll.AddChild(detail);
        _detailTitle = UiTheme.Label("", 22, UiTheme.Text, bold: true);
        detail.AddChild(_detailTitle);
        _detailInfo = Wrapped(14, UiTheme.TextDim);
        detail.AddChild(_detailInfo);
        _detailDescription = Wrapped(16, UiTheme.Text);
        detail.AddChild(_detailDescription);
        detail.AddChild(UiTheme.Label("Abhängigkeiten", 16, UiTheme.AccentHover, bold: true));
        _tree = UiTheme.VBox(2);
        detail.AddChild(_tree);
        detail.AddChild(UiTheme.Label("Prüfung", 16, UiTheme.AccentHover, bold: true));
        _messages = UiTheme.VBox(4);
        detail.AddChild(_messages);

        // ---- bottom
        _footer = UiTheme.Label("", 14, UiTheme.TextDim);
        _footer.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_footer);
        var buttons = UiTheme.HBox(12);
        var folder = UiTheme.Button("Mod-Ordner öffnen", 230, 44, 17);
        folder.Name = "OpenFolder";
        folder.Pressed += () =>
        {
            string problem = ModLoader.OpenUserFolder();
            _footer.Text = problem ?? $"Geöffnet: {ModLoader.UserFolder} – neue Mods erscheinen nach einem Neustart des Spiels.";
        };
        buttons.AddChild(folder);
        HasOpenFolderButton = true;
        var reset = UiTheme.Button("Zurücksetzen", 170, 44, 17);
        reset.TooltipText = "Alle Mods so, wie es ihre mod.json vorsieht, Reihenfolge nach Abhängigkeiten";
        reset.Pressed += () =>
        {
            _selection = new ModSelection { NewModsEnabled = _selection.NewModsEnabled };
            if (!_selection.NewModsEnabled)
                foreach (var e in ModLoader.Preview(new ModSelection()).Entries.Where(e => e.Manifest != null)) _selection.Set(e.Id, e.Manifest.Enabled);
            Refresh();
        };
        buttons.AddChild(reset);
        var spacer = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        buttons.AddChild(spacer);
        var cancel = UiTheme.Button("Abbrechen", 160, 44, 17);
        cancel.Pressed += Cancel;
        buttons.AddChild(cancel);
        _apply = UiTheme.Button("Übernehmen", 190, 44, 17);
        _apply.Name = "Apply";
        _apply.Pressed += Apply;
        buttons.AddChild(_apply);
        box.AddChild(buttons);
    }

    static Label Wrapped(int size, Color color)
    {
        var l = UiTheme.Label("", size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.CustomMinimumSize = new Vector2(420, 0);
        return l;
    }

    // ---------------------------------------------------------------- opening

    /// <summary>From the main menu: the default profile, the saved worlds selectable in "Gilt für".</summary>
    public void OpenFromMenu()
    {
        _fixedScope = false;
        _onApply = null;
        _scope.Clear();
        _scope.AddItem("Standard (neue Welten, Mehrspieler)");
        _worlds = SaveSystem.ListWorlds().ToList();
        foreach (var w in _worlds) _scope.AddItem($"Welt: {w.Meta.Name}");
        _scope.Disabled = false;
        _scope.Select(0);
        LoadScope(0);
        Present();
    }

    /// <summary>From "Neue Welt": edits the mods of the world being created; <paramref name="done"/> gets the result.</summary>
    public void OpenForNewWorld(ModSelection initial, Action<ModSelection> done)
    {
        _fixedScope = true;
        _onApply = done;
        _scope.Clear();
        _scope.AddItem("Neue Welt");
        _scope.Select(0);
        _scope.Disabled = true;
        Begin((initial ?? ModLoader.Profile).Clone());
        _scopeHint.Text = "Die Auswahl wird mit der neuen Welt gespeichert. Später installierte Mods bleiben in dieser Welt aus, bis du sie hier einschaltest.";
        Present();
    }

    /// <summary>Index of a saved world in "Gilt für" (-1 if not listed).</summary>
    public int ScopeIndexOf(string worldFolder)
    {
        int i = _worlds.FindIndex(w => string.Equals(w.FolderPath, worldFolder, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? -1 : i + 1;
    }

    /// <summary>Selects "Gilt für" like the drop-down does (tests).</summary>
    public void SelectScope(int index)
    {
        if (_fixedScope || index < 0 || index >= _scope.ItemCount) return;
        _scope.Select(index);
        LoadScope(index);
    }

    /// <summary>Selects a scope: 0 = default profile, 1.. = a saved world (tests and the drop-down).</summary>
    public void LoadScope(int index)
    {
        if (_fixedScope) return;
        if (index <= 0 || index > _worlds.Count)
        {
            Begin(ModLoader.Profile.Clone());
            _scopeHint.Text = "Standard gilt für neue Welten, ältere Welten ohne eigene Auswahl und beim Beitreten eines Servers. " +
                              "Änderungen wirken beim nächsten Start einer Welt.";
            return;
        }
        var world = _worlds[index - 1];
        var own = ModLoader.WorldSelection(world);
        Begin(own?.Clone() ?? ModLoader.ForWorld(ModLoader.Profile));
        _scopeHint.Text = own == null
            ? $"„{world.Meta.Name}“ hat noch keine eigene Auswahl und folgt bisher Standard. Übernehmen speichert eine eigene Auswahl für diese Welt."
            : $"Eigene Auswahl von „{world.Meta.Name}“. Änderungen wirken beim nächsten Laden der Welt; Gegenstände und Gebäude einer ausgeschalteten Mod bleiben im Spielstand, werden aber nicht angezeigt.";
    }

    void Begin(ModSelection selection)
    {
        _selection = selection;
        _original = selection.Clone();
        _selected = null;
        _footer.Text = $"Eigene Mods liegen in {ModLoader.UserFolder}. Mitgelieferte Mods liegen im Spielordner unter mods/.";
        Refresh();
    }

    void Present()
    {
        Visible = true;
        MoveToFront();
        _apply.GrabFocus();
    }

    // ---------------------------------------------------------------- editing (UI and tests)

    public void SetEnabled(string id, bool on)
    {
        _selection.Materialize(_resolution.Entries); // switching a mod on or off keeps the order the player sees
        _selection.Set(id, on);
        _selected = id;
        Refresh();
    }

    /// <summary>Moves a mod one place up (-1) or down (+1).</summary>
    public void Move(string id, int delta)
    {
        _selection.Move(id, delta, _resolution.Entries);
        _selected = id;
        Refresh();
    }

    public void Select(string id)
    {
        _selected = id;
        ShowDetails();
        foreach (var row in _rows.GetChildren().OfType<PanelContainer>()) Highlight(row, row.Name == RowName(id));
    }

    public string RowStatus(string id) => _resolution.Get(id)?.StatusText;

    /// <summary>"Übernehmen": stores the selection for its scope and closes.</summary>
    public void Apply()
    {
        if (_fixedScope) _onApply?.Invoke(_selection.Clone());
        else if (_scope.Selected <= 0) ModLoader.SaveProfile(_selection);
        else ModLoader.SaveWorldSelection(_worlds[_scope.Selected - 1], _selection);
        GD.Print($"[mods] manager applied for {ScopeText}: order {_resolution.OrderText}");
        Close();
    }

    public void Cancel()
    {
        _selection = _original.Clone();
        Close();
    }

    void Close()
    {
        Visible = false;
        Closed?.Invoke();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        Cancel();
    }

    // ---------------------------------------------------------------- drawing

    void Refresh()
    {
        _resolution = ModLoader.Preview(_selection);
        foreach (var c in _rows.GetChildren())
        {
            _rows.RemoveChild(c);
            c.QueueFree();
        }
        var entries = _resolution.Entries;
        if (entries.Count == 0)
        {
            var none = UiTheme.Label("Keine Mods installiert. „Mod-Ordner öffnen“ und einen Mod-Ordner mit mod.json hineinlegen.", 16, UiTheme.TextDim);
            none.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            none.CustomMinimumSize = new Vector2(540, 0);
            var wrap = new PanelContainer { Name = "Empty" };
            wrap.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
            wrap.AddChild(none);
            _rows.AddChild(wrap);
        }
        for (int i = 0; i < entries.Count; i++) _rows.AddChild(Row(entries[i], i, entries.Count));
        _order.Text = $"Ladereihenfolge: {_resolution.OrderText}";
        if (_selected == null || _resolution.Get(_selected) == null) _selected = entries.FirstOrDefault()?.Id;
        Select(_selected);
    }

    static string RowName(string id) => "Mod_" + (id ?? "").Replace('.', '_');

    PanelContainer Row(ModEntry e, int index, int count)
    {
        var row = new PanelContainer { Name = RowName(e.Id), MouseFilter = MouseFilterEnum.Stop };
        Highlight(row, false);
        row.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Select(e.Id);
        };
        var h = UiTheme.HBox(12);
        h.MouseFilter = MouseFilterEnum.Pass;
        row.AddChild(h);

        var toggle = new CheckButton { ButtonPressed = e.Enabled, FocusMode = FocusModeEnum.None, Disabled = e.Manifest == null };
        toggle.TooltipText = e.Enabled ? "Mod ausschalten" : "Mod einschalten";
        toggle.Toggled += on => Callable.From(() => SetEnabled(e.Id, on)).CallDeferred(); // the row is rebuilt: not inside its own signal
        h.AddChild(toggle);

        var text = UiTheme.VBox(0);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.MouseFilter = MouseFilterEnum.Pass;
        var name = UiTheme.Label($"{e.Name}  {e.Version}", 17, e.Status == ModStatus.Disabled ? UiTheme.TextDim : UiTheme.Text, bold: true);
        name.MouseFilter = MouseFilterEnum.Pass;
        name.ClipText = true;
        text.AddChild(name);
        string by = string.IsNullOrWhiteSpace(e.Author) ? "" : $"von {e.Author} · ";
        string origin = e.Source?.Origin switch { "res" => "mitgeliefert", "test" => "Testordner", _ => "Mod-Ordner" };
        var sub = UiTheme.Label($"{by}{e.Id} · {origin}", 13, UiTheme.TextDim);
        sub.MouseFilter = MouseFilterEnum.Pass;
        sub.ClipText = true;
        text.AddChild(sub);
        h.AddChild(text);

        var status = UiTheme.Label(e.StatusText, 15, StatusColor(e), bold: e.Status == ModStatus.Error);
        status.MouseFilter = MouseFilterEnum.Pass;
        status.CustomMinimumSize = new Vector2(120, 0);
        status.HorizontalAlignment = HorizontalAlignment.Right;
        status.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(status);

        var up = UiTheme.Button("▲", 38, 34, 14);
        up.TooltipText = "Früher laden";
        up.Disabled = index == 0 || e.Manifest == null;
        up.FocusMode = FocusModeEnum.None;
        up.Pressed += () => Callable.From(() => Move(e.Id, -1)).CallDeferred();
        h.AddChild(up);
        var down = UiTheme.Button("▼", 38, 34, 14);
        down.TooltipText = "Später laden";
        down.Disabled = index == count - 1 || e.Manifest == null;
        down.FocusMode = FocusModeEnum.None;
        down.Pressed += () => Callable.From(() => Move(e.Id, +1)).CallDeferred();
        h.AddChild(down);
        return row;
    }

    static Color StatusColor(ModEntry e) => e.Status switch
    {
        ModStatus.Error => UiTheme.Danger,
        ModStatus.Disabled => UiTheme.TextDim,
        _ when e.ErrorCount + e.WarningCount > 0 => UiTheme.Warning,
        _ => UiTheme.Positive,
    };

    static void Highlight(PanelContainer row, bool on) =>
        row.AddThemeStyleboxOverride("panel", UiTheme.Box(on ? UiTheme.RowBgHover : UiTheme.RowBg, 6, on ? UiTheme.Accent : new Color(1, 1, 1, 0.05f), on ? 2 : 1, 12, 8));

    void ShowDetails()
    {
        foreach (var c in _tree.GetChildren()) { _tree.RemoveChild(c); c.QueueFree(); }
        foreach (var c in _messages.GetChildren()) { _messages.RemoveChild(c); c.QueueFree(); }
        var e = _selected == null ? null : _resolution.Get(_selected);
        if (e == null)
        {
            _detailTitle.Text = "Keine Mod gewählt";
            _detailInfo.Text = "";
            _detailDescription.Text = "";
            return;
        }
        _detailTitle.Text = e.Name;
        var info = new List<string> { $"Version {e.Version}" };
        if (!string.IsNullOrWhiteSpace(e.Author)) info.Add($"Autor {e.Author}");
        info.Add($"Id {e.Id}");
        info.Add(e.Status == ModStatus.Active ? $"aktiv, lädt als {e.LoadIndex + 1}." : e.StatusText);
        if (e.Info.GameVersion != null) info.Add($"Spielversion {e.Info.GameVersion.Text}");
        _detailInfo.Text = string.Join(" · ", info) + (e.Source?.Folder != null ? $"\n{e.Source.Folder.Replace('\\', '/')}" : "");
        _detailDescription.Text = string.IsNullOrWhiteSpace(e.Description) ? "(keine Beschreibung)" : e.Description;

        foreach (var line in _resolution.DependencyTree(e.Id).Skip(1))
        {
            bool bad = line.Contains("nicht installiert") || line.Contains("passt nicht") || line.Contains("Fehler") || line.Contains("deaktiviert") && line.Contains("benötigt");
            _tree.AddChild(UiTheme.Label(line, 14, bad ? UiTheme.Warning : UiTheme.TextDim));
        }
        if (e.Info.LoadBefore.Count + e.Info.LoadAfter.Count > 0)
        {
            string hints = string.Join(", ", e.Info.LoadAfter.Select(x => "nach " + x).Concat(e.Info.LoadBefore.Select(x => "vor " + x)));
            _tree.AddChild(UiTheme.Label($"  Ladehinweise: {hints}", 14, UiTheme.TextDim));
        }

        var msgs = e.Messages.OrderByDescending(m => m.Severity).ToList();
        if (msgs.Count == 0) _messages.AddChild(UiTheme.Label(e.Status == ModStatus.Disabled ? "Ausgeschaltet – wird nicht geprüft." : "Keine Probleme gefunden.", 14, UiTheme.Positive));
        foreach (var m in msgs.Take(40))
        {
            var color = m.Severity switch { ModSeverity.Error => UiTheme.Danger, ModSeverity.Warning => UiTheme.Warning, _ => UiTheme.TextDim };
            var l = Wrapped(14, color);
            l.Text = $"{m.SeverityLabel}: {m.Text}{(m.Where.Length > 0 ? $"  [{ShortWhere(m, e)}]" : "")}";
            _messages.AddChild(l);
        }
        if (msgs.Count > 40) _messages.AddChild(UiTheme.Label($"… und {msgs.Count - 40} weitere (siehe Log)", 14, UiTheme.TextDim));
    }

    /// <summary>"mod.json:8" or "data/items.json:3" (the folder is in the info line).</summary>
    static string ShortWhere(ModMessage m, ModEntry e)
    {
        string where = m.Where;
        string folder = e.Source?.Folder?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(folder) && where.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) where = where[folder.Length..].TrimStart('/');
        return where;
    }
}
