using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.40 (user): the stone wall no longer exists twice. "Steinmauer" (building.stone_wall) is walkable on top and has the
// price, health and look of the former "Steinmauer mit Wehrgang" (building.wall_walk), whose id is only an alias now
// (BuildingDef.ReplacedBy). Worlds saved before are converted once when their owner loads them. Godot-free.

/// <summary>0.40: the one-time change of the two old stone walls into the one of today.</summary>
public static class StoneWallRules
{
    /// <summary>metadata.json "stoneWalls" of a converted (or new) world.</summary>
    public const int Version = 40;

    /// <summary>What a Steinmauer cost before 0.40 (such segments carry Building.OldPrice and give exactly this back).</summary>
    public static readonly IReadOnlyDictionary<string, int> OldCost = new Dictionary<string, int>(StringComparer.Ordinal)
        { ["item.stone"] = 4, ["item.planks"] = 1 };

    /// <summary>Building time of a Steinmauer before 0.40 (seconds of work; sites keep their share).</summary>
    public const float OldSeconds = 8f;

    /// <summary>Segments changed: former thin walls, former wall walks.</summary>
    public readonly record struct Report(int Walls, int Walks);

    /// <summary>
    /// Converts the walls of a store (authority side, before anything is shown or sent). <paramref name="version"/> = the
    /// world's "stoneWalls" so far: below <see cref="Version"/> the thin walls keep the damage taken (so their health grows
    /// with the new maximum and never shrinks), their building progress and the material they were paid with. Buildings of a
    /// retired type become the type that replaced it, always (a world may come from a mod or an older game again).
    /// </summary>
    public static Report Convert(BuildingStore store, int version)
    {
        int walls = 0, walks = 0;
        if (store == null) return default;
        foreach (var b in store.All.ToList())
        {
            var def = BuildingDatabase.Get(b.Def);
            if (def == null) continue;
            if (version < Version && b.Def == DefenseRules.StoneWall)
            {
                b.OldPrice = true;
                if (b.Construction is { } done) b.Construction = done * (VillageRules.BuildSeconds(def) / OldSeconds);
                walls++;
            }
            else if (BuildingDatabase.Resolve(b.Def) is { } to && to != def)
            {
                float was = VillageRules.BuildSeconds(def), now = VillageRules.BuildSeconds(to);
                if (b.Construction is { } done && was > 0f) b.Construction = done * (now / was);
                b.Def = to.Id;
                walks++;
            }
            else continue;
            store.Upsert(b);
        }
        return new Report(walls, walks);
    }
}
