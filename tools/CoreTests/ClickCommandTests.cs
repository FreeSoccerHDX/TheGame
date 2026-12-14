using System;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>The mouse scheme: what a right click does on a building for the hero and for selected units (ClickCommands).</summary>
static class ClickCommandTests
{
    public static void Register(Action<string, Action> add)
    {
        add("clicks: hero on buildings", Hero);
        add("clicks: units on buildings", Units);
        add("clicks: names and hint line", Names);
    }

    static (Building B, BuildingDef Def) Make(string def, float? construction = null, int team = VillageRules.DefaultTeam) =>
        (new Building { Id = 7, Def = def, Team = team, Construction = construction }, BuildingDatabase.Get(def));

    static ClickCommand HeroAt((Building B, BuildingDef Def) x, bool thirsty = false, bool goods = false, bool shift = false) =>
        ClickCommands.HeroAt(x.B, x.Def, VillageRules.DefaultTeam, thirsty, goods, shift);

    static void Hero()
    {
        Assert.Equal(ClickCommand.Build, HeroAt(Make(VillageRules.Storehouse, 0f)), "site");
        Assert.Equal(ClickCommand.Deliver, HeroAt(Make(VillageRules.Storehouse), goods: true), "goods into the storehouse");
        Assert.Equal(ClickCommand.Walk, HeroAt(Make(VillageRules.Storehouse)), "nothing to deliver: just go there");
        Assert.Equal(ClickCommand.Drink, HeroAt(Make(VillageRules.Well), thirsty: true), "thirsty at the well");
        Assert.Equal(ClickCommand.Walk, HeroAt(Make(VillageRules.Well)), "not thirsty");
        Assert.Equal(ClickCommand.Work, HeroAt(Make(FoodRules.Field)), "field");
        Assert.Equal(ClickCommand.Enter, HeroAt(Make(PortalRules.Portal)), "portal");
        Assert.Equal(ClickCommand.Walk, HeroAt(Make("building.chest")), "a chest is opened with the left click");
        var hurt = Make(VillageRules.Well);
        hurt.B.Damage = DefenseRules.MaxHealth(hurt.B) * 0.5f;
        Assert.Equal(ClickCommand.Drink, HeroAt(hurt, thirsty: true), "half broken well: still drinks");
        Assert.Equal(ClickCommand.Repair, HeroAt(hurt, thirsty: true, shift: true), "Shift: repairs first");
        Assert.Equal(ClickCommand.Repair, HeroAt(hurt), "nothing else to do: repairs");
        hurt.B.Damage = DefenseRules.MaxHealth(hurt.B) * 0.95f;
        Assert.Equal(ClickCommand.Repair, HeroAt(hurt, thirsty: true), "wrecked: only repairing helps");
    }

    static void Units()
    {
        var workers = new Commanded(3);
        var archers = new Commanded(0, 2, 2);
        ClickCommand At((Building B, BuildingDef Def) x, Commanded who) => ClickCommands.UnitsAt(x.B, x.Def, VillageRules.DefaultTeam, who);
        Assert.Equal(ClickCommand.Build, At(Make(VillageRules.Storehouse, 0f), workers), "workers build");
        Assert.Equal(ClickCommand.Walk, At(Make(VillageRules.Storehouse, 0f), archers), "soldiers do not build");
        Assert.Equal(ClickCommand.Work, At(Make(FoodRules.Field), workers), "workers take a place");
        Assert.Equal(ClickCommand.Walk, At(Make(FoodRules.Field), archers), "soldiers do not farm");
        Assert.Equal(ClickCommand.Crew, At(Make(DefenseRules.Watchtower), archers), "archers man the tower");
        Assert.Equal(ClickCommand.Walk, At(Make(DefenseRules.Watchtower), workers), "workers do not");
        Assert.Equal(ClickCommand.Enter, At(Make(PortalRules.Portal), workers), "through the portal");
    }

    static void Names()
    {
        Assert.Equal("Held", default(Commanded).Name, "nothing selected");
        Assert.True(default(Commanded).Hero, "hero gets the click");
        Assert.Equal("1 Arbeiter", new Commanded(1).Name, "one worker");
        Assert.Equal("Rechtsklick: Fällen (3 Arbeiter)", ClickCommands.Line("Rechtsklick", "Fällen", new Commanded(3)), "hint line");
        Assert.Equal("", ClickCommands.Line("Rechtsklick", "", new Commanded(3)), "nothing to say");
        Assert.Equal("Mitbauen", ClickCommands.Verb(ClickCommand.Build, true), "hero");
        Assert.Equal("Bauen", ClickCommands.Verb(ClickCommand.Build, false), "units");
    }
}
