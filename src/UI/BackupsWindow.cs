using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.19 (roadmap stage 48): "Sicherungen" of a world (from the world details of the Einzelspieler page):
/// every backup with time, kind, game version and size; "Wiederherstellen" asks first and backs the
/// current state up before it copies the backup back (WorldBackups.Restore); "Jetzt sichern" makes a
/// manual backup. The same overlay also asks what to do when a world to be loaded has unreadable files
/// ("Spielstand beschädigt": newest backup, load anyway, cancel).
/// </summary>
public partial class BackupsWindow : Control
{
    /// <summary>A backup was restored into the world folder (the world list reads it again).</summary>
    public event Action<SaveInfo> Restored;
    /// <summary>Damaged save: load the world from this backup (Main restores it first).</summary>
    public event Action<SaveInfo, BackupInfo> LoadBackupRequested;
    /// <summary>Damaged save: load it as it is.</summary>
    public event Action<SaveInfo> LoadAnywayRequested;
    public event Action Closed;

    readonly Control _listPage;
    readonly Label _title;
    readonly Label _subtitle;
    readonly VBoxContainer _rows;
    readonly Label _empty;
    readonly Label _message;
    readonly Button _close;

    readonly Control _confirm;
    readonly Label _confirmText;
    readonly Button _confirmCancel;

    readonly Control _corrupt;
    readonly Label _corruptText;
    readonly Button _corruptBackup;
    readonly Button _corruptCancel;
    readonly Button _corruptAnyway;

    SaveInfo _save;
    List<BackupInfo> _backups = new();
    int _pending = -1;
    BackupInfo _corruptNewest;

