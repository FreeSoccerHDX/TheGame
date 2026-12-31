using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 multiplayer group "caves49" (host "j9a", guest "j9b", own clans): each clan finds its own caves. The guest finds one:
// his map shows it, the host's does not; the save keeps it.
public partial class Main
{
    bool _caves49Done;

    async Task MpCaves49(string role, IPlayerDirectory dir)
    {
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            if (role == "j9a") await MpCaves49Host(dir.Players.First(pl => pl.NetId != dir.LocalNetId).NetId);
            else await MpCaves49Guest();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] caves49: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            _caves49Done = true;
        }
    }

    /// <summary>The cave farthest from the world's start: the same in both games, and nobody was near it.</summary>
    CaveSite FarCave49()
    {
        var (x, z) = _world.Generator.FindSpawn();
        return _world.Generator.Caves.Open.OrderByDescending(s => Dist(s.EntranceX, s.EntranceZ, x, z)).First();
    }

    async Task MpCaves49Host(int guest)
    {
        var a = _authority;
        a.EnemyMode = EnemyMode.Off;
        await WaitFor(() => !InGame || a.TeamOf(guest) != a.TeamOf(NetConst.HostNetId), 90);
        int team = a.TeamOf(guest), mine = a.TeamOf(NetConst.HostNetId);
        var finds = a.CaveStates.Finds;
        var site = FarCave49();
        bool found = await WaitFor(() => !InGame || finds.Has(team, site.Id), 60);
        await Wait(3);
        bool secret = !finds.Has(mine, site.Id) && !_session.CavesKnown.Has(site.Id) && _session.CavesKnown.Received > 0;
        GD.Print($"[mp] caves49: host: the guest's clan found cave {site.Id} {found}, his own does not know it {secret} ok={team != mine && found && secret}");
        // The save: written and read back.
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gw_caves49_" + Guid.NewGuid().ToString("N")[..8]);
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            a.CaveStates.Save(folder);
            var back = new CaveStore();
            back.Load(folder);
            GD.Print($"[mp] caves49: host: saved finds read back ok={back.Finds.Ready && back.Finds.Has(team, site.Id) && !back.Finds.Has(mine, site.Id)}");
        }
        finally
        {
            System.IO.Directory.Delete(folder, true);
        }
        // 0.53: the guest's soldiers are in the cave: they are done at once.
        var raids = a.CaveStates.Raids;
        bool inside = await WaitFor(() => !InGame || raids.Raids.Any(r => r.Team == team && r.Phase == CaveRaidPhase.Inside), 60);
        await Wait(2);
        bool hidden = _session.CaveRaids.Raids.Count == 0;
        if (raids.Raids.FirstOrDefault() is { } raid) raid.Left = 0.1;
        bool seen = await WaitFor(() => !InGame || _session.CaveRaids.Chests.Any(c => c.Team == team), 20);
        GD.Print($"[mp] caves49: host: the guest's squad is in the cave {inside}, not told to the host {hidden}, its chest is seen {seen} ok={inside && hidden && seen}");
        // The town may be kilometres away from this cave: the way home ends here (the core tests walk it).
        if (raids.Raids.FirstOrDefault() is { Phase: CaveRaidPhase.Home } home && raids.Chest(home.Chest) is { Carrier: not 0 } load)
        {
            GD.Print($"[mp] caves49: way home of {Dist(load.X, load.Z, home.GoalX, home.GoalZ):0} m shortened");
            (home.GoalX, home.GoalZ) = (load.X, load.Z);
        }
        await WaitFor(() => !InGame || dir49Left(), 60);

        bool dir49Left() => (_server?.Players.Count ?? 0) < 2;
    }

    /// <summary>0.53: chance, squad, chest and opening it over the network.</summary>
    async Task MpRaid53Guest(CaveSite site)
    {
        CaveRaidOddsEvent odds = null;
        int things = 0;
        void Hear(GameEvent e)
        {
            odds = e as CaveRaidOddsEvent ?? odds;
            if (e is ItemsGainedEvent) things++;
        }
        _session.Actions.EventReceived += Hear;
        try
        {
            var (x, z) = site.OutsidePos;
            var (fx, fz) = site.FrontDir;
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Warrior, x + fx * 3, z + fz * 3, 5));
            List<long> Own() => _session.Units.All.Where(u => u.Team == VillageRules.LocalTeam && MilitaryRules.IsSoldier(u)).Select(u => u.Id).ToList();
            await WaitFor(() => !InGame || Own().Count == 5, 20);
            _session.Actions.Send(new CaveRaidCommand("odds", site.Id, Own()));
            bool told = await WaitFor(() => !InGame || odds != null, 10);
            _session.Actions.Send(new CaveRaidCommand("start", site.Id, Own()));
            bool inside = await WaitFor(() => !InGame || Own().Count == 0 && _session.CaveRaids.Raids.Any(r => r.Phase == CaveRaidPhase.Inside && r.Count == 5), 60);
            bool chest = await WaitFor(() => !InGame || _session.CaveRaids.Chests.Any(c => c.Carrier == 0), 60);
            var c = _session.CaveRaids.Chests.FirstOrDefault();
            things = 0;
            _session.Actions.Send(new CaveRaidCommand("open", Chest: c?.Id ?? 0));
            bool open = await WaitFor(() => !InGame || _session.CaveRaids.Chests.Count == 0 && things > 0, 15);
            GD.Print($"[mp] caves49: guest: chance {odds?.Chance:0.00} for {odds?.Count} {told}, squad inside {inside}, back {Own().Count}, chest {chest}, opened {open} ok={told && odds?.Count == 5 && inside && Own().Count == 5 && chest && open}");
        }
        finally
        {
            _session.Actions.EventReceived -= Hear;
        }
    }

    async Task MpCaves49Guest()
    {
        var known = _session.CavesKnown;
        int lists = known.Received, team0 = VillageRules.LocalTeam;
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Höhlensucher"));
        await WaitFor(() => !InGame || VillageRules.LocalTeam != team0, 20);
        bool list = await WaitFor(() => !InGame || known.Received > lists && known.Hint >= 0, 20);
        var site = FarCave49();
        bool before = known.Has(site.Id);
        GD.Print($"[mp] caves49: guest: own clan {VillageRules.LocalTeam != team0}, list received {list}, hint {known.Hint} ok={VillageRules.LocalTeam != team0 && list}");
        _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
        bool found = await WaitFor(() => !InGame || known.Has(site.Id), 30);
        bool told = await WaitFor(() => _hud.Feed.LastMessage.Contains(site.Name), 5);
        GD.Print($"[mp] caves49: guest: cave {site.Id} unknown before {!before}, found {found}, feed '{_hud.Feed.LastMessage}' ok={!before && found && told}");
        await MpRaid53Guest(site);
        await Wait(4);
    }
}
