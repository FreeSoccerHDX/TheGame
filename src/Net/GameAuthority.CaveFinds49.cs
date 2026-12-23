using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 (exploring 4) finding caves: once a second of game time every hero (outside caves), worker and soldier looks for cave
// mouths nearby (CaveFindDef) and his clan knows what he found from then on (CaveStates.Finds, saved with the caves). While
// caves are left the clan's map also has a hint, the nearest unfound one ("?"); it stays the same until it is found. Each
// player gets the list of his own clan (CaveFindsEvent) when he joins, changes clan, or it changed.
public sealed partial class GameAuthority
{
    double _caveFindScan;
    readonly Dictionary<int, (int Team, int Version)> _caveFindsSent = new();

    /// <summary>A clan found a cave (clan, cave; logs, tests).</summary>
    public event Action<int, int> CaveFound;

    /// <summary>The clan knows the cave from now on; false if it did before.</summary>
    public bool FindCave(int team, int cave)
    {
        if (team <= 0 || Caves?.Get(cave) is not { HasEntrance: true } || !CaveStates.Finds.Add(team, cave)) return false;
        CaveFound?.Invoke(team, cave);
        return true;
    }

    void TickCaveFinds49(double dt)
    {
        _caveFindScan -= dt;
        if (_caveFindScan > 0 || Caves == null || CaveStates == null) return;
        _caveFindScan = CaveFindRules.ScanSeconds;
        var open = Caves.Open.ToList();
        var finds = CaveStates.Finds;
        if (!finds.Ready) CaveFindRules.TakeOver(finds, open, CaveStates, OreExplored, Teams.Data.Teams.Select(t => t.Id).Concat(_players.Keys.Select(id => TeamOf(id))).Where(t => t > 0));
        var def = CaveDatabase.Data.Find;
        foreach (var (netId, p) in _players)
            if (Caves.SiteAt(p.X, p.Z) is not { } inside) LookForCaves(open, TeamOf(netId), p.X, p.Z, def.HeroRadius);
            else FindCave(TeamOf(netId), inside.Id);
        if (Units != null)
            foreach (var u in Units.All)
                if (u.Team > 0 && (u.Kind == UnitRules.Worker || MilitaryRules.IsSoldier(u))) LookForCaves(open, u.Team, u.X, u.Z, def.CrewRadius);
        foreach (var (netId, p) in _players) HintCave(open, TeamOf(netId), p);
        SendCaveFinds49();
    }

    void LookForCaves(List<CaveSite> open, int team, double x, double z, double radius)
    {
        foreach (var s in open)
        {
            double dx = s.EntranceX - x, dz = s.EntranceZ - z;
            if (dx * dx + dz * dz <= radius * radius) FindCave(team, s.Id);
        }
    }

    /// <summary>The clan's "?": nearest to its town centre (to the hero before it has one); kept until that cave is found.</summary>
    void HintCave(List<CaveSite> open, int team, Player p)
    {
        var finds = CaveStates.Finds;
        if (team <= 0 || finds.Hint(team) >= 0) return;
        if (finds.Found(team).Count >= open.Count) return;
        var tc = NearestTownCentre(team, p.X, p.Z);
        if (tc == null && InCaveSpace(p.X, p.Z)) return; // its place is not the surface
        var (x, z) = tc?.GetFootprint() is { } f ? (f.CenterX, f.CenterZ) : (p.X, p.Z);
        finds.SetHint(team, CaveFindRules.NextHint(open, id => finds.Has(team, id), x, z));
    }

    void SendCaveFinds49()
    {
        foreach (int gone in _caveFindsSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _caveFindsSent.Remove(gone);
        if (Sink == null) return;
        var finds = CaveStates.Finds;
        foreach (int netId in _players.Keys)
        {
            int team = TeamOf(netId), version = finds.Version(team);
            bool known = _caveFindsSent.TryGetValue(netId, out var sent);
            if (known && sent == (team, version)) continue;
            _caveFindsSent[netId] = (team, version);
            Sink.Send(netId, new CaveFindsEvent(!known || sent.Team != team, finds.Found(team).ToList(), finds.Hint(team)));
        }
    }

    /// <summary>
    /// The event "revealCave": the clan learns of a cave it did not know, and a rumour of treasure lies on it: its chest is
    /// filled like that of a cave one level harder, with a crystal for certain (CaveRules.RumourLoot). Null = no caves.
    /// </summary>
    CaveSite RevealCave49(int team, double cx, double cz)
    {
        if (Caves == null || CaveStates == null) return null;
        var site = CaveFindRules.Rumour(Caves.Open, id => CaveStates.Finds.Has(team, id), CaveStates, cx, cz);
        if (site == null) return null;
        FindCave(team, site.Id);
        var s = CaveStates.Of(site.Id);
        if (!s.Rumour)
        {
            s.Rumour = true;
            PublishCave(s);
        }
        return site;
    }
}
