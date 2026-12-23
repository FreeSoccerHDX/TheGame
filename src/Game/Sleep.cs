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

    /// <summary>0.49: the hours of the Feierabend, the same in every season (before: as long as it was dark, half the day in winter).</summary>
    public const double RestFromHour = 22, RestToHour = 5;

    // 0.46: how far a worker goes to sleep. The rest lasts 7 game hours, at 24 real minutes a day 420 s. At UnitRules.Speed
    // (3.4 m/s) and 1.3 times the straight line as real way, 144 m take 55 s: an eighth of the night, and less than the work
    // the +10 % house bonus gains in a day, so the way back in the morning never costs more than the bed brings. Shorter days
    // shorten the night and so the way; farther away he rests where he is.
    /// <summary>Metres (straight line) to the house per real minute of a day.</summary>
    public const double HomeMetresPerDayMinute = 6.0;
    public const double MinHomeMetres = 40.0, MaxHomeMetres = 200.0;

    /// <summary>0.46: farthest house (straight line to its footprint, metres) a worker goes to sleep in.</summary>
    public static double HomeReach(double dayMinutes) => System.Math.Clamp(dayMinutes * HomeMetresPerDayMinute, MinHomeMetres, MaxHomeMetres);

    public const string TextAsleep = "Schläft im Haus";
    public const string TextGoingHome = "Geht nach Hause schlafen";

    /// <summary>It is dark (0 day .. 1 deep night).</summary>
    public static bool IsNight(double night) => night >= NightFrom;

    /// <summary>The workers' night: 22 to 5 o'clock.</summary>
    public static bool IsRestHour(double hourOfDay) => hourOfDay >= RestFromHour || hourOfDay < RestToHour;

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
