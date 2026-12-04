using System;
using System.Collections.Generic;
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

    /// <summary>Every generated node (depleted ones too) whose circle (position, reach radius) reaches within <paramref name="radius"/> of (x, z).</summary>
    public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius)
    {
        if (_field == null) yield break;
        foreach (var kind in new[] { ResourceKind.Tree, ResourceKind.Rock })
        {
            int grid = kind == ResourceKind.Tree ? ResourceId.TreeGrid : ResourceId.RockGrid;
            // Nodes lie inside their grid cell; a margin of 3 m covers the largest reach radius.
            double r = radius + 3.0;
            long x0 = (long)Math.Floor((x - r) / grid), x1 = (long)Math.Floor((x + r) / grid);
            long z0 = (long)Math.Floor((z - r) / grid), z1 = (long)Math.Floor((z + r) / grid);
            for (long gz = z0; gz <= z1; gz++)
            for (long gx = x0; gx <= x1; gx++)
            {
                var id = new ResourceId(kind, gx, gz);
                if (!TryGet(id, out var facts)) continue;
                double dx = facts.X - x, dz = facts.Z - z, reach = radius + facts.ReachRadius;
                if (dx * dx + dz * dz <= reach * reach) yield return (id, facts);
            }
        }
    }
}