    public BackupsWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        // ---- list
        _listPage = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _listPage.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_listPage);
        var box = UiTheme.CenteredPanel(_listPage, 780, 12);
        _title = UiTheme.Label("Sicherungen", 26, UiTheme.Text, bold: true);
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(_title);
        _subtitle = UiTheme.Label("", 15, UiTheme.TextDim);
        _subtitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_subtitle);

        var head = UiTheme.HBox(10);
        foreach (var (text, w) in new[] { ("Zeitpunkt", 190f), ("Art", 190f), ("Version", 90f), ("Größe", 90f) })
        {
            var l = UiTheme.Label(text, 14, UiTheme.TextDim, bold: true);
            l.CustomMinimumSize = new Vector2(w, 0);
            head.AddChild(l);
        }
        box.AddChild(head);

        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 300), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        box.AddChild(scroll);
        var inner = UiTheme.VBox(4);
        inner.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(inner);
        _rows = UiTheme.VBox(4);
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        inner.AddChild(_rows);
        _empty = UiTheme.Label("Noch keine Sicherung. Sicherungen entstehen automatisch beim Spielen (Optionen → Spiel) und beim Verlassen der Welt.", 15, UiTheme.TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        inner.AddChild(_empty);

        _message = UiTheme.Label("", 15, UiTheme.Positive);
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _message.Visible = false;
        box.AddChild(_message);

        var actions = UiTheme.HBox(10);
        actions.AddChild(MenuBrowser.Small("Jetzt sichern", BackupNow, 170));
        actions.AddChild(MenuBrowser.Small("Ordner öffnen", () => { if (_save != null) OS.ShellOpen(WorldBackups.BackupFolder(_save.FolderPath)); }));
        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _close = MenuBrowser.Primary("Schließen", 150);
        _close.Pressed += Close;
        actions.AddChild(_close);
        box.AddChild(actions);

        // ---- restore confirmation
        _confirm = new Control { Visible = false };
        _confirm.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_confirm);
        var cbox = UiTheme.CenteredPanel(_confirm, 560);
        cbox.AddChild(UiTheme.Label("Sicherung wiederherstellen?", 24, UiTheme.Text, bold: true));
        _confirmText = UiTheme.Label("", 16, UiTheme.TextDim);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        cbox.AddChild(UiDialogs.ScrollText(_confirmText)); // 0.38: long text scrolls, the buttons stay on screen
        var crow = UiTheme.HBox(12);
        crow.Alignment = BoxContainer.AlignmentMode.End;
        _confirmCancel = UiTheme.Button("Abbrechen", 150);
        _confirmCancel.Pressed += () => { _confirm.Visible = false; _pending = -1; };
        crow.AddChild(_confirmCancel);
        var yes = MenuBrowser.Primary("Wiederherstellen", 210);
        yes.Pressed += ConfirmRestore;
        crow.AddChild(yes);
        cbox.AddChild(crow);

        // ---- damaged save
        _corrupt = new Control { Visible = false };
        _corrupt.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_corrupt);
        var kbox = UiTheme.CenteredPanel(_corrupt, 620);
        kbox.AddChild(UiTheme.Label("Spielstand beschädigt", 26, UiTheme.Warning, bold: true));
        _corruptText = UiTheme.Label("", 16, UiTheme.TextDim);
        _corruptText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        kbox.AddChild(UiDialogs.ScrollText(_corruptText)); // 0.38
        var krow = UiTheme.HBox(10);
        krow.Alignment = BoxContainer.AlignmentMode.End;
        _corruptCancel = UiTheme.Button("Abbrechen", 140);
        _corruptCancel.Pressed += Close;
        krow.AddChild(_corruptCancel);
        var anyway = UiTheme.Button("Trotzdem laden", 180);
        anyway.TooltipText = "Unlesbare Teile werden übersprungen (z. B. fehlen dann Gebäude).";
        anyway.Pressed += () =>
        {
            var s = _save;
            Close();
            LoadAnywayRequested?.Invoke(s);
        };
        krow.AddChild(anyway);
        _corruptAnyway = anyway;
        _corruptBackup = MenuBrowser.Primary("Neueste Sicherung laden", 250);
        _corruptBackup.Pressed += () =>
        {
            var (s, b) = (_save, _corruptNewest);
            Close();
            if (b != null) LoadBackupRequested?.Invoke(s, b);
        };
        krow.AddChild(_corruptBackup);
        kbox.AddChild(krow);
    }

    public bool IsOpen => Visible;
    internal bool ConfirmOpen => _confirm.Visible;
    internal bool CorruptOpen => Visible && _corrupt.Visible;
    internal int RowCount => _backups.Count;
    internal string RowText(int i) => i >= 0 && i < _backups.Count ? Describe(_backups[i]) : "";
    internal string Message => _message.Visible ? _message.Text : "";
    internal string CorruptText => _corruptText.Text;
    /// <summary>0.38 tests: the scrolling text of the damaged-save dialog and its "Abbrechen" button.</summary>
    internal BoundedScroll CorruptScroll => _corruptText.GetParent() as BoundedScroll;
    internal Button CorruptCancelButton => _corruptCancel;
    internal void AskRestoreIndex(int i) => AskRestore(i);
    internal void ChooseNewestBackup() => _corruptBackup.EmitSignal(BaseButton.SignalName.Pressed);

    /// <summary>Shows the backups of <paramref name="save"/>.</summary>
    public void OpenList(SaveInfo save)
    {
        _save = save;
        _listPage.Visible = true;
        _corrupt.Visible = false;
        _confirm.Visible = false;
        _message.Visible = false;
        _title.Text = $"Sicherungen – {save.Meta.Name}";
        Refresh();
        Visible = true;
        _close.GrabFocus();
    }

    /// <summary>A world to be loaded has unreadable files: offer its newest healthy backup (null = none).</summary>
    public void OpenCorrupt(SaveInfo save, IReadOnlyList<string> problems, BackupInfo newest)
    {
        _save = save;
        _corruptNewest = newest;
        _listPage.Visible = false;
        _confirm.Visible = false;
        var shown = problems.Take(4).Select(p => "• " + p).ToList();
        if (problems.Count > 4) shown.Add($"• … und {problems.Count - 4} weitere");
        _corruptAnyway.Visible = !save.Recovered || newest == null; // 0.49: without the world's description only the backup is whole
        _corruptText.Text = $"Einige Dateien von „{save.Meta.Name}“ lassen sich nicht lesen:\n{string.Join("\n", shown)}\n\n"
            + (newest != null
                ? $"Neueste lesbare Sicherung: {WhenExact(newest.CreatedUtc)} ({newest.ReasonText}). Der beschädigte Stand wird vorher selbst gesichert."
                : "Es gibt keine lesbare Sicherung. „Trotzdem laden“ überspringt die unlesbaren Teile.");
        _corruptBackup.Visible = newest != null;
        _corrupt.Visible = true;
        Visible = true;
        (newest != null ? _corruptBackup : _corruptCancel).GrabFocus();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        _confirm.Visible = false;
        _corrupt.Visible = false;
        _pending = -1;
        Closed?.Invoke();
    }

    /// <summary>Esc: closes the confirmation first, then the window. False if nothing was open.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        if (_confirm.Visible)
        {
            _confirm.Visible = false;
            _pending = -1;
        }
        else Close();
        return true;
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        HandleCancel();
        GetViewport().SetInputAsHandled();
    }

    void Refresh()
    {
        foreach (var c in _rows.GetChildren()) c.QueueFree();
        _backups = _save == null ? new List<BackupInfo>() : WorldBackups.List(_save.FolderPath);
        _empty.Visible = _backups.Count == 0;
        _subtitle.Text = (_backups.Count == 1 ? "1 Sicherung im Ordner backups der Welt. " : $"{_backups.Count} Sicherungen im Ordner backups der Welt. ")
            + (GameSettings.Current.BackupMinutes > 0
                ? $"Automatische Sicherungen entstehen alle {GameSettings.Current.BackupMinutes} Minuten, die neuesten {GameSettings.Current.BackupsKept} bleiben. "
                : "Automatische Sicherungen entstehen nur beim Verlassen der Welt. ")
            + $"Zwischenstände sind die letzten {WorldBackups.RollingKept} gespeicherten Stände.";
        for (int i = 0; i < _backups.Count; i++)
        {
            var b = _backups[i];
            int index = i;
            var row = new PanelContainer();
            row.AddThemeStyleboxOverride("panel", MenuBrowser.RowNormal);
            var h = UiTheme.HBox(10);
            row.AddChild(h);
            void Cell(string text, float w, Color c)
            {
                var l = UiTheme.Label(text, 16, c);
                l.CustomMinimumSize = new Vector2(w, 0);
                l.VerticalAlignment = VerticalAlignment.Center;
                l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                h.AddChild(l);
            }
            Cell(WhenExact(b.CreatedUtc), 180, UiTheme.Text);
            Cell(b.ReasonText, 190, UiTheme.TextDim);
            bool older = WorldBackups.IsOlder(b.GameVersion, SaveSystem.GameVersion());
            Cell(string.IsNullOrEmpty(b.GameVersion) ? "–" : b.GameVersion, 90, older ? UiTheme.Warning : UiTheme.TextDim);
            Cell(WorldNames.FormatBytes(b.Bytes), 90, UiTheme.TextDim);
            h.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            var restore = UiTheme.Button("Wiederherstellen", 0, 34, 15);
            restore.Pressed += () => AskRestore(index);
            h.AddChild(restore);
            row.TooltipText = b.FileName;
            _rows.AddChild(row);
        }
    }

    /// <summary>Like MenuBrowser.When, with seconds (several backups a minute are possible).</summary>
    static string WhenExact(DateTime utc)
    {
        var t = utc.ToLocalTime();
        var today = DateTime.Now.Date;
        if (t.Date == today) return $"heute {t:HH:mm:ss}";
        if (t.Date == today.AddDays(-1)) return $"gestern {t:HH:mm:ss}";
        return $"{t:dd.MM.yyyy HH:mm}";
    }

    static string Describe(BackupInfo b) => $"{WhenExact(b.CreatedUtc)} · {b.ReasonText} · {b.GameVersion} · {WorldNames.FormatBytes(b.Bytes)}";

    void AskRestore(int index)
    {
        if (_save == null || index < 0 || index >= _backups.Count) return;
        _pending = index;
        var b = _backups[index];
        _confirmText.Text = $"„{_save.Meta.Name}“ wird auf die Sicherung „{WhenExact(b.CreatedUtc)} · {b.ReasonText}“ (Version {b.GameVersion}) zurückgesetzt. "
            + "Der aktuelle Stand wird vorher als Sicherung „Vor Wiederherstellung“ abgelegt – so lässt sich das rückgängig machen.";
        _confirm.Visible = true;
        _confirmCancel.GrabFocus(); // Enter does not restore by accident
    }

    internal void ConfirmRestore()
    {
        _confirm.Visible = false;
        if (_save == null || _pending < 0 || _pending >= _backups.Count) return;
        var b = _backups[_pending];
        _pending = -1;
        try
        {
            SaveSystem.WaitForWrites("restore"); // 0.20: a save or backup of the world may still be written
            WorldBackups.Restore(_save.FolderPath, b.Path, GameSettings.Current.BackupsKept);
            GD.Print($"[backup] restored {_save.FolderName} from {b.FileName}");
            ShowMessage($"Wiederhergestellt: Sicherung {WhenExact(b.CreatedUtc)}. Der vorherige Stand liegt als Sicherung „Vor Wiederherstellung“ bereit.", false);
            Refresh();
            Restored?.Invoke(_save);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[backup] restore of {b.FileName} failed: {e.Message}");
            ShowMessage("Wiederherstellen fehlgeschlagen: " + e.Message, true);
        }
    }

    /// <summary>"Jetzt sichern" (manual backup of the saved state on disk).</summary>
    void BackupNow()
    {
        if (_save == null) return;
        try
        {
            SaveSystem.WaitForWrites("backup"); // 0.20
            var (b, _) = WorldBackups.Create(_save.FolderPath, WorldBackups.Manual, GameSettings.Current.BackupsKept);
            GD.Print($"[backup] manual {b.FileName} ({b.Bytes} bytes)");
            ShowMessage($"Sicherung angelegt ({WorldNames.FormatBytes(b.Bytes)}).", false);
            Refresh();
        }
        catch (Exception e)
        {
            ShowMessage("Sichern fehlgeschlagen: " + e.Message, true);
        }
    }

    void ShowMessage(string text, bool error)
    {
        _message.Text = text;
        _message.AddThemeColorOverride("font_color", error ? UiTheme.Danger.Lightened(0.2f) : UiTheme.Positive);
        _message.Visible = true;
    }
}
