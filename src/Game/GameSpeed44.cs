using System;

namespace Gnomeworks.Game;

// 0.44 (agent G) game speed and the workers' evening off ("Feierabend"). Godot-free (CoreTests).
// - Game speed (world option "Spieltempo", WorldConfig.GameSpeed, default on): pause, 1×, 2×, 3×. Only a game that runs
//   its own world with nobody else in it may change it (single player, a host alone); as soon as another player is
//   connected it is 1× again. Main scales the simulation ticks a frame runs (MainSimClock.cs), not Engine.TimeScale: the
//   hero, the camera, the UI and the network keep their real time, only the world (units, buildings, clock) runs faster.
// - Feierabend (world option, WorldConfig.NightRest, default on; authority: src/Net/GameAuthority.NightRest44.cs): at
//   night (22 to 5 o'clock) every villager working on his own stops – except at a well, on guard (towers, soldiers) and at
//   building sites – and sleeps in a house with a free place (SleepRules: the same sleep as after a long wait) or, without
//   one, where he stands. Whom the player placed or sent himself goes on (0.49). In the morning they go back to work.

/// <summary>0.44: the steps of the game speed and who may change it.</summary>
public static class GameSpeedRules
{
    /// <summary>The steps: 0 = pause, then 1×, 2×, 3×.</summary>
    public static readonly int[] Steps = { 0, 1, 2, 3 };
    public const int Max = 3;

    public const string TextForced = "Spieltempo 1×: ein anderer Spieler ist verbunden";
    public const string TextOff = "Das Spieltempo ist in dieser Welt aus (Welt-Einstellung).";
    public const string TextOnlyAlone = "Das Spieltempo ändert nur, wer allein spielt.";

    public static int Clamp(int speed) => Math.Clamp(speed, 0, Max);

    /// <summary>"Pause", "1×", "2×", "3×".</summary>
    public static string Label(int speed) => speed <= 0 ? "Pause" : $"{Clamp(speed)}×";

    /// <summary>The speed may be changed: the option is on, this game runs the world and nobody else is connected.</summary>
    public static bool MayChange(bool optionOn, bool runsWorld, int otherPlayers) => optionOn && runsWorld && otherPlayers <= 0;

    /// <summary>The speed the world runs at: the wanted one where it may be changed, else 1×.</summary>
    public static int Effective(int wanted, bool optionOn, bool runsWorld, int otherPlayers) =>
        MayChange(optionOn, runsWorld, otherPlayers) ? Clamp(wanted) : 1;

    /// <summary>One step faster (pause → 1×) or slower (1× → pause); stays within pause .. 3×.</summary>
    public static int Next(int speed, int direction) => Clamp(Clamp(speed) + Math.Sign(direction));

    /// <summary>Most simulation ticks one frame may run at this speed (MainSimClock: the catch-up limit grows with it).</summary>
    public static int CatchUp(int baseCatchUp, int speed) => baseCatchUp * Math.Max(1, Clamp(speed));
}

/// <summary>0.44: the workers' evening off ("Feierabend").</summary>
public static class NightRestRules
{
    /// <summary>Wait reason of a worker who sleeps where he stands (no house with a free place).</summary>
    public const string TextResting = "Feierabend – schläft hier";
    public const string HintResting = "Von 22 bis 5 Uhr ruhen die Arbeiter. Baustellen, Brunnen und Wachen gehen weiter,\nebenso jeder, den du selbst eingesetzt hast (Rechtsklick auf den Arbeitsplatz).\nOhne freien Platz in einem Haus schläft er an Ort und Stelle.";
    /// <summary>0.51: notices to the clan after the switch in the town centre, and the switch itself.</summary>
    public const string TextOn = "Feierabend an: Von 22 bis 5 Uhr ruhen die Arbeiter.";
    public const string TextOff = "Feierabend aus: Die Arbeiter arbeiten auch nachts.";
    public const string TextSwitch = "Von 22 bis 5 Uhr ruhen";
    public const string TipSwitch = "An: Von 22 bis 5 Uhr schlafen die Arbeiter (im Haus oder an Ort und Stelle).\nBaustellen, Brunnen und Wachen gehen weiter, ebenso jeder, den du selbst eingesetzt hast.\nAus: Alle arbeiten rund um die Uhr. Gilt für das ganze Dorf.";
    /// <summary>Wait reason while he walks home for the night.</summary>
    public const string TextGoingHome = "Feierabend – geht nach Hause";

    /// <summary>Seconds (play time) between two looks of the authority for workers who should stop for the night.</summary>
    public const double CheckSeconds = 1.0;

    /// <summary>Workplaces whose workers work on at night: the well (water) and every tower (guards).</summary>
    public static bool WorksAtNight(BuildingDef workplace) => VillageRules.IsWell(workplace) || DefenseRules.IsTower(workplace);

    /// <summary>
    /// The unit stops for the night: a worker (no soldier) with an order of the village's work (gathering, hauling, carrying,
    /// a workplace or none) whose workplace does not work at night. Building sites go on (0.49); fighting, fleeing and
    /// walking somewhere the player sent him are left alone.
    /// </summary>
    public static bool Applies(Unit u, BuildingDef workplace)
    {
        if (u == null || u.Kind != UnitRules.Worker || MilitaryRules.IsSoldier(u)) return false;
        switch (u.Order)
        {
            case UnitOrder.Idle:
            case UnitOrder.Gather:
            case UnitOrder.Haul:
            case UnitOrder.Carry:
                return true;
            case UnitOrder.Work:
                return !WorksAtNight(workplace);
            default:
                return false;
        }
    }
}
