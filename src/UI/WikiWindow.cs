using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.42 help window ("Hilfe"): the "?" in the top left corner of the HUD or F1 ("toggle_help"). Left a search field and
/// the entries by category, right the entry: title, an example picture, short text in which the names of other entries
/// are links (click = open, "Zurück" goes back), "Siehe auch". A small "?" above an open building window or the build
/// menu (with a building chosen) opens that building's entry. Data and rules: <see cref="WikiDatabase"/>, data/wiki.json.
/// Created by Main.BindWiki as child "Wiki" of the HUD.
/// </summary>
public partial class WikiWindow : Control, INeedsMouse
{
    public const string ImageFolder = "res://assets/wiki/";

    readonly PanelContainer _panel;
    readonly LineEdit _search;
    readonly Tree _tree;
    readonly Label _title, _category, _caption, _empty;
    readonly TextureRect _icon, _image;
    readonly RichTextLabel _text, _see;
    readonly ScrollContainer _scroll;
    readonly Button _back;
    readonly Button _hudButton;
    readonly Button _contextButton;
    readonly List<string> _history = new();
    readonly Dictionary<string, Texture2D> _images = new(StringComparer.Ordinal);
    bool _treeBusy;
    string _contextId;

    public bool IsOpen => Visible;
    /// <summary>The entry shown (null = none).</summary>
    public string CurrentId { get; private set; }
    /// <summary>Visible text of the entry (tests, screenshots).</summary>
    public string ShownText => WikiRules.Plain(_text.Text);
    /// <summary>Entries linked from the shown text, in text order.</summary>
    public IReadOnlyList<string> ShownLinks { get; private set; } = Array.Empty<string>();
    /// <summary>Entries the list shows right now (after a search).</summary>
    public IReadOnlyList<string> ListedIds { get; private set; } = Array.Empty<string>();
    public bool ImageShown => _image.Visible && _image.Texture != null;
    public int HistoryCount => _history.Count;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();
    public Rect2 HudButtonRect => _hudButton.IsVisibleInTree() ? _hudButton.GetGlobalRect() : new Rect2();
    public Rect2 ContextButtonRect => _contextButton.IsVisibleInTree() ? _contextButton.GetGlobalRect() : new Rect2();
    public Rect2 BackRect => IsOpen && _back.Visible ? _back.GetGlobalRect() : new Rect2();
    /// <summary>The entry the small "?" over a window would open (null = none shown).</summary>
    public string ContextId => _contextButton.Visible ? _contextId : null;

    /// <summary>Main: may the window open now (playing, no menu)?</summary>
    public Func<bool> CanToggle { get; set; }
    /// <summary>0.49: the window was closed (the pause menu comes back).</summary>
    public event Action Closed;
    /// <summary>Main: hide the HUD "?" (e.g. while the debug window covers the corner).</summary>
    public Func<bool> HideHudButton { get; set; }
    /// <summary>Main: the building of an open window or the build menu, and where that window is.</summary>
    public Func<(string Id, Rect2 Rect)?> Context { get; set; }
    /// <summary>The search field got (true) or lost the keyboard focus.</summary>
    public event Action<bool> TypingChanged;

    /// <summary>0.49: the place of the small "?" in a window's title row (beside ×); the button itself belongs to the help window.</summary>
    public static Control Spot() => new() { Name = "WikiSpot", CustomMinimumSize = new Vector2(26, 26), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };

    /// <summary>0.49: where the "?" of an open window goes: its spot, else above its right corner.</summary>
    public static Rect2 SpotOf(Node window, Rect2 panel) =>
        window?.FindChild("WikiSpot", true, false) is Control { } s && s.IsVisibleInTree() ? s.GetGlobalRect()
            : new Rect2(Mathf.Max(0, panel.End.X - 34), Mathf.Max(0, panel.Position.Y - 30), 26, 26);

    public static WikiWindow Find(Control hud) => hud?.GetNodeOrNull<WikiWindow>("Wiki");

