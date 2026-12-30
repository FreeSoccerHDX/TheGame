using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.40 "Gedankenlenkung": building windows opened from afar. With the research a window stays open out of the hero's
/// reach and only shows things there: contents, history, work distribution, crew, upgrades. Taking out, putting in and
/// training stay disabled with <see cref="TextFar"/> until the hero stands next to the building (the authority refuses
/// them anyway: TransferStorage, VillageBuildingInReach). Without the research a window closes out of reach as before.
/// 0.52.1: without the research the town centre opened by the task list and every research page only show from afar (<see cref="TipLook"/>).
/// </summary>
public static class RemoteView
{
    public const string TextFar = "Zu weit weg – nur ansehen";
    public const string TipFar = "Dein Held ist zu weit weg.\nGeh mit ihm zum Gebäude, um etwas herauszunehmen oder hineinzulegen.";
    public const string TipLook = "Dein Held ist zu weit weg.\nGeh mit ihm zum Gebäude, um hier etwas zu ändern.";
    public const string TipTrainFar = "Dein Held ist zu weit weg.\nGeh mit ihm zum Gebäude, um hier auszubilden.";

    /// <summary>The local team has "Gedankenlenkung" (set by Main.BindResearchPerks; null = no).</summary>
    public static Func<bool> NoReachLimit;

    public static bool StaysOpen => NoReachLimit?.Invoke() == true;

    /// <summary>The local hero stands farther than <paramref name="range"/> metres from the building (without the research or a hero: false, the window closes as before).</summary>
    public static bool OutOfReach(Node window, Building b, double range) => StaysOpen && Beyond(window, b, range);

    /// <summary>The distance alone, with or without the research.</summary>
    public static bool Beyond(Node window, Building b, double range) =>
        b != null && window.IsInsideTree() && window.GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p
        && StationRules.Distance(b, p.WorldX, p.WorldZ) > range;

    /// <summary>Reach of the storage window (chest, workplaces, towers): the authority's range.</summary>
    public const double StorageRange = GameAuthority.StationRange;

    /// <summary>Reach of town centre, storehouse and troop buildings: like GameAuthority.VillageBuildingInReach.</summary>
    public static double VillageRange(BuildingDef def) => GameAuthority.StationRange + Math.Max(def?.SizeX ?? 1, def?.SizeZ ?? 1) * 0.5;
}
