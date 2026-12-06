using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.34 cave minimap: the authority reveals the cells each hero sees in a cave (CaveMapRules.Reveal, every
// CaveMapRules.ScanSeconds), keeps them per stable player id and cave (CaveStates.Maps, saved in entities/caves.json)
// and sends them to that player only (CaveMapEvent) when they grew, when the hero enters a cave or (re)connects inside one.
// Others never get someone else's map.
public sealed partial class GameAuthority
{
    double _caveMapScan;
    /// <summary>What each connected player last got: cave and explored cells.</summary>
    readonly Dictionary<int, (int Cave, int Cells)> _caveMapSent = new();

    /// <summary>The explored cells of a player's cave (null = never entered; tests, logs).</summary>
    public byte[] CaveMapOf(int netId, int cave) => CaveStates?.Maps.Get(HeroKey(netId), cave);

    void TickCaveMaps(double dt)
    {
        _caveMapScan -= dt;
        if (_caveMapScan > 0 || Caves == null || CaveStates == null) return;
        _caveMapScan = CaveMapRules.ScanSeconds;
        foreach (var gone in _caveMapSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _caveMapSent.Remove(gone);
        foreach (var (netId, p) in _players)
        {
            var site = Caves.SiteAt(p.X, p.Z);
            if (site == null)
            {
                _caveMapSent.Remove(netId);
                continue;
            }
            var bits = CaveStates.Maps.Of(HeroKey(netId), site.Id, site.Layout);
            var (cx, cz) = site.CellOf(p.X, p.Z);
            int added = CaveMapRules.Reveal(site.Layout, bits, cx, cz);
            if (added == 0 && _caveMapSent.TryGetValue(netId, out var sent) && sent.Cave == site.Id) continue;
            int cells = CaveMapRules.Count(bits);
            _caveMapSent[netId] = (site.Id, cells);
            Sink?.Send(netId, new CaveMapEvent(site.Id, CaveMapRules.Encode(bits)));
        }
    }
}
