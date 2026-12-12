using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

// 0.36 (agent E, playtest feedback): the character window is the hero half of the combined window on E
// (HeroInventoryDock): placed left of the inventory (Dock; 0.38: the inventory keeps its place at the right edge), its columns wrap when narrow, items of the inventory
// can be dragged straight onto a rune slot, a gear slot or an equipment slot (only the fitting ones light up while
// dragging), and whatever just went into a slot is outlined green with "Eingesetzt"/"Angelegt" for a moment.
public partial class CharacterWindow
{
    /// <summary>Raised after the window closed (Close, ×, Esc, the key).</summary>
    public event Action Closed;
    /// <summary>0.36: the panel's screen rectangle in the combined window (null = centred on its own, as before).</summary>
    public Rect2? Dock { get; set; }
    /// <summary>0.36: what the hero key does (the combined window, HeroInventoryDock); null = toggle this window alone.</summary>
    public System.Action KeyToggle { get; set; }
    /// <summary>0.36: screen rectangle of the panel while open (tests, the combined window).</summary>
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    Label _keyLabel;
    readonly Dictionary<string, (InventoryDropCard Card, Func<string, bool> Accepts)> _dropCards = new();
    readonly Dictionary<string, double> _flashUntil = new();
    Dictionary<string, string> _seen;
    const double FlashSeconds = 2.5;

    static double Now => Time.GetTicksMsec() / 1000.0;

    static HFlowContainer Flow(int separation)
    {
        var f = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        f.AddThemeConstantOverride("h_separation", separation);
        f.AddThemeConstantOverride("v_separation", separation);
        return f;
    }

    static string KeyText()
    {
        string k = Core.InputSetup.DescribeAction("toggle_character", 0, shortForm: true);
        string e = Core.InputSetup.DescribeAction("toggle_inventory", 0, shortForm: true);
        return !string.IsNullOrEmpty(k) ? "Taste " + k : !string.IsNullOrEmpty(e) ? $"Taste {e} (mit dem Inventar)" : "";
    }

    /// <summary>0.36: shows the tab where an item goes (runes: Werte und Runen; equipment, weapons, tools: Ausrüstung).</summary>
    public void ShowFor(string item)
    {
        if (string.IsNullOrEmpty(item)) return;
        if (RuneRules.IsRune(item)) ShowTab(TabRunes);
        else if (EquipmentRules.IsEquipment(item) || GearRules.SlotFor(item) >= 0) ShowTab(TabEquipment);
    }

    /// <summary>0.36: keys of the slots outlined right now ("rune0", "gear1", "equip2"; tests).</summary>
    public IEnumerable<string> Flashing
    {
        get
        {
            double now = Now;
            foreach (var (k, until) in _flashUntil)
                if (until > now) yield return k;
        }
    }

    /// <summary>0.36: keys of the drop targets lit for the item being dragged (tests).</summary>
    public List<string> DropTargetsFor(string item)
    {
        var list = new List<string>();
        foreach (var (k, d) in _dropCards)
            if (IsInstanceValid(d.Card) && d.Card.IsVisibleInTree() && d.Accepts(item)) list.Add(k);
        return list;
    }

    /// <summary>0.36: screen rectangle of a drop target ("rune0", "gear0", "equip1"), empty if not shown (tests).</summary>
    public Rect2 DropRect(string key) =>
        IsOpen && _dropCards.TryGetValue(key, out var d) && IsInstanceValid(d.Card) && d.Card.IsVisibleInTree() ? UiReveal.Rect(d.Card) : new Rect2();

    /// <summary>0.36: drops an inventory slot on a target as if dragged there (tests); false if it does not fit.</summary>
    public bool DropOn(string key, int inventorySlot)
    {
        if (!_dropCards.TryGetValue(key, out var d) || !IsInstanceValid(d.Card) || d.Card.Dropped == null) return false;
        if (!d.Card.Fits(inventorySlot)) return false;
        d.Card.Dropped(inventorySlot);
        return true;
    }

