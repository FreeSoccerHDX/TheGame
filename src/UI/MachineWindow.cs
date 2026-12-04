using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// Window of a machine (furnace, saw; roadmap stage 23), shown left of the inventory window like the
/// chest window. Shows Input, Fuel and Output slots, a progress bar, a fuel bar, the status and the
/// machine's recipes (click = choose, again = automatic). Click a machine slot = take the stack into
/// the inventory; Shift+click an inventory slot = put it into the machine (fuel or input).
/// Sends MachineTransferCommand / MachineRecipeCommand through session.Actions. Created lazily by
/// <see cref="OpenFor"/> as child "Machine" of the HUD (no HUD change needed).
/// </summary>
public partial class MachineWindow : Control
{
    const float Gap = 12;
    const float SlotSize = 64;

    readonly PanelContainer _panel;
    readonly Label _title, _status;
    readonly HBoxContainer _input, _fuel, _output;
    readonly Label _fuelLabel;
    readonly ProgressBar _progress, _fuelBar;
    readonly VBoxContainer _recipes;
    readonly List<Button> _slotButtons = new();

    WorldSession _session;
    InventoryWindow _inventoryWindow;
    double _rangeCheck;
    bool _dirty = true;

    public long BuildingId { get; private set; }
    public bool IsOpen => Visible;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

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
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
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
        close.FocusMode = FocusModeEnum.None;
        close.Pressed += Close;
        header.AddChild(close);

        _status = CraftingStyle.Text("", 16, UiTheme.TextDim);
        col.AddChild(_status);
        col.AddChild(CraftingStyle.Text("Eingabe", 14, UiTheme.TextDim));
        _input = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(_input);
        _progress = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(220, 12), MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(_progress);
        _fuelLabel = CraftingStyle.Text("Brennstoff", 14, UiTheme.TextDim);
        col.AddChild(_fuelLabel);
        _fuel = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(_fuel);
        _fuelBar = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(220, 8), MouseFilter = MouseFilterEnum.Ignore };
        _fuelBar.AddThemeStyleboxOverride("fill", UiTheme.Box(new Color(0.95f, 0.55f, 0.2f), 3, null, 0, 0, 0));
        col.AddChild(_fuelBar);
        col.AddChild(CraftingStyle.Text("Ausgabe", 14, UiTheme.TextDim));
        _output = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(_output);
        col.AddChild(CraftingStyle.Text("Rezepte", 14, UiTheme.TextDim));
        _recipes = CraftingStyle.Quiet(UiTheme.VBox(4));
        col.AddChild(_recipes);
        col.AddChild(CraftingStyle.Text("Klick: nehmen · Shift+Klick im\nInventar: hineinlegen", 13, UiTheme.TextDim));
    }

    public void Open(long buildingId)
    {
        var b = _session?.Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (!MachineRules.IsMachine(def)) return;
        BuildingId = buildingId;
        _title.Text = def.Name;
        BuildSlots(def);
        BuildRecipes(def);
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
        AudioManager.Play(Sfx.ChestClose);
    }

    public override void _Process(double delta)
    {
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
            btn.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.PanelLight, 6, new Color(1, 1, 1, 0.1f), 1, 4, 4));
            btn.AddThemeFontSizeOverride("font_size", 14);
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
            btn.Icon = s == null ? null : GameData.Icon(s.Item);
            btn.Text = s == null ? "" : s.Count.ToString();
            btn.TooltipText = s == null ? "" : ItemDatabase.NameOf(s.Item);
        }
        string status = m.Status ?? MachineRules.StatusIdle; // the authority sets "Kein Strom" when PowerSatisfaction < 1
        var active = m.ActiveRecipe != null ? RecipeDatabase.Get(m.ActiveRecipe) : null;
        _status.Text = active != null && m.Working ? $"{status}: {active.DisplayName}" : status;
        _status.AddThemeColorOverride("font_color", m.Working ? new Color(0.55f, 0.85f, 0.45f) : UiTheme.TextDim);
        _progress.Value = m.ProgressMax > 0 ? Math.Clamp(m.Progress / m.ProgressMax, 0, 1) : 0;
        _fuelBar.Value = m.FuelMax > 0 ? Math.Clamp(m.FuelLeft / m.FuelMax, 0, 1) : 0;
        foreach (var c in _recipes.GetChildren())
        {
            if (c is not Button btn) continue;
            var r = RecipeDatabase.Get(btn.GetMeta("recipe").AsString());
            if (r == null) continue;
            string ins = string.Join(" + ", r.Inputs.ConvertAll(i => $"{i.Count} {ItemDatabase.NameOf(i.Item)}"));
            string outs = string.Join(" + ", r.Outputs.ConvertAll(o => $"{o.Count} {ItemDatabase.NameOf(o.Item)}"));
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
        inv.QuickMove = PutFromInventory;
        inv.Closed += OnInventoryClosed;
    }

    void UnhookInventoryWindow()
    {
        if (_inventoryWindow == null) return;
        if (_inventoryWindow.QuickMove == PutFromInventory) _inventoryWindow.QuickMove = null;
        _inventoryWindow.Closed -= OnInventoryClosed;
        _inventoryWindow = null;
    }

    void OnInventoryClosed() => Close();

    void Place()
    {
        var screen = GetViewportRect().Size;
        var inv = _inventoryWindow?.PanelRect ?? new Rect2();
        _panel.ResetSize();
        var size = _panel.GetCombinedMinimumSize();
        float right = inv.Size.X > 0 ? inv.Position.X - Gap : screen.X - 24 - 520 - Gap;
        float top = inv.Size.X > 0 ? inv.Position.Y : (screen.Y - size.Y) / 2;
        top = Mathf.Clamp(top, 8, Mathf.Max(8, screen.Y - size.Y - 8));
        _panel.Position = new Vector2(Mathf.Round(Mathf.Max(8, right - size.X)), Mathf.Round(top));
        _panel.Size = size;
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
