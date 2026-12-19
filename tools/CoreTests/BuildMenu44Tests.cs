using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.44 (agent E): build menu groups (one card per group, the variant chosen last) and the age rule (next age greyed, later hidden).</summary>
public static class BuildMenu44Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("0.44: build menu groups from the data (Wohnhaus, Mauer, Tor, Turm …), one card per group", Groups);
        add("0.44: build menu ages – next age greyed with \"ab <Zeitalter>\", later ones hidden", Ages);
        add("0.44: build menu group card shows the remembered, else the first free variant", Front);
        add("0.45: build menu drop-down of a large group gets more columns", DropDown);
    }

    static BuildingDef Def(string id) => BuildingDatabase.Get(id) ?? throw new Exception("missing " + id);

    static void DropDown()
    {
        Assert.Equal(1, BuildMenuGroups.DropColumns(3, 80, 4, 448, 8), "three variants: one column");
        Assert.Equal(1, BuildMenuGroups.DropColumns(5, 80, 4, 416, 8), "exactly five rows fit");
        Assert.Equal(2, BuildMenuGroups.DropColumns(6, 80, 4, 416, 8), "the sixth opens a second column");
        Assert.Equal(3, BuildMenuGroups.DropColumns(12, 80, 4, 416, 8), "twelve: three columns");
        Assert.Equal(4, BuildMenuGroups.DropColumns(4, 80, 4, 20, 8), "hardly any room: side by side");
        Assert.Equal(2, BuildMenuGroups.DropColumns(12, 80, 4, 80, 2), "never wider than the screen");
    }

    static void Groups()
    {
        Assert.Equal("Wohnhaus", BuildMenuGroups.GroupOf(Def(VillageRules.House)), "house in Wohnhaus");
        var walls = BuildMenuGroups.Variants(BuildingDatabase.All, BuildMenuGroups.Key(Def(DefenseRules.WattleFence))).Select(d => d.Id).ToList();
        Assert.Equal("building.wattle_fence,building.palisade,building.stone_wall", string.Join(",", walls), "Mauer variants in menu order");
        Assert.Equal("Tor", BuildMenuGroups.GroupOf(Def("building.stone_gate")), "stone gate in Tor");
        Assert.Equal("Turm", BuildMenuGroups.GroupOf(Def(DefenseRules.Watchtower)), "watchtower in Turm");
        Assert.Equal(null, BuildMenuGroups.GroupOf(Def("building.barracks")), "barracks own card");
        var shops = BuildMenuGroups.Variants(BuildingDatabase.All, BuildMenuGroups.Key(Def("building.toolmaker"))).Select(d => d.Id);
        Assert.Equal("building.toolmaker,building.weapon_smith,building.weaving_mill,building.mechanics_workshop,building.factory", string.Join(",", shops), "Werkstatt variants in menu order");
        // Every group lies in one tab and has the same role badge, so the card does not change its tab.
        foreach (var g in BuildingDatabase.All.Where(d => BuildMenuGroups.GroupOf(d) != null).GroupBy(BuildMenuGroups.GroupOf))
            Assert.Equal(1, g.Select(d => (d.Category ?? "").Trim()).Distinct().Count(), $"group {g.Key} in one tab");
        var defense = BuildingDatabase.All.Where(d => d.Category == "Verteidigung").ToList();
        Assert.Equal(defense.Count - 6, BuildMenuGroups.EntryCount(defense), "Verteidigung: Mauer 3→1, Tor 2→1, Turm 4→1");
        Assert.Equal(2, BuildMenuGroups.EntryCount(new[] { Def("building.barracks"), Def("building.stable") }), "no group: one card each");
        Assert.True(BuildMenuGroups.Key(Def("building.gate")) != BuildMenuGroups.Key(new BuildingDef { Id = "x", Category = "Dorf", Group = "Tor" }), "same name in another tab = another card");
    }

    static void Ages()
    {
        int settlement = TechDatabase.AgeIndex("age.settlement"), village = TechDatabase.AgeIndex("age.village");
        Assert.True(settlement == 0 && village == 1, "ages in order");
        var house = Def(VillageRules.House);
        var school = Def("building.school"); // Dorf
        var furnace = Def("building.furnace"); // Handwerk
        Assert.False(BuildMenuGroups.Hidden(house, settlement), "first age shown");
        Assert.Equal(null, BuildMenuGroups.NextAge(house, settlement), "first age not greyed");
        Assert.False(BuildMenuGroups.Hidden(school, settlement), "next age shown");
        Assert.Equal($"ab {TechRules.AgeName("age.village")}", BuildMenuGroups.NextAge(school, settlement), "next age greyed");
        Assert.Equal("ab Dorf", BuildMenuGroups.NextAge(school, settlement), "text ab Dorf");
        Assert.True(BuildMenuGroups.Hidden(furnace, settlement), "two ages ahead hidden");
        Assert.Equal(null, BuildMenuGroups.NextAge(furnace, settlement), "hidden is not greyed");
        Assert.Equal($"ab {TechRules.AgeName("age.craft")}", BuildMenuGroups.NextAge(furnace, village), "one age later: greyed");
        Assert.Equal(null, BuildMenuGroups.NextAge(school, village), "reached age free");
        // A group: Mauer in the first age shows Flechtzaun and Palisade; the stone wall (Handwerk) stays hidden.
        var key = BuildMenuGroups.Key(Def(DefenseRules.WattleFence));
        var shown = BuildMenuGroups.Variants(BuildingDatabase.All, key).Where(d => !BuildMenuGroups.Hidden(d, settlement)).Select(d => d.Id).ToList();
        Assert.Equal("building.wattle_fence,building.palisade", string.Join(",", shown), "stone wall hidden in the first age");
    }

    static void Front()
    {
        var walls = BuildMenuGroups.Variants(BuildingDatabase.All, BuildMenuGroups.Key(Def(DefenseRules.WattleFence)));
        Assert.Equal("building.wattle_fence", BuildMenuGroups.Front(walls, null, null, null)?.Id, "first variant without a choice");
        Assert.Equal("building.stone_wall", BuildMenuGroups.Front(walls, null, null, "building.stone_wall")?.Id, "remembered variant");
        Assert.Equal("building.wattle_fence", BuildMenuGroups.Front(walls, d => d.Id != "building.stone_wall", null, "building.stone_wall")?.Id, "remembered but hidden: first");
        Assert.Equal("building.palisade", BuildMenuGroups.Front(walls, null, d => d.Id == "building.wattle_fence", null)?.Id, "first free variant");
        Assert.Equal("building.wattle_fence", BuildMenuGroups.Front(walls, null, _ => true, null)?.Id, "all locked: the first");
        Assert.Equal(null, BuildMenuGroups.Front(walls, _ => false, null, null), "none shown: no card");
        Assert.Equal(0, BuildMenuGroups.Variants(BuildingDatabase.All, null).Count, "no key, no variants");
    }
}
