using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.45 package Q: the ore map (layer "Erze"). Tour step "oremap45"; multiplayer group "oremap45" (host "o5a", guest
// "o5b" in his own clan; tools/mp_test.ps1).
public partial class Main
{
    bool _oreMap45Done;

    /// <summary>A gold deposit near the hero's side that the clan has not explored yet (null = none found).</summary>
    OreSpot UnexploredGold(int team, double x, double z)
    {
        foreach (var (dx, dz) in new[] { (300.0, 0.0), (0.0, 300.0), (-300.0, 0.0), (0.0, -300.0), (450.0, 450.0) })
        {
            var s = OreMapRules.NearestDeposit(_authority.Changes.Seed, x + dx, z + dz, 4);
            if (s != null && !_authority.OreExplored.IsExplored(team, s.X, s.Z)) return s;
        }
        return null;
    }

    /// <summary>
    /// Tour step "oremap45": the map layer "Erze" shows iron and coal from the start; a gold deposit 300 m away is not on the
    /// client's list until the hero has been there, then it is ("oremap45_map"). Prints "[auto] oremap45: … ok=…".
    /// </summary>
    async Task TourOreMap45(string dir)
    {
        var watch = OreMapWatch45.Find(_hud);
        var map = MapWindow.Find(_hud);
        if (watch == null || map == null || _authority == null || _world?.Player == null)
        {
            GD.Print($"[auto] oremap45: setup (watch {watch != null}, map {map != null}) ok=False");
            return;
        }
        int team = VillageRules.LocalTeam;
        double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
        await WaitFor(() => watch.Received > 0, 5);
        var spot = UnexploredGold(team, hx, hz);
        bool unknownFirst = spot != null && !OreMapWatch45.Known.Contains(spot);
        bool layer = MapLayers.Get(MapLayers.Ore)?.Label == "Erze" && OreMapRules.AlwaysVisible(IronRules.Ore) && OreMapRules.AlwaysVisible(VeinRules.Coal);
        GD.Print(Invariant($"[auto] oremap45: layer '{MapLayers.Get(MapLayers.Ore)?.Label}', {OreMapWatch45.Known.Count} known deposits, gold at {spot?.X:0.0},{spot?.Z:0.0} unknown first {unknownFirst} ok={layer && unknownFirst}"));
        if (spot == null) return;
        bool before = MapWindow.IsLayerOn(MapLayers.Ore);
        try
        {
            _world.TeleportPlayer(spot.X + 4, spot.Z + 4);
            bool known = await WaitFor(() => OreMapWatch45.Known.Contains(spot), 10);
            bool explored = _authority.OreExplored.IsExplored(team, spot.X, spot.Z);
            PressKey(Key.M);
            await Frames(3);
            map.SetLayer(MapLayers.Ore, true);
            map.View.Follow = false;
            map.View.CenterOn(spot.X, spot.Z);
            map.View.ZoomTo(2f);
            await WaitUntil(() => map.Terrain != null && map.Terrain.ReadyCount >= 6 && !map.Terrain.Busy, 20);
            await Wait(0.3);
            await Shot(dir, "oremap45_map");
            GD.Print($"[auto] oremap45: after the visit explored {explored}, on the client's map {known}, {OreMapWatch45.Known.Count} known deposits ok={known && explored}");
        }
        finally
        {
            map.SetLayer(MapLayers.Ore, before);
            if (map.IsOpen) PressKey(Key.M);
            await Frames(3);
            _world.TeleportPlayer(hx, hz);
            await Wait(0.5);
        }
    }

    /// <summary>
    /// MP group "oremap45": the guest founds "Erzsucher". The host's hero visits a gold deposit 300 m away that neither clan
    /// has explored; the host's map gets it. The guest prints every deposit he ever received; mp_test.ps1 checks that the
    /// host's deposit is not among them. Prints "[mp] oremap45: host: …" / "[mp] oremap45: guest: …".
    /// </summary>
    async Task MpOreMap45(string role, IPlayerDirectory dir)
    {
        bool host = role == "o5a";
        var received = new System.Collections.Generic.HashSet<OreSpot>();
        int events = 0;
        void OnEvent(GameEvent e)
        {
            if (e is not OreMapEvent m) return;
            events++;
            foreach (var s in m.Spots ?? new()) received.Add(s);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (host)
            {
                var a = _authority;
                int mine = a.TeamOf(dir.LocalNetId);
                bool clan = await WaitFor(() => !InGame || a.TeamOf(other) != mine, 60);
                int theirs = a.TeamOf(other);
                double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
                var spot = UnexploredGold(mine, hx, hz);
                bool freeForThem = spot != null && !a.OreExplored.IsExplored(theirs, spot.X, spot.Z);
                if (spot != null) _world.TeleportPlayer(spot.X + 4, spot.Z + 4);
                bool own = spot != null && await WaitFor(() => OreMapWatch45.Known.Contains(spot), 15);
                bool notTheirs = spot != null && !a.OreSpotsOf(theirs).Contains(spot);
                GD.Print(Invariant($"[mp] oremap45: host: guest clan {clan} ({theirs}), gold at {spot?.X:0.0},{spot?.Z:0.0} unexplored by them {freeForThem}, on my map {own}, not in their list {notTheirs} ok={clan && freeForThem && own && notTheirs}"));
                await Wait(50); // the guest keeps listening meanwhile (he prints after 40 s)
                if (spot != null) _world.TeleportPlayer(hx, hz);
            }
            else
            {
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Erzsucher"));
                bool clan = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 30);
                await Wait(40); // the host explores meanwhile
                string list = string.Join(";", received.Select(s => Invariant($"{s.X:0.0},{s.Z:0.0}")));
                GD.Print($"[mp] oremap45: guest: own clan {clan}, {events} ore map events, spots={list} ok={clan && events > 0}");
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] oremap45: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _oreMap45Done = true;
        }
    }
}
