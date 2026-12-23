using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49 pause menu → "Fehler melden": shows the text about the running game, copies it and opens the form on GitHub in the
/// browser. Nothing is sent by the game; the player sees what he pastes and that the page is public.
/// </summary>
public partial class BugReportDialog49 : Control
{
    readonly RichTextLabel _text;
    readonly Label _note;

    public event Action Closed;
    public Button CopyButton { get; }
    public Button CloseButton { get; }
    /// <summary>The shown report.</summary>
    public string ReportText { get; private set; } = "";
    /// <summary>Clipboard and browser (tests replace them).</summary>
    public Action<string> CopyText { get; set; } = DisplayServer.ClipboardSet;
    public Action<string> OpenPage { get; set; } = url => OS.ShellOpen(url);

    public BugReportDialog49()
    {
        Name = "BugReport";
        Visible = false;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 760, 12);
        box.AddChild(UiTheme.Label("Fehler melden", 30, UiTheme.Text, bold: true));
        var how = UiTheme.Label("Der Knopf unten kopiert diesen Bericht und öffnet im Browser das Formular auf GitHub. Beschreibe dort kurz, was passiert ist, "
            + "und füge den Bericht mit Strg+V ein. Du brauchst dafür ein GitHub-Konto. Das Formular ist öffentlich; das Spiel selbst verschickt nichts.", 16, UiTheme.Text);
        how.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(how);
        _text = new RichTextLabel { BbcodeEnabled = false, ScrollActive = true, SelectionEnabled = true, CustomMinimumSize = new Vector2(0, 260), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _text.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.9f), 6, new Color(1, 1, 1, 0.07f), 1, 16, 12));
        _text.AddThemeFontSizeOverride("normal_font_size", 14);
        _text.AddThemeColorOverride("default_color", UiTheme.TextDim);
        box.AddChild(_text);
        var row = UiTheme.HBox(12);
        box.AddChild(row);
        _note = UiTheme.Label("", 15, UiTheme.Positive);
        _note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _note.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(_note);
        CloseButton = UiTheme.Button("Zurück", 140);
        CloseButton.Pressed += Close;
        row.AddChild(CloseButton);
        CopyButton = UiTheme.Button("Kopieren und Formular öffnen", 300);
        CopyButton.Pressed += () =>
        {
            CopyText?.Invoke(ReportText);
            OpenPage?.Invoke(BugReport.IssueUrl);
            _note.Text = BugReport.CopiedNote;
        };
        row.AddChild(CopyButton);
    }

    public void Open(string report)
    {
        ReportText = report ?? "";
        _text.Text = ReportText;
        _note.Text = "";
        Visible = true;
        CopyButton.GrabFocus();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    /// <summary>Esc. False if the dialog was not open.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        Close();
        return true;
    }
}
