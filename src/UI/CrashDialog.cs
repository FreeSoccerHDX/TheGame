using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.39: shown over the main menu when an earlier run of the game ended unexpectedly (CrashLog.CheckEarlier): what is known
/// about it, the report file, and "Ordner öffnen", "Bericht kopieren", "Schließen" (also Esc). Nothing is sent anywhere.
/// </summary>
public partial class CrashDialog : Control
{
    readonly Label _what, _report, _note;

    public event Action Closed;

    public bool IsOpen => Visible;
    public CrashReport Shown { get; private set; }
    public Button FolderButton { get; }
    public Button CopyButton { get; }
    public Button CloseButton { get; }
    /// <summary>0.49: "Fehler melden": copies the report without personal data and opens the form on GitHub.</summary>
    public Button ReportButton { get; }
    /// <summary>0.42: "X11 verwenden" after a crash of the Wayland display (Linux).</summary>
    public Button X11Button { get; }
    public PanelContainer Panel { get; }

    /// <summary>Opens a folder in the file manager (tests replace it).</summary>
    public Action<string> OpenFolder { get; set; } = dir =>
    {
        if (!string.IsNullOrEmpty(dir)) OS.ShellOpen(dir);
    };

    /// <summary>0.49: opens the issue form in the browser (tests replace it).</summary>
    public Action<string> OpenPage { get; set; } = url => OS.ShellOpen(url);

    /// <summary>Puts the report on the clipboard (tests replace it).</summary>
    public Action<string> CopyText { get; set; } = DisplayServer.ClipboardSet;

    public CrashDialog()
    {
        Name = "CrashDialog";
        Visible = false;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var dim = new ColorRect { Color = new Color(0f, 0.02f, 0.04f, 0.68f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        Panel = new PanelContainer { CustomMinimumSize = new Vector2(820, 0), MouseFilter = MouseFilterEnum.Stop };
        Panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 18, 0.45f));
        center.AddChild(Panel);
        var margin = UiTheme.Margin(32, 26, 32, 26);
        Panel.AddChild(margin);
        var box = UiTheme.VBox(12);
        margin.AddChild(box);

        var title = UiTheme.Label(CrashRules.DialogTitle, 24, UiTheme.Text, bold: true);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(title);
        _what = UiTheme.Label("", 16, UiTheme.Text);
        box.AddChild(UiDialogs.ScrollText(_what, 0.3f));
        _report = UiTheme.Label("", 15, UiTheme.TextDim);
        box.AddChild(UiDialogs.ScrollText(_report, 0.3f));
        box.AddChild(UiTheme.Spacer(4));
        var buttons = UiTheme.HBox(12);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        box.AddChild(buttons);
        _note = UiTheme.Label("", 15, UiTheme.Positive);
        _note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _note.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        buttons.AddChild(_note);
        FolderButton = UiTheme.Button("Ordner öffnen", 160);
        FolderButton.Pressed += () => OpenFolder?.Invoke(System.IO.Path.GetDirectoryName(Shown?.Path));
        buttons.AddChild(FolderButton);
        X11Button = UiTheme.Button("X11 verwenden", 170);
        X11Button.TooltipText = "Beim nächsten Start den Anzeige-Treiber X11 statt Wayland nehmen (änderbar unter Optionen → Grafik).";
        X11Button.Pressed += () =>
        {
            string error = DisplayDriver.Choose(true);
            _note.Text = error ?? "Nächster Start mit X11";
            X11Button.Disabled = error == null;
        };
        buttons.AddChild(X11Button);
        CopyButton = UiTheme.Button("Bericht kopieren", 180);
        CopyButton.Pressed += () =>
        {
            if (Shown == null) return;
            CopyText?.Invoke(Shown.Text);
            _note.Text = "Kopiert";
        };
        buttons.AddChild(CopyButton);
        ReportButton = UiTheme.Button("Fehler melden", 170);
        ReportButton.TooltipText = "Kopiert den Bericht und öffnet das Formular auf GitHub im Browser. Dort fügst du ihn mit Strg+V ein.";
        ReportButton.Pressed += () =>
        {
            if (Shown == null) return;
            CopyText?.Invoke(CrashLog.ForPublic(Shown.Text));
            OpenPage?.Invoke(BugReport.IssueUrl);
            _note.Text = BugReport.CopiedNote;
        };
        buttons.AddChild(ReportButton);
        CloseButton = UiTheme.Button("Schließen", 140);
        CloseButton.Pressed += Close;
        buttons.AddChild(CloseButton);
    }

    public void Open(CrashReport report, int count = 1)
    {
        Shown = report;
        string world = string.IsNullOrEmpty(report.World) ? "" : $" in der Welt „{report.World}“";
        _what.Text = $"{report.LocalTime.ToString("dd.MM.yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture)} Uhr{world}\nUrsache: {report.Cause}"
                     + (string.IsNullOrEmpty(report.Hint) ? "" : $"\n{report.Hint}")
                     + (count > 1 ? $"\nEs gab {count} Abstürze, das ist der neueste." : "");
        X11Button.Visible = report.OfferX11;
        X11Button.Disabled = false;
        _report.Text = $"Der Bericht liegt auf deinem PC: {System.IO.Path.GetFileName(report.Path)}\n"
                       + "Das Spiel verschickt ihn nicht. „Fehler melden“ kopiert ihn und öffnet das Formular auf GitHub; dort fügst du ihn ein.";
        _note.Text = "";
        Visible = true;
        CloseButton.GrabFocus();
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
