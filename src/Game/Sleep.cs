namespace Gnomeworks.Game;

// 0.34 sleep (authority: src/Net/GameAuthority.Sleep.cs). A worker who waits at his workplace with nothing to do – at
// night for a short while (a field worker while the grain grows), by day longer than one game hour (no material, no
// room in the store) – walks to a house with a free place and sleeps there (Unit.Home, UnitActivity.Inside: hidden).
// He wakes when it is day and his work can go on (material came, room in the store) or, where that can not be told,
// after an hour of sleep; at night he sleeps until the morning. Any new order wakes him at once. Without a house with
// a free place he waits at his workplace as before. Houses: every finished building with "population" that is not a
// drop-off (Hütte/Haus, Langhaus, Steinhaus). Godot-free (CoreTests).
public static class SleepRules
{
    /// <summary>Game hours a worker waits by day before he goes home.</summary>
    public const double WaitHours = 1.0;
    /// <summary>Game hours a worker with nothing to do waits at night before he goes home.</summary>
    public const double NightWaitHours = 0.15;
    /// <summary>WorldClock.Night from which it counts as night (0 day .. 1 deep night).</summary>
    public const double NightFrom = 0.5;
    /// <summary>Game hours of sleep after which a worker whose work can not be checked goes back by day.</summary>
    public const double NapHours = 1.0;
    /// <summary>Seconds (play time) between two wake checks of a sleeping worker.</summary>
    public const double CheckSeconds = 3.0;

    public const string TextAsleep = "Schläft im Haus";
    public const string TextGoingHome = "Geht nach Hause schlafen";

    public static bool IsNight(double night) => night >= NightFrom;

    /// <summary>Panel text of a worker with a home (Unit.Home != 0).</summary>
    public static string Text(Unit u) => u?.Activity == UnitActivity.Inside ? TextAsleep : TextGoingHome;

    /// <summary>A house: finished, gives "population", not the town centre or a storehouse.</summary>
    public static bool IsHouse(BuildingDef def) => def != null && def.Population > 0 && !def.DropOff;

    /// <summary>Sleeping places of a house at its level (0.45: Housing45.cs).</summary>
    public static int Places(Building b, BuildingDef def) => IsHouse(def) ? HousingRules.Places(b, def) : 0;

    /// <summary>The worker may go home from this workplace (not from a tower: the guard stays).</summary>
    public static bool MaySleep(Unit u, BuildingDef workplace) =>
        u != null && u.Kind == UnitRules.Worker && !MilitaryRules.IsSoldier(u) && !DefenseRules.IsTower(workplace?.Id);
}
