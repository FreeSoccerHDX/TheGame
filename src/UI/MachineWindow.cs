using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Window of a machine (furnace, saw; roadmap stage 23), opened centred on the screen (0.10; moved
/// left only as far as needed not to cover the inventory window, see WindowPlacement). Shows Input, Fuel and Output slots, a progress bar, a fuel bar, the status and the
/// machine's recipes (click = choose, again = automatic). Click a machine slot = take the stack into
/// the inventory; Shift+click an inventory slot = put it into the machine (fuel or input).
/// Sends MachineTransferCommand / MachineRecipeCommand through session.Actions. Created lazily by
/// <see cref="OpenFor"/> as child "Machine" of the HUD (no HUD change needed).
/// </summary>
public partial class MachineWindow : Control, INeedsMouse
{
    const float SlotSize = 64;

    readonly PanelContainer _panel;
    readonly Label _title, _status;
    readonly HBoxContainer _input, _fuel, _output;
    readonly Label _fuelLabel;
    readonly ProgressBar _progress, _fuelBar;
    readonly VBoxContainer _recipes;
    readonly TwoColumns _columns;
    readonly List<Button> _slotButtons = new();

    WorldSession _session;
    readonly InventoryBeside _beside; // 0.54: the inventory comes and goes with the window
    InventoryWindow _inventoryWindow;
    double _rangeCheck;
    bool _dirty = true;

    public long BuildingId { get; private set; }
    public bool IsOpen => Visible;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    bool OverPanel(Vector2 at) => PanelRect.HasPoint(at);

    /// <summary>Finds or creates the window under the HUD and opens it for a machine building.</summary>
    public static MachineWindow OpenFor(Control hud, WorldSession session, long buildingId)
    {
        var w = hud.GetNodeOrNull<MachineWindow>("Machine");
        if (w == null)
        {
            w = new MachineWindow { Name = "Machine", Visible = false };
            hud.AddChild(w);
        }
        w._session = session;
        w.Open(buildingId);
        return w;
    }

    public MachineWindow()
    {
        _beside = new InventoryBeside(this);
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Line(0.08f), 1, 0, 0), 16, 0.4f));
        _panel.AnchorLeft = _panel.AnchorRight = _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 14, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(header);
        _title = CraftingStyle.Text("Maschine", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        header.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));
        var close = UiTheme.Button("×", 34, 34, 22);
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.FocusMode = FocusModeEnum.None;
        close.Pressed += Close;
        header.AddChild(WikiWindow.Spot()); // 0.49: "?" beside ×
        header.AddChild(close);

        // 0.54: input → bar → output in one row with the fuel below, the recipes beside it (below it on a narrow screen).
        _columns = new TwoColumns(300, 250, 300);
        col.AddChild(_columns);
        var flow = CraftingStyle.Quiet(UiTheme.VBox(8));
        _columns.Add(flow, false);
        _status = CraftingStyle.Text("", 16, UiTheme.TextDim);
        flow.AddChild(_status);
        var row = CraftingStyle.Quiet(UiTheme.HBox(8));
        flow.AddChild(row);
        _input = CraftingStyle.Quiet(UiTheme.HBox(6));
        row.AddChild(_input);
        var mid = CraftingStyle.Quiet(UiTheme.VBox(4));
        mid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mid.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(mid);
        var arrow = CraftingStyle.Text("→", 20, UiTheme.TextDim, bold: true);
        arrow.HorizontalAlignment = HorizontalAlignment.Center;
        mid.AddChild(arrow);
        _progress = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(70, 12), MouseFilter = MouseFilterEnum.Ignore };
        mid.AddChild(_progress);
        _output = CraftingStyle.Quiet(UiTheme.HBox(6));
        row.AddChild(_output);
        _fuelLabel = CraftingStyle.Text("Brennstoff", 14, UiTheme.TextDim);
        flow.AddChild(_fuelLabel);
        _fuel = CraftingStyle.Quiet(UiTheme.HBox(6));
        flow.AddChild(_fuel);
        _fuelBar = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(220, 8), MouseFilter = MouseFilterEnum.Ignore };
        _fuelBar.AddThemeStyleboxOverride("fill", UiTheme.Box(new Color(0.95f, 0.55f, 0.2f), 3, null, 0, 0, 0));
        flow.AddChild(_fuelBar);
        var recipes = CraftingStyle.Quiet(UiTheme.VBox(8));
        _columns.Add(recipes, true);
        recipes.AddChild(CraftingStyle.Text("Rezepte", 14, UiTheme.TextDim));
        _recipes = CraftingStyle.Quiet(UiTheme.VBox(4));
        recipes.AddChild(_recipes);
    }

    public void Open(long buildingId)
    {
        var b = _session?.Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (!MachineRules.IsMachine(def)) return;
        BuildingId = buildingId;
        _title.Text = def.Name;
        RoleTag.Attach(_title, def); // 0.15: player or village building
        BuildSlots(def);
        BuildRecipes(def);
        _beside.Want(_session, true); // 0.54
        HookInventoryWindow();
        Visible = true;
        _dirty = true;
        _rangeCheck = 0.25;
        Refresh();
        AudioManager.Play(Sfx.ChestOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        BuildingId = 0;
        UnhookInventoryWindow();
        _beside.Release();
        AudioManager.Play(Sfx.ChestClose);
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible) return;
        _rangeCheck -= delta;
        if (_rangeCheck <= 0)
        {
            _rangeCheck = 0.25;
            var b = _session?.Buildings?.Get(BuildingId);
            if (b == null || (GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p
                && StationRules.Distance(b, p.WorldX, p.WorldZ) > GameAuthority.StationRange + 1.0))
            {
                Close();
                return;
            }
            _dirty = true; // progress comes with every upsert; polling keeps it simple
        }
        if (_dirty) Refresh();
        Place();
    }

    // ---------------------------------------------------------------- content

    void BuildSlots(BuildingDef def)
    {
        foreach (var box in new[] { _input, _fuel, _output })
            foreach (var c in box.GetChildren()) c.QueueFree();
        _slotButtons.Clear();
        Add(_input, MachineSlots.Input, MachineRules.SlotCount(def, MachineSlots.Input));
        Add(_fuel, MachineSlots.Fuel, MachineRules.SlotCount(def, MachineSlots.Fuel));
        Add(_output, MachineSlots.Output, MachineRules.SlotCount(def, MachineSlots.Output));
        bool fuel = MachineRules.NeedsFuel(def);
        _fuel.Visible = _fuelBar.Visible = _fuelLabel.Visible = fuel;
    }

    void Add(HBoxContainer box, MachineSlots group, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var btn = new Button
            {
                Name = $"{group}{i}",
                CustomMinimumSize = new Vector2(SlotSize, SlotSize),
                FocusMode = FocusModeEnum.None,
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Center,
                VerticalIconAlignment = VerticalAlignment.Top,
                Alignment = HorizontalAlignment.Right,
                ClipText = false,
            };
            SlotLook.Apply(btn, SlotSize); // 0.15: looks (and hovers) like an inventory slot
            btn.SetMeta("group", (int)group);
            btn.SetMeta("slot", i);
            int slot = i;
            btn.Pressed += () => Take(group, slot);
            box.AddChild(btn);
            _slotButtons.Add(btn);
        }
    }

    void BuildRecipes(BuildingDef def)
    {
        foreach (var c in _recipes.GetChildren()) c.QueueFree();
        foreach (var r in MachineRules.RecipesFor(def))
        {
            var btn = UiTheme.Button("", 0, 34, 15);
            btn.FocusMode = FocusModeEnum.None;
            btn.SetMeta("recipe", r.Id);
            string id = r.Id;
            btn.Pressed += () =>
            {
                var m = _session?.Buildings?.Get(BuildingId)?.Machine;
                Send(new MachineRecipeCommand(BuildingId, m?.RecipeId == id ? null : id));
            };
            _recipes.AddChild(btn);
        }
    }

    void Refresh()
    {
        _dirty = false;
        var b = _session?.Buildings?.Get(BuildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null) return;
        var m = b.Machine ?? new MachineState();
        foreach (var btn in _slotButtons)
        {
            var g = (MachineSlots)btn.GetMeta("group").AsInt32();
            int slot = btn.GetMeta("slot").AsInt32();
            SlotData s = null;
            foreach (var d in m.Group(g)) if (d.Slot == slot && d.Count > 0) s = d;
            SlotLook.Set(btn, s?.Item, s?.Count ?? 0, s == null ? null : ItemDatabase.NameOf(s.Item)); // 0.15
        }
        string status = m.Status ?? MachineRules.StatusIdle; // the authority sets "Kein Strom" when PowerSatisfaction < 1
        var active = m.ActiveRecipe != null ? RecipeDatabase.Get(m.ActiveRecipe) : null;
        _status.Text = active != null && m.Working ? $"{status}: {active.DisplayName}" : status;
        if (DefenseRules.Wrecked(b)) _status.Text = DefenseRules.TextWrecked; // 0.36: below 20 % it does not work
        _status.AddThemeColorOverride("font_color", m.Working ? new Color(0.55f, 0.85f, 0.45f) : UiTheme.TextDim);
        _progress.Value = m.ProgressMax > 0 ? Math.Clamp(m.Progress / m.ProgressMax, 0, 1) : 0;
        _fuelBar.Value = m.FuelMax > 0 ? Math.Clamp(m.FuelLeft / m.FuelMax, 0, 1) : 0;
        foreach (var c in _recipes.GetChildren())
        {
            if (c is not Button btn) continue;
            var r = RecipeDatabase.Get(btn.GetMeta("recipe").AsString());
            if (r == null) continue;
            string ins = string.Join(" + ", r.Inputs.ConvertAll(i => $"{ItemDatabase.Amount(i.Item, i.Count)}"));
            string outs = string.Join(" + ", r.Outputs.ConvertAll(o => $"{ItemDatabase.Amount(o.Item, o.Count)}"));
            btn.Text = (m.RecipeId == r.Id ? "● " : "") + $"{ins} → {outs}";
        }
    }

    // ---------------------------------------------------------------- commands

    void Send(GameCommand c)
    {
        if (_session?.Actions == null || BuildingId == 0) return;
        _session.Actions.Send(c);
        AudioManager.Play(Sfx.UiClick);
    }

    internal void Take(MachineSlots group, int slot) =>
        Send(new MachineTransferCommand(BuildingId, (int)group, false, slot, -1, 0));

    /// <summary>Inventory slot → machine: fuel if it burns and the fuel slot is empty (or it is no ingredient), else input.</summary>
    internal bool PutFromInventory(int inventorySlot)
    {
        if (!Visible || _session?.Inventory == null || _session.Inventory[inventorySlot].IsEmpty) return false;
        var b = _session.Buildings?.Get(BuildingId);
        var def = BuildingDatabase.Get(b?.Def);
        string item = _session.Inventory[inventorySlot].Item;
        bool burns = MachineRules.BurnSeconds(def, item) > 0, input = MachineRules.IsInput(def, item);
        bool fuelEmpty = b?.Machine?.Fuel == null || b.Machine.Fuel.TrueForAll(s => s.Count <= 0);
        var group = burns && (!input || fuelEmpty) ? MachineSlots.Fuel : MachineSlots.Input;
        Send(new MachineTransferCommand(BuildingId, (int)group, true, inventorySlot, -1, 0));
        return true;
    }

    void HookInventoryWindow()
    {
        var inv = GetParent()?.GetNodeOrNull<InventoryWindow>("Inventory");
        if (inv == _inventoryWindow) return;
        UnhookInventoryWindow();
        _inventoryWindow = inv;
        if (inv == null) return;
        inv.QuickMoveHint = null; // 0.32: the village window sets its own hint
        inv.QuickMove = PutFromInventory;
        inv.QuickMoveArea = OverPanel; // 0.42: dropping a slot on the window puts it in
        inv.Closed += OnInventoryClosed;
    }

    void UnhookInventoryWindow()
    {
        if (_inventoryWindow == null) return;
        if (_inventoryWindow.QuickMove == PutFromInventory) _inventoryWindow.QuickMove = null;
        if (_inventoryWindow.QuickMoveArea == OverPanel) _inventoryWindow.QuickMoveArea = null;
        _inventoryWindow.Closed -= OnInventoryClosed;
        _inventoryWindow = null;
    }

    void OnInventoryClosed() => Close();

    void Place()
    {
        var inv = _inventoryWindow != null && _inventoryWindow.IsOpen ? _inventoryWindow.PanelRect : new Rect2();
        var screen = GetViewportRect().Size;
        _columns.Wide = _columns.WidthOf(true) + 60 <= (inv.Size.X > 0 ? inv.Position.X : screen.X); // 0.54
        WindowPlacement.CenterAvoiding(_panel, screen, inv);
    }

    // ---------------------------------------------------------------- test hooks (tour)

    internal int OutputCount(string item)
    {
        var m = _session?.Buildings?.Get(BuildingId)?.Machine;
        int n = 0;
        if (m?.Output != null) foreach (var s in m.Output) if (s.Item == item) n += s.Count;
        return n;
    }
}
