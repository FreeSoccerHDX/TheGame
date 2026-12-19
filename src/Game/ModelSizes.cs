using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// Footprints that differ from today's size of a building type (data/buildings.json): the one its procedural model was
/// drawn for (the model is scaled uniformly to the real footprint) and the one that counts for balance.
/// </summary>
public static class ModelSizes
{
    /// <summary>The small footprint the models of these types were drawn for; hit points and construction crews count from it.</summary>
    public static readonly IReadOnlyDictionary<string, (int X, int Z)> Small = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["building.town_center"] = (4, 4),
        ["building.storehouse"] = (2, 2),
        ["building.house"] = (2, 2),
        [HousingRules.Longhouse] = (4, 3), // 0.45
        [HousingRules.StoneHouse] = (4, 4),
        ["building.school"] = (3, 3),
        ["building.mill"] = (3, 3),
        ["building.fisher"] = (2, 2),
        ["building.hunter"] = (2, 2),
        ["building.gatherer"] = (2, 2),
        ["building.forester"] = (2, 2),
        ["building.woodcutter_hut"] = (2, 2),
        ["building.toolmaker"] = (2, 2),
        ["building.well"] = (2, 2),
        ["building.mine"] = (4, 4),
        ["building.coop"] = (3, 3),
        ["building.barracks"] = (3, 3),
        ["building.laboratory"] = (3, 3),
        ["building.sawmill"] = (3, 3),
        ["building.weapon_smith"] = (3, 3),
        ["building.archery_range"] = (4, 3),
        ["building.stable"] = (5, 4),
        ["building.steam_engine"] = (3, 2),
        ["building.war_academy"] = (3, 3),
        [PortalRules.Portal] = (3, 3),
    };

    /// <summary>Models drawn for another footprint than the small one.</summary>
    static readonly Dictionary<string, (int X, int Z)> Drawn = new(StringComparer.Ordinal)
    {
        ["building.house"] = (4, 4),
        [HousingRules.Longhouse] = (8, 5), // 0.45
        [HousingRules.StoneHouse] = (6, 6),
        [HousingRules.Tenement] = (8, 6), // 0.46
        [HousingRules.ApartmentBlock] = (8, 8),
        ["building.storehouse"] = (4, 4),
        ["building.woodcutter_hut"] = (4, 4),
        ["building.war_academy"] = (6, 6),
        [PortalRules.Portal] = (6, 3),
    };

    /// <summary>The footprint a procedural model id ("building.house" or "house") is drawn for, or null (drawn for any size).</summary>
    public static (int X, int Z)? ModelSize(string modelId)
    {
        if (string.IsNullOrEmpty(modelId)) return null;
        string id = modelId.StartsWith("building.", StringComparison.Ordinal) ? modelId : "building." + modelId;
        return Drawn.TryGetValue(id, out var d) ? d : Small.TryGetValue(id, out var s) ? s : null;
    }

    /// <summary>
    /// Uniform scale of the model <paramref name="modelId"/> on the footprint of <paramref name="def"/>: the smaller of the two
    /// side ratios (no stretched parts; a longer side keeps a little margin). 1 for models drawn for any size.
    /// </summary>
    public static float ModelScale(BuildingDef def, string modelId)
    {
        if (def == null || ModelSize(modelId) is not { } m || m.X <= 0 || m.Z <= 0) return 1f;
        float s = Math.Min(def.SizeX / (float)m.X, def.SizeZ / (float)m.Z);
        return s > 0.05f && Math.Abs(s - 1f) > 1e-3f ? s : 1f;
    }

    /// <summary>Footprint cells that count for balance (hit points, construction crew).</summary>
    public static int BalanceCells(BuildingDef def)
    {
        if (def == null) return 1;
        return def.Id != null && Small.TryGetValue(def.Id, out var s) ? s.X * s.Z : Math.Max(1, def.SizeX) * Math.Max(1, def.SizeZ);
    }
}