    public static WikiWindow Ensure(Control hud)
    {
        var w = Find(hud);
        if (w != null) return w;
        w = new WikiWindow { Name = "Wiki", Visible = false };
        hud.AddChild(w);
        // The corner "?" lies under every window (just above the debug window).
        hud.AddChild(w._hudButton);
        hud.MoveChild(w._hudButton, Math.Min(1, hud.GetChildCount() - 1));
        hud.AddChild(w._contextButton);
        return w;
    }

    public WikiWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _hudButton = RoundButton("?", 34, 20);
        _hudButton.Name = "WikiHudButton";
        _hudButton.Position = new Vector2(14, 14);
        _hudButton.TooltipText = KeyText.Resolve("Hilfe ({key:toggle_help})\nAnleitungen zu Gebäuden, Arbeitern, Steuerung und mehr – mit Suche.");
        _hudButton.Pressed += () => Toggle();
        _contextButton = RoundButton("?", 26, 16);
        _contextButton.Name = "WikiContextButton";
        _contextButton.Visible = false;
        _contextButton.TooltipText = "Hilfe zu diesem Gebäude";
        _contextButton.Pressed += () => { if (_contextId != null) Open(_contextId); };

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(UiTheme.Panel, 1f), 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(16, 12, 14, 14));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        _back = UiTheme.Button("← Zurück", 96, 32, 14);
        _back.FocusMode = FocusModeEnum.None;
        _back.TooltipText = "Zum vorigen Eintrag";
        _back.Pressed += Back;
        header.AddChild(_back);
        var title = CraftingStyle.Text("Hilfe", 22, UiTheme.Text, bold: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.TooltipText = KeyText.Resolve("Schließen (Esc oder {key:toggle_help})");
        close.Pressed += Close;
        header.AddChild(close);

        var body = CraftingStyle.Quiet(UiTheme.HBox(14));
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(body);

        // Left: search and list.
        var left = CraftingStyle.Quiet(UiTheme.VBox(8));
        left.CustomMinimumSize = new Vector2(250, 0);
        body.AddChild(left);
        _search = new LineEdit { Name = "Search", PlaceholderText = "Suchen …", ClearButtonEnabled = true };
        _search.AddThemeFontSizeOverride("font_size", 15);
        _search.TextChanged += _ => FillTree();
        _search.TextSubmitted += _ => OpenFirstHit();
        _search.FocusEntered += () => TypingChanged?.Invoke(true); // the hero must not walk while typing
        _search.FocusExited += () => TypingChanged?.Invoke(false);
        left.AddChild(_search);
        _tree = new Tree { Name = "List", HideRoot = true, SelectMode = Tree.SelectModeEnum.Row, FocusMode = FocusModeEnum.Click };
        _tree.SizeFlagsVertical = SizeFlags.ExpandFill;
        _tree.AddThemeFontSizeOverride("font_size", 14);
        _tree.AddThemeConstantOverride("v_separation", 3);
        _tree.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.045f, 0.085f, 0.11f, 0.9f), 8, new Color(1, 1, 1, 0.05f), 1, 6, 6));
        _tree.ItemSelected += OnTreeSelected;
        left.AddChild(_tree);
        _empty = CraftingStyle.Text("Nichts gefunden.", 13, UiTheme.TextDim);
        _empty.Visible = false;
        left.AddChild(_empty);

        // Right: the entry.
        _scroll = new ScrollContainer { Name = "Page", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(_scroll);
        var page = CraftingStyle.Quiet(UiTheme.VBox(8));
        page.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(page);
        var head = CraftingStyle.Quiet(UiTheme.HBox(10));
        page.AddChild(head);
        _icon = new TextureRect
        {
            CustomMinimumSize = new Vector2(36, 36), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
        };
        head.AddChild(_icon);
        var names = CraftingStyle.Quiet(UiTheme.VBox(0));
        names.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(names);
        _title = CraftingStyle.Text("", 22, UiTheme.Text, bold: true);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        names.AddChild(_title);
        _category = CraftingStyle.Text("", 12, UiTheme.TextDim);
        names.AddChild(_category);
        _image = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspect,
            MouseFilter = MouseFilterEnum.Ignore, Visible = false,
        };
        page.AddChild(_image);
        _caption = CraftingStyle.Text("", 12, UiTheme.TextDim);
        _caption.Visible = false;
        page.AddChild(_caption);
        _text = MakeRich(16).Raw(); // 0.49: translated in Show, before the links are set
        page.AddChild(_text);
        _see = MakeRich(14).Raw(); // 0.49: ShowEntry translates it itself
        page.AddChild(_see);
    }

    internal static Button RoundButton(string text, int size, int font)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(size, size), Size = new Vector2(size, size), FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Stop };
        b.AddThemeFontSizeOverride("font_size", font);
        b.AddThemeFontOverride("font", UiTheme.Bold);
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.065f, 0.12f, 0.16f, 0.88f), size / 2, new Color(1, 1, 1, 0.14f), 1, 0, 0));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), size / 2, UiTheme.AccentHover, 1, 0, 0));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent, size / 2, UiTheme.AccentHover, 1, 0, 0));
        foreach (string state in new[] { "disabled", "hover_pressed", "focus" }) b.AddThemeStyleboxOverride(state, new StyleBoxEmpty()); // the theme's margins made it oval
        b.AddThemeColorOverride("font_color", UiTheme.Text);
        return b;
    }

    RichTextLabel MakeRich(int size)
    {
        var r = new RichTextLabel
        {
            BbcodeEnabled = true, FitContent = true, ScrollActive = false, SelectionEnabled = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Pass,
            MetaUnderlined = true,
        };
        r.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        r.AddThemeFontSizeOverride("normal_font_size", size);
        r.AddThemeFontSizeOverride("bold_font_size", size);
        r.AddThemeFontOverride("bold_font", UiTheme.Bold);
        r.AddThemeColorOverride("default_color", UiTheme.Text);
        r.AddThemeConstantOverride("line_separation", 3);
        r.MetaClicked += meta => FollowLink(meta.AsString());
        return r;
    }

    // ---------------------------------------------------------------- open, close, history

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>Opens the window (on an entry, else on the last one or the first).</summary>
    public void Open(string id = null)
    {
        if (WikiDatabase.All.Count == 0) return;
        bool was = Visible;
        Visible = true;
        if (GetParent() is Node p) p.MoveChild(this, p.GetChildCount() - 1); // above every window
        if (!was)
        {
            FillTree();
            Core.AudioManager.Play(Core.Sfx.InventoryOpen);
        }
        string target = WikiDatabase.Get(id) != null ? id : CurrentId ?? WikiDatabase.All[0].Id;
        Show(target, remember: was || id != null);
        Place();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        _search.ReleaseFocus();
        Core.AudioManager.Play(Core.Sfx.InventoryClose);
        Closed?.Invoke();
    }

    /// <summary>Shows an entry; the one shown before goes into the history ("Zurück").</summary>
    public bool Show(string id, bool remember = true)
    {
        var e = WikiDatabase.Get(id);
        if (e == null) return false;
        if (remember && CurrentId != null && CurrentId != id) _history.Add(CurrentId);
        if (_history.Count > 50) _history.RemoveAt(0);
        CurrentId = id;
        _title.Text = e.Title;
        _category.Text = WikiDatabase.CategoryName(e.Category);
        var icon = string.IsNullOrEmpty(e.Icon) ? null : GameData.IconFile(e.Icon);
        _icon.Texture = icon;
        _icon.Visible = icon != null;
        var image = ImageOf(e.Image);
        _image.Texture = image;
        _image.Visible = image != null;
        if (image != null)
        {
            float w = Mathf.Min(480f, image.GetWidth());
            _image.CustomMinimumSize = new Vector2(w, w * image.GetHeight() / Mathf.Max(1f, image.GetWidth()));
        }
        _caption.Text = e.Caption ?? "";
        _caption.Visible = image != null && !string.IsNullOrEmpty(e.Caption);
        var links = new List<string>();
        _text.Text = WikiRules.ToBbcode(L.T(KeyText.Resolve(e.Text)), e.Id, WikiDatabase.LinkTerms, links); // 0.43: "{key:…}" = current binding
        _caption.Text = KeyText.Resolve(_caption.Text);
        ShownLinks = links;
        var see = e.See.Where(s => s != e.Id && WikiDatabase.Get(s) != null).Distinct().ToList();
        _see.Text = see.Count == 0 ? "" : $"[color=#a1b5c4]{L.T("Siehe auch:")}[/color] " + string.Join(" · ",
            see.Select(s => $"[url={WikiRules.LinkPrefix}{s}][color=#8fd0ee]{L.T(WikiDatabase.Get(s).Title).Replace("[", "[lb]")}[/color][/url]"));
        _see.Visible = see.Count > 0;
        _back.Disabled = _history.Count == 0;
        _scroll.ScrollVertical = 0;
        SelectInTree(id);
        return true;
    }

    public void Back()
    {
        while (_history.Count > 0)
        {
            string id = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (Show(id, remember: false)) break;
        }
        _back.Disabled = _history.Count == 0;
    }

    /// <summary>A clicked link ("wiki:id"); false when it names no entry.</summary>
    public bool FollowLink(string meta)
    {
        string id = WikiRules.IdOfLink(meta);
        if (id == null || WikiDatabase.Get(id) == null) return false;
        Core.AudioManager.Play(Core.Sfx.UiClick);
        return Show(id);
    }

    /// <summary>Tests: a click on a link of the shown text (through the label's own signal).</summary>
    public bool ClickLink(string id)
    {
        if (!ShownLinks.Contains(id)) return false;
        _text.EmitSignal(RichTextLabel.SignalName.MetaClicked, WikiRules.LinkPrefix + id);
        return CurrentId == id;
    }

    /// <summary>Types into the search field (tests) – the list filters like a typed query.</summary>
    public void Search(string query)
    {
        _search.Text = query ?? "";
        FillTree();
    }

    void OpenFirstHit()
    {
        if (ListedIds.Count > 0) Show(ListedIds[0]);
    }

    Texture2D ImageOf(string file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        if (L.Translated && file.EndsWith(".png", StringComparison.Ordinal) && !file.EndsWith(".en.png", StringComparison.Ordinal)
            && ImageOf(file[..^4] + ".en.png") is { } english) return english; // 0.49: a picture with words has an English twin
        if (_images.TryGetValue(file, out var t) && IsInstanceValid(t)) return t;
        string path = ImageFolder + file;
        t = ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        if (t == null)
        {
            string global = ProjectSettings.GlobalizePath(path);
            if (System.IO.File.Exists(global) && Image.LoadFromFile(global) is { } img && !img.IsEmpty()) t = ImageTexture.CreateFromImage(img);
        }
        _images[file] = t;
        return t;
    }

    // ---------------------------------------------------------------- list

    void FillTree()
    {
        _treeBusy = true;
        _tree.Clear();
        var root = _tree.CreateItem();
        string q = _search.Text?.Trim() ?? "";
        var listed = new List<string>();
        if (q.Length == 0)
        {
            foreach (var c in WikiDatabase.Categories)
            {
                var entries = WikiDatabase.InCategory(c.Id).ToList();
                if (L.Translated) entries = entries.OrderBy(e => e.Source == null ? 0 : 1).ThenBy(e => e.Source == null ? "" : L.T(e.Title), StringComparer.CurrentCulture).ToList(); // 0.49
                if (entries.Count == 0) continue;
                var cat = _tree.CreateItem(root);
                cat.SetText(0, c.Name);
                cat.SetSelectable(0, false);
                cat.SetCustomColor(0, UiTheme.AccentHover);
                cat.Collapsed = CurrentId == null || WikiDatabase.Get(CurrentId)?.Category != c.Id;
                foreach (var e in entries) AddEntry(cat, e, listed);
            }
        }
        else
        {
            // Hits grouped by category (the category of the best hit first), every group open.
            foreach (var group in WikiDatabase.Search(q).GroupBy(h => h.Entry.Category))
            {
                var cat = _tree.CreateItem(root);
                cat.SetText(0, WikiDatabase.CategoryName(group.Key));
                cat.SetSelectable(0, false);
                cat.SetCustomColor(0, UiTheme.AccentHover);
                foreach (var h in group) AddEntry(cat, h.Entry, listed);
            }
        }
        ListedIds = listed;
        _empty.Visible = listed.Count == 0;
        _treeBusy = false;
        SelectInTree(CurrentId);
    }

    void AddEntry(TreeItem parent, WikiEntry e, List<string> listed)
    {
        var item = _tree.CreateItem(parent);
        item.SetText(0, e.Title);
        item.SetMetadata(0, e.Id);
        if (e.Source == null) item.SetCustomColor(0, UiTheme.Text);
        else item.SetCustomColor(0, new Color(0.80f, 0.85f, 0.89f));
        listed.Add(e.Id);
    }

    void OnTreeSelected()
    {
        if (_treeBusy) return;
        var item = _tree.GetSelected();
        string id = item?.GetMetadata(0).AsString();
        if (!string.IsNullOrEmpty(id) && id != CurrentId) Show(id);
    }

    void SelectInTree(string id)
    {
        if (id == null || _tree.GetRoot() == null) return;
        _treeBusy = true;
        for (var cat = _tree.GetRoot().GetFirstChild(); cat != null; cat = cat.GetNext())
        {
            if (cat.GetMetadata(0).AsString() == id)
            {
                cat.Select(0);
                _tree.ScrollToItem(cat);
                break;
            }
            bool found = false;
            for (var e = cat.GetFirstChild(); e != null; e = e.GetNext())
            {
                if (e.GetMetadata(0).AsString() != id) continue;
                cat.Collapsed = false;
                e.Select(0);
                _tree.ScrollToItem(e);
                found = true;
                break;
            }
            if (found) break;
        }
        _treeBusy = false;
    }

    // ---------------------------------------------------------------- layout and input

    void Place()
    {
        var size = GetViewportRect().Size;
        float w = Mathf.Min(900f, size.X - 40f), h = Mathf.Min(620f, size.Y - 80f);
        _panel.Size = new Vector2(w, h);
        _panel.Position = new Vector2(Mathf.Round((size.X - w) * 0.5f), Mathf.Round(Mathf.Max(40f, (size.Y - h) * 0.45f)));
        float pageW = Mathf.Max(200f, w - 250f - 14f - 30f - 16f);
        if (_image.Texture is { } img)
        {
            float iw = Mathf.Min(Mathf.Min(480f, pageW), img.GetWidth());
            _image.CustomMinimumSize = new Vector2(iw, iw * img.GetHeight() / Mathf.Max(1f, img.GetWidth()));
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("toggle_help") && !e.IsEcho() && (IsOpen || CanToggle?.Invoke() == true))
        {
            if (IsOpen) Close();
            else if (ContextId != null) Open(ContextId);
            else Open();
            GetViewport().SetInputAsHandled();
        }
        else if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        bool playing = CanToggle?.Invoke() ?? true;
        _hudButton.Visible = playing && !(HideHudButton?.Invoke() ?? false);
        var ctx = !IsOpen && playing ? Context?.Invoke() : null;
        if (ctx is { } c && WikiDatabase.Get(c.Id) != null && c.Rect.Size.X > 0)
        {
            _contextId = c.Id;
            _contextButton.Visible = true;
            _contextButton.Position = c.Rect.Position;
            if (_contextButton.GetParent() is Node p && _contextButton.GetIndex() != p.GetChildCount() - 1) p.MoveChild(_contextButton, p.GetChildCount() - 1);
        }
        else
        {
            _contextId = null;
            _contextButton.Visible = false;
        }
        if (IsOpen)
        {
            if (!playing && CanToggle != null) Close();
            else Place();
        }
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_hudButton) && _hudButton.GetParent() != null) _hudButton.QueueFree();
        if (IsInstanceValid(_contextButton) && _contextButton.GetParent() != null) _contextButton.QueueFree();
    }
}
