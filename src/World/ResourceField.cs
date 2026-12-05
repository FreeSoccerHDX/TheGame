using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>A natural resource node (tree or rock) as placed by the decoration rules, with its game data.</summary>
public sealed class ResourceNode
{
    public ResourceId Id;
    public ResourceDef Def;
    /// <summary>World position of the trunk / rock centre on the ground.</summary>
    public double X, Z;
    /// <summary>Terrain height at the node.</summary>
    public float Ground;
    /// <summary>Decoration scale (trees 0.7–1.3, rocks 0.35–2.65).</summary>
    public float Scale;
    public int MaxUnits;
    public float RegenPerHour;
    /// <summary>Collision radius; 0 = not an obstacle (small rocks).</summary>
    public float BlockRadius;
    /// <summary>Vertical cylinder used for mouse picking.</summary>
    public float PickRadius, PickHeight;
    /// <summary>Valid when Id.Kind == Tree.</summary>
    public TreeSpot Tree;
    /// <summary>Valid when Id.Kind == Rock.</summary>
    public RockSpot Rock;

    public bool IsTree => Id.Kind == ResourceKind.Tree;

    /// <summary>Radius used for the gathering reach: trunk for trees, body for rocks.</summary>
    public float ReachRadius => IsTree ? Tree.TrunkRadius : Mathf.Max(0.3f, Scale * 1.05f);
}

/// <summary>
/// Resource nodes around a position, resolved from the deterministic decoration rules and
/// the world changes (depleted nodes are gone). Cached per grid cell. Main thread only.
/// </summary>
public sealed class ResourceField
{
    /// <summary>Rocks smaller than this scale can be stepped over (same rule as the obstacle field).</summary>
    public const float MinBlockingRockScale = 0.5f;
    /// <summary>Most cached nodes (then the cache starts over); the authority's field keeps more (0.12: workers all over the map).</summary>
    public int CacheLimit { get; init; } = 16384;
    /// <summary>Cache size for the authority's own field (GameAuthority node lookup).</summary>
    public const int AuthorityCacheLimit = 1 << 19;

    readonly WorldGenerator _gen;
    readonly WorldChanges _changes;
    readonly Dictionary<ResourceId, ResourceNode> _cache = new();
    readonly float[] _weights = new float[WorldGenerator.MaterialCount];
    readonly HashSet<ResourceId> _seen = new();
    readonly List<ResourceNode> _candidates = new();

    public ResourceField(WorldGenerator gen, WorldChanges changes)
    {
        _gen = gen;
        _changes = changes;
        if (_changes != null) _changes.Changed += id => _cache.Remove(id); // 0.13: a planted tree changes the node of its cell
    }

    /// <summary>Node of a grid cell, or null if the cell holds none. Ignores depletion.</summary>
    public ResourceNode Get(ResourceId id)
    {
        if (_cache.TryGetValue(id, out var hit)) return hit;
        if (_cache.Count >= CacheLimit) _cache.Clear();
        var node = Build(id);
        _cache[id] = node;
        return node;
    }

    /// <summary>True if the node exists and is not depleted.</summary>
    public bool IsPresent(ResourceId id) => Get(id) != null && !_changes.IsDepleted(id);

    /// <summary>Units left now (with regeneration).</summary>
    public double UnitsLeft(ResourceNode node) => _changes.UnitsLeft(node.Id, node.MaxUnits, node.RegenPerHour);

    /// <summary>Present nodes whose centre lies within radius of (x, z).</summary>
    public List<ResourceNode> Near(double x, double z, double radius)
    {
        var list = new List<ResourceNode>();
        foreach (var kind in Kinds)
        {
            int grid = kind == ResourceKind.Tree ? ResourceId.TreeGrid : ResourceId.RockGrid;
            long x0 = (long)Math.Floor((x - radius) / grid), x1 = (long)Math.Floor((x + radius) / grid);
            long z0 = (long)Math.Floor((z - radius) / grid), z1 = (long)Math.Floor((z + radius) / grid);
            for (long gz = z0; gz <= z1; gz++)
            for (long gx = x0; gx <= x1; gx++)
            {
                var id = new ResourceId(kind, gx, gz);
                var node = Get(id);
                if (node == null || _changes.IsDepleted(id)) continue;
                double dx = node.X - x, dz = node.Z - z;
                if (dx * dx + dz * dz <= radius * radius) list.Add(node);
            }
        }
        return list;
    }

    /// <summary>Closest present node hit by a ray (world coordinates), or null.</summary>
    /// <remarks>
    /// Walks the ray in 1 m steps and tests the nodes of the grid cells around every sample, so
    /// keep the ray short (the caller starts it a few metres above the ground hit). Trees are a
    /// trunk cylinder plus a crown cylinder, so open ground between crowns stays clickable.
    /// </remarks>
    public ResourceNode Pick(double ox, double oy, double oz, Vector3 dir, double maxDistance)
    {
        _seen.Clear();
        _candidates.Clear();
        int steps = Math.Max(1, (int)Math.Ceiling(maxDistance));
        for (int i = 0; i <= steps; i++)
        {
            double t = Math.Min(i, maxDistance);
            double px = ox + dir.X * t, pz = oz + dir.Z * t;
            foreach (var kind in Kinds)
            {
                int grid = kind == ResourceKind.Tree ? ResourceId.TreeGrid : ResourceId.RockGrid;
                long cx = (long)Math.Floor(px / grid), cz = (long)Math.Floor(pz / grid);
                for (long gz = cz - 1; gz <= cz + 1; gz++)
                for (long gx = cx - 1; gx <= cx + 1; gx++)
                {
                    var id = new ResourceId(kind, gx, gz);
                    if (!_seen.Add(id)) continue;
                    var node = Get(id);
                    if (node != null && !_changes.IsDepleted(id)) _candidates.Add(node);
                }
            }
        }

        // A rock under a crown would never be clickable otherwise (and the crown near the player
        // is faded out): when the first hit is a crown, a rock further along the ray wins.
        ResourceNode best = null, bestRock = null;
        double bestT = maxDistance + 1e-3, bestRockT = bestT;
        bool bestIsCrown = false;
        foreach (var node in _candidates)
        {
            double t = Intersect(node, ox, oy, oz, dir, out bool crown);
            if (t < 0) continue;
            if (t < bestT)
            {
                bestT = t;
                best = node;
                bestIsCrown = crown;
            }
            if (!node.IsTree && t < bestRockT)
            {
                bestRockT = t;
                bestRock = node;
            }
        }
        return bestIsCrown && bestRock != null ? bestRock : best;
    }

