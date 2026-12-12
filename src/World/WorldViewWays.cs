using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37 "Wege und Ebenen" on the client: wall walk decks, stairs and paths of the session's buildings (heights of units
// standing on them, the hero's speed on paths). The same rules as the authority's index (GameAuthority.Ways.cs).
public partial class WorldView
{
    readonly WayIndex _ways = new();
    System.Func<double, double, float> _waysGround;
    WorldGenerator _waysGen;

    /// <summary>The ways of the session's buildings (refreshed on access when the store changed).</summary>
    public WayIndex Ways
    {
        get
        {
            if (Generator is { } gen)
            {
                if (!ReferenceEquals(gen, _waysGen))
                {
                    _waysGen = gen;
                    _waysGround = (x, z) => gen.Height(x, z);
                }
                _ways.Refresh(Session?.Buildings, _waysGround, gen.Edits?.Revision ?? 0); // 0.38: no wall clock
            }
            return _ways;
        }
    }
}
