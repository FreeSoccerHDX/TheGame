using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.16 hero progression in the character window (roadmap stages 38-39): the level with the experience in the header
// and three tabs: "Werte und Runen" (stages 35-36), "Ausrüstung" (0.34: weapon and tool slots; worn items: Kopf, Körper,
// Amulett) and "Skillbäume" (Kämpfer, Baumeister, Sammler: learn a node by click, reset for
// a cost from the stockpile, the unlocked abilities). Every change is a command the server checks.
public partial class CharacterWindow
{
    public const int TabRunes = 0, TabEquipment = 1, TabSkills = 2;
    static readonly string[] TabNames = { "Werte und Runen", "Ausrüstung", "Skillbäume" };

    Label _levelLabel;
    readonly List<Button> _tabButtons = new();
    Control _runeBody;
    HFlowContainer _equipPanel; // 0.36: wraps in the narrow hero half
    VBoxContainer _equipSlots, _equipBag, _equipStats;
    VBoxContainer _skillPanel;
    HeroProgress _progress;
    int _tab;
    // 0.31: content scrolls inside the fixed window; the skill selected by click and its detail area.
    ScrollContainer _content;
    PanelContainer _skillDetailBox;
    Label _skillDetailTitle, _skillDetail;
    string _selectedNode;
    readonly Dictionary<string, (PanelContainer Card, StyleBoxFlat Normal, StyleBoxFlat Hover, StyleBoxFlat Selected)> _nodeCards = new();

    /// <summary>0.31: id of the skill selected by click (null = none).</summary>
    public string SelectedNode => _selectedNode;
    /// <summary>0.31: the detail text of the selected skill as shown (tests).</summary>
    public string SkillDetailText => _skillDetail?.Text ?? "";

    /// <summary>The tab shown (TabRunes, TabEquipment, TabSkills).</summary>
    public int Tab => _tab;
    /// <summary>"Stufe 3 · 45 / 141 EP · 1 Skillpunkt" as shown in the header (tests).</summary>
    public string LevelText => _levelLabel?.Text ?? "";

