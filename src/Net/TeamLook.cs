using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// 0.42 clan colours: a clan chooses one of the <see cref="PlayerPalette"/> colours (<see cref="PlayerTeam.Color"/>,
/// DiplomacyCommand "color"); without a choice a team keeps the colour of its id (team 1 = the first colour). Workers,
/// soldiers, ships, the map and the banners of the town centres ask here. <see cref="Store"/> is the teams of the running
/// game (set by Main when a world starts).
/// </summary>
public static class TeamLook
{
    public static TeamStore Store { get; set; }

    /// <summary>Palette index of a team's colour.</summary>
    public static int PaletteIndex(int team, TeamStore store = null)
    {
        var t = (store ?? Store)?.ClanOf(team);
        if (t != null && t.Color >= 0) return t.Color % NetConst.ColorCount;
        return Math.Max(0, (team <= 0 ? VillageRules.DefaultTeam : team) - 1);
    }

    public static (float R, float G, float B) Rgb(int team) => PlayerPalette.Rgb(PaletteIndex(team));

    /// <summary>German names of the palette colours (the colour buttons of the clan window).</summary>
    public static readonly string[] ColorNames = { "Rot", "Blau", "Grün", "Ocker", "Lila", "Türkis", "Rosa", "Schiefer" };

    /// <summary>The first colour no other team shows yet (a new clan starts with it); the default team counts too.</summary>
    public static int FreeColor(TeamStore store, int self = 0)
    {
        var used = new HashSet<int> { PaletteIndex(VillageRules.DefaultTeam, store) };
        foreach (var t in store?.Teams ?? Enumerable.Empty<PlayerTeam>())
            if (t.Id != self) used.Add(PaletteIndex(t.Id, store));
        for (int i = 0; i < NetConst.ColorCount; i++)
            if (!used.Contains(i)) return i;
        return Math.Max(0, self - 1) % NetConst.ColorCount;
    }

    /// <summary>Is a colour index valid for a clan?</summary>
    public static bool Valid(int color) => color >= 0 && color < NetConst.ColorCount;
}
