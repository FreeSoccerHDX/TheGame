using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// 0.37 bigger buildings (playtest: "Alle Gebäude sollten 1,5–2x größer werden, vor allem Häuser und Lager 2x so groß"):
// data/buildings.json carries the new footprints (houses and the Lager 4×4, the other former 2×2 village buildings 3×3,
// the bigger ones about 1.5×; fields, pastures, walls, gates, fences, towers, ramps, platforms, player stations and
// decoration keep their size). This file keeps the 0.36 sizes for three things:
// - the procedural models were drawn for the old footprints: BuildingModels scales them uniformly to the new one
//   (ModelScale; house and Lager are drawn anew for 4×4);
// - balance stays: hit points and construction crews are still counted from the 0.36 footprint (BalanceCells);
// - worlds saved before 0.37 are converted once on load (GameAuthority.BuildingSizes.cs): every building gets its new
//   footprint around its old centre (a mine keeps its back against the rock); where that overlaps another building, a
//   wall, a cliff or the water it moves to the nearest free spot on the same level (spiral search, same rotation).
//   Walls, gates and fences never move. Godot-free (also compiled into CoreTests).
// 0.39: Kriegsakademie 3×3 -> 6×6 and Holzfällerhütte 3×3 -> 4×4 (OldSizes39), same conversion. The world's stored size
// version decides what is converted: below 37 everything in one go (a 0.36 hut goes 2×2 -> 4×4), 37 (worlds of 0.37 and
// 0.38) only the two new sizes, 39 nothing.
// 0.40: the portal 3×3 -> 6×3 (same depth, OldSizes40, size version 40). In place both halves grow along its front; without
// room there it moves like the others (nearest free spot within MaxShift, same rotation; its Heimportal binding goes by id
// and stays). Without any free spot it keeps its place and overlaps its neighbours: nothing is ever removed, the window still
// works and travellers arrive on the nearest free side (GameAuthority.PortalGate.cs).

/// <summary>What one conversion did (log line, notice, tests).</summary>
public sealed record BuildingSizeReport(int Grown, int Moved, int Unplaced, int UnitsMoved, int PilesMoved, int NodesCleared, int Pads)
{
    public static readonly BuildingSizeReport None = new(0, 0, 0, 0, 0, 0, 0);
    public override string ToString() => $"grown={Grown} moved={Moved} unplaced={Unplaced} units moved={UnitsMoved} piles moved={PilesMoved} nodes cleared={NodesCleared} pads={Pads}";
}

/// <summary>Old (0.36) footprints, model scaling and the texts of the 0.37 size conversion.</summary>
public static class BuildingSizeRules
{
    /// <summary>Stored in metadata.json ("buildingSizes") once a world has today's sizes; missing/lower = convert on load.</summary>
    public const int Version = 40;
    /// <summary>0.40: stored by 0.39; only the portal is missing.</summary>
    public const int Version039 = 39;
    /// <summary>Stored by 0.37 and 0.38: the 0.37 sizes are done, only the two 0.39 sizes are missing.</summary>
    public const int Version037 = 37;
    /// <summary>Backup kind (file "&lt;stamp&gt;_vor-groesse-037.zip").</summary>
    public const string BackupReason = "vor-groesse-037";
    public const string NoticeTitle = "Größere Gebäude (0.37)";
    /// <summary>0.39: the same for worlds that already have the 0.37 sizes.</summary>
    public const string BackupReason039 = "vor-groesse-039", NoticeTitle039 = "Größere Gebäude (0.39)";
    /// <summary>0.40: the same for worlds of 0.39 (portals).</summary>
    public const string BackupReason040 = "vor-groesse-040", NoticeTitle040 = "Breitere Portale (0.40)";

    /// <summary>0.40: a world of this size version was built at the prices before 0.39 (BuildPriceRules.MarkOldPrices).</summary>
    public static bool PaidOldPrices(int from) => from < Version039;

    /// <summary>0.40: backup kind for the conversion of a world of size version <paramref name="from"/>.</summary>
    public static string BackupReasonFor(int from) => from >= Version039 ? BackupReason040 : from >= Version037 ? BackupReason039 : BackupReason;