    static readonly ResourceKind[] Kinds = { ResourceKind.Tree, ResourceKind.Rock };

    /// <summary>Entry distance of the ray into the node, or -1. <paramref name="crown"/>: the hit is a tree crown.</summary>
    static double Intersect(ResourceNode node, double ox, double oy, double oz, Vector3 dir, out bool crown)
    {
        crown = false;
        if (!node.IsTree)
            return Cylinder(node.X, node.Z, node.PickRadius, node.Ground - 0.2, node.Ground + node.PickHeight, ox, oy, oz, dir);

        var tree = node.Tree;
        double crownBase = node.Ground + 2.0 * tree.Scale * tree.Stretch;
        double trunkT = Cylinder(node.X, node.Z, Math.Max(0.35, tree.TrunkRadius * 1.5), node.Ground - 0.2, crownBase + 0.2, ox, oy, oz, dir);
        double crownT = Cylinder(node.X, node.Z, node.PickRadius, crownBase, node.Ground + node.PickHeight, ox, oy, oz, dir);
        crown = crownT >= 0 && (trunkT < 0 || crownT < trunkT);
        return crown ? crownT : trunkT;
    }

    /// <summary>Entry distance of a ray into a vertical cylinder, or -1.</summary>
    static double Cylinder(double cx, double cz, double r, double y0, double y1, double ox, double oy, double oz, Vector3 d)
    {
        double best = -1;
        double rx = ox - cx, rz = oz - cz;
        double a = d.X * d.X + d.Z * d.Z;
        if (a > 1e-9)
        {
            double b = 2 * (rx * d.X + rz * d.Z);
            double c = rx * rx + rz * rz - r * r;
            double disc = b * b - 4 * a * c;
            if (disc >= 0)
            {
                double s = Math.Sqrt(disc);
                for (int k = 0; k < 2; k++)
                {
                    double t = (-b + (k == 0 ? -s : s)) / (2 * a);
                    if (t < 0) continue;
                    double y = oy + d.Y * t;
                    if (y >= y0 && y <= y1)
                    {
                        best = t;
                        break;
                    }
                }
            }
        }
        // Caps (the ray usually comes from above).
        if (Math.Abs(d.Y) > 1e-9)
        {
            for (int k = 0; k < 2; k++)
            {
                double t = ((k == 0 ? y1 : y0) - oy) / d.Y;
                if (t < 0) continue;
                double px = rx + d.X * t, pz = rz + d.Z * t;
                if (px * px + pz * pz <= r * r && (best < 0 || t < best)) best = t;
            }
        }
        return best;
    }

    ResourceNode Build(ResourceId id)
    {
        if (id.Kind == ResourceKind.Tree)
        {
            if (!PlantedTrees.TryTree(_gen, _changes, id.GX, id.GZ, _weights, out var tree)) return null; // 0.13: planted trees
            var def = ResourceDatabase.Get(tree.Conifer ? ResourceDatabase.ConiferTree : ResourceDatabase.BroadleafTree);
            if (def == null) return null;
            return new ResourceNode
            {
                Id = id,
                Def = def,
                X = tree.X,
                Z = tree.Z,
                Ground = tree.Ground,
                Scale = tree.Scale,
                MaxUnits = ResourceRules.MaxUnits(def, tree.Scale),
                RegenPerHour = ResourceRules.RegenPerHour(_changes.Seed, id, def, _changes.RegenMultiplier),
                BlockRadius = tree.TrunkRadius + 0.04f,
                PickRadius = (tree.Conifer ? 1.6f : 1.75f) * tree.Scale,
                PickHeight = (tree.Conifer ? 6.6f : 5.9f) * tree.Scale * tree.Stretch,
                Tree = tree,
            };
        }
        else
        {
            if (!DecorRules.TryRock(_gen, id.GX, id.GZ, _weights, out var rock)) return null;
            var def = ResourceDatabase.Get(ResourceDatabase.Rock);
            if (def == null) return null;
            return new ResourceNode
            {
                Id = id,
                Def = def,
                X = rock.X,
                Z = rock.Z,
                Ground = rock.Ground,
                Scale = rock.Scale,
                MaxUnits = ResourceRules.MaxUnits(def, rock.Scale),
                RegenPerHour = ResourceRules.RegenPerHour(_changes.Seed, id, def, _changes.RegenMultiplier),
                BlockRadius = rock.Scale >= MinBlockingRockScale ? rock.Scale * 1.05f : 0f,
                PickRadius = Mathf.Max(0.45f, rock.Scale * 1.25f),
                PickHeight = Mathf.Max(0.4f, rock.Scale * 0.6f),
                Rock = rock,
            };
        }
    }
}
