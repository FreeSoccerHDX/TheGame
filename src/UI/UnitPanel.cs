using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Overlay of the worker selection (0.11, created by World.UnitView on its own canvas layer below
/// the menus): the selection rectangle while dragging, a small panel with the selected workers
/// (count, jobs, load) above the hint bar and the button "Untätige Arbeiter (n)" at the top right.
/// 0.49: the panel reads from left to right: who and what he does, his slots, the choices with "Stopp", a round "?" with
/// the controls. Every fact stands once; numbers are in the tooltips. Only where the room is too narrow do the choices go below.
/// </summary>
public partial class UnitPanel : Control
{
    readonly Panel _rect;
    readonly PanelContainer _panel;
    readonly Label _title;
    readonly Label _jobs;
    /// <summary>0.17: worker intelligence level of the team and the squad of a single worker.</summary>
    readonly Label _intel;
    readonly HelpDot _help = new();
    readonly Button _idle, _waiting, _stop;
    readonly HBoxContainer _head;
    readonly BoxContainer _body;
    // 0.13: inventory of a single selected worker (fixed tool and carry slots).
    readonly HBoxContainer _inventory;
    readonly UnitSlotView[] _toolSlots = new UnitSlotView[UnitRules.ToolSlots];
    readonly UnitSlotView[] _carrySlots = new UnitSlotView[UnitRules.CarrySlots];
    string _inventoryText = "";
    /// <summary>"Trägt 7/10" above the carry slots (one item kind split over the slots, whose icons tell what it is).</summary>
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

    /// <summary>0.49: the symbol of the workers waiting at a full store was clicked.</summary>
    public event Action WaitingClicked;
    /// <summary>0.49: "Stopp" was pressed.</summary>
    public event Action StopPressed;

    /// <summary>The idle button (tests).</summary>
    public Button IdleButton => _idle;
    /// <summary>0.49: the button of the workers waiting at a full store (hidden without one).</summary>
    public Button WaitingButton => _waiting;
    /// <summary>0.49: "Stopp" (tests).</summary>
    public Button StopButton => _stop;
    /// <summary>The selection panel (tests, screenshots).</summary>
    public PanelContainer SelectionPanel => _panel;
    /// <summary>Text of the selection panel (tests).</summary>
    public string PanelText => _panel.Visible ? $"{_title.Text} | {_jobs.Text}" + (_inventory.Visible ? " | " + _inventoryText : "") + (_intelText.Length > 0 ? " | " + _intelText : "")
                                                + (Mind.Visible ? " | " + Mind.StateText : "") + (Stance.Visible ? " | " + Stance.StateText : "") : ""; // 0.30; 0.34 stance
    /// <summary>0.17: level and squads of the selection ("Intelligenz Stufe 3 – Regeln · Trupp Holz (Regel 1)"; tests). 0.49: shown are only the squads, the level is told by the buttons.</summary>
    public string IntelligenceText => _panel.Visible ? _intelText : "";
    string _intelText = "";
    /// <summary>0.13: the worker's tool slots and carry slots (tests, screenshots).</summary>
    public UnitSlotView[] ToolSlots => _toolSlots;
    public UnitSlotView[] CarrySlots => _carrySlots;
    /// <summary>0.13: the inventory row is shown (exactly one worker selected).</summary>
    public bool InventoryVisible => _panel.Visible && _inventory.Visible;
    /// <summary>0.36: screen rectangle of the selection panel while one worker's slots are shown (drop target for inventory items), else empty.</summary>
    public Rect2 WorkerDropRect => InventoryVisible && IsVisibleInTree() ? _panel.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, _panel.Size) : new Rect2();

    /// <summary>0.15: the controls of a selection, also in the hero mode (right click orders the selection, Alt+right click lets the hero walk); one hint per " · ".</summary>
    public static string HintText => KeyText.Resolve("{key:command}: Befehl (Baum, Stein, Baustelle, Haufen, Boden) · Umschalt+{key:command}: danach · Alt+{key:command}: Held läuft · {key:unit_stop}: Stopp · Doppelklick: alle dieser Art · Esc oder Klick ins Leere: abwählen");

    /// <summary>Its place over the hint bar or above the open build menu.</summary>
    public BottomSlide Slide { get; } = new();
    /// <summary>0.49: width of the text beside the slots of a worker (fixed: a new status does not move the slots), and the least and most a wrapped text gets without them.</summary>
    const float TextBesideSlots = 190f, TextNarrow = 150f, TextLeast = 300f, TextAlone = 620f;
    /// <summary>0.49: gap between the parts of the panel.</summary>
    const int PartGap = 18;
    string _hintText = "";

    /// <summary>Width of a label: its text; a long one gets the width for about two lines, but not below <paramref name="least"/>.</summary>
    static float WidthOf(Label l, float least)
    {
        if (!l.Visible) return 0f;
        float w = Mathf.Ceil(l.GetThemeFont("font").GetStringSize(L.T(l.Text), HorizontalAlignment.Left, -1, l.GetThemeFontSize("font_size")).X) + 2f;
        return w > least ? Mathf.Clamp(w * 0.56f, least, Mathf.Max(least, TextAlone)) : w;
    }

    /// <summary>
    /// 0.49: one row if the room allows it, a worker's text a little narrower if needed; else the choices go below the rest and
    /// the text of several units may be as wide as they are.
    /// </summary>
    void Arrange()
    {
        float room = (Slide.Room != 0 ? Slide.Room : GetViewportRect().Size.X) - 2 * PanelMargin - _help.CustomMinimumSize.X - PartGap;
        float mind = Mind.Visible ? Mind.GetCombinedMinimumSize().X : 0f, stance = Stance.Visible ? Stance.GetCombinedMinimumSize().X : 0f;
        float choices = mind + stance + (mind > 0 && stance > 0 ? PartGap : 0) + PartGap;
        float slots = _inventory.Visible ? _inventory.GetCombinedMinimumSize().X + PartGap : 0f;
        float Text(float least)
        {
            float w = 0f;
            foreach (var l in Texts) w = Mathf.Max(w, WidthOf(l, least));
            return w;
        }
        // A single worker keeps one width: a new status does not move his slots.
        float text = slots > 0 ? TextBesideSlots : Text(TextLeast);
        if (slots > 0 && slots + text + choices > room && slots + TextNarrow + choices <= room) text = TextNarrow;
        bool below = slots + text + choices > room;
        if (below && slots <= 0) text = Text(Mathf.Min(choices - PartGap, room));
        foreach (var l in Texts)
        {
            if (l.AutowrapMode != TextServer.AutowrapMode.WordSmart) l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            if (l.CustomMinimumSize.X != text) l.CustomMinimumSize = new Vector2(text, 0);
        }
        if (_body.Vertical == below) return;
        _body.Vertical = below;
        _body.AddThemeConstantOverride("separation", below ? 6 : PartGap);
    }

    /// <summary>0.49: the choices stand below the rest (tests).</summary>
    public bool TwoRows => _body.Vertical;

    public override void _Process(double delta)
    {
        if (_panel.Visible) Arrange();
        Slide.Step(_panel, delta);
    }

    Label[] Texts { get; }

    /// <summary>The controls of the selection, behind the "?" of the panel (tests).</summary>
    public string Hint => _panel.Visible ? _hintText : "";
    /// <summary>0.49: the round "?" at the upper right (tests).</summary>
    public HelpDot Help => _help;
    const int PanelMargin = 14;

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
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.82f), 8, new Color(0.45f, 1f, 0.5f, 0.5f), 1, PanelMargin, 8));
        _panel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetTop = _panel.OffsetBottom = BottomSlide.Rest;
        var row = UiTheme.HBox(PartGap);
        row.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(row);
        _body = new BoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _body.AddThemeConstantOverride("separation", PartGap);
        row.AddChild(_body);
        _help.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        row.AddChild(_help);
        _head = UiTheme.HBox(PartGap);
        _head.MouseFilter = MouseFilterEnum.Ignore;
        _body.AddChild(_head);
        var text = UiTheme.VBox(1);
        text.MouseFilter = MouseFilterEnum.Ignore;
        text.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _head.AddChild(text);
        _title = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        _jobs = UiTheme.Label("", 14, UiTheme.TextDim);
        _intel = UiTheme.Label("", 13, new Color(0.56f, 0.71f, 0.94f)); // 0.17: colour of the skill tree "Führung"
        _intel.Visible = false;
        _rested.Visible = false;
        Texts = new[] { _title, _jobs, _intel, _rested };
        foreach (var l in Texts) text.AddChild(l);
        UnitLinks.Attach(_jobs, () => _jobsLink); // 0.49
        _inventory = UiTheme.HBox(14);
        _inventory.MouseFilter = MouseFilterEnum.Ignore;
        _inventory.Visible = false;
        _inventory.AddChild(Group("Werkzeug", _toolSlots, out _));
        _inventory.AddChild(Group("Trägt", _carrySlots, out _carryLabel));
        _inventory.AddChild(Food);
        _head.AddChild(_inventory);
        var choices = UiTheme.HBox(PartGap);
        choices.MouseFilter = MouseFilterEnum.Ignore;
        choices.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        choices.AddChild(Mind); // 0.30
        choices.AddChild(Stance); // 0.34
        _body.AddChild(choices);
        _stop = CraftingStyle.SmallButton("Stopp", 0, UnitMindGroup.RowHeight, 12);
        _stop.Name = "Stop";
        _stop.FocusMode = FocusModeEnum.None;
        _stop.MouseEntered += () => _stop.TooltipText = KeyText.Resolve("Die Auswahl hört sofort auf und bleibt stehen (Taste {key:unit_stop}).\nAuch die danach geplanten Ziele fallen weg.\nKoordiniert das Dorf die Arbeiter, gibt es ihnen nach einer Weile wieder Arbeit.");
        _stop.Pressed += () => StopPressed?.Invoke();
        Mind.HeadRow.AddChild(_stop);
        AddChild(_panel);

        // 0.42: a symbol with the count; Main puts it into the top bar beside the workers (ResourceBar.AttachIdle).
        _idle = Counter("IdleWorkers", HudIcons.Idle);
        _idle.Pressed += () => IdleClicked?.Invoke();
        AddChild(_idle);
        // 0.49: who waits at a full store stands apart: he has work, but nowhere to put it.
        _waiting = Counter("WaitingWorkers", HudIcons.WaitingAtStore);
        _waiting.Pressed += () => WaitingClicked?.Invoke();
        AddChild(_waiting);
    }

    /// <summary>A symbol with a number: the icon keeps its size, the button grows with the digits (0.49: it shrank the icon before).</summary>
    static Button Counter(string name, Texture2D icon)
    {
        var b = UiTheme.Button("", 0, 30, 14);
        b.Name = name;
        b.Icon = icon;
        b.AddThemeConstantOverride("icon_max_width", 20);
        b.AddThemeConstantOverride("h_separation", 4);
        b.CustomMinimumSize = new Vector2(58, 30);
        b.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        b.Visible = false;
        b.FocusMode = FocusModeEnum.None;
        return b;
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
        if (_panel.Visible) PlaceStop();
        _title.Text = title ?? "";
        _jobs.Text = jobs ?? "";
    }

    /// <summary>"Stopp" ends the row of the soldiers' commands, or the workers' first row.</summary>
    void PlaceStop()
    {
        var row = Stance.Visible ? Stance.CommandRow : Mind.HeadRow;
        if (_stop.GetParent() != row) _stop.Reparent(row, false);
    }

    long _jobsLink;

    /// <summary>0.36: tooltip of the job line (why the selected workers wait; empty = none); 0.49: a click shows the unit the reason names.</summary>
    public void SetJobsTooltip(string text, Unit named = null)
    {
        _jobsLink = named?.Id ?? 0;
        UnitLinks.Mark(_jobs, named, text);
    }

    /// <summary>0.49: the unit a click on the job line shows (0 = none; tests).</summary>
    public long JobsLink => _panel.Visible ? _jobsLink : 0;

    /// <summary>0.36: the job line as shown (tests).</summary>
    public string JobsText => _jobs.Text;

    /// <summary>The controls behind the "?" (null = the workers' <see cref="HintText"/>), one hint per line.</summary>
    public void SetHint(string text)
    {
        _hintText = string.IsNullOrEmpty(text) ? HintText : text;
        _help.Text = _hintText.Replace(" · ", "\n");
    }

    /// <summary>0.17: level and squads of the selection; 0.49: only <paramref name="squads"/> (null = none) get a line.</summary>
    public void SetIntelligence(string text, string squads)
    {
        _intelText = text ?? "";
        _intel.Visible = !string.IsNullOrEmpty(squads);
        _intel.Text = squads ?? "";
    }

    static VBoxContainer Group(string title, UnitSlotView[] slots, out Label label)
    {
        var box = UiTheme.VBox(3);
        box.MouseFilter = MouseFilterEnum.Ignore;
        label = UiTheme.Label(title, 13, UiTheme.AccentHover, bold: true);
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
            string trip = ToolMakingRules.SlotTripCaption(unit, i);
            if (trip != null) caption = $"{UnitRules.GameToolName(cls)}: {trip}";
            if (i == ShopToolRules.Slot) _toolSlots[i].Visible = item != null; // 0.45: only workshop workers have a hammer
            _toolSlots[i].Set(item, 1, wear, caption, cls, tip: item != null ? $"{ItemDatabase.NameOf(item)}\nHaltbarkeit {caption}"
                : trip != null ? caption : $"Keine {UnitRules.GameToolName(cls)}.\nOhne arbeitet er langsamer.");
            if (item != null || i != ShopToolRules.Slot) parts.Add(item == null ? caption : $"{ItemDatabase.NameOf(item)} {caption}");
        }
        string load = unit.CarryCount > 0 ? unit.Carry : null;
        for (int i = 0; i < _carrySlots.Length; i++)
        {
            int n = load == null ? 0 : UnitRules.CarryInSlot(i, unit.CarryCount, carryCapacity);
            _carrySlots[i].Set(n > 0 ? load : null, 1, 0, n > 0 ? $"{n} {ItemDatabase.NameOf(load)}" : "", // the sum stands once, in the title
                tip: load == null ? $"Trägt nichts, bis zu {carryCapacity} passen hinein" : $"Trägt {unit.CarryCount} von {carryCapacity} {ItemDatabase.NameOf(load)}");
        }
        string carried = load == null ? $"nichts (0/{carryCapacity})" : $"{unit.CarryCount}/{carryCapacity} {ItemDatabase.NameOf(load)}";
        _carryLabel.Text = $"Trägt {unit.CarryCount}/{carryCapacity}";
        _inventoryText = "Werkzeug: " + string.Join(", ", parts) + " | Trägt: " + carried;
        Food.Set(unit, CanGiveFood?.Invoke(unit) == true); // 0.15
        _inventoryText += $" | Essen: {(unit.FoodCount > 0 ? $"{unit.FoodCount} {ItemDatabase.NameOf(unit.FoodItem)}" : "leer")}, {WorkerFoodRules.HungerText(unit)}";
    }

    /// <summary>Number of free workers of the own team and, apart from them (0.49), of those <paramref name="waiting"/> at a full store.</summary>
    public void SetIdleCount(int count, int waiting = 0)
    {
        // 0.36: always shown ("Untätige Arbeiter: 0" dimmed) so the right column does not jump.
        _idle.Visible = true;
        _idle.Text = count.ToString(); // 0.42: symbol and number, the words in the tooltip
        _idle.TooltipText = DisplayTexts.IdleText(count) + "\n" + KeyText.Resolve("Klick oder Taste {key:select_idle_workers}: den nächsten auswählen");
        _idle.Modulate = count > 0 ? Colors.White : new Color(1, 1, 1, 0.6f);
        IdleCount = count;
        _waiting.Visible = waiting > 0;
        _waiting.Text = waiting.ToString();
        _waiting.TooltipText = DisplayTexts.WaitingText(waiting) + "\nEin Lagerhaus oder verbrauchte Vorräte bringen sie wieder an die Arbeit.\nKlick: den nächsten auswählen";
        WaitingCount = waiting;
    }

    /// <summary>The count on the idle button (tests).</summary>
    public int IdleCount { get; private set; }
    /// <summary>0.49: the count on the button of the ones waiting at a full store (tests).</summary>
    public int WaitingCount { get; private set; }
}
