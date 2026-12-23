using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.13: the world list of the "Einzelspieler" page (replaces the "Welt laden" dialog). Shown
/// next to the menu buttons (placed by <see cref="MainMenu"/>): every save as a row (name, last
/// played, seed, size, play time); one click selects a world and shows its details (small map
/// around the hero, all metadata, rename field, Spielen / Löschen / Ordner öffnen), a double
/// click or Enter plays it. Deleting asks first.
/// </summary>
public partial class LoadWorldDialog : Control
{
    public event Action<SaveInfo> LoadRequested;
    public event Action<SaveInfo> DeleteRequested;
    /// <summary>A world got a new name (the menu updates "Weiterspielen").</summary>
    public event Action<SaveInfo> WorldRenamed;
    /// <summary>0.19: "Sicherungen" of the selected world (Main opens the BackupsWindow).</summary>
    public event Action<SaveInfo> BackupsRequested;

    readonly PanelContainer _frame;
    readonly BoxContainer _body;
    readonly PanelContainer _details;
    readonly Label _count;
    readonly VBoxContainer _list;
    readonly Label _empty;
    readonly List<(PanelContainer Row, Label Title, SaveInfo Save)> _rows = new();
    int _selected = -1;

    // details card
    readonly Control _detailContent;
    readonly Label _noSelection;
    readonly Label _dName;
    readonly TextureRect _thumb;
    readonly Label _thumbHint;
    readonly Label _dLast, _dCreated, _dTime, _dDay, _dSeed, _dSize, _dMap, _dNeeds, _dVersion, _dDisk, _dFolder;
    readonly LineEdit _rename;
    readonly Button _renameButton;
    readonly Label _message;
    readonly Button _play;
    readonly Button _delete;
    readonly Dictionary<string, ImageTexture> _thumbs = new();
    CancellationTokenSource _thumbCts;

    // delete confirmation
    readonly Control _confirm;
    readonly Label _confirmText;
    readonly Button _confirmCancel;

    public LoadWorldDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _frame = MenuBrowser.Frame(this, out var content);
        _count = MenuBrowser.Header(content, "Deine Welten", out _);
        _body = MenuBrowser.Body(content, out _list, out _empty, "Noch keine Welt – erstelle eine neue mit „Neue Welt“.", out _details, out var d);

        _noSelection = UiTheme.Label("Wähle eine Welt aus, um Details zu sehen.", 16, UiTheme.TextDim);
        _noSelection.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noSelection.HorizontalAlignment = HorizontalAlignment.Center;
        _noSelection.CustomMinimumSize = new Vector2(0, 80);
        _noSelection.VerticalAlignment = VerticalAlignment.Center;
        d.AddChild(_noSelection);

        var dc = UiTheme.VBox(10);
        dc.SizeFlagsVertical = SizeFlags.ExpandFill;
        _detailContent = dc;
        d.AddChild(dc);
        _dName = UiTheme.Label("", 23, UiTheme.Text, bold: true).Raw();
        _dName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _dName.ClipText = true;
        dc.AddChild(_dName);

