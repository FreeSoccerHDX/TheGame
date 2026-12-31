using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Character window (0.16, roadmap stages 35-36), toggled with "toggle_character" (K): the hero's rune slots
/// (take a rune out), the runes in the inventory (put one in; also right click in the inventory), the hero's
/// attributes with base and total value, and an explanation of the selected value (every source, stacking, formula).
/// Values are computed with the same pipeline as the server (HeroStats). Created by Main.BindRunes as child "Character" of the HUD.
/// 0.31 (playtest feedback): the window has one fixed size (content scrolls); a value or skill is selected by CLICK
/// (highlighted, its details in a fixed area), hovering only highlights the row and never changes the layout.
/// </summary>
public partial class CharacterWindow : Control, INeedsMouse
{
    readonly PanelContainer _panel;
    readonly HBoxContainer _slots;
    readonly VBoxContainer _bag;
    readonly VBoxContainer _stats;
    readonly VBoxContainer _village;
    readonly Label _explainTitle;
    readonly Label _explain;
    readonly Dictionary<string, Button> _buttons = new();
    readonly Dictionary<string, string> _rowTexts = new();

    WorldSession _session;
    HeroRunes _runes;
    TechStore _tech;
    Inventory _inventory;
    bool _dirty = true;
    string _selected = HeroStats.Damage;

    /// <summary>Main: may the key toggle the window now?</summary>
    public Func<bool> CanToggle { get; set; }
    /// <summary>The hero (for the explanation of the walking speed nothing else is needed; kept for later stages).</summary>
    public PlayerCharacter Player { get; set; }
    public bool IsOpen => Visible;
    public string Selected => _selected;
    /// <summary>Explanation lines of the selected attribute as shown (tests).</summary>
    public string ExplainText => _explain.Text;

    public static CharacterWindow Find(Control hud) => hud?.GetNodeOrNull<CharacterWindow>("Character");

    /// <summary>0.31: the one size of the window on every tab (smaller screens: the viewport minus a margin).</summary>
    public const float PanelWidth = 1290, PanelHeight = 760; // four skill trees side by side
    /// <summary>0.31: the panel's size on screen (tests: the same on every tab, with any selection or hover).</summary>
    public Vector2 PanelSize => _panel.Size;

