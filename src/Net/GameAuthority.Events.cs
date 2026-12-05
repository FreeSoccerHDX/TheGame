using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Roadmap stage 5: entities in the snapshot, active mods for the join check, and the domain
// events on the game-wide bus (GameEvents.Bus). The rules call the Publish helpers with one line
// each; nothing here changes shared state.
public sealed partial class GameAuthority
{
    /// <summary>Placed entities of the world (the signpost at the spawn); null = none.</summary>
    public EntityStore Entities { get; set; }

    /// <summary>The bus the domain events go to (default: the game-wide one).</summary>
    public EventBus Events { get; set; } = GameEvents.Bus;

    void AddEntitiesAndMods(WorldSnapshot snapshot)
    {
        if (Entities != null) snapshot.Entities.AddRange(Entities.All.OrderBy(e => e.Id).Select(e => e.Clone()));
        snapshot.Mods = ModRegistry.Active.ToList();
        snapshot.AssetPacks = AssetPackRegistry.Active.ToList(); // 0.18 asset packs
    }

    void PublishGained(int netId, List<ItemStack> gained, string source)
    {
        foreach (var g in gained) Events?.Publish(new ItemsGained(netId, g.Item, g.Count, source));
    }

    static int OutputCount(RecipeDef recipe) => recipe.Outputs.Sum(o => o.Count);
}