        // Map, then two info columns; on narrow panels the second column wraps below.
        var top = new HFlowContainer();
        top.AddThemeConstantOverride("h_separation", 18);
        top.AddThemeConstantOverride("v_separation", 8);
        dc.AddChild(top);
        var thumbFrame = new PanelContainer { CustomMinimumSize = new Vector2(136, 136), SizeFlagsVertical = SizeFlags.ShrinkBegin };
        thumbFrame.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.03f, 0.06f, 0.08f), 6, new Color(1, 1, 1, 0.1f), 1, 2, 2));
        top.AddChild(thumbFrame);
        _thumb = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            CustomMinimumSize = new Vector2(132, 132),
            TooltipText = "Umgebung deines Helden (2 × 2 km)",
        };
        thumbFrame.AddChild(_thumb);
        _thumbHint = UiTheme.Label("Karte …", 13, UiTheme.TextDim);
        _thumbHint.HorizontalAlignment = HorizontalAlignment.Center;
        _thumbHint.VerticalAlignment = VerticalAlignment.Center;
        thumbFrame.AddChild(_thumbHint);

        var grid = MenuBrowser.InfoGrid();
        grid.CustomMinimumSize = new Vector2(270, 0);
        grid.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        top.AddChild(grid);
        _dLast = MenuBrowser.Info(grid, "Zuletzt");
        _dTime = MenuBrowser.Info(grid, "Spielzeit");
        _dDay = MenuBrowser.Info(grid, "Spieltag");
        _dSeed = MenuBrowser.Info(grid, "Seed");
        _dMap = MenuBrowser.Info(grid, "Kartentyp"); // 0.40
        _dSize = MenuBrowser.Info(grid, "Größe");
        _dNeeds = MenuBrowser.Info(grid, "Hunger/Durst");

        var grid2 = MenuBrowser.InfoGrid();
        grid2.CustomMinimumSize = new Vector2(250, 0);
        grid2.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        top.AddChild(grid2);
        _dCreated = MenuBrowser.Info(grid2, "Erstellt");
        _dVersion = MenuBrowser.Info(grid2, "Version");
        _dDisk = MenuBrowser.Info(grid2, "Speicherplatz");
        _dFolder = MenuBrowser.Info(grid2, "Ordner");

        var renameRow = UiTheme.HBox(8);
        _rename = new LineEdit { PlaceholderText = "Name der Welt", MaxLength = WorldNames.MaxLength, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rename.TextChanged += _ => UpdateRenameButton();
        _rename.TextSubmitted += _ => RenameSelected(_rename.Text);
        renameRow.AddChild(_rename);
        _renameButton = MenuBrowser.Small("Umbenennen", () => RenameSelected(_rename.Text), 140);
        renameRow.AddChild(_renameButton);
        dc.AddChild(renameRow);

        _message = UiTheme.Label("", 14, UiTheme.TextDim);
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _message.Visible = false;
        dc.AddChild(_message);

        var actions = UiTheme.HBox(10);
        _delete = MenuBrowser.Danger("Löschen");
        _delete.Pressed += AskDelete;
        actions.AddChild(_delete);
        actions.AddChild(MenuBrowser.Small("Ordner öffnen", OpenFolder));
        actions.AddChild(MenuBrowser.Small("Sicherungen", () => { if (_selected >= 0) BackupsRequested?.Invoke(_rows[_selected].Save); })); // 0.19
        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _play = MenuBrowser.Primary("Spielen");
        _play.Pressed += LoadSelected;
        actions.AddChild(_play);
        dc.AddChild(actions);

        // Confirmation overlay (whole screen, dims the menu).
        _confirm = new Control { Visible = false };
        _confirm.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_confirm);
        var cbox = UiTheme.CenteredPanel(_confirm, 520);
        cbox.AddChild(UiTheme.Label("Welt löschen?", 26, UiTheme.Text, bold: true));
        _confirmText = UiTheme.Label("", 16, UiTheme.TextDim);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        cbox.AddChild(UiDialogs.ScrollText(_confirmText)); // 0.38: long text scrolls, the buttons stay on screen
        var crow = UiTheme.HBox(12);
        crow.Alignment = BoxContainer.AlignmentMode.End;
        _confirmCancel = UiTheme.Button("Abbrechen", 150);
        _confirmCancel.Pressed += CloseConfirm;
        crow.AddChild(_confirmCancel);
        var yes = UiTheme.Button("Endgültig löschen", 210);
        yes.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Danger.Darkened(0.25f), 6));
        yes.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger, 6));
        yes.Pressed += ConfirmDelete;
        crow.AddChild(yes);
        cbox.AddChild(crow);

        ShowDetails();
    }

    // ---------------------------------------------------------------- public API

    public bool ConfirmOpen => _confirm.Visible;

    public void CloseConfirm()
    {
        _confirm.Visible = false;
        FocusSelected();
    }

    /// <summary>Called by the menu every frame while shown: frame rect in menu coordinates.</summary>
    public void Place(Rect2 rect) => MenuBrowser.Place(_frame, _body, _details, rect);

    /// <summary>Fills the list (newest first) and keeps the selected world if it is still there.</summary>
    public void Open(IReadOnlyList<SaveInfo> saves)
    {
        string keep = _selected >= 0 && _selected < _rows.Count ? _rows[_selected].Save.FolderPath : null;
        foreach (var (row, _, _) in _rows) row.QueueFree();
        _rows.Clear();
        _selected = -1;
        _empty.Visible = saves.Count == 0;
        _count.Text = saves.Count == 0 ? "" : saves.Count == 1 ? "1 Welt" : $"{saves.Count} Welten";
        for (int i = 0; i < saves.Count; i++) AddRow(saves[i], i);
        int sel = keep == null ? -1 : _rows.FindIndex(r => r.Save.FolderPath == keep);
        Select(sel >= 0 ? sel : saves.Count > 0 ? 0 : -1);
        _confirm.Visible = false;
        Visible = true;
    }

    /// <summary>Focuses the selected row (keyboard and controller start in the list).</summary>
    public void FocusSelected()
    {
        if (_selected >= 0 && _rows[_selected].Row.IsVisibleInTree()) _rows[_selected].Row.GrabFocus();
    }

    public void LoadSelected()
    {
        if (_selected < 0) return;
        if (_rows[_selected].Save.FormatProblem is { } problem) ShowMessage(problem, error: true); // 0.45: double click, Enter
        else LoadRequested?.Invoke(_rows[_selected].Save);
    }

    /// <summary>
    /// A focused text field swallows Esc before Main sees it: Esc in the rename field puts the
    /// old name back and returns to the list.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || !e.IsActionPressed("ui_cancel")) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit field && IsAncestorOf(field))
        {
            GetViewport().SetInputAsHandled();
            if (_selected >= 0) _rename.Text = _rows[_selected].Save.Meta.Name;
            UpdateRenameButton();
            FocusSelected();
        }
    }

    // Test hooks (tour step "menus").
    internal int RowCount => _rows.Count;
    internal int SelectedIndex => _selected;
    internal SaveInfo SelectedSave => _selected >= 0 ? _rows[_selected].Save : null;
    internal bool DetailsShown => _detailContent.Visible;
    internal string DetailName => _dName.Text;
    internal string DetailText => string.Join(" | ", new[] { _dLast, _dTime, _dDay, _dSeed, _dMap, _dSize, _dNeeds, _dCreated, _dVersion, _dDisk, _dFolder }.Select(l => l.Text));
    internal bool PlayEnabled => !_play.Disabled;
    internal bool ThumbnailReady => _thumb.Texture != null;
    internal string RowTitle(int i) => _rows[i].Title.Text;
    internal Rect2 FrameRect => _frame.GetGlobalRect();
    internal Rect2 DetailsRect => _details.GetGlobalRect();
    internal void SelectIndex(int i) => Select(i);
    internal void AskDeleteSelected() => AskDelete();
    internal string Message => _message.Visible ? _message.Text : "";

    // ---------------------------------------------------------------- list

    void AddRow(SaveInfo save, int index)
    {
        var c = save.Config;
        string title = TitleOf(save);
        string detail = save.Unreadable ?? (save.FormatProblem != null ? $"{Game.WorldFormat.Title} · " : "") + $"{Game.MapTypes.Label(Game.MapTypes.Parse(c.MapType))} · Seed {c.SeedText} · {UiTheme.Number(c.Width)} × {UiTheme.Number(c.Height)} · Spielzeit {MenuBrowser.PlayTime(save.Meta.PlayTimeSeconds)}";
        var row = MenuBrowser.Row(title, MenuBrowser.When(save.Meta.LastPlayedUtc), detail, out var titleLabel, out _);
        titleLabel.Raw();
        row.Name = "World_" + index;
        row.TooltipText = save.FolderName;
        row.FocusEntered += () => Select(index);
        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb)
            {
                Select(index);
                if (mb.DoubleClick) LoadSelected();
                row.AcceptEvent();
            }
            else if (e.IsActionPressed("ui_accept"))
            {
                Select(index);
                LoadSelected();
                row.AcceptEvent();
            }
        };
        _list.AddChild(row);
        _rows.Add((row, titleLabel, save));
    }

    /// <summary>0.49: a damaged world says so in the list.</summary>
    static string TitleOf(SaveInfo save) => save.Meta.Name + L.T(save.Unreadable != null ? " – beschädigt" : save.Recovered ? " – beschädigt, Sicherung vorhanden" : "");

    void Select(int index)
    {
        if (index >= _rows.Count) index = _rows.Count - 1;
        bool changed = index != _selected;
        _selected = index;
        for (int i = 0; i < _rows.Count; i++) MenuBrowser.Highlight(_rows[i].Row, i == index);
        if (changed) _message.Visible = false;
        ShowDetails();
    }

    void ShowDetails()
    {
        bool any = _selected >= 0;
        _detailContent.Visible = any;
        _noSelection.Visible = !any;
        _noSelection.Text = _rows.Count == 0 ? "Hier erscheinen Infos zur ausgewählten Welt." : "Wähle eine Welt aus, um Details zu sehen.";
        var problem = any ? _rows[_selected].Save.FormatProblem : null; // 0.45
        _play.Disabled = !any || problem != null;
        _play.TooltipText = problem ?? "";
        if (problem != null) ShowMessage(problem, error: true);
        else if (any && _rows[_selected].Save.Recovered)
            ShowMessage("Die Beschreibung dieser Welt ist beschädigt. „Spielen“ bietet dir die neueste lesbare Sicherung an.", error: true);
        _delete.Disabled = !any;
        if (!any) return;
        var s = _rows[_selected].Save;
        var c = s.Config;
        var m = s.Meta;
        _dName.Text = m.Name;
        _dName.TooltipText = m.Name;
        _dLast.Text = MenuBrowser.When(m.LastPlayedUtc);
        _dCreated.Text = MenuBrowser.When(m.CreatedUtc);
        _dTime.Text = MenuBrowser.PlayTime(m.PlayTimeSeconds);
        _dDay.Text = m.WorldHours is double h ? $"Tag {(int)(h / 24) + 1}, {(int)(h % 24):00}:{(int)(h * 60 % 60):00}" : "Tag 1";
        _dDay.Text += " · " + Game.SeasonRules.Name(Game.SeasonRules.SeasonAt(m.WorldHours ?? 8, c.SeasonDays ?? Game.SeasonRules.DefaultSeasonDays)); // 0.19
        _dSeed.Text = c.SeedText.Length > 0 && c.SeedText != c.Seed.ToString() ? $"{c.SeedText} ({c.Seed})" : c.Seed.ToString();
        _dSeed.TooltipText = _dSeed.Text;
        _dSize.Text = $"{UiTheme.Number(c.Width)} × {UiTheme.Number(c.Height)} m";
        _dMap.Text = Game.MapTypes.Label(Game.MapTypes.Parse(c.MapType)); // 0.40
        _dMap.TooltipText = Game.MapTypes.Description(Game.MapTypes.Parse(c.MapType));
        _dNeeds.Text = c.NeedsEnabled ? "an" : "aus";
        bool sameVersion = m.GameVersion == SaveSystem.GameVersion();
        _dVersion.Text = sameVersion || problem != null ? m.GameVersion : $"{m.GameVersion} (wird beim Speichern {SaveSystem.GameVersion()})";
        _dVersion.TooltipText = _dVersion.Text;
        _dDisk.Text = WorldNames.FormatBytes(WorldNames.FolderBytes(s.FolderPath));
        _dFolder.Text = s.FolderName;
        _dFolder.TooltipText = s.FolderPath;
        _rename.Text = m.Name;
        _rename.Editable = s.Unreadable == null && !s.Recovered; // 0.49: a damaged world is restored first, not rewritten
        UpdateRenameButton();
        if (s.Unreadable == null) ShowThumbnail(s);
        else
        {
            // Nothing below the name is known for sure.
            foreach (var l in new[] { _dTime, _dDay, _dSeed, _dSize, _dMap, _dNeeds, _dCreated, _dVersion }) l.Text = "unbekannt";
            _thumbCts?.Cancel();
            _thumb.Texture = null;
            _thumbHint.Text = "keine Karte";
            _thumbHint.Visible = true;
        }
    }

    async void ShowThumbnail(SaveInfo s)
    {
        _thumbCts?.Cancel();
        string key = s.FolderPath;
        if (_thumbs.TryGetValue(key, out var cached))
        {
            _thumb.Texture = cached;
            _thumbHint.Visible = false;
            return;
        }
        _thumb.Texture = null;
        _thumbHint.Text = "Karte …";
        _thumbHint.Visible = true;
        var cts = _thumbCts = new CancellationTokenSource();
        var tex = await WorldThumbnail.RenderAsync(s, cts.Token);
        if (!IsInstanceValid(this) || cts.IsCancellationRequested) return;
        if (tex == null)
        {
            _thumbHint.Text = "keine Karte";
            return;
        }
        _thumbs[key] = tex;
        if (SelectedSave?.FolderPath != key) return;
        _thumb.Texture = tex;
        _thumbHint.Visible = false;
    }

    void UpdateRenameButton()
    {
        if (_selected < 0)
        {
            _renameButton.Disabled = true;
            return;
        }
        string clean = WorldNames.Clean(_rename.Text);
        _renameButton.Disabled = !_rename.Editable || clean.Length == 0 || clean == _rows[_selected].Save.Meta.Name;
    }

    /// <summary>"Umbenennen": new display name in metadata.json. Returns "" or the reason it failed (also shown).</summary>
    internal string RenameSelected(string name)
    {
        if (_selected < 0) return "Keine Welt ausgewählt.";
        var (row, title, save) = _rows[_selected];
        string old = save.Meta.Name;
        if (WorldNames.Clean(name) == old)
        {
            FocusSelected();
            return "";
        }
        string problem = SaveSystem.RenameWorld(save, name);
        if (problem.Length > 0)
        {
            ShowMessage(problem, error: true);
            return problem;
        }
        title.Text = TitleOf(save);
        ShowDetails();
        ShowMessage($"Umbenannt: „{old}“ → „{save.Meta.Name}“.", error: false);
        WorldRenamed?.Invoke(save);
        FocusSelected();
        return "";
    }

    void ShowMessage(string text, bool error)
    {
        _message.Text = text;
        _message.AddThemeColorOverride("font_color", error ? UiTheme.Danger.Lightened(0.2f) : UiTheme.Positive);
        _message.Visible = true;
    }

    void OpenFolder()
    {
        if (_selected >= 0) OS.ShellOpen(_rows[_selected].Save.FolderPath);
    }

    void AskDelete()
    {
        if (_selected < 0) return;
        var s = _rows[_selected].Save;
        _confirmText.Text = $"„{s.Meta.Name}“ ({s.FolderName}) wird mit allen Spielständen und Sicherungen von der Festplatte entfernt. Das lässt sich nicht rückgängig machen.";
        _confirm.Visible = true;
        _confirmCancel.GrabFocus(); // Enter does not delete by accident
    }

    internal void ConfirmDelete()
    {
        _confirm.Visible = false;
        if (_selected < 0) return;
        var save = _rows[_selected].Save;
        _thumbs.Remove(save.FolderPath);
        DeleteRequested?.Invoke(save);
    }

    public override void _ExitTree() => _thumbCts?.Cancel();
}
