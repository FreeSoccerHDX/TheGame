using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// Debug window in the top left corner, toggled with "toggle_debug" (F2). Shows lines grouped in
/// sections ("Welt", "Leistung", "Netz", …). Anyone can add lines with <see cref="AddLine"/>: the
/// text provider is called on every <see cref="Refresh"/> (only while the window is open).
/// Hidden by default; the open state is not saved.
/// </summary>
public partial class DebugPanel : PanelContainer
{
    sealed class Line
    {
        public string Key;
        public Label Label;
        public Func<string> Text;
    }

    sealed class Section
    {
        public string Title;
        public VBoxContainer Box;
        public Label Caption;
        public readonly List<Line> Lines = new();
    }

    readonly VBoxContainer _root;
    readonly Label _title;
    readonly Label _footer;
    readonly List<Section> _sections = new();

    public DebugPanel()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.84f), 8, new Color(1, 1, 1, 0.08f), 1, 16, 12));
        _root = UiTheme.VBox(6);
        _root.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_root);
        _title = UiTheme.Label("", 19, UiTheme.Text, bold: true);
        _root.AddChild(_title);
        _footer = UiTheme.Label("", 12, UiTheme.TextDim);
        _root.AddChild(_footer);
    }

    public bool IsOpen => Visible;

    /// <summary>Heading of the window (the world name).</summary>
    public string Title
    {
        get => _title.Text;
        set => _title.Text = value ?? "";
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (Visible) Refresh();
    }

    public void Close() => Visible = false;

    /// <summary>
    /// Adds a line to <paramref name="section"/> (created at the end on first use) or replaces the
    /// provider of the line with the same <paramref name="key"/>. The provider returns the text;
    /// null or empty hides the line. A section without visible lines is hidden.
    /// </summary>
    public void AddLine(string section, string key, Func<string> text)
    {
        var s = _sections.FirstOrDefault(x => x.Title == section) ?? CreateSection(section);
        var line = s.Lines.FirstOrDefault(l => l.Key == key);
        if (line == null)
        {
            line = new Line { Key = key, Label = UiTheme.Label("", 14, UiTheme.Text) };
            line.Label.MouseFilter = MouseFilterEnum.Ignore;
            s.Lines.Add(line);
            s.Box.AddChild(line.Label);
        }
        line.Text = text;
        if (Visible) Refresh();
    }

    /// <summary>Removes a line added with <see cref="AddLine"/> (no-op if unknown).</summary>
    public void RemoveLine(string section, string key)
    {
        var s = _sections.FirstOrDefault(x => x.Title == section);
        var line = s?.Lines.FirstOrDefault(l => l.Key == key);
        if (line == null) return;
        s.Lines.Remove(line);
        line.Label.QueueFree();
    }

    Section CreateSection(string title)
    {
        var s = new Section { Title = title, Box = UiTheme.VBox(1) };
        s.Box.MouseFilter = MouseFilterEnum.Ignore;
        s.Caption = UiTheme.Label(title.ToUpperInvariant(), 11, UiTheme.TextDim, bold: true);
        s.Box.AddChild(s.Caption);
        _sections.Add(s);
        _root.AddChild(s.Box);
        _root.MoveChild(_footer, -1);
        return s;
    }

    /// <summary>Fetches every line's text again.</summary>
    public void Refresh()
    {
        foreach (var s in _sections)
        {
            bool any = false;
            foreach (var line in s.Lines)
            {
                string text;
                try
                {
                    text = line.Text?.Invoke();
                }
                catch (Exception e)
                {
                    text = $"{line.Key}: {e.GetType().Name}";
                }
                line.Label.Text = text ?? "";
                line.Label.Visible = !string.IsNullOrEmpty(text);
                any |= line.Label.Visible;
            }
            s.Box.Visible = any;
        }
        string key = Core.InputSetup.DescribeAction("toggle_debug", 0, shortForm: true);
        _footer.Text = string.IsNullOrEmpty(key) ? "" : $"{key} schließen";
        _footer.Visible = _footer.Text.Length > 0;
    }

    /// <summary>All visible lines as plain text, one per line (log output of the tour).</summary>
    public string Dump()
    {
        var parts = new List<string> { _title.Text };
        foreach (var s in _sections.Where(s => s.Box.Visible))
        {
            parts.Add($"[{s.Title}]");
            parts.AddRange(s.Lines.Where(l => l.Label.Visible).Select(l => l.Label.Text));
        }
        return string.Join("\n", parts);
    }
}
