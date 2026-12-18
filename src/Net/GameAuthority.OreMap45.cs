using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 (plan43, package Q) ore map: every OreMapRules.ScanSeconds of game time the authority marks the chunks around
// each hero (outside caves) and each worker as explored by their clan (OreExplored) and sends a player the rare ore
// deposits of his clan's explored chunks (OreMapEvent, full list) when that area grew, when he joined or changed clan.
// Iron and coal are not sent: clients draw them from the seed (VeinRules). Not saved yet (explored again after loading).
public sealed partial class GameAuthority
{
    double _oreMapScan;
    /// <summary>What each connected player last got: clan and that clan's explored version.</summary>
    readonly Dictionary<int, (int Team, int Version)> _oreMapSent = new();

    /// <summary>The explored chunks of all clans (authority only).</summary>
    public OreExplored OreExplored { get; } = new();

    /// <summary>The rare ore deposits a clan may see (what its players get).</summary>
    public List<OreSpot> OreSpotsOf(int team) => OreExplored.Visible(Changes.Seed, team);

    /// <summary>Marks the area around (x, z) as explored by a clan (tests; the scan does the same for heroes and workers).</summary>
    public int ExploreOre(int team, double x, double z) => OreExplored.Reveal(team, x, z);

    void TickOreMap45(double dt)
    {
        _oreMapScan -= dt;
        if (_oreMapScan > 0) return;
        _oreMapScan = OreMapRules.ScanSeconds;
        foreach (var (netId, p) in _players)
        {
            if (Caves?.SiteAt(p.X, p.Z) != null) continue; // inside a cave instance: its place is not the surface
            OreExplored.Reveal(TeamOf(netId), p.X, p.Z);
        }
        if (Units != null)
            foreach (var u in Units.All)
                if (u.Kind == UnitRules.Worker && u.Team > 0 && Caves?.SiteAt(u.X, u.Z) == null)
                    OreExplored.Reveal(u.Team, u.X, u.Z);
        foreach (int gone in _oreMapSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _oreMapSent.Remove(gone);
        if (Sink == null) return;
        var lists = new Dictionary<int, List<OreSpot>>();
        foreach (int netId in _players.Keys)
        {
            int team = TeamOf(netId);
            int version = OreExplored.Version(team);
            if (_oreMapSent.TryGetValue(netId, out var sent) && sent == (team, version)) continue;
            _oreMapSent[netId] = (team, version);
            if (!lists.TryGetValue(team, out var spots)) lists[team] = spots = OreSpotsOf(team);
            Sink.Send(netId, new OreMapEvent(spots));
        }
    }
}
