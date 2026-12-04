using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Game state of a loaded world besides the terrain: resource changes, item piles and the
/// local player's inventory. Created by the game flow (Main) from a save and handed to the
/// <see cref="WorldView"/>; saved back by Main.
/// </summary>
public sealed class WorldSession
{
    public WorldChanges Changes { get; }
    public PileStore Piles { get; }
    public Inventory Inventory { get; }

    public WorldSession(WorldChanges changes, PileStore piles, Inventory inventory)
    {
        Changes = changes;
        Piles = piles;
        Inventory = inventory;
    }
}
