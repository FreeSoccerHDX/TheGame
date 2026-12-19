using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.45 ore map, authority side (single player, host, dedicated server): the saved explored chunks and the ground rule of
// the rare deposits (dry, reachable; on the generated ground without player edits, so a deposit never moves).
public partial class Main
{
    void InitOreMap45(GameAuthority authority, WorldSession session, WorldGenerator gen)
    {
        session.OreExplored ??= new OreExplored();
        authority.OreExplored = session.OreExplored;
        session.OreDug ??= new OreDug(); // 0.46: what was dug out (entities/oredug.json)
        authority.OreDug = session.OreDug;
        authority.OreGround = gen == null ? null : (x, z) => !gen.InCave(x, z) && !gen.AtCaveMouth(x, z) && !gen.InSettlement(x, z) && OreMapRules.GoodGround(gen.BaseHeight, x, z);
    }
}
