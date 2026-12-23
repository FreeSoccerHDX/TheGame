using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49 main menu → "Über das Spiel": the terms of the game (LICENSE.txt), the software it is made with (THIRD_PARTY.txt), the
/// parts of the Godot engine with their authors, and the licence texts, both straight from the engine of this build.
/// </summary>
public partial class CreditsDialog49 : Control
{
    readonly RichTextLabel _text;
    readonly Button[] _tabs;
    readonly Func<string>[] _sources = { GameText, OtherText, PartsText, LicencesText };
    readonly string[] _cache = new string[4];

    static readonly string[] Titles = { "Gnomeworks", "Fremde Software", "Teile der Engine", "Lizenztexte" };

    public event Action Closed;
    public Button CloseButton { get; }
    internal Button Tab(int index) => _tabs[index];
    internal string Shown => _text.GetParsedText();
    /// <summary>Characters of all pages (checks).</summary>
    public int TextLength => Enumerable.Range(0, _sources.Length).Sum(i => Page(i).Length);

    public CreditsDialog49()
    {
        Name = "Credits";
        Visible = false;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 860, 12);
        box.AddChild(UiTheme.Label("Über das Spiel", 30, UiTheme.Text, bold: true));
        var row = UiTheme.HBox(8);
        box.AddChild(row);
        var group = new ButtonGroup();
        _tabs = Titles.Select((title, i) =>
        {
            var b = UiTheme.Button(title, 0, 40, 16);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.ToggleMode = true;
            b.ButtonGroup = group;
            b.Pressed += () => Show(i);
            row.AddChild(b);
            return b;
        }).ToArray();
        _text = new RichTextLabel { BbcodeEnabled = false, ScrollActive = true, SelectionEnabled = true, CustomMinimumSize = new Vector2(0, 400), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _text.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.9f), 6, new Color(1, 1, 1, 0.07f), 1, 18, 14));
        _text.AddThemeFontSizeOverride("normal_font_size", 15);
        _text.AddThemeColorOverride("default_color", new Color(0.85f, 0.9f, 0.93f));
        box.AddChild(_text);
        var foot = UiTheme.HBox(12);
        foot.Alignment = BoxContainer.AlignmentMode.End;
        box.AddChild(foot);
        CloseButton = UiTheme.Button("Zurück", 160);
        CloseButton.Pressed += Close;
        foot.AddChild(CloseButton);
    }

    public void Open()
    {
        Visible = true;
        _text.CustomMinimumSize = new Vector2(0, Mathf.Clamp(GetViewportRect().Size.Y - 300, 220, 460));
        Show(0);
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

    void Show(int page)
    {
        _tabs[page].SetPressedNoSignal(true);
        _text.Text = Page(page);
        _text.ScrollToLine(0);
    }

    string Page(int i) => _cache[i] ??= _sources[i]();

    // ---------------------------------------------------------------- texts

    static string GameText() => $"Gnomeworks {ProjectSettings.GetSetting("application/config/version", "")}\n\n{ReadText("res://LICENSE.txt")}";

    static string OtherText() => ReadText("res://THIRD_PARTY.txt");

    static string ReadText(string path) => FileAccess.FileExists(path) ? Flow(FileAccess.GetFileAsString(path).Replace("\r\n", "\n").Trim()) + "\n" : "";

    /// <summary>The files are wrapped at about 118 characters; the dialog wraps by itself: a line over 85 characters runs on into the next one.</summary>
    static string Flow(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"(?m)(?<=^.{85,})\n(?!\n|- ) *", " ");

    /// <summary>Every component of the engine: name, authors, licence.</summary>
    static string PartsText()
    {
        var b = new StringBuilder("Die Godot Engine enthält diese Teile. Den Wortlaut der Lizenzen findest du unter „Lizenztexte“.\n");
        foreach (var part in Engine.GetCopyrightInfo())
        {
            b.Append('\n').Append(part["name"].AsString()).Append('\n');
            foreach (var p in part["parts"].AsGodotArray())
            {
                var d = p.AsGodotDictionary();
                foreach (string who in d["copyright"].AsStringArray()) b.Append("  © ").Append(who).Append('\n');
                b.Append("  Lizenz: ").Append(d["license"].AsString()).Append('\n');
            }
        }
        return b.ToString();
    }

    static string LicencesText()
    {
        var b = new StringBuilder("Godot Engine\n\n").Append(Engine.GetLicenseText().Trim()).Append('\n');
        var all = Engine.GetLicenseInfo();
        foreach (string name in all.Keys.Select(k => k.AsString()).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            b.Append("\n\n———  ").Append(name).Append("  ———\n\n").Append(all[name].AsString().Trim()).Append('\n');
        return b.ToString();
    }
}
