using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>What a right click does with the thing under the mouse.</summary>
public enum ClickCommand
{
    None, Walk, Gather, Pull, PickUp, Haul, Build, Repair, Demolish, Work, Open, Drink, Enter, Board, Crew, Attack, Siege, Sail,
}

/// <summary>Who the right click speaks to: the selected units, or the hero when nothing is selected.</summary>
public readonly record struct Commanded(int Workers, int Soldiers = 0, int Archers = 0, int Rams = 0, int Ships = 0)
{
    public bool Units => Workers + Soldiers > 0;
    /// <summary>Only ships are selected: every right click on the world is a sailing goal.</summary>
    public bool ShipsOnly => !Units && Ships > 0;
    public bool Hero => !Units && Ships == 0;

    /// <summary>"Held", "3 Arbeiter", "1 Arbeiter, 2 Soldaten", "2 Schiffe".</summary>
    public string Name
    {
        get
        {
            if (Hero) return "Held";
            if (ShipsOnly) return Ships == 1 ? "1 Schiff" : $"{Ships} Schiffe";
            var parts = new List<string>();
            if (Workers > 0) parts.Add($"{Workers} Arbeiter");
            if (Soldiers > 0) parts.Add(Soldiers == 1 ? "1 Soldat" : $"{Soldiers} Soldaten");
            return string.Join(", ", parts);
        }
    }
}

/// <summary>
/// The mouse scheme: left selects and opens, right commands whoever is selected. These rules say what a right click on a
/// building means; the hover hint, the cursor and the hero's own actions all read them, so they cannot contradict.
/// </summary>
public static class ClickCommands
{
    /// <summary>
    /// The hero's command on a building. <paramref name="thirsty"/>: he would drink; <paramref name="repairFirst"/> (Shift):
    /// repair before anything else. 0.42: at a town centre or storehouse he opens its window (nothing is put in by itself).
    /// </summary>
    public static ClickCommand HeroAt(Building b, BuildingDef def, int team, bool thirsty, bool repairFirst = false)
    {
        if (b == null || def == null || !TeamRules.CanControl(team, VillageRules.TeamOf(b))) return ClickCommand.Walk;
        if (DemolishRules.Running(b)) return ClickCommand.Demolish;
        if (b.Construction != null) return ClickCommand.Build;
        bool damaged = DefenseRules.NeedsRepair(b);
        if (damaged && (repairFirst || DefenseRules.Wrecked(b))) return ClickCommand.Repair;
        if (b.Upgrade != null) return ClickCommand.Build;
        if (PortalRules.Ready(b)) return ClickCommand.Enter;
        if (VillageRules.IsWell(def) && thirsty) return ClickCommand.Drink;
        if (damaged) return ClickCommand.Repair;
        if (HeroWorkRules.HeroMayWork(def)) return ClickCommand.Work;
        if (VillageRules.IsDropOff(def)) return ClickCommand.Open; // 0.42: no more "Alles einlagern" by right click
        return ClickCommand.Walk;
    }

    /// <summary>What the selected units do at a building (the same order the authority follows, GameAuthority.OrderUnits).</summary>
    public static ClickCommand UnitsAt(Building b, BuildingDef def, int team, Commanded who)
    {
        if (b == null || def == null || PierRules.IsPier(def) && b.Construction == null) return ClickCommand.Walk;
        if (!TeamRules.CanControl(team, VillageRules.TeamOf(b))) return who.Rams > 0 ? ClickCommand.Siege : ClickCommand.Walk;
        if (PortalRules.Ready(b)) return ClickCommand.Enter;
        if (who.Workers > 0)
        {
            if (DemolishRules.Running(b)) return ClickCommand.Demolish;
            if (b.Construction != null || b.Upgrade != null) return ClickCommand.Build;
            if (DefenseRules.NeedsRepair(b)) return ClickCommand.Repair;
        }
        if (b.Construction != null) return ClickCommand.Walk;
        if (DefenseRules.IsTower(def)) return who.Archers > 0 ? ClickCommand.Crew : ClickCommand.Walk;
        return who.Workers > 0 && def.WorkerSlots > 0 ? ClickCommand.Work : ClickCommand.Walk;
    }

    /// <summary>Text of the command in the hover hint.</summary>
    public static string Verb(ClickCommand c, bool hero) => c switch
    {
        ClickCommand.Gather => "Abbauen",
        ClickCommand.Pull => "Setzling herausziehen",
        ClickCommand.PickUp => "Aufheben",
        ClickCommand.Haul => "Ins Lager bringen",
        ClickCommand.Build => hero ? "Mitbauen" : "Bauen",
        ClickCommand.Repair => "Reparieren",
        ClickCommand.Demolish => "Beim Abriss helfen",
        ClickCommand.Work => hero ? "Mitarbeiten" : "Hier arbeiten",
        ClickCommand.Open => "Lager öffnen",
        ClickCommand.Drink => "Trinken",
        ClickCommand.Enter => "Betreten",
        ClickCommand.Board => "An Bord gehen",
        ClickCommand.Crew => "Turm besetzen",
        ClickCommand.Attack => "Angreifen",
        ClickCommand.Siege => "Belagern",
        ClickCommand.Sail => "Hierher segeln",
        _ => "Hingehen",
    };

    /// <summary>"Rechtsklick: Fällen (3 Arbeiter)".</summary>
    public static string Line(string key, string verb, Commanded who) =>
        string.IsNullOrEmpty(key) || string.IsNullOrEmpty(verb) ? "" : $"{key}: {verb} ({who.Name})";
}