    public static CharacterWindow Ensure(Control hud, WorldSession session)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new CharacterWindow { Name = "Character", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session);
        return w;
    }

    public CharacterWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Line(0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        header.AddChild(CraftingStyle.Text("Held", 24, UiTheme.Text, bold: true));
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        var body = Flow(16); // 0.36: the columns wrap when the window is narrow (hero half of the combined window)
        col.AddChild(body);

        // Left: rune slots and runes in the inventory.
        var left = CraftingStyle.Quiet(UiTheme.VBox(8));
        left.CustomMinimumSize = new Vector2(430, 0);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill; // 0.54: the columns share the full width
        body.AddChild(left);
        left.AddChild(CraftingStyle.Text("Runenplätze", 17, UiTheme.Text, bold: true));
        _slots = CraftingStyle.Quiet(UiTheme.HBox(8));
        _slots.Name = "Slots";
        left.AddChild(_slots);
        left.AddChild(UiTheme.Spacer(4));
        left.AddChild(Hint(CraftingStyle.Text("Runen im Inventar", 17, UiTheme.Text, bold: true), RuneHint));
        _bag = CraftingStyle.Quiet(UiTheme.VBox(6));
        _bag.Name = "Bag";
        left.AddChild(_bag);

        // Right: attributes and the explanation.
        var right = CraftingStyle.Quiet(UiTheme.VBox(6));
        right.CustomMinimumSize = new Vector2(430, 0);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(right);
        right.AddChild(StatHeader("Werte des Helden", 17));
        _stats = CraftingStyle.Quiet(UiTheme.VBox(4));
        _stats.Name = "Stats";
        right.AddChild(_stats);

        var box = new PanelContainer { Name = "Explain", MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        right.AddChild(box);
        var ev = CraftingStyle.Quiet(UiTheme.VBox(3));
        box.AddChild(ev);
        _explainTitle = CraftingStyle.Text("", 15, UiTheme.AccentHover, bold: true);
        CraftingStyle.Ellipsis(_explainTitle);
        ev.AddChild(_explainTitle);
        // 0.31: a fixed area (scrolls inside) so another explanation never changes the window's layout.
        var explainScroll = new ScrollContainer { Name = "ExplainScroll", CustomMinimumSize = new Vector2(380, 150), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        ev.AddChild(explainScroll);
        _explain = CraftingStyle.Text("", 14, UiTheme.Text);
        _explain.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _explain.CustomMinimumSize = new Vector2(366, 0);
        _explain.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        explainScroll.AddChild(_explain);

        right.AddChild(StatHeader("Dorf (aus der Forschung)", 15));
        _village = CraftingStyle.Quiet(UiTheme.VBox(4));
        _village.Name = "Village";
        right.AddChild(_village);
        BuildHeroTabs(col, header, body); // 0.16 stages 38-39: level, equipment and skill tree tabs (CharacterWindow.Hero.cs)
    }

    const string RuneHint = "Einsetzen hier oder per Rechtsklick im Inventar. Runen findest du selten bei Wölfen und Banditen.";

    /// <summary>0.54: rows keep their text off the border (the shared row styles have no margins).</summary>
    static StyleBoxFlat Padded(StyleBoxFlat box, int vertical = 6)
    {
        box.ContentMarginLeft = box.ContentMarginRight = 10;
        box.ContentMarginTop = box.ContentMarginBottom = vertical;
        return box;
    }

    static StyleBoxFlat StatStyle(bool selected) => Padded(selected ? CraftingStyle.RowSelected : CraftingStyle.Row, 3);

    /// <summary>0.54: an explanation on hover instead of a paragraph in the window.</summary>
    static Label Hint(Label l, string text)
    {
        l.TooltipText = text;
        l.MouseFilter = MouseFilterEnum.Pass;
        l.MouseDefaultCursorShape = CursorShape.Help;
        return l;
    }

    /// <summary>0.54: heading of a value list, its column names right above the two numbers of the rows.</summary>
    static Control StatHeader(string title, int size)
    {
        var m = CraftingStyle.Quiet(UiTheme.Margin(0, 0, 10, 0));
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        m.AddChild(h);
        var t = CraftingStyle.Text(title, size, UiTheme.Text, bold: true);
        t.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(t);
        h.AddChild(Column("Grundwert", UiTheme.TextDim, 13));
        h.AddChild(Column("Gesamt", UiTheme.TextDim, 13));
        return m;
    }

    static Label Column(string text, Color color, int size, bool bold = false)
    {
        var l = CraftingStyle.Text(text, size, color, bold);
        l.CustomMinimumSize = new Vector2(92, 0);
        l.HorizontalAlignment = HorizontalAlignment.Right;
        return l;
    }

    // ---------------------------------------------------------------- binding

    public void Bind(WorldSession session)
    {
        Unsubscribe();
        _session = session;
        _dirty = true;
    }

    void Subscribe()
    {
        if (_session == null) return;
        if (_runes != _session.Runes)
        {
            if (_runes != null) _runes.Changed -= MarkDirty;
            _runes = _session.Runes;
            if (_runes != null) _runes.Changed += MarkDirty;
        }
        if (_tech != _session.Tech)
        {
            if (_tech != null) _tech.Changed -= OnTech;
            _tech = _session.Tech;
            if (_tech != null) _tech.Changed += OnTech;
        }
        if (_inventory != _session.Inventory)
        {
            if (_inventory != null) _inventory.Changed -= MarkDirty;
            _inventory = _session.Inventory;
            if (_inventory != null) _inventory.Changed += MarkDirty;
        }
        SubscribeHero(); // 0.16 (CharacterWindow.Hero.cs)
    }

    void Unsubscribe()
    {
        if (_runes != null) _runes.Changed -= MarkDirty;
        if (_tech != null) _tech.Changed -= OnTech;
        if (_inventory != null) _inventory.Changed -= MarkDirty;
        _runes = null;
        _tech = null;
        _inventory = null;
        UnsubscribeHero(); // 0.16 (CharacterWindow.Hero.cs)
    }

    void MarkDirty() => _dirty = true;
    void OnTech(int team) => _dirty = true;

    public override void _ExitTree() => Unsubscribe();

    // ---------------------------------------------------------------- open / close

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (_session == null) return;
        bool was = Visible;
        Visible = true;
        _dirty = true;
        Refresh();
        if (!was) Core.AudioManager.Play(Core.Sfx.InventoryOpen);
        if (!was) ArmFlash(); // 0.36: changes from now on light up
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Core.AudioManager.Play(Core.Sfx.InventoryClose);
        Closed?.Invoke(); // 0.36: the combined window closes its item half too
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("toggle_character") && !e.IsEcho() && (IsOpen || CanToggle?.Invoke() == true))
        {
            if (KeyToggle != null) KeyToggle(); // 0.36: the combined window (HeroInventoryDock)
            else Toggle();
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
        using var prof = Profiler.Scope("ui");
        if (!Visible) return;
        if (_session?.Actions == null)
        {
            Close();
            return;
        }
        Subscribe();
        if (_dirty) Refresh();
        // 0.31: one fixed size (the content scrolls inside); hover or another selection never resizes the window.
        ProcessDock(); // 0.36: drop targets while dragging, end of the highlight (CharacterWindow.Dock.cs)
        if (Dock is { } dock) // 0.36: the hero half of the combined window (HeroInventoryDock)
        {
            _panel.CustomMinimumSize = dock.Size;
            _panel.Size = dock.Size;
            _panel.Position = dock.Position;
            return;
        }
        var size = GetViewportRect().Size;
        var fixedSize = new Vector2(Mathf.Min(PanelWidth, size.X - 40), Mathf.Min(PanelHeight, size.Y - 40));
        _panel.CustomMinimumSize = fixedSize;
        _panel.Size = fixedSize;
        _panel.Position = new Vector2(Mathf.Round((size.X - _panel.Size.X) * 0.5f), Mathf.Max(20f, Mathf.Round((size.Y - _panel.Size.Y) * 0.45f)));
    }

    // ---------------------------------------------------------------- content

    TechTeamData Team => _session?.Tech?.Of(VillageRules.LocalTeam);
    IReadOnlyList<string> Slots => _session?.Runes?.Slots ?? new List<string>();

    /// <summary>The value of a hero attribute as this window shows it.</summary>
    public AttributeValue Value(string attribute) =>
        HeroStats.Evaluate(attribute, Team, Slots, attribute == HeroStats.Damage ? CombatRules.HeroWeapon(_session?.Inventory).Damage : null,
            SkillRules.Sources(_session?.Progress)); // 0.16: skills and equipment (CharacterWindow.Hero.cs)

    void Refresh()
    {
        _dirty = false;
        Subscribe();
        TrackChanges(); // 0.36: what just went into a slot lights up (CharacterWindow.Dock.cs)
        _rowTexts.Clear();
        _buttons.Clear();
        _statRows.Clear();
        Clear(_slots);
        Clear(_bag);
        Clear(_stats);
        Clear(_village);
        var slots = Slots;
        int count = Math.Max(RuneRules.SlotCount, slots.Count);
        for (int i = 0; i < count; i++) _slots.AddChild(SlotCard(i, i < slots.Count ? slots[i] : null));

        var inv = _session?.Inventory;
        bool any = false;
        bool free = slots.Any(s => s == null) || slots.Count < RuneRules.SlotCount;
        if (inv != null)
            for (int i = 0; i < inv.SlotCount; i++)
            {
                var s = inv[i];
                if (s.IsEmpty || !RuneRules.IsRune(s.Item)) continue;
                any = true;
                _bag.AddChild(BagRow(i, s, free));
            }
        if (!any) _bag.AddChild(Hint(CraftingStyle.Text("leer", 14, UiTheme.TextDim), RuneHint));

        foreach (var def in AttributeDatabase.For("hero")) _stats.AddChild(StatRow(def, Value(def.Id), selectable: true));
        foreach (var def in AttributeDatabase.For("worker"))
            _village.AddChild(StatRow(def, ModifierPipeline.Evaluate(def, null, ModifierPipeline.TechSources(def, Team)), selectable: true));
        ShowExplain();
        RefreshHero(); // 0.16 (CharacterWindow.Hero.cs)
    }

    static void Clear(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            n.RemoveChild(c);
            c.QueueFree();
        }
    }

    Control SlotCard(int index, string item)
    {
        var card = new InventoryDropCard { Name = $"Slot{index}", MouseFilter = MouseFilterEnum.Pass, CustomMinimumSize = new Vector2(138, 150), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var rarity = item != null ? RuneDatabase.Rarity(RuneDatabase.Get(item)?.Rarity) : null;
        var border = rarity != null ? new Color(rarity.Color) : UiTheme.Line(0.08f);
        card.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Well with { A = 0.95f }), 8, border, item != null ? 2 : 1, 8, 8));
        int runeSlot = index;
        RegisterDrop(card, "rune" + index, s => RuneRules.IsRune(s), slot => _session?.Actions?.Send(new SocketRuneCommand(slot, runeSlot))); // 0.36: drag a rune here
        var v = CraftingStyle.Quiet(UiTheme.VBox(4));
        card.AddChild(v);
        v.AddChild(CraftingStyle.Text($"Platz {index + 1}", 13, UiTheme.TextDim));
        AddFlashLabel(v, "rune" + index, "Eingesetzt");
        if (item == null)
        {
            var empty = CraftingStyle.Text("leer", 15, UiTheme.TextDim);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.SizeFlagsVertical = SizeFlags.ExpandFill;
            v.AddChild(empty);
            card.TooltipText = "Rune aus dem Inventar hierher ziehen";
            return card;
        }
        var icon = CraftingStyle.Icon(item, 44);
        icon.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        v.AddChild(icon);
        var name = CraftingStyle.Text(ItemDatabase.NameOf(item), 14, rarity != null ? new Color(rarity.Color) : UiTheme.Text, bold: true);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.CustomMinimumSize = new Vector2(122, 0);
        v.AddChild(name);
        var fx = CraftingStyle.Text(string.Join("\n", RuneRules.EffectLines(item)), 12, UiTheme.Positive);
        v.AddChild(fx);
        var b = CraftingStyle.SmallButton("Herausnehmen", 0, 26, 13);
        b.Name = $"Unsocket{index}";
        _buttons[b.Name] = b;
        int i = index;
        b.Pressed += () => _session?.Actions?.Send(new UnsocketRuneCommand(i));
        v.AddChild(b);
        card.TooltipText = RuneRules.TooltipText(item);
        _rowTexts[$"slot{index}"] = item;
        return card;
    }

    Control BagRow(int invSlot, ItemStack stack, bool free)
    {
        var row = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeStyleboxOverride("panel", Padded(CraftingStyle.Row));
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.AddChild(h);
        h.AddChild(CraftingStyle.Icon(stack.Item, 38));
        var def = RuneDatabase.Get(stack.Item);
        var rarity = RuneDatabase.Rarity(def?.Rarity);
        var text = CraftingStyle.Quiet(UiTheme.VBox(1));
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(text);
        text.AddChild(CraftingStyle.Text($"{ItemDatabase.NameOf(stack.Item)}{(stack.Count > 1 ? $" ×{stack.Count}" : "")}", 14, new Color(rarity.Color), bold: true));
        text.AddChild(CraftingStyle.Text($"{rarity.Name} · {string.Join(", ", RuneRules.EffectLines(stack.Item))}", 12, UiTheme.Text));
        var b = CraftingStyle.SmallButton("Einsetzen", 92, 30, 14);
        b.Name = "Socket";
        _buttons.TryAdd("Socket_" + stack.Item, b);
        b.Disabled = !free;
        b.TooltipText = free ? "In den ersten freien Runenplatz setzen" : RuneRules.TextNoFreeSlot + " – erst eine herausnehmen";
        int slot = invSlot;
        b.Pressed += () => _session?.Actions?.Send(new SocketRuneCommand(slot, -1));
        h.AddChild(b);
        row.TooltipText = RuneRules.TooltipText(stack.Item);
        return row;
    }

    Control StatRow(AttributeDef def, AttributeValue v, bool selectable)
    {
        var row = new PanelContainer { Name = "Stat_" + def.Id, MouseFilter = MouseFilterEnum.Stop };
        row.AddThemeStyleboxOverride("panel", StatStyle(selectable && def.Id == _selected));
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.AddChild(h);
        var name = CraftingStyle.Text(def.Name, 14, UiTheme.Text);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(name);
        h.AddChild(Column(AttributeFormat.Value(def, v.Base), UiTheme.TextDim, 14));
        var color = !v.Changed ? UiTheme.Text : v.Total > v.Base ? UiTheme.Positive : CraftingStyle.Missing;
        h.AddChild(Column(AttributeFormat.Value(def, v.Total), color, 14, bold: true));
        _rowTexts[def.Id] = $"{def.Name} {AttributeFormat.Value(def, v.Base)} {AttributeFormat.Value(def, v.Total)}";
        if (selectable)
        {
            _statRows[def.Id] = row;
            // 0.31: click selects (explanation in the fixed area); hover only highlights the row, no tooltip, no layout change.
            string id = def.Id;
            row.MouseDefaultCursorShape = CursorShape.PointingHand;
            row.MouseEntered += () =>
            {
                if (id != _selected) row.AddThemeStyleboxOverride("panel", Padded(CraftingStyle.RowHover, 3));
            };
            row.MouseExited += () => row.AddThemeStyleboxOverride("panel", StatStyle(id == _selected));
            row.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                {
                    Select(id);
                    Core.AudioManager.Play(Core.Sfx.UiClick);
                }
            };
        }
        else row.TooltipText = string.Join("\n", v.Explain());
        return row;
    }

    /// <summary>Shows the explanation of an attribute (0.31: a click on its row; tests).</summary>
    public void Select(string attribute)
    {
        if (attribute == _selected || AttributeDatabase.Get(attribute) == null) return;
        _selected = attribute;
        // 0.31: by id (node names lose the dots of "hero.damage", so the old name compare never highlighted the selection)
        foreach (var (id, row) in _statRows)
            if (IsInstanceValid(row)) row.AddThemeStyleboxOverride("panel", StatStyle(id == _selected));
        ShowExplain();
    }

    void ShowExplain()
    {
        var def = AttributeDatabase.Get(_selected);
        if (def == null)
        {
            _explain.Text = "";
            return;
        }
        var v = def.Target == "hero" ? Value(def.Id) : ModifierPipeline.Evaluate(def, null, ModifierPipeline.TechSources(def, Team));
        _explainTitle.Text = def.Name;
        _explain.Text = (def.Description.Length > 0 ? def.Description + "\n" : "") + string.Join("\n", v.Explain());
    }

    // ---------------------------------------------------------------- tests

    /// <summary>"Schaden 5 5,75" of a shown attribute row, or "" (tests).</summary>
    public string RowText(string attribute) => _rowTexts.GetValueOrDefault(attribute, "");

    /// <summary>0.31: screen rectangle of a value row ("Stat_hero.damage"), empty if not shown (tests).</summary>
    public Rect2 StatRowRect(string attribute) =>
        IsOpen && _statRows.TryGetValue(attribute, out var r) && IsInstanceValid(r) && r.IsVisibleInTree() ? r.GetGlobalRect() : new Rect2();

    readonly Dictionary<string, Control> _statRows = new();

    /// <summary>0.31: screen rectangle of a skill card, empty if not shown (tests).</summary>
    public Rect2 NodeRect(string node) => IsOpen && _nodeCards.TryGetValue(node, out var c) && IsInstanceValid(c.Card) && c.Card.IsVisibleInTree() ? c.Card.GetGlobalRect() : new Rect2();

    /// <summary>Screen rectangle of a named button ("Unsocket0", "Socket_item.rune_strength"), empty if not shown (tests).</summary>
    public Rect2 ButtonRect(string name) =>
        IsOpen && _buttons.TryGetValue(name, out var b) && IsInstanceValid(b) ? UiReveal.Rect(b) : new Rect2(); // 0.31: scrolled into view
}