    void RegisterDrop(InventoryDropCard card, string key, Func<string, bool> accepts, Action<int> drop)
    {
        card.Accepts = slot =>
        {
            var inv = _session?.Inventory;
            return inv != null && slot >= 0 && slot < inv.SlotCount && !inv[slot].IsEmpty && accepts(inv[slot].Item);
        };
        card.Dropped = slot =>
        {
            drop(slot);
            Core.AudioManager.Play(Core.Sfx.UiClick);
        };
        card.Flash = IsFlashing(key);
        _dropCards[key] = (card, accepts);
    }

    bool IsFlashing(string key) => _flashUntil.TryGetValue(key, out double until) && until > Now;

    void AddFlashLabel(Container box, string key, string text)
    {
        if (!IsFlashing(key)) return;
        var l = CraftingStyle.Text("✓ " + text, 12, UiTheme.Positive, bold: true);
        l.Name = "Flash";
        box.AddChild(l);
    }

    Dictionary<string, string> Snapshot()
    {
        var d = new Dictionary<string, string>();
        var slots = Slots;
        for (int i = 0; i < slots.Count; i++) d["rune" + i] = slots[i];
        var inv = _session?.Inventory;
        for (int i = 0; i < GearRules.SlotCount; i++) d["gear" + i] = inv == null ? null : inv.Gear(i).IsEmpty ? null : inv.Gear(i).Item + ":" + inv.Gear(i).Wear;
        var g = _session?.Progress;
        for (int i = 0; i < EquipmentRules.SlotCount; i++) d["equip" + i] = g?.EquippedIn(i);
        return d;
    }

    void ArmFlash()
    {
        _flashUntil.Clear();
        _seen = Snapshot();
    }

    /// <summary>Start of Refresh: compares the slots with the last refresh; a slot that got something lights up.</summary>
    void TrackChanges()
    {
        _dropCards.Clear();
        if (_seen == null || !Visible) return;
        var now = Snapshot();
        foreach (var (k, v) in now)
            if (v != null && (!_seen.TryGetValue(k, out var old) || old != v)) _flashUntil[k] = Now + FlashSeconds;
        _seen = now;
    }

    void ProcessDock()
    {
        double now = Now;
        List<string> over = null;
        foreach (var (k, until) in _flashUntil)
            if (until <= now) (over ??= new()).Add(k);
        if (over != null)
        {
            foreach (var k in over) _flashUntil.Remove(k);
            _dirty = true;
        }
        // While an inventory slot is dragged the fitting targets are outlined.
        var vp = GetViewport();
        int slot = -1;
        bool dragging = vp != null && vp.GuiIsDragging() && InventoryWindow.TryGetDrag(vp.GuiGetDragData(), out slot);
        foreach (var (_, d) in _dropCards)
            if (IsInstanceValid(d.Card)) d.Card.Highlight = dragging && d.Card.Fits(slot);
    }
}

/// <summary>
/// 0.36: a card of the hero half that takes an inventory slot dragged onto it (rune slot, gear slot, equipment slot).
/// Outlined while a fitting item is dragged (Highlight) and right after something went in (Flash).
/// </summary>
public partial class InventoryDropCard : PanelContainer
{
    public Func<int, bool> Accepts;
    public Action<int> Dropped;
    bool _highlight, _flash;

    public bool Highlight
    {
        get => _highlight;
        set
        {
            if (_highlight == value) return;
            _highlight = value;
            QueueRedraw();
        }
    }

    public bool Flash
    {
        get => _flash;
        set
        {
            if (_flash == value) return;
            _flash = value;
            QueueRedraw();
        }
    }

    public bool Fits(int slot) => Accepts?.Invoke(slot) == true;

    public override bool _CanDropData(Vector2 atPosition, Variant data) => InventoryWindow.TryGetDrag(data, out int slot) && Fits(slot);

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (InventoryWindow.TryGetDrag(data, out int slot) && Fits(slot)) Dropped?.Invoke(slot);
    }

    public override void _Draw()
    {
        if (!_highlight && !_flash) return;
        var c = _highlight ? UiTheme.AccentHover : UiTheme.Positive;
        DrawRect(new Rect2(Vector2.Zero, Size).Grow(-1), c, false, 3f);
    }
}
