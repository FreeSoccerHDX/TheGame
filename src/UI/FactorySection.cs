using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.46: the part of the Fabrik's window that chooses the product (one button per series, the chosen one pressed; a locked
/// one says from which age). Sends BuildingSettingsCommand.Product and shows the mirrored building.
/// </summary>
public partial class FactorySection : PanelContainer, IBuildingWindowSection
{
    readonly List<Button> _buttons = new();
    WorldSession _session;
    long _buildingId;

    public static void Register() => BuildingWindowSections.Register(() => new FactorySection());

    /// <summary>The section shown last (tests).</summary>
    public static FactorySection Last { get; private set; }
    public long BuildingId => _buildingId;
    /// <summary>The button of a product (tests).</summary>
    public Button ButtonOf(string item)
    {
        for (int i = 0; i < _buttons.Count; i++)
            if (FactoryRules.Series[i].Output == item) return _buttons[i];
        return null;
    }

    public FactorySection()
    {
        Name = "Factory";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        AddChild(col);
        col.AddChild(CraftingStyle.Text("Serie wählen", 13, UiTheme.AccentHover, bold: true));
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(row);
        foreach (var p in FactoryRules.Series)
        {
            var b = CraftingStyle.SmallButton("", 90, 34, 13);
            b.Name = p.Output.Replace('.', '_');
            b.ToggleMode = true;
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.ExpandIcon = true;
            b.Icon = GameData.Icon(p.Output);
            string item = p.Output;
            b.Pressed += () => Choose(item);
            row.AddChild(b);
            _buttons.Add(b);
        }
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && b.Construction == null && FactoryRules.Is(def?.Id);
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        Last = this;
        _buildingId = b.Id;
        int age = TechRules.AgeIndex(session?.Tech?.Of(VillageRules.TeamOf(b)));
        string chosen = FactoryRules.Current(b).Output;
        for (int i = 0; i < _buttons.Count; i++)
        {
            var p = FactoryRules.Series[i];
            string locked = FactoryRules.Lock(p.Output, age), name = ItemDatabase.NameOf(p.Output);
            _buttons[i].SetPressedNoSignal(p.Output == chosen);
            _buttons[i].Disabled = locked != null;
            _buttons[i].Text = locked == null ? name : $"{name} ({locked})";
            _buttons[i].TooltipText = WorkRecipe.Of(new Building { Def = def.Id, Product = p.Output }, def).Text + (locked == null ? "" : $"\n{name}: {locked}");
        }
    }

    void Choose(string item)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(new BuildingSettingsCommand(_buildingId, Product: item));
        if (_session.Buildings?.Get(_buildingId) is { } b) ShowFor(b, BuildingDatabase.Get(b.Def), _session); // the button shows the server's answer, not the click
        AudioManager.Play(Sfx.UiClick);
    }
}