    /// <summary>How far (cells) a building may move to find room.</summary>
    public const int MaxShift = 24;
    /// <summary>Ground difference (m) over a new footprint still taken without a better spot (a pad flattens it).</summary>
    public const float RelaxedSlope = 1.6f;
    /// <summary>"Same level": the ground at the new centre differs at most this much (m) from the old centre.</summary>
    public const float SameLevel = 1.0f;

    /// <summary>The 0.36 footprint (sizeX, sizeZ) of every building type that grew in 0.37.</summary>
    public static readonly IReadOnlyDictionary<string, (int X, int Z)> OldSizes = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["building.town_center"] = (4, 4),
        ["building.storehouse"] = (2, 2),
        ["building.house"] = (2, 2),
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
    };

    /// <summary>The 0.37/0.38 footprint of the building types that grew in 0.39.</summary>
    public static readonly IReadOnlyDictionary<string, (int X, int Z)> OldSizes39 = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["building.war_academy"] = (3, 3),
        ["building.woodcutter_hut"] = (3, 3),
    };

    /// <summary>0.40: the 0.37–0.39 footprint of the building types that grew in 0.40 (the portal got its walk-through gate).</summary>
    public static readonly IReadOnlyDictionary<string, (int X, int Z)> OldSizes40 = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        [PortalRules.Portal] = (3, 3),
    };

    /// <summary>Footprint a building type had in a world of size version <paramref name="from"/>; false = the same as today.</summary>
    static bool OldSize(string id, int from, out (int X, int Z) old)
    {
        old = default;
        return id != null && (from < Version037 && OldSizes.TryGetValue(id, out old) || from < Version039 && OldSizes39.TryGetValue(id, out old)
            || from < Version && OldSizes40.TryGetValue(id, out old));
    }

    /// <summary>Models drawn anew for 0.37 (footprint they are drawn for); the others keep their 0.36 drawing size.</summary>
    static readonly Dictionary<string, (int X, int Z)> Redrawn = new(StringComparer.Ordinal)
    {
        ["building.house"] = (4, 4),
        ["building.storehouse"] = (4, 4),
        ["building.woodcutter_hut"] = (4, 4), // 0.39
        ["building.war_academy"] = (6, 6), // 0.39
        [PortalRules.Portal] = (6, 3), // 0.40
    };

    /// <summary>The footprint a procedural model id ("building.house" or "house") is drawn for, or null (drawn for any size).</summary>
    public static (int X, int Z)? ModelSize(string modelId)
    {
        if (string.IsNullOrEmpty(modelId)) return null;
        string id = modelId.StartsWith("building.", StringComparison.Ordinal) ? modelId : "building." + modelId;
        if (Redrawn.TryGetValue(id, out var r)) return r;
        return OldSizes.TryGetValue(id, out var o) ? o : null;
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

    /// <summary>Footprint cells that count for balance (hit points, construction crew): the 0.36 footprint of grown types (0.39: the Kriegsakademie's 3×3).</summary>
    public static int BalanceCells(BuildingDef def)
    {
        if (def == null) return 1;
        if (OldSize(def.Id, 0, out var o)) return o.X * o.Z;
        return Math.Max(1, def.SizeX) * Math.Max(1, def.SizeZ);
    }

    /// <summary>
    /// True if a building of this type must be converted in a world of size version <paramref name="from"/> (it grew since
    /// and is not turned by 45°).
    /// </summary>
    public static bool Grew(Building b, BuildingDef def, out (int X, int Z) old, int from = 0)
    {
        old = default;
        if (b == null || def?.Id == null || BuildAngle.Diagonal(b.Rotation)) return false;
        return OldSize(def.Id, from, out old) && (old.X != def.SizeX || old.Z != def.SizeZ);
    }

    /// <summary>The old footprint of a building of a grown type (its origin cell was the same).</summary>
    public static Footprint OldFootprint(Building b, (int X, int Z) old) => Footprint.Of(old.X, old.Z, b.X, b.Z, b.Rotation);

    /// <summary>
    /// The new footprint in place: around the old centre (an odd growth goes one cell more towards −X/−Z); a mine keeps its
    /// back edge against the rock and grows towards its portal.
    /// </summary>
    public static Footprint GrownInPlace(Building b, BuildingDef def, (int X, int Z) old)
    {
        var fo = OldFootprint(b, old);
        var fn = Footprint.Of(def, 0, 0, b.Rotation);
        int x = fo.X0 + (int)Math.Floor((fo.W - fn.W) / 2.0), z = fo.Z0 + (int)Math.Floor((fo.D - fn.D) / 2.0);
        if (MineRules.IsMine(def))
        {
            var (fx, fz) = MineRules.Front(b.Rotation);
            if (fx < 0) x = fo.X1 - fn.W; // portal towards −X: the back (+X) edge stays
            else if (fx > 0) x = fo.X0;
            if (fz < 0) z = fo.Z1 - fn.D;
            else if (fz > 0) z = fo.Z0;
        }
        return new Footprint(x, z, fn.W, fn.D);
    }

    /// <summary>Origin cells around (x, z) up to <paramref name="radius"/>, nearest first (the spot itself first).</summary>
    public static List<(int X, int Z)> Spiral(int x, int z, int radius)
    {
        var list = new List<(int X, int Z, int D)>((2 * radius + 1) * (2 * radius + 1));
        for (int dz = -radius; dz <= radius; dz++)
        for (int dx = -radius; dx <= radius; dx++)
        {
            int d = dx * dx + dz * dz;
            if (d <= radius * radius) list.Add((x + dx, z + dz, d));
        }
        list.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
        var result = new List<(int X, int Z)>(list.Count);
        foreach (var (cx, cz, _) in list) result.Add((cx, cz));
        return result;
    }

    /// <summary>0.38: this conversion's part of the combined notice (WorldUpgradeNotice): short summary, details as a list.</summary>
    public static UpgradeNoticeSection Section(BuildingSizeReport r, string backupFile, int from = 0)
    {
        var d = new List<string>
        {
            from >= Version039 // 0.40
                ? "Portale sind jetzt doppelt so breit (6×3 Felder) und haben ein Tor, durch das der Held hindurchgehen kann. Alle anderen Gebäude bleiben, wie sie sind."
                : from >= Version037 // 0.39
                ? "Die Kriegsakademie ist jetzt 6×6 Felder groß, die Holzfällerhütte 4×4, Portale 6×3. Alle anderen Gebäude bleiben, wie sie sind."
                : "Häuser und Lager sind doppelt so groß, die übrigen Dorfgebäude etwa anderthalbmal. Felder, Weiden, Mauern, Tore, Zäune und Türme behalten ihre Größe.",
            $"{Count(r.Grown, "Gebäude ist", "Gebäude sind")} in dieser Welt mitgewachsen.",
            r.Moved > 0
                ? $"{Count(r.Moved, "Gebäude hatte", "Gebäude hatten")} keinen Platz mehr und {(r.Moved == 1 ? "steht" : "stehen")} jetzt ein Stück daneben (gleiche Ausrichtung)."
                : "Kein Gebäude musste verschoben werden.",
        };
        if (r.Unplaced > 0) d.Add($"{Count(r.Unplaced, "Gebäude fand", "Gebäude fanden")} keinen freien Platz in der Nähe und {(r.Unplaced == 1 ? "steht" : "stehen")} beengt – bitte prüfen.");
        if (r.UnitsMoved + r.PilesMoved > 0) d.Add($"{Count(r.UnitsMoved, "Einheit", "Einheiten")} und {Count(r.PilesMoved, "Haufen", "Haufen")} standen im neuen Grundriss und wurden daneben abgesetzt.");
        if (r.NodesCleared > 0) d.Add($"{Count(r.NodesCleared, "Baum oder Felsen", "Bäume oder Felsen")} im neuen Grundriss {(r.NodesCleared == 1 ? "wurde" : "wurden")} entfernt.");
        string summary = $"{Count(r.Grown, "Gebäude ist", "Gebäude sind")} größer geworden"
            + (r.Moved > 0 ? $", {r.Moved} davon {(r.Moved == 1 ? "steht" : "stehen")} jetzt ein Stück daneben" : "")
            + (r.Unplaced > 0 ? $", {r.Unplaced} bitte prüfen" : "") + ".";
        return new UpgradeNoticeSection(from >= Version039 ? NoticeTitle040 : from >= Version037 ? NoticeTitle039 : NoticeTitle, summary, d, backupFile);
    }

    /// <summary>The notice of this conversion alone as plain text (log, tests).</summary>
    public static string NoticeText(BuildingSizeReport r, string backupFile) => WorldUpgradeNotice.PlainText(new[] { Section(r, backupFile) });

    static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
