using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Overlay of the worker selection (0.11, created by World.UnitView on its own canvas layer below
/// the menus): the selection rectangle while dragging, a small panel with the selected workers
/// (count, jobs, load) above the hint bar and the button "Untätige Arbeiter (n)" at the top right.
/// </summary>
public partial class UnitPanel : Control
{
    readonly Panel _rect;
    readonly PanelContainer _panel;
    readonly Label _title;
    readonly Label _jobs;
    /// <summary>0.17: worker intelligence level of the team and the squad of a single worker.</summary>
    readonly Label _intel;
    readonly Label _hint;
    readonly Button _idle;
    // 0.13: inventory of a single selected worker (fixed tool and carry slots).
    readonly HBoxContainer _inventory;
    readonly UnitSlotView[] _toolSlots = new UnitSlotView[UnitRules.ToolSlots];
    readonly UnitSlotView[] _carrySlots = new UnitSlotView[UnitRules.CarrySlots];
    string _inventoryText = "";
    /// <summary>0.13: "Trägt: 7/10 Holz" above the carry slots (one item kind split over the slots).</summary>
    Label _carryLabel;

    /// <summary>0.15: the worker's food slot (UnitFoodGroup; UnitControl sends the commands).</summary>
    public UnitFoodGroup Food { get; } = new() { Name = "Food" };
    /// <summary>0.30: the row "Selbstständigkeit" (worker intelligence levels 0-2; UnitControl sends the command).</summary>
    public UnitMindGroup Mind { get; } = new() { Name = "Mind" };
    /// <summary>0.34: the row "Haltung" of selected soldiers (stances, hold, patrol; UnitView sends the commands).</summary>
    public UnitStanceGroup Stance { get; } = new() { Name = "Stance", Visible = false };
    /// <summary>0.15: true if the hero has food to give to this worker (enables "Geben").</summary>
    public Func<Unit, bool> CanGiveFood { get; set; }

    /// <summary>"Untätige Arbeiter" was clicked.</summary>
    public event Action IdleClicked;

    /// <summary>The idle button (tests).</summary>
    public Button IdleButton => _idle;
    /// <summary>The selection panel (tests, screenshots).</summary>
    public PanelContainer SelectionPanel => _panel;
    /// <summary>Text of the selection panel (tests).</summary>
    public string PanelText => _panel.Visible ? $"{_title.Text} | {_jobs.Text}" + (_inventory.Visible ? " | " + _inventoryText : "") + (_intel.Visible ? " | " + _intel.Text : "")
                                                + (Mind.Visible ? " | " + Mind.StateText : "") + (Stance.Visible ? " | " + Stance.StateText : "") : ""; // 0.30; 0.34 stance
    /// <summary>0.17: the intelligence line ("Intelligenz Stufe 3 – Regeln · Trupp Holz (Regel 1)"; tests).</summary>
    public string IntelligenceText => _panel.Visible && _intel.Visible ? _intel.Text : "";
    /// <summary>0.13: the worker's tool slots and carry slots (tests, screenshots).</summary>
    public UnitSlotView[] ToolSlots => _toolSlots;
    public UnitSlotView[] CarrySlots => _carrySlots;
    /// <summary>0.13: the inventory row is shown (exactly one worker selected).</summary>
    public bool InventoryVisible => _panel.Visible && _inventory.Visible;
    /// <summary>0.36: screen rectangle of the selection panel while one worker's slots are shown (drop target for inventory items), else empty.</summary>
    public Rect2 WorkerDropRect => InventoryVisible && IsVisibleInTree() ? _panel.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, _panel.Size) : new Rect2();

    /// <summary>0.15: the controls of a selection, also in the hero mode (right click orders the selection, Alt+right click lets the hero walk).</summary>
    public const string HintText = "Rechtsklick: Befehl (Baum, Stein, Baustelle, Haufen, Boden) · Alt+Rechtsklick: Held läuft · Doppelklick: alle dieser Art · Esc oder Klick ins Leere: abwählen";

    /// <summary>Its place over the hint bar or above the open build menu.</summary>
    public BottomSlide Slide { get; } = new();
    float _hintWidth;
    string _hintMeasured;

    public override void _Process(double delta)
    {
        if (_panel.Visible && Slide.Room > 0)
        {
            // The hint wraps when the room beside the inventory is narrower than the line.
            if (_hintMeasured != _hint.Text)
            {
                _hintMeasured = _hint.Text;
                _hintWidth = Mathf.Ceil(_hint.GetThemeFont("font").GetStringSize(_hint.Text, HorizontalAlignment.Left, -1, _hint.GetThemeFontSize("font_size")).X) + 2f;
            }
            var min = new Vector2(Mathf.Min(_hintWidth, Slide.Room - 30f), 0);
            if (_hint.CustomMinimumSize != min) _hint.CustomMinimumSize = min;
        }
        Slide.Step(_panel, delta);
    }

    /// <summary>0.15: the hint line of the selection panel (tests).</summary>
    public string Hint => _panel.Visible && _hint.Visible ? _hint.Text : "";

    public UnitPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Create();

        _rect = new Panel { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        var box = new StyleBoxFlat { BgColor = new Color(0.45f, 1f, 0.5f, 0.12f), BorderColor = new Color(0.55f, 1f, 0.6f, 0.9f) };
        box.SetBorderWidthAll(2);
        _rect.AddThemeStyleboxOverride("panel", box);
        AddChild(_rect);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.82f), 8, new Color(0.45f, 1f, 0.5f, 0.5f), 1, 14, 8));
        _panel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetTop = _panel.OffsetBottom = BottomSlide.Rest;
        var v = UiTheme.VBox(2);
        _panel.AddChild(v);
        _title = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        _jobs = UiTheme.Label("", 14, UiTheme.TextDim);
        _hint = UiTheme.Label(HintText, 12, UiTheme.TextDim);
        _intel = UiTheme.Label("", 13, new Color(0.56f, 0.71f, 0.94f)); // 0.17: colour of the skill tree "Führung"
        _intel.Visible = false;
        _rested.HorizontalAlignment = HorizontalAlignment.Center;
        _rested.Visible = false;
        foreach (var l in new[] { _title, _jobs, _intel })
        {
            l.HorizontalAlignment = HorizontalAlignment.Center;
            v.AddChild(l);
        }
        v.AddChild(_rested); // 0.45
        v.AddChild(Mind); // 0.30
        v.AddChild(Stance); // 0.34
        _inventory = UiTheme.HBox(6);
        _inventory.Alignment = BoxContainer.AlignmentMode.Center;
        _inventory.MouseFilter = MouseFilterEnum.Ignore;
        _inventory.Visible = false;
        _inventory.AddChild(Group("Werkzeug", _toolSlots));
        var gap = new Control { CustomMinimumSize = new Vector2(14, 0), MouseFilter = MouseFilterEnum.Ignore };
        _inventory.AddChild(gap);
        _inventory.AddChild(Group("Trägt", _carrySlots, out _carryLabel));
        _inventory.AddChild(new Control { CustomMinimumSize = new Vector2(14, 0), MouseFilter = MouseFilterEnum.Ignore }); // 0.15
        _inventory.AddChild(Food);
        v.AddChild(_inventory);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(_hint);
        AddChild(_panel);

        // 0.42: a symbol with the count; Main puts it into the top bar beside the workers (ResourceBar.AttachIdle).
        _idle = UiTheme.Button("", 0, 30, 14);
        _idle.Name = "IdleWorkers";
        _idle.Icon = HudIcons.Idle;
        _idle.ExpandIcon = true;
        _idle.CustomMinimumSize = new Vector2(58, 30);
        _idle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _idle.Visible = false;
        _idle.FocusMode = FocusModeEnum.None;
        _idle.Pressed += () => IdleClicked?.Invoke();
        AddChild(_idle);
    }

    /// <summary>Shows the selection rectangle between two screen points; null hides it.</summary>
    public void ShowRect(Rect2? rect)
    {
        _rect.Visible = rect.HasValue;
        if (rect is not { } r) return;
        // Screen (viewport) coordinates → this control's coordinates (UI scaling).
        var inv = GetGlobalTransformWithCanvas().AffineInverse();
        var a = inv * r.Position;
        var b = inv * r.End;
        _rect.Position = new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y));
        _rect.Size = (b - a).Abs();
    }

    /// <summary>Selection panel: title ("3 Arbeiter ausgewählt") and the job line; empty title hides it.</summary>
    public void SetSelection(string title, string jobs)
    {
        _panel.Visible = !string.IsNullOrEmpty(title);
        _title.Text = title ?? "";
        _jobs.Text = jobs ?? "";
    }

    /// <summary>0.36: tooltip of the job line (why the selected workers wait; empty = none).</summary>
    public void SetJobsTooltip(string text)
    {
        _jobs.TooltipText = text ?? "";
        _jobs.MouseFilter = string.IsNullOrEmpty(text) ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
    }

    /// <summary>0.36: the job line as shown (tests).</summary>
    public string JobsText => _jobs.Text;

    /// <summary>0.30 military: the hint line (null = the workers' <see cref="HintText"/>).</summary>
    public void SetHint(string text) => _hint.Text = string.IsNullOrEmpty(text) ? HintText : text;

    /// <summary>0.17: the intelligence line under the jobs (null or empty hides it).</summary>
    public void SetIntelligence(string text)
    {
        _intel.Visible = !string.IsNullOrEmpty(text);
        _intel.Text = text ?? "";
    }

    static VBoxContainer Group(string title, UnitSlotView[] slots) => Group(title, slots, out _);

    static VBoxContainer Group(string title, UnitSlotView[] slots, out Label label)
    {
        var box = UiTheme.VBox(2);
        box.MouseFilter = MouseFilterEnum.Ignore;
        label = UiTheme.Label(title, 12, UiTheme.AccentHover, bold: true);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        box.AddChild(label);
        var row = UiTheme.HBox(4);
        row.MouseFilter = MouseFilterEnum.Ignore;
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = new UnitSlotView();
            row.AddChild(slots[i]);
        }
        box.AddChild(row);
        return box;
    }

    // 0.45: house bonus of a single selected worker (Housing45.cs), hidden without one.
    readonly Label _rested = UiTheme.Label("", 13, UiTheme.AccentHover);

    /// <summary>0.45: the world's day (the house bonus lasts until midnight); set before <see cref="SetUnit"/>.</summary>
    public int Today { get; set; }
    /// <summary>0.45: the line of the house bonus (empty = none; tests).</summary>
    public string RestedText => _rested.Visible ? _rested.Text : "";

    /// <summary>
    /// 0.13: the inventory of a single selected worker — tool slots (axe, pickaxe) with their durability
    /// and the carry slots (the load split over them, <paramref name="carryCapacity"/> in all); null hides it.
    /// </summary>
    public void SetUnit(Unit unit, int carryCapacity)
    {
        _inventory.Visible = unit != null;
        string rested = HousingRules.RestedText(unit, Today);
        _rested.Visible = rested.Length > 0;
        _rested.Text = rested;
        _rested.TooltipText = rested.Length > 0 ? "Er hat letzte Nacht in einem Haus geschlafen." : "";
        _rested.MouseFilter = rested.Length > 0 ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        if (unit == null)
        {
            _inventoryText = "";
            return;
        }
        var parts = new System.Collections.Generic.List<string>();
        for (int i = 0; i < _toolSlots.Length; i++)
        {
            string item = unit.ToolIn(i), cls = UnitRules.ToolSlotClass(i);
            int wear = unit.WearIn(i);
            string caption = item == null ? $"keine {UnitRules.GameToolName(cls)}" : $"{ToolWear.Left(item, wear)}/{ToolWear.Max(item)}";
            // 0.15 toolmaking: what happens to an empty slot, and a warning when a tool is nearly used up.
            if (ToolMakingRules.SlotTripCaption(unit, i) is { } trip) caption = $"{UnitRules.GameToolName(cls)}: {trip}";
            bool low = item != null && ToolWear.Max(item) > 0 && ToolWear.Fraction(item, wear) < ToolMakingRules.LowShare;
            if (i == ShopToolRules.Slot) _toolSlots[i].Visible = item != null; // 0.45: only workshop workers have a hammer
            _toolSlots[i].Set(item, 1, wear, caption);
            _toolSlots[i].SetCaptionColor(item == null || low ? UiTheme.Warning : UiTheme.TextDim);
            if (item != null || i != ShopToolRules.Slot) parts.Add(item == null ? caption : $"{ItemDatabase.NameOf(item)} {caption}");
        }
        string load = unit.CarryCount > 0 ? unit.Carry : null;
        for (int i = 0; i < _carrySlots.Length; i++)
        {
            int n = load == null ? 0 : UnitRules.CarryInSlot(i, unit.CarryCount, carryCapacity);
            _carrySlots[i].Set(n > 0 ? load : null, n, 0, n > 0 ? $"{n} {ItemDatabase.NameOf(load)}" : "leer");
        }
        string carried = load == null ? $"nichts (0/{carryCapacity})" : $"{unit.CarryCount}/{carryCapacity} {ItemDatabase.NameOf(load)}";
        _carryLabel.Text = "Trägt: " + carried; // 0.13: one item kind, split over the slots
        _inventoryText = "Werkzeug: " + string.Join(", ", parts) + " | Trägt: " + carried;
        Food.Set(unit, CanGiveFood?.Invoke(unit) == true); // 0.15
        _inventoryText += $" | Essen: {(unit.FoodCount > 0 ? $"{unit.FoodCount} {ItemDatabase.NameOf(unit.FoodItem)}" : "leer")}, {WorkerFoodRules.HungerText(unit)}";
    }

    /// <summary>Number of idle workers of the own team (0 hides the button); 0.13: <paramref name="waiting"/> of them rest at a full store.</summary>
    public void SetIdleCount(int count, int waiting = 0)
    {
        // 0.36: always shown ("Untätige Arbeiter: 0" dimmed) so the right column does not jump.
        _idle.Visible = true;
        _idle.Text = waiting > 0 ? $"{count} ({waiting})" : count.ToString(); // 0.42: symbol and number, the words in the tooltip
        _idle.TooltipText = DisplayTexts.IdleText(count, waiting) + "\nKlick oder Taste .: den nächsten auswählen";
        _idle.Modulate = count > 0 ? Colors.White : new Color(1, 1, 1, 0.6f);
        IdleCount = count;
    }

    /// <summary>The count on the idle button (tests).</summary>
    public int IdleCount { get; private set; }
}
