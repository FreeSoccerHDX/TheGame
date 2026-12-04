using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// INodeLookup over a <see cref="ResourceField"/> (the deterministic decoration rules of the
/// world generator). Depleted nodes are still found: the authority checks depletion itself.
/// The field should be the authority's own instance (Main thread only, like the field).
/// </summary>
public sealed class ResourceFieldLookup : INodeLookup
{
    readonly ResourceField _field;

    public ResourceFieldLookup(ResourceField field) => _field = field;

    public bool TryGet(ResourceId id, out NodeFacts facts)
    {
        var node = _field?.Get(id);
        // Same numbers the player's own reach test uses (PlayerCharacter.InReach): trunk radius
        // for trees, body radius for rocks; Ground = terrain height at the node.
        facts = node == null
            ? default
            : new NodeFacts(node.Def, node.X, node.Z, node.Ground, node.MaxUnits, node.RegenPerHour, node.ReachRadius);
        return node != null && node.Def != null;
    }
}
