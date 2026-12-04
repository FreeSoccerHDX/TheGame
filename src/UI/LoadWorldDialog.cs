using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.UI;

/// <summary>List of saves with load and delete (with confirmation).</summary>
public partial class LoadWorldDialog : Control
{
    public event Action<SaveInfo> LoadRequested;
    public event Action<SaveInfo> DeleteRequested;
    public event Action BackRequested;

    readonly VBoxContainer _list;
    readonly Label _empty;
    readonly Button _load;
    readonly Button _delete;
    readonly Control _confirm;
    readonly Label _confirmText;
    readonly List<(PanelContainer Row, SaveInfo Save)> _rows = new();
    int _selected = -1;

    static readonly StyleBoxFlat RowNormal = UiTheme.Box(new Color(0.10f, 0.17f, 0.22f), 6, new Color(1, 1, 1, 0.05f), 1, 16, 10);
    static readonly StyleBoxFlat RowSelected = UiTheme.Box(new Color(0.14f, 0.29f, 0.38f), 6, UiTheme.AccentHover, 2, 16, 10);

    public LoadWorldDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 720);
        box.AddChild(UiTheme.Label("Welt laden", 30, UiTheme.Text, bold: true));

        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 380),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        box.AddChild(scroll);
        _list = UiTheme.VBox(8);
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_list);

        _empty = UiTheme.Label("Noch keine Welten gespeichert. Erstelle im Hauptmenü eine neue Welt.", 16, UiTheme.TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _list.AddChild(_empty);

        var buttons = UiTheme.HBox(12);
        _delete = UiTheme.Button("Löschen", 140);
        _delete.AddThemeColorOverride("font_color", UiTheme.Danger.Lightened(0.25f));
        _delete.Pressed += AskDelete;
        buttons.AddChild(_delete);
        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var back = UiTheme.Button("Zurück", 140);
        back.Pressed += () => BackRequested?.Invoke();
        buttons.AddChild(back);
        _load = UiTheme.Button("Laden", 200);
        _load.Pressed += LoadSelected;
        buttons.AddChild(_load);
        box.AddChild(buttons);

        // Confirmation overlay (kept inside this control so it shares the theme).
        _confirm = new Control { Visible = false };
        _confirm.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_confirm);
        var cbox = UiTheme.CenteredPanel(_confirm, 520);
        cbox.AddChild(UiTheme.Label("Welt löschen?", 26, UiTheme.Text, bold: true));
        _confirmText = UiTheme.Label("", 16, UiTheme.TextDim);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        cbox.AddChild(_confirmText);
        var crow = UiTheme.HBox(12);
        crow.Alignment = BoxContainer.AlignmentMode.End;
        var cancel = UiTheme.Button("Abbrechen", 150);
        cancel.Pressed += () => _confirm.Visible = false;
        crow.AddChild(cancel);
        var yes = UiTheme.Button("Endgültig löschen", 210);
        yes.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Danger.Darkened(0.25f), 6));
        yes.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger, 6));
        yes.Pressed += ConfirmDelete;
        crow.AddChild(yes);
        cbox.AddChild(crow);
    }

    public bool ConfirmOpen => _confirm.Visible;

    public void CloseConfirm() => _confirm.Visible = false;

    public void Open(IReadOnlyList<SaveInfo> saves)
    {
        foreach (var (row, _) in _rows) row.QueueFree();
        _rows.Clear();
        _selected = -1;
        _empty.Visible = saves.Count == 0;
        for (int i = 0; i < saves.Count; i++) AddRow(saves[i], i);
        Select(saves.Count > 0 ? 0 : -1);
        _confirm.Visible = false;
        Visible = true;
        if (saves.Count > 0) _load.GrabFocus();
    }

    void AddRow(SaveInfo save, int index)
    {
        var row = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand };
        row.AddThemeStyleboxOverride("panel", RowNormal);
        var v = UiTheme.VBox(2);
        v.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(v);

        var title = UiTheme.Label(save.Meta.Name + (save.Recovered ? "  (aus Backup wiederhergestellt)" : ""), 20, UiTheme.Text, bold: true);
        title.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(title);
        var c = save.Config;
        var played = TimeSpan.FromSeconds(save.Meta.PlayTimeSeconds);
        string detail = $"Seed {c.SeedText} · {UiTheme.Number(c.Width)} × {UiTheme.Number(c.Height)} · " +
                        $"zuletzt {save.Meta.LastPlayedUtc.ToLocalTime():dd.MM.yyyy HH:mm} · Spielzeit {(int)played.TotalHours}:{played.Minutes:00} h · {save.FolderName}";
        var sub = UiTheme.Label(detail, 14, UiTheme.TextDim);
        sub.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(sub);

        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                Select(index);
                if (mb.DoubleClick) LoadSelected();
            }
        };
        _list.AddChild(row);
        _rows.Add((row, save));
    }

    void Select(int index)
    {
        _selected = index;
        for (int i = 0; i < _rows.Count; i++)
            _rows[i].Row.AddThemeStyleboxOverride("panel", i == index ? RowSelected : RowNormal);
        _load.Disabled = index < 0;
        _delete.Disabled = index < 0;
    }

    public void LoadSelected()
    {
        if (_selected >= 0) LoadRequested?.Invoke(_rows[_selected].Save);
    }

    void AskDelete()
    {
        if (_selected < 0) return;
        var s = _rows[_selected].Save;
        _confirmText.Text = $"„{s.Meta.Name}“ ({s.FolderName}) wird mit allen Spielständen und Backups von der Festplatte entfernt. Das lässt sich nicht rückgängig machen.";
        _confirm.Visible = true;
    }

    void ConfirmDelete()
    {
        _confirm.Visible = false;
        if (_selected >= 0) DeleteRequested?.Invoke(_rows[_selected].Save);
    }
}
