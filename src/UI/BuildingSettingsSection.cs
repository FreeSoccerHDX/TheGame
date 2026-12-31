using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.36 (agent G): the settings part of a work building's window (StorageWindow, registered through
/// BuildingWindowSections): "Priorität" Niedrig / Normal / Hoch (Building.Priority) and, for the forester and the
/// Waffenschmiede, one switch per sapling kind / weapon (Building.Disabled). Sends BuildingSettingsCommand; shows the
/// mirrored building, so it is the same for every client.
/// </summary>
public partial class BuildingSettingsSection : PanelContainer, IBuildingWindowSection
{
    readonly Label _title, _toggleTitle;
    readonly Button[] _prio = new Button[3];
    readonly HBoxContainer _prioRow;
    readonly VBoxContainer _toggles;
    readonly List<(string Id, Button Button)> _toggleButtons = new();
    WorldSession _session;
    long _buildingId;
    string _shownDef;

    /// <summary>Registers the section for every building window (Main._Ready, once).</summary>
    public static void Register() => BuildingWindowSections.Register(Create);

    static Control Create() => new BuildingSettingsSection();

    /// <summary>The section shown last (tests).</summary>
    public static BuildingSettingsSection Last { get; private set; }

    public BuildingSettingsSection()
    {
        Name = "BuildingSettings";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(4);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _title = CraftingStyle.Text("Priorität", 13, UiTheme.AccentHover, bold: true);
        _title.MouseFilter = MouseFilterEnum.Pass;
        _title.TooltipText = BuildingPriorityRules.Tooltip;
        col.AddChild(_title);
        _prioRow = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(_prioRow);
        for (int p = 0; p < 3; p++)
        {
            int prio = p;
            var b = CraftingStyle.SmallButton(BuildingPriorityRules.Name(p), 76, 30, 14);
            b.Name = "Prio" + p;
            b.ToggleMode = true;
            b.TooltipText = BuildingPriorityRules.Tooltip;
            b.Pressed += () => Send(new BuildingSettingsCommand(_buildingId, Priority: prio));
            _prio[p] = b;
            _prioRow.AddChild(b);
        }
        _toggleTitle = CraftingStyle.Text("", 13, UiTheme.AccentHover, bold: true);
        col.AddChild(_toggleTitle);
        _toggles = CraftingStyle.Quiet(UiTheme.VBox(4));
        col.AddChild(_toggles);
    }

    /// <summary>Priority shown (tests).</summary>
    public int ShownPriority { get; private set; } = BuildingPriorityRules.Normal;
    /// <summary>Texts of the switches (tests).</summary>
    public IEnumerable<string> ToggleTexts
    {
        get
        {
            foreach (var (_, b) in _toggleButtons) yield return b.Text;
        }
    }
    public long BuildingId => _buildingId;
    /// <summary>Presses a priority button (tests).</summary>
    public void PressPriority(int p) => _prio[BuildingPriorityRules.Clamp(p)].EmitSignal(BaseButton.SignalName.Pressed);
    /// <summary>Presses the switch of an item (tests); false if there is none.</summary>
    public bool PressToggle(string id)
    {
        foreach (var (tid, b) in _toggleButtons)
            if (tid == id)
            {
                b.EmitSignal(BaseButton.SignalName.Pressed);
                return true;
            }
        return false;
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        IReadOnlyList<string> toggles = SmeltRules.Managed(def?.Id) ? System.Array.Empty<string>() : BuildingToggleRules.Toggles(def); // 0.39: fuels are switched in FuelSection
        bool prio = BuildingPriorityRules.Applies(def);
        Visible = b != null && b.Construction == null && (prio || toggles.Count > 0);
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        _buildingId = b.Id;
        Last = this;
        _title.Visible = _prioRow.Visible = prio;
        ShownPriority = BuildingPriorityRules.Of(b);
        for (int p = 0; p < 3; p++) _prio[p].SetPressedNoSignal(p == ShownPriority);
        if (_shownDef != def.Id)
        {
            _shownDef = def.Id;
            foreach (var (_, btn) in _toggleButtons) btn.QueueFree();
            _toggleButtons.Clear();
            foreach (var id in toggles)
            {
                string item = id;
                var btn = CraftingStyle.SmallButton("", 0, 30, 14);
                btn.Alignment = HorizontalAlignment.Left;
                btn.TooltipText = BuildingToggleRules.Tooltip(def, item)
                    + (WeaponRules.ProductsOf(def.Id).FirstOrDefault(p => p.Item == item) is { } made ? $"\n{VillageRules.CostText(made.Inputs)} · {made.Seconds:0} s" : ""); // 0.54
                btn.Pressed += () => Send(new BuildingSettingsCommand(_buildingId, Toggle: item, Off: BuildingToggleRules.Enabled(_session?.Buildings?.Get(_buildingId), item)));
                _toggles.AddChild(btn);
                _toggleButtons.Add((item, btn));
            }
        }
        _toggleTitle.Visible = _toggles.Visible = toggles.Count > 0;
        _toggleTitle.Text = BuildingToggleRules.Title(def);
        int on = 0;
        foreach (var (id, btn) in _toggleButtons)
        {
            bool enabled = BuildingToggleRules.Enabled(b, id);
            if (enabled) on++;
            btn.Text = enabled ? $"An  ·  {ItemDatabase.NameOf(id)}" : $"Aus  ·  {ItemDatabase.NameOf(id)}";
            btn.Modulate = enabled ? Colors.White : new Color(1, 1, 1, 0.6f);
        }
        if (toggles.Count > 0 && on == 0) _toggleTitle.Text += " – alle aus";
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }
}
