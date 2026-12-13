using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

// 0.40 (agent W) the water side of the build mode: the harbour's shore rule (the same WaterRules.ShoreProblem the authority
// checks) on a depth map of the client's own terrain, and the turn towards the water: a harbour that looks at the land
// turns by itself to the side it can stand on, so the player only has to point at the shore.
public partial class BuildMenu
{
    WaterMap _water;
    object _waterOf;
    long _waterBuildings = -1;
    readonly Dictionary<(int X, int Z, int R), (string Problem, int Hint)> _shoreKnown = new();
    int _pierWidth = 2;

    /// <summary>Why the selected shore building cannot stand here, or null (also for every other building).</summary>
    string ShoreProblemOf(BuildingDef def, Footprint f, int rotation) => HarbourRules.IsHarbour(def) ? Shore(f, rotation).Problem : null;

    (string Problem, int Hint) Shore(Footprint f, int rotation)
    {
        var gen = _world?.Generator;
        if (gen == null) return (null, -1);
        if (_water == null || !ReferenceEquals(_waterOf, gen))
        {
            _waterOf = gen;
            _water = new WaterMap((x, z) => gen.Height(x, z), (x, z) => gen.Caves?.InCave(x, z) == true);
            _shoreKnown.Clear();
        }
        long version = _session?.Buildings?.Version ?? 0;
        if (version != _waterBuildings)
        {
            _waterBuildings = version;
            _shoreKnown.Clear();
            var list = new List<Footprint>();
            if (_session?.Buildings != null)
                foreach (var b in _session.Buildings.All)
                    if (BuildingDatabase.Get(b.Def) is { } d && (Net.PowerRules.NeedsWater(d) || PierRules.IsPier(d))) list.Add(b.GetFootprint(d));
            _water.SetObstacles(list);
        }
        var key = (f.X0, f.Z0, rotation);
        if (_shoreKnown.TryGetValue(key, out var known)) return known;
        if (_shoreKnown.Count > 400) _shoreKnown.Clear();
        string problem = WaterRules.ShoreProblem(f, rotation, _water, ShoreNeeds.Harbour, out _, out int hint);
        return _shoreKnown[key] = (problem, hint);
    }

    /// <summary>Preview at (wx, wz): turns a harbour to the water when its present side does not work but another one does.</summary>
    void TurnToWater(double wx, double wz)
    {
        if (!HarbourRules.IsHarbour(_selected)) return;
        (string Problem, int Hint) At(int rotation)
        {
            var (x, z) = Footprint.OriginFor(_selected, rotation, wx, wz);
            return Shore(Footprint.Of(_selected, x, z, rotation), rotation);
        }
        var now = At(_rotation);
        if (now.Problem == null || now.Hint < 0) return;
        if (At(now.Hint).Problem == null) _rotation = now.Hint;
    }
}