    void BuildHeroTabs(VBoxContainer col, HBoxContainer header, Control body)
    {
        _runeBody = body;
        _levelLabel = CraftingStyle.Text("", 15, UiTheme.Warning, bold: true);
        _levelLabel.Name = "Level";
        header.AddChild(_levelLabel);
        header.MoveChild(_levelLabel, 1);

        var tabs = CraftingStyle.Quiet(UiTheme.HBox(6));
        tabs.Name = "Tabs";
        col.AddChild(tabs);
        col.MoveChild(tabs, body.GetIndex());
        for (int i = 0; i < TabNames.Length; i++)
        {
            var b = CraftingStyle.SmallButton(TabNames[i], 160, 32, 15);
            b.Name = "Tab" + i;
            int tab = i;
            b.Pressed += () => ShowTab(tab);
            tabs.AddChild(b);
            _tabButtons.Add(b);
        }

        _equipPanel = Flow(16);
        _equipPanel.Name = "Equipment";
        _equipPanel.Visible = false;
        col.AddChild(_equipPanel);
        var left = CraftingStyle.Quiet(UiTheme.VBox(8));
        left.CustomMinimumSize = new Vector2(430, 0);
        _equipPanel.AddChild(left);
        left.AddChild(CraftingStyle.Text("Angelegt", 17, UiTheme.Text, bold: true));
        _equipSlots = CraftingStyle.Quiet(UiTheme.VBox(6));
        left.AddChild(_equipSlots);
        var right = CraftingStyle.Quiet(UiTheme.VBox(8));
        right.CustomMinimumSize = new Vector2(440, 0);
        _equipPanel.AddChild(right);
        right.AddChild(CraftingStyle.Text("Ausrüstung im Inventar", 17, UiTheme.Text, bold: true));
        var hint = CraftingStyle.Text("Anlegen hier oder per Rechtsklick im Inventar. Fellkappe, Fellwams und Glücksbringer entstehen an der Werkbank; " +
                                      "das Wolfszahn-Amulett findest du selten bei Wölfen und Banditen. Schwert, Speer, Bogen und Pfeile macht die Waffenwerkbank.", 13, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(440, 0);
        right.AddChild(hint);
        _equipBag = CraftingStyle.Quiet(UiTheme.VBox(6));
        right.AddChild(_equipBag);
        right.AddChild(UiTheme.Spacer(4));
        right.AddChild(CraftingStyle.Text("Werte mit allem, was der Held trägt und gelernt hat", 15, UiTheme.Text, bold: true));
        _equipStats = CraftingStyle.Quiet(UiTheme.VBox(4));
        right.AddChild(_equipStats);

        _skillPanel = CraftingStyle.Quiet(UiTheme.VBox(10));
        _skillPanel.Name = "Skills";
        _skillPanel.Visible = false;
        col.AddChild(_skillPanel);

        // 0.31: the tab pages scroll inside one fixed area, so the window keeps its size on every tab.
        _content = new ScrollContainer { Name = "Content", SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Auto };
        var inner = CraftingStyle.Quiet(UiTheme.VBox(0));
        inner.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _content.AddChild(inner);
        int at = body.GetIndex();
        col.AddChild(_content);
        col.MoveChild(_content, at);
        foreach (var page in new[] { body, _equipPanel, (Control)_skillPanel })
        {
            col.RemoveChild(page);
            inner.AddChild(page);
        }
        // 0.31: details of the skill selected by click, always in the same place below the trees.
        _skillDetailBox = new PanelContainer { Name = "SkillDetail", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, 128), Visible = false };
        _skillDetailBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(_skillDetailBox);
        var dv = CraftingStyle.Quiet(UiTheme.VBox(3));
        _skillDetailBox.AddChild(dv);
        _skillDetailTitle = CraftingStyle.Text("Skill-Details", 15, UiTheme.AccentHover, bold: true);
        _skillDetailTitle.ClipText = true;
        dv.AddChild(_skillDetailTitle);
        var ds = new ScrollContainer { CustomMinimumSize = new Vector2(0, 86), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        dv.AddChild(ds);
        _skillDetail = CraftingStyle.Text("", 13, UiTheme.Text);
        _skillDetail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _skillDetail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        ds.AddChild(_skillDetail);
        StyleTabs();
    }

    void SubscribeHero()
    {
        SubscribeIntel(); // 0.30
        if (_session == null || _progress == _session.Progress) return;
        if (_progress != null) _progress.Changed -= MarkDirty;
        _progress = _session.Progress;
        if (_progress != null) _progress.Changed += MarkDirty;
    }

    void UnsubscribeHero()
    {
        if (_progress != null) _progress.Changed -= MarkDirty;
        _progress = null;
        if (_intelVillage != null) _intelVillage.Changed -= OnVillageIntel; // 0.30
        _intelVillage = null;
    }

    // 0.30: the worker intelligence ladder of the "Führung" nodes follows the team's level (not every stock change).
    VillageStore _intelVillage;
    int _intelSeen = -1;

    void SubscribeIntel()
    {
        if (_session == null || _intelVillage == _session.Village) return;
        if (_intelVillage != null) _intelVillage.Changed -= OnVillageIntel;
        _intelVillage = _session.Village;
        if (_intelVillage != null) _intelVillage.Changed += OnVillageIntel;
    }

    void OnVillageIntel(int team)
    {
        if (team != VillageRules.LocalTeam) return;
        var r = _intelVillage?.RulesOf(team);
        int key = (r?.Level ?? IntelligenceRules.BaseLevel) * 10 + IntelligenceRules.StartOf(r);
        if (key == _intelSeen) return;
        _intelSeen = key;
        _dirty = true;
    }

    /// <summary>Shows a tab (buttons, tests).</summary>
    public void ShowTab(int tab)
    {
        int next = Math.Clamp(tab, 0, TabNames.Length - 1);
        if (next != _tab && _content != null) _content.ScrollVertical = 0;
        _tab = next;
        StyleTabs();
        _dirty = true;
    }

    void StyleTabs()
    {
        if (_runeBody == null) return;
        _runeBody.Visible = _tab == TabRunes;
        _equipPanel.Visible = _tab == TabEquipment;
        _skillPanel.Visible = _tab == TabSkills;
        if (_skillDetailBox != null) _skillDetailBox.Visible = _tab == TabSkills;
        for (int i = 0; i < _tabButtons.Count; i++)
        {
            var b = _tabButtons[i];
            b.AddThemeStyleboxOverride("normal", i == _tab ? CraftingStyle.RowSelected : CraftingStyle.Row);
            b.AddThemeColorOverride("font_color", i == _tab ? UiTheme.Text : UiTheme.TextDim);
            _buttons["Tab" + i] = b;
        }
    }

    HeroProgress Progress => _session?.Progress ?? new HeroProgress();

    void RefreshHero()
    {
        if (_levelLabel == null) return;
        var g = Progress;
        int level = g.Level, need = SkillRules.XpForNext(level), from = SkillRules.XpToReach(level);
        string xp = need <= 0 ? "höchste Stufe" : $"{g.Xp - from} / {need} EP";
        _levelLabel.Text = $"Stufe {level} · {xp}" + (g.Points > 0 ? $" · {g.Points} Skillpunkt{(g.Points == 1 ? "" : "e")}" : "");
        _tabButtons[TabSkills].Text = TabNames[TabSkills] + (g.Points > 0 ? $" ({g.Points})" : "");
        StyleTabs();
        Clear(_equipSlots);
        Clear(_equipBag);
        Clear(_equipStats);
        Clear(_skillPanel);
        _nodeCards.Clear();
        if (_tab == TabEquipment) FillEquipment(g);
        if (_tab == TabSkills) FillSkills(g);
        ShowSkillDetail();
    }

    // ---------------------------------------------------------------- equipment

    void FillEquipment(HeroProgress g)
    {
        // 0.34: weapon and tool slots first (they take no room in the inventory), then the worn equipment.
        var inv = _session?.Inventory;
        _equipSlots.AddChild(CraftingStyle.Text("Waffe und Werkzeuge", 15, UiTheme.Warning, bold: true));
        for (int i = 0; i < GearRules.SlotCount; i++) _equipSlots.AddChild(GearRow(i, inv?.Gear(i) ?? ItemStack.Empty));
        var weapon = CombatRules.HeroWeapon(inv);
        bool ranged = weapon.Item != null && GearRules.IsRanged(ItemDatabase.Get(weapon.Item));
        string fight = (weapon.Item == null ? $"Kampf: mit den Fäusten · Schaden {AttributeFormat.Number(weapon.Damage, 1)}"
            : weapon.Slot == GearRules.Weapon ? $"Kampf: {ItemDatabase.NameOf(weapon.Item)} · Schaden {AttributeFormat.Number(weapon.Damage, 1)}"
            : $"Kampf ohne Waffe: {ItemDatabase.NameOf(weapon.Item)} (schwächer) · Schaden {AttributeFormat.Number(weapon.Damage, 1)}")
            + " · " + WeaponReachText.Of(weapon.Reach, ranged) + (ranged ? $" · {inv?.Count(GearRules.Arrows) ?? 0} Pfeile" : ""); // 0.36: the attack range of every weapon
        var bowItem = inv?.Gear(GearRules.Weapon).Item; // 0.40: a bow without arrows is not used: say so and where they are made
        bool noArrows = bowItem != null && GearRules.IsRanged(ItemDatabase.Get(bowItem)) && inv.Count(GearRules.Arrows) == 0;
        if (noArrows) fight += "\n" + CraftSources.NoArrows(_session?.Tech?.Of(VillageRules.LocalTeam));
        var fightLabel = CraftingStyle.Text(fight, 13, noArrows ? UiTheme.Warning : UiTheme.TextDim);
        fightLabel.Name = "FightText";
        fightLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        fightLabel.CustomMinimumSize = new Vector2(400, 0);
        _equipSlots.AddChild(fightLabel);
        _rowTexts["fight"] = fight;
        _equipSlots.AddChild(UiTheme.Spacer(4));
        _equipSlots.AddChild(CraftingStyle.Text("Kleidung und Schmuck", 15, UiTheme.Warning, bold: true));
        for (int i = 0; i < EquipmentRules.SlotCount; i++)
        {
            string item = g.EquippedIn(i);
            _equipSlots.AddChild(EquipRow(EquipmentRules.SlotName(i), item, item == null ? "leer" : string.Join(", ", EquipmentRules.EffectLines(item)),
                item == null ? null : "Ablegen", i));
        }
        bool any = false;
        if (inv != null)
            for (int i = 0; i < inv.SlotCount; i++)
            {
                var s = inv[i];
                if (s.IsEmpty) continue;
                if (EquipmentRules.IsEquipment(s.Item)) _equipBag.AddChild(EquipBagRow(i, s.Item));
                else if (GearRules.SlotFor(s.Item) >= 0) _equipBag.AddChild(GearBagRow(i, s, inv));
                else continue;
                any = true;
            }
        if (!any) _equipBag.AddChild(CraftingStyle.Text("Keine Ausrüstung, Waffen oder Werkzeuge im Inventar.", 14, UiTheme.TextDim));
        foreach (var id in new[] { HeroStats.Health, HeroStats.Armor, HeroStats.Damage, HeroStats.WorkSpeed, HeroStats.GatherSpeed })
            if (AttributeDatabase.Get(id) is { } def) _equipStats.AddChild(StatRow(def, Value(id), selectable: false));
    }

    /// <summary>0.34: one gear slot (Waffe, Axt, Spitzhacke, Werkzeug) with its item, wear and "Ablegen".</summary>
    Control GearRow(int slot, ItemStack s)
    {
        var row = new InventoryDropCard { Name = $"Gear{slot}", MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
        RegisterDrop(row, "gear" + slot, it => GearRules.SlotFor(it) == slot, i => _session?.Actions?.Send(new EquipCommand(i))); // 0.36
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.AddChild(h);
        var slotLabel = CraftingStyle.Text(GearRules.SlotName(slot), 13, UiTheme.TextDim);
        slotLabel.CustomMinimumSize = new Vector2(84, 0);
        h.AddChild(slotLabel);
        if (!s.IsEmpty) h.AddChild(CraftingStyle.Icon(s.Item, 38));
        else h.AddChild(new Control { CustomMinimumSize = new Vector2(38, 38), MouseFilter = MouseFilterEnum.Ignore });
        var v = CraftingStyle.Quiet(UiTheme.VBox(1));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(v);
        v.AddChild(CraftingStyle.Text(s.IsEmpty ? "–" : ItemDatabase.NameOf(s.Item), 14, s.IsEmpty ? UiTheme.TextDim : UiTheme.Text, bold: !s.IsEmpty));
        AddFlashLabel(v, "gear" + slot, "Angelegt");
        var def = ItemDatabase.Get(s.Item);
        string detail = s.IsEmpty ? GearRules.SlotHint(slot)
            : slot == GearRules.Weapon ? $"Schaden {AttributeFormat.Number(def?.Damage ?? 0, 1)} · {WeaponReachText.OfItem(def)}" + (GearRules.IsRanged(def) ? " · braucht Pfeile" : "") // 0.36: Angriffsreichweite
            : $"Arbeitstempo ×{AttributeFormat.Number(def?.ToolPower ?? 1, 2)}";
        string wear = s.IsEmpty ? "" : ToolWear.Text(s.Item, s.Wear);
        if (wear.Length > 0) detail += " · " + wear;
        var t = CraftingStyle.Text(detail, 12, s.IsEmpty ? UiTheme.TextDim : UiTheme.Positive);
        t.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        t.CustomMinimumSize = new Vector2(200, 0);
        v.AddChild(t);
        if (!s.IsEmpty)
        {
            var b = CraftingStyle.SmallButton("Ablegen", 92, 30, 14);
            b.Name = $"UnequipGear{slot}";
            b.TooltipText = "Zurück ins Inventar. Der Platz bleibt leer, bis du wieder etwas anlegst.";
            _buttons[b.Name] = b;
            int i = slot;
            b.Pressed += () => _session?.Actions?.Send(new UnequipGearCommand(i));
            h.AddChild(b);
        }
        row.TooltipText = $"{GearRules.SlotName(slot)}\n{GearRules.SlotHint(slot)}\n{GearRules.TextHint}";
        _rowTexts[$"gear{slot}"] = s.IsEmpty ? "" : s.Item;
        if (slot == GearRules.Weapon) _rowTexts["weapon"] = s.IsEmpty ? "" : s.Item;
        return row;
    }

    /// <summary>0.34: a weapon or tool in the bag with "Anlegen" / "Tauschen".</summary>
    Control GearBagRow(int invSlot, ItemStack s, Inventory inv)
    {
        var row = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.AddChild(h);
        h.AddChild(CraftingStyle.Icon(s.Item, 38));
        var v = CraftingStyle.Quiet(UiTheme.VBox(1));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(v);
        int slot = GearRules.SlotFor(s.Item);
        v.AddChild(CraftingStyle.Text($"{ItemDatabase.NameOf(s.Item)} · {GearRules.SlotName(slot)}", 14, UiTheme.Text, bold: true));
        string wear = ToolWear.Text(s.Item, s.Wear);
        v.AddChild(CraftingStyle.Text(wear.Length > 0 ? wear : GearRules.SlotHint(slot), 12, UiTheme.TextDim));
        var worn = inv.Gear(slot);
        var b = CraftingStyle.SmallButton(worn.IsEmpty ? "Anlegen" : "Tauschen", 92, 30, 14);
        b.Name = "EquipGear";
        _buttons.TryAdd("EquipGear_" + s.Item, b);
        b.TooltipText = worn.IsEmpty ? $"In den Platz {GearRules.SlotName(slot)} legen" : $"Statt {ItemDatabase.NameOf(worn.Item)} nehmen";
        int i = invSlot;
        b.Pressed += () => _session?.Actions?.Send(new EquipCommand(i));
        h.AddChild(b);
        return row;
    }

    Control EquipRow(string slotName, string item, string text, string button, int slot)
    {
        var row = new InventoryDropCard { Name = slot < 0 ? "Weapon" : $"Equip{slot}", MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
        if (slot >= 0) RegisterDrop(row, "equip" + slot, it => EquipmentRules.IsEquipment(it) && EquipmentRules.SlotOf(it) == slot, i => _session?.Actions?.Send(new EquipCommand(i))); // 0.36
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.AddChild(h);
        var slotLabel = CraftingStyle.Text(slotName, 13, UiTheme.TextDim);
        slotLabel.CustomMinimumSize = new Vector2(64, 0);
        h.AddChild(slotLabel);
        if (item != null) h.AddChild(CraftingStyle.Icon(item, 38));
        else h.AddChild(new Control { CustomMinimumSize = new Vector2(38, 38), MouseFilter = MouseFilterEnum.Ignore });
        var v = CraftingStyle.Quiet(UiTheme.VBox(1));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(v);
        v.AddChild(CraftingStyle.Text(item == null ? (slot < 0 ? "Keine Waffe" : "–") : ItemDatabase.NameOf(item), 14, item == null ? UiTheme.TextDim : UiTheme.Text, bold: item != null));
        if (slot >= 0) AddFlashLabel(v, "equip" + slot, "Angelegt");
        var t = CraftingStyle.Text(text, 12, slot >= 0 && item != null ? UiTheme.Positive : UiTheme.TextDim);
        t.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        t.CustomMinimumSize = new Vector2(220, 0);
        v.AddChild(t);
        if (button != null)
        {
            var b = CraftingStyle.SmallButton(button, 92, 30, 14);
            b.Name = $"Unequip{slot}";
            _buttons[b.Name] = b;
            int s = slot;
            b.Pressed += () => _session?.Actions?.Send(new UnequipCommand(s));
            h.AddChild(b);
        }
        if (item != null) row.TooltipText = EquipmentRules.IsEquipment(item) ? EquipmentRules.TooltipText(item) : EquipmentRules.TextWeaponHint;
        _rowTexts[slot < 0 ? "weapon" : $"equip{slot}"] = item ?? "";
        return row;
    }

    Control EquipBagRow(int invSlot, string item)
    {
        var row = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.AddChild(h);
        h.AddChild(CraftingStyle.Icon(item, 38));
        var v = CraftingStyle.Quiet(UiTheme.VBox(1));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(v);
        int slot = EquipmentRules.SlotOf(item);
        v.AddChild(CraftingStyle.Text($"{ItemDatabase.NameOf(item)} · {EquipmentRules.SlotName(slot)}", 14, UiTheme.Text, bold: true));
        v.AddChild(CraftingStyle.Text(string.Join(", ", EquipmentRules.EffectLines(item)), 12, UiTheme.Positive));
        string worn = Progress.EquippedIn(slot);
        var b = CraftingStyle.SmallButton(worn == null ? "Anlegen" : "Tauschen", 92, 30, 14);
        b.Name = "Equip";
        _buttons.TryAdd("Equip_" + item, b);
        b.TooltipText = worn == null ? $"In den Platz {EquipmentRules.SlotName(slot)} anlegen" : $"Statt {ItemDatabase.NameOf(worn)} anlegen";
        int i = invSlot;
        b.Pressed += () => _session?.Actions?.Send(new EquipCommand(i));
        h.AddChild(b);
        row.TooltipText = EquipmentRules.TooltipText(item);
        return row;
    }

    // ---------------------------------------------------------------- skill trees

    void FillSkills(HeroProgress g)
    {
        var top = CraftingStyle.Quiet(UiTheme.HBox(12));
        _skillPanel.AddChild(top);
        var free = Badge(g.Points > 0 ? $"{PointsText(g.Points)} frei" : "0 Punkte frei", 18, g.Points > 0 ? UiTheme.Positive : UiTheme.TextDim);
        free.Name = "FreePoints";
        _rowTexts["points"] = g.Points > 0 ? $"{PointsText(g.Points)} frei" : "0 Punkte frei";
        top.AddChild(free);
        var info = CraftingStyle.Text($"Je Stufe {SkillDatabase.Data.Levels.PointsPerLevel} Punkt · Erfahrung durch Kämpfe, Bauen, Mitarbeit und Forschung", 13, UiTheme.TextDim);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(info);
        var reset = CraftingStyle.SmallButton($"Zurücksetzen ({SkillRules.ResetCostText()})", 0, 30, 13);
        reset.Name = "ResetSkills";
        reset.Disabled = g.Skills.Count == 0;
        reset.TooltipText = "Alle Skills vergessen und die Punkte neu verteilen. Kosten aus dem Dorflager.";
        reset.Pressed += () => _session?.Actions?.Send(new ResetSkillsCommand());
        _buttons[reset.Name] = reset;
        top.AddChild(reset);

        var trees = Flow(12); // 0.36: the trees wrap in the narrow hero half
        _skillPanel.AddChild(trees);
        var skills = g.Skills.ToList();
        foreach (var t in SkillDatabase.Trees)
        {
            var column = new PanelContainer { Name = "Tree_" + t.Id, MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(296, 0) };
            column.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
            trees.AddChild(column);
            var v = CraftingStyle.Quiet(UiTheme.VBox(6));
            column.AddChild(v);
            int learned = t.Nodes.Count(n => skills.Contains(n.Id));
            v.AddChild(CraftingStyle.Text($"{t.Name}  {learned}/{t.Nodes.Count}", 17, new Color(t.Color), bold: true));
            var d = CraftingStyle.Text(t.Description, 12, UiTheme.TextDim);
            d.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            d.CustomMinimumSize = new Vector2(272, 0);
            v.AddChild(d);
            foreach (var n in t.Nodes.OrderBy(n => n.Row)) v.AddChild(NodeCard(g, skills, t, n));
        }

        var abilities = CraftingStyle.Quiet(UiTheme.VBox(3));
        _skillPanel.AddChild(abilities);
        abilities.AddChild(CraftingStyle.Text("Fähigkeiten", 15, UiTheme.Text, bold: true));
        foreach (var a in SkillDatabase.Abilities.OrderBy(a => a.Key))
        {
            bool on = SkillRules.Unlocked(skills, a.Id);
            string keyName = Core.InputSetup.DescribeAction("ability_" + a.Key, 0, shortForm: true);
            var node = SkillDatabase.Nodes.FirstOrDefault(n => n.Ability == a.Id);
            abilities.AddChild(CraftingStyle.Text($"Taste {keyName}: {a.Name} – {a.Description}" + (on ? "" : $" (gesperrt: Skill {node?.Name})"), 13, on ? UiTheme.Positive : UiTheme.TextDim));
        }
    }

    static string PointsText(int n) => n == 1 ? "1 Punkt" : $"{n} Punkte";

    /// <summary>A small coloured plate (price of a skill, free points).</summary>
    static PanelContainer Badge(string text, int size, Color color)
    {
        var b = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        b.AddThemeStyleboxOverride("panel", UiTheme.Box(color with { A = 0.16f }, 5, color with { A = 0.75f }, 1, 8, 1));
        b.AddChild(CraftingStyle.Text(text, size, color, bold: true));
        return b;
    }

    Control NodeCard(HeroProgress g, List<string> skills, SkillTree t, SkillNode n)
    {
        bool has = skills.Contains(n.Id);
        var intel = _session?.Village?.RulesOf(VillageRules.LocalTeam); // 0.30: worker intelligence ladder (start of the world, level now)
        string why = has ? null : SkillRules.CannotLearn(g.Xp, skills, n.Id, IntelligenceRules.StartOf(intel), intel?.Level ?? IntelligenceRules.BaseLevel);
        var card = new PanelContainer { Name = "Node_" + n.Id, MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand };
        var border = has ? new Color(t.Color) : why == null ? UiTheme.Warning : new Color(1, 1, 1, 0.07f);
        var bg = has ? new Color(t.Color).Darkened(0.72f) : new Color(0.055f, 0.10f, 0.135f, 0.95f);
        var normal = UiTheme.Box(bg, 7, border, has || why == null ? 2 : 1, 10, 6);
        var hover = UiTheme.Box(bg.Lightened(0.06f), 7, UiTheme.AccentHover, has || why == null ? 2 : 1, 10, 6);
        var selected = UiTheme.Box(bg.Lightened(0.1f), 7, UiTheme.AccentHover, 3, 10, 6);
        card.AddThemeStyleboxOverride("panel", n.Id == _selectedNode ? selected : normal);
        _nodeCards[n.Id] = (card, normal, hover, selected);
        // 0.31: click selects the skill (details below the trees); hover only highlights the card.
        string nodeId = n.Id;
        card.MouseEntered += () =>
        {
            if (nodeId != _selectedNode) card.AddThemeStyleboxOverride("panel", hover);
        };
        card.MouseExited += () => card.AddThemeStyleboxOverride("panel", nodeId == _selectedNode ? selected : normal);
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                SelectNode(nodeId);
                Core.AudioManager.Play(Core.Sfx.UiClick);
            }
        };
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        card.AddChild(h);
        var v = CraftingStyle.Quiet(UiTheme.VBox(1));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(v);
        var name = CraftingStyle.Text(n.Name, 14, has || why == null ? UiTheme.Text : UiTheme.TextDim, bold: true);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(name);
        // The price is on every card, above the button: green = enough points, red = not enough.
        var side = CraftingStyle.Quiet(UiTheme.VBox(4));
        side.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        side.CustomMinimumSize = new Vector2(76, 0);
        h.AddChild(side);
        string price = has ? "gelernt" : PointsText(n.Cost);
        bool enough = g.Points >= n.Cost;
        var badge = Badge(price, 14, has ? new Color(t.Color) : enough ? UiTheme.Positive : CraftingStyle.Missing);
        badge.GetChild<Label>(0).HorizontalAlignment = HorizontalAlignment.Center;
        side.AddChild(badge);
        var fx = CraftingStyle.Text(string.Join("\n", SkillRules.EffectLines(n)), 12, has || why == null ? UiTheme.Positive : UiTheme.TextDim);
        v.AddChild(fx);
        if (why != null)
        {
            var st = CraftingStyle.Text(why, 11, UiTheme.TextDim);
            st.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            st.CustomMinimumSize = new Vector2(160, 0);
            v.AddChild(st);
        }
        if (!has)
        {
            var b = CraftingStyle.SmallButton("Lernen", 72, 28, 13);
            b.Name = "Learn";
            b.Disabled = why != null;
            b.TooltipText = why ?? $"{n.Name} lernen ({PointsText(n.Cost)})";
            string id = n.Id;
            b.Pressed += () => _session?.Actions?.Send(new LearnSkillCommand(id));
            _buttons["Learn_" + n.Id] = b;
            side.AddChild(b);
        }
        _rowTexts["node:" + n.Id] = $"{n.Name} [{price}{(has ? "" : enough ? " grün" : " rot")}] {why}".TrimEnd();
        return card;
    }

    /// <summary>0.31: selects a skill (click on its card; tests): highlighted, its details in the fixed area below the trees.</summary>
    public void SelectNode(string id)
    {
        if (SkillDatabase.Node(id) == null) return;
        _selectedNode = id;
        foreach (var (key, c) in _nodeCards)
            if (IsInstanceValid(c.Card)) c.Card.AddThemeStyleboxOverride("panel", key == id ? c.Selected : c.Normal);
        ShowSkillDetail();
    }

    void ShowSkillDetail()
    {
        if (_skillDetail == null) return;
        var n = _selectedNode != null ? SkillDatabase.Node(_selectedNode) : null;
        if (n == null)
        {
            _skillDetailTitle.Text = "Skill-Details";
            _skillDetail.Text = "Klicke auf einen Skill, um seine Wirkung, Voraussetzungen und Kosten hier zu sehen.";
            return;
        }
        var g = Progress;
        var skills = g.Skills.ToList();
        var tree = SkillDatabase.Trees.FirstOrDefault(t => t.Nodes.Any(x => x.Id == n.Id));
        bool has = skills.Contains(n.Id);
        var intel = _session?.Village?.RulesOf(VillageRules.LocalTeam);
        string why = has ? null : SkillRules.CannotLearn(g.Xp, skills, n.Id, IntelligenceRules.StartOf(intel), intel?.Level ?? IntelligenceRules.BaseLevel);
        _skillDetailTitle.Text = $"{n.Name}" + (tree != null ? $" · {tree.Name}" : "");
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(n.Description)) lines.Add(n.Description);
        var fx = SkillRules.EffectLines(n).ToList();
        if (fx.Count > 0) lines.Add("Wirkung: " + string.Join(", ", fx));
        if (n.Requires.Count > 0) lines.Add("Benötigt: " + string.Join(", ", n.Requires.Select(r => SkillDatabase.Node(r)?.Name ?? r)));
        if (n.MinLevel > 0) lines.Add($"Ab Stufe {n.MinLevel}");
        if (!has) lines.Add($"Preis: {PointsText(n.Cost)} (du hast {g.Points})");
        lines.Add(has ? "Status: gelernt" : why == null ? "Status: lernbar" : $"Status: {why}");
        _skillDetail.Text = string.Join("\n", lines);
    }
}
