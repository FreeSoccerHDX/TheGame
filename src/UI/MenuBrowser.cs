using System;
using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// Shared look of the two list pages of the main menu (0.13): the world list (Einzelspieler,
/// <see cref="LoadWorldDialog"/>) and the server list (Mehrspieler, <see cref="MultiplayerDialog"/>).
/// Both draw one framed panel in the centre/right of the screen, next to the menu buttons on the
/// left (placed by <see cref="MainMenu"/>): the list on top (full width, so names and details
/// stay readable) and the details card of the selected entry below it.
/// </summary>
public static class MenuBrowser
{
    public static readonly StyleBoxFlat RowNormal = UiTheme.Box(new Color(0.10f, 0.17f, 0.22f, 0.92f), 6, new Color(1, 1, 1, 0.05f), 1, 14, 9);
    public static readonly StyleBoxFlat RowSelected = UiTheme.Box(new Color(0.14f, 0.29f, 0.38f), 6, UiTheme.AccentHover, 2, 14, 9);
    static readonly StyleBoxFlat FrameBox = UiTheme.Box(new Color(0.045f, 0.09f, 0.12f, 0.93f), 10, new Color(1, 1, 1, 0.07f), 1, 22, 18);
    static readonly StyleBoxFlat ListBox = UiTheme.Box(new Color(0.03f, 0.065f, 0.09f, 0.6f), 8, new Color(1, 1, 1, 0.05f), 1, 8, 8);
    static readonly StyleBoxFlat DetailsBox = UiTheme.Box(new Color(0.075f, 0.135f, 0.175f, 0.95f), 8, new Color(1, 1, 1, 0.07f), 1, 18, 16);

    /// <summary>The outer frame (placed with <see cref="Place"/>) and its content column.</summary>
    public static PanelContainer Frame(Control owner, out VBoxContainer content)
    {
        var frame = new PanelContainer { Name = "Frame", MouseFilter = Control.MouseFilterEnum.Stop };
        frame.AddThemeStyleboxOverride("panel", FrameBox);
        owner.AddChild(frame);
        content = UiTheme.VBox(12);
        frame.AddChild(content);
        return frame;
    }

    /// <summary>Header line: title on the left, a quiet note (e.g. the count) on the right.</summary>
    public static Label Header(VBoxContainer content, string title, out HBoxContainer row)
    {
        row = UiTheme.HBox(12);
        var t = UiTheme.Label(title, 26, UiTheme.Text, bold: true);
        t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(t);
        var note = UiTheme.Label("", 15, UiTheme.TextDim);
        note.VerticalAlignment = VerticalAlignment.Center;
        note.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(note);
        content.AddChild(row);
        return note;
    }

    /// <summary>List (scrolling, framed) above the details card.</summary>
    public static BoxContainer Body(VBoxContainer content, out VBoxContainer list, out Label empty, string emptyText, out PanelContainer details, out VBoxContainer detailsBox)
    {
        var body = new BoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, Vertical = true };
        body.AddThemeConstantOverride("separation", 16);
        content.AddChild(body);

        var listFrame = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        listFrame.AddThemeStyleboxOverride("panel", ListBox);
        body.AddChild(listFrame);
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
            CustomMinimumSize = new Vector2(0, 120),
        };
        listFrame.AddChild(scroll);
        list = UiTheme.VBox(6);
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(list);
        empty = UiTheme.Label(emptyText, 17, UiTheme.TextDim);
        empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        empty.CustomMinimumSize = new Vector2(0, 110);
        list.AddChild(empty);

        details = new PanelContainer();
        details.AddThemeStyleboxOverride("panel", DetailsBox);
        body.AddChild(details);
        detailsBox = UiTheme.VBox(10);
        details.AddChild(detailsBox);
        return body;
    }

    /// <summary>Puts the frame at <paramref name="rect"/> (menu coordinates).</summary>
    public static void Place(PanelContainer frame, BoxContainer body, PanelContainer details, Rect2 rect)
    {
        frame.Position = rect.Position;
        frame.Size = rect.Size;
        details.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        details.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
    }

    /// <summary>A focusable list row with a bold title line (title + right note) and a dim detail line.</summary>
    public static PanelContainer Row(string title, string note, string detail, out Label titleLabel, out Label detailLabel)
    {
        var row = new PanelContainer
        {
            FocusMode = Control.FocusModeEnum.All,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        row.AddThemeStyleboxOverride("panel", RowNormal);
        var v = UiTheme.VBox(2);
        v.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(v);
        var top = UiTheme.HBox(10);
        top.MouseFilter = Control.MouseFilterEnum.Ignore;
        v.AddChild(top);
        titleLabel = UiTheme.Label(title, 19, UiTheme.Text, bold: true);
        titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        titleLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        titleLabel.ClipText = true;
        titleLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
        top.AddChild(titleLabel);
        var n = UiTheme.Label(note, 14, UiTheme.TextDim);
        n.Name = "NoteLabel";
        n.MouseFilter = Control.MouseFilterEnum.Ignore;
        n.VerticalAlignment = VerticalAlignment.Center;
        top.AddChild(n);
        detailLabel = UiTheme.Label(detail, 14, UiTheme.TextDim);
        detailLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        detailLabel.ClipText = true;
        detailLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
        v.AddChild(detailLabel);
        return row;
    }

    public static void Highlight(PanelContainer row, bool selected) =>
        row.AddThemeStyleboxOverride("panel", selected ? RowSelected : RowNormal);

    /// <summary>Two-column grid of "label  value" lines.</summary>
    public static GridContainer InfoGrid()
    {
        var g = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        g.AddThemeConstantOverride("h_separation", 14);
        g.AddThemeConstantOverride("v_separation", 3);
        return g;
    }

    /// <summary>Adds a line to an <see cref="InfoGrid"/> and returns its value label.</summary>
    public static Label Info(GridContainer grid, string label)
    {
        var l = UiTheme.Label(label, 15, UiTheme.TextDim);
        grid.AddChild(l);
        var v = UiTheme.Label("", 15, UiTheme.Text);
        v.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        v.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        v.ClipText = true;
        grid.AddChild(v);
        return v;
    }

    /// <summary>The main action of a details card ("Spielen", "Verbinden").</summary>
    public static Button Primary(string text, float width = 170)
    {
        var b = UiTheme.Button(text, width, 46, 19);
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover, 1));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1));
        return b;
    }

    /// <summary>A destructive action ("Löschen", "Entfernen"): red text, red when hovered.</summary>
    public static Button Danger(string text, float width = 0)
    {
        var b = UiTheme.Button(text, width, 40, 16);
        b.AddThemeColorOverride("font_color", UiTheme.Danger.Lightened(0.3f));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger.Darkened(0.35f), 6, UiTheme.Danger, 1));
        return b;
    }

    public static Button Small(string text, Action action, float width = 0)
    {
        var b = UiTheme.Button(text, width, 40, 16);
        b.Pressed += action;
        return b;
    }

    /// <summary>"heute 14:32", "gestern 09:10", else "03.12.2026 14:32" (local time).</summary>
    public static string When(DateTime utc)
    {
        var t = utc.ToLocalTime();
        var today = DateTime.Now.Date;
        if (t.Date == today) return $"heute {t:HH:mm}";
        if (t.Date == today.AddDays(-1)) return $"gestern {t:HH:mm}";
        return $"{t:dd.MM.yyyy HH:mm}";
    }

    /// <summary>Play time as "0:05 h".</summary>
    public static string PlayTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours}:{t.Minutes:00} h";
    }
}
