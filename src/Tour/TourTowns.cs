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

// Destroyed buildings and faction towns: tour steps "ruins" and "towns" and the multiplayer step MpTowns (roles "twa"
// and "twb", group towns in tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "ruins": enemies damage a house (smoke and flames) and burn it down: a ruin stays, its window offers
    /// rebuilding for half the price and clearing; rebuilt it is a building site, a second one is cleared.
    /// Prints "[auto] ruins: … ok=…".
    /// </summary>
    async Task TourRuins(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var p = _world?.Player;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || _authority == null || tc == null || _ruinView == null)
        {
            GD.Print("[auto] ruins: setup ok=False (no player, authority, view or town centre)");
            return;
        }
        var def = BuildingDatabase.Get(VillageRules.House);
        var tf = tc.GetFootprint();
        var made = new List<long>();
        var window = RuinWindow.Find(_hud);
        try
        {
            (int X, int Z)? Ground()
            {
                for (int r = 10; r <= 60; r += 3)
                for (int i = 0; i < 24; i++)
                {
                    double a = i * Math.Tau / 24;
                    int x = (int)(tf.CenterX + Math.Cos(a) * r), z = (int)(tf.CenterZ + Math.Sin(a) * r);
                    if (GameAuthority.PlacementProblem(def, x, z, 0, _authority.GroundAt, _authority.Nodes, _session.Changes, _session.Buildings) == null) return (x, z);
                }
                return null;
            }
            Building Put()
            {
                if (Ground() is not { } at) return null;
                var before = _session.Buildings.All.Select(b => b.Id).ToHashSet();
                _authority.Handle(me, new DebugTroopsCommand("building", def.Id, at.X, at.Z));
                var b = _session.Buildings.All.FirstOrDefault(b => !before.Contains(b.Id));
                if (b != null) made.Add(b.Id);
                return b;
            }
            var house = Put();
            var second = Put();
            if (house == null || second == null)
            {
                GD.Print("[auto] ruins: setup ok=False (no ground for two houses)");
                return;
            }
            var f = house.GetFootprint();
            _world.TeleportPlayer(f.CenterX + 1, f.Z1 + 4);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(18f, 45f);
            _world.Rig.SnapToTarget();
            float max = DefenseRules.MaxHealth(house);
            _authority.Handle(me, new DebugDamageBuildingCommand(house.Id, max * 0.8f));
            bool fire = await WaitFor(() => _ruinView.DamageFires > 0, 4);
            await Wait(1.5);
            await Shot(dir, "ruins_burning");
            _authority.Handle(me, new DebugDamageBuildingCommand(house.Id, max));
            _authority.Handle(me, new DebugDamageBuildingCommand(second.Id, max * 2));
            bool fell = _session.Buildings.Get(house.Id) == null && _session.Buildings.Ruins.All.Count(r => r.Of.X == house.X && r.Of.Z == house.Z) == 1;
            bool shown = await WaitFor(() => _ruinView.ShownCount >= 2 && _ruinView.BurningCount >= 1, 4);
            await Wait(1.5);
            await Shot(dir, "ruins_ruin");
            GD.Print($"[auto] ruins: house at 20 % burns {fire}, destroyed leaves a ruin {fell}, shown and burning {shown} ok={fire && fell && shown}");

            var ruin = _session.Buildings.Ruins.All.First(r => r.Of.X == house.X && r.Of.Z == house.Z);
            window?.Open(ruin);
            await Frames(3);
            string text = window?.Text ?? "";
            await Shot(dir, "ruins_window");
            window?.Close();
            foreach (var c in RuinRules.Cost(def)) _authority.Handle(me, new DebugGrantCommand(c.Item, c.Amount));
            _session.Actions.Send(new RuinCommand(ruin.Id, true));
            bool rebuilt = await WaitFor(() => _session.Buildings.All.Any(b => b.Def == def.Id && b.X == house.X && b.Z == house.Z), 4);
            foreach (var b in _session.Buildings.All.Where(b => b.Def == def.Id && b.X == house.X && b.Z == house.Z)) made.Add(b.Id);
            var other = _session.Buildings.Ruins.All.FirstOrDefault(r => r.Of.X == second.X && r.Of.Z == second.Z);
            if (other != null) _session.Actions.Send(new RuinCommand(other.Id, false));
            bool cleared = await WaitFor(() => !_session.Buildings.Ruins.All.Any(r => r.Of.X == second.X && r.Of.Z == second.Z), 4);
            GD.Print($"[auto] ruins: window '{text.Replace("\n", " / ")}', rebuilt as a site {rebuilt}, the other cleared {cleared} ok={text.Length > 0 && rebuilt && other != null && cleared}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] ruins: failed {e.Message} ok=False");
        }
        finally
        {
            window?.Close();
            foreach (long id in made.Where(id => _session.Buildings.Get(id) != null))
            {
                _authority.Handle(me, new DebugDamageBuildingCommand(id, 1e6f));
            }
            foreach (var r in _session.Buildings.Ruins.All.ToList()) _authority.Handle(me, new RuinCommand(r.Id, false));
            _world.TeleportPlayer(tf.CenterX, tf.Z1 + 4.0);
            _world.Rig.SnapToTarget();
        }
        GD.Print("[auto] ruins: done");
    }

    /// <summary>
    /// Tour step "towns": the nearest settlement as a hamlet with a scaffold, as a walled town (ring, towers, gate, the
    /// stores in the window), its guards against soldiers of a team at war, its surrender and the takeover: houses, ring
    /// and people belong to the player. Then everything is put back. Prints "[auto] towns: … ok=…".
    /// </summary>
    async Task TourTowns(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var p = _world?.Player;
        var sites = _world?.Generator?.Factions;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        var hud = _hud != null ? FactionHud.Ensure(_hud) : null;
        if (p == null || _authority == null || tc == null || sites == null || _factionView == null || hud == null)
        {
            GD.Print("[auto] towns: setup ok=False (no player, authority, settlements, view or town centre)");
            return;
        }
        var tf = tc.GetFootprint();
        var site = sites.Sites.Where(s => _session.Factions.Get(s.Id) is { Abandoned: false }).OrderBy(s => Dist(s.X, s.Z, tf.CenterX, tf.CenterZ)).FirstOrDefault();
        if (site == null)
        {
            GD.Print("[auto] towns: setup ok=False (no settlement)");
            return;
        }
        int id = site.Id, last = FactionDatabase.Data.Levels.Count - 1;
        FactionState S() => _session.Factions.Get(id);
        int Standing() => ConquestRules.StandingIndexes(site, S()).Count();
        void Do(string op, double value = 0) => _authority.Handle(me, new DebugFactionCommand(id, op, value));
        var workers0 = _session.Units.All.Select(u => u.Id).ToHashSet();
        double rel0 = FactionRules.Relation(S(), team);
        try
        {
            Do("relation", 0);
            Do("level", 0);
            Do("teleport");
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.X, site.Z) < 12, 5);
            _world.Rig.RotateTo(0.5f);
            _world.Rig.ZoomTo(45f, 50f);
            _world.Rig.SnapToTarget();
            await WaitUntil(() => _world.Terrain.IsSettled, 25);
            Do("tick", 6);
            bool hamlet = await WaitFor(() => _factionView.BuildingsShown(id) == Standing(), 5);
            int small = Standing();
            hud.Close();
            await Wait(0.5);
            await Shot(dir, "towns_hamlet");

            Do("level", last);
            bool town = await WaitFor(() => _factionView.BuildingsShown(id) == Standing() && Standing() > small * 4, 5);
            _world.Rig.ZoomTo(75f, 55f);
            _world.Rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "towns_town");
            hud.Open(id);
            await Frames(3);
            await Shot(dir, "towns_window");
            hud.Close();
            GD.Print(Inv($"[auto] towns: '{site.Name}' {small} buildings shown {hamlet}, as {FactionRules.LevelName(last)} {Standing()} shown {town}, strength {S().Strength:0}, guards {TownRules.Guards(site, S())} ok={hamlet && town && TownRules.Guards(site, S()) > 5}"));

            // War: the guards of a smaller town come out against soldiers, towers shoot; quiet again without them.
            Do("level", 3);
            Do("relation", -80);
            var hall = site.Hall.Footprint;
            // In reach of a tower by the gate: a third of the way from it to the hall.
            var tower = ConquestRules.StandingIndexes(site, S()).Select(i => site.Buildings[i]).First(b => FactionDatabase.Data.Kind(b.Kind)?.Shoots == true).Footprint;
            _authority.Handle(me, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, tower.CenterX + (hall.CenterX - tower.CenterX) / 3, tower.CenterZ + (hall.CenterZ - tower.CenterZ) / 3, 3));
            bool guards = await WaitFor(() => S().GuardsOut > 0 && _session.Units.All.Any(u => TownRules.IsGuardKind(u.Kind)), 4);
            int arrows0 = _authority.TownArrows;
            await WaitFor(() => _authority.TownArrows > arrows0, 6);
            _world.Rig.ZoomTo(28f, 45f);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            await Shot(dir, "towns_guards");
            GD.Print($"[auto] towns: war, guards out {S().GuardsOut}, tower arrows {_authority.TownArrows} ok={guards && _authority.TownArrows > 0}");

            // Beaten (time shortened) and taken over.
            _authority.ClearTroops(team);
            _authority.Handle(me, new DebugConquestCommand("weaken", hall.CenterX, hall.CenterZ, id, 30));
            _authority.HurtTown(id, site.Buildings.IndexOf(site.Hall), 1000f, team);
            bool beaten = await WaitFor(() => ConquestRules.IsSubjugated(S(), team), 3);
            S().Damage = null; // all whole again: the takeover gets buildings, not ruins
            Do("level", 3);
            int people = TownRules.Villagers(site, S());
            hud.Open(id);
            await Frames(3);
            await Shot(dir, "towns_beaten");
            hud.Annex();
            bool mine = await WaitFor(() => S().Abandoned && _session.Buildings.All.Count(b => b.Team == team && site.Contains(b.X, b.Z)) > 100, 4);
            hud.Close();
            int came = _session.Units.All.Count(u => u.Kind == UnitRules.Worker && u.Team == team && !workers0.Contains(u.Id));
            bool gone = await WaitFor(() => _factionView.BuildingsShown(id) < 0, 3);
            _world.Rig.ZoomTo(60f, 55f);
            _world.Rig.SnapToTarget();
            await WaitUntil(() => _world.Buildings.AddsWaiting == 0, 30); // two hundred models come in over some frames
            await Shot(dir, "towns_taken");
            GD.Print($"[auto] towns: beaten {beaten}, taken over {mine} ({_session.Buildings.All.Count(b => site.Contains(b.X, b.Z))} buildings), {came} of {people} people, old town hidden {gone} ok={beaten && mine && came == people && gone}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] towns: failed {e.Message} ok=False");
        }
        finally
        {
            hud.Close();
            _authority.ClearTroops(team);
            Do("clear-town");
            Do("reset");
            Do("relation", rel0);
            _world.TeleportPlayer(tf.CenterX, tf.Z1 + 4.0);
            _world.Rig.SnapToTarget();
        }
        GD.Print("[auto] towns: done");
    }

    bool _townsDone;

    /// <summary>
    /// MP roles "twa" (Reni) and "twb" (Bodo) on their own server, both team 1. Reni announces a raid (both see the
    /// countdown), burns a house down (both see the ruin) and clears the ruin (gone for both); then a settlement that
    /// surrendered is taken over: both see its buildings as their own and the settlement gone. Prints "[mp] towns: … ok=…".
    /// </summary>
    async Task MpTowns(string role, IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam;
        bool a = role == "twa";
        bool warned = false, taken = false;
        long ruinSeen = 0; // 0.49 (r47b): from the server's messages, the ruin stands only a few seconds
        bool ruinGone = false;
        void OnEvent(GameEvent e)
        {
            warned |= e is RaidWarningEvent;
            taken |= e is NoticeEvent n && n.Text.Contains("gehört jetzt deinem Clan");
            if (e is RuinEvent { Ruin: not null } r) ruinSeen = r.Ruin.Id;
            else if (e is RuinEvent g && ruinSeen != 0 && g.Id == ruinSeen) ruinGone = true;
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            if (!await MpMeet49("towns", dir)) return; // 0.49: the raid was called while Bodo still loaded his world
            var p = _world.Player;
            var site = _world.Generator?.Factions?.Sites.Where(s => _session.Factions.Get(s.Id) is { Abandoned: false }).OrderBy(s => Dist(s.X, s.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
            if (site == null)
            {
                GD.Print("[mp] towns: no settlement ok=False");
                return;
            }
            var ruins = _session.Buildings.Ruins;
            int Own() => _session.Buildings.All.Count(b => b.Team == team && site.Contains(b.X, b.Z));
            if (a)
            {
                await Wait(2);
                double cx = p.WorldX, cz = p.WorldZ + 70;
                _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Bandit, cx, cz, 3));
                await Wait(0.5);
                _session.Actions.Send(new DebugTroopsCommand("camp-raid", X: cx, Z: cz, Value: 20));
            }
            bool countdown = await WaitFor(() => !InGame || warned && RaidHud.Find(_hud)?.Showing == true, 60);
            GD.Print($"[mp] towns: raid warning {warned}, countdown {countdown} ok={warned && countdown}");
            if (a)
            {
                await Wait(1);
                _session.Actions.Send(new DebugTroopsCommand("building", VillageRules.House, p.WorldX + 14, p.WorldZ - 14));
                await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == VillageRules.House && Dist(b.X, b.Z, p.WorldX + 14, p.WorldZ - 14) < 3), 10);
                if (_session.Buildings.All.Where(b => b.Def == VillageRules.House).OrderByDescending(b => b.Id).FirstOrDefault() is { } h)
                    _session.Actions.Send(new DebugDamageBuildingCommand(h.Id, 1e6f));
            }
            bool ruin = await WaitFor(() => !InGame || ruinSeen != 0 && (ruinGone || ruins.All.Any(r => r.Id == ruinSeen)), 30);
            if (a)
            {
                await Wait(4); // Bodo sees it
                foreach (var r in ruins.All.ToList()) _session.Actions.Send(new RuinCommand(r.Id, false));
            }
            bool cleared = await WaitFor(() => !InGame || ruin && ruinGone && ruins.All.All(r => r.Id != ruinSeen), 30);
            GD.Print($"[mp] towns: ruin seen {ruin}, cleared {cleared} ok={ruin && cleared}");
            if (a)
            {
                _session.Actions.Send(new DebugFactionCommand(site.Id, "level", 2));
                _session.Actions.Send(new DebugFactionCommand(site.Id, "surrender"));
                _session.Actions.Send(new DebugFactionCommand(site.Id, "teleport"));
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, site.X, site.Z) < 12 && ConquestRules.IsSubjugated(_session.Factions.Get(site.Id), team), 15);
                await Wait(1);
                _session.Actions.Send(new FactionCommand(site.Id, FactionAction.Annex));
            }
            bool mine = await WaitFor(() => !InGame || _session.Factions.Get(site.Id) is { Abandoned: true } && Own() >= 10, 60);
            GD.Print($"[mp] towns: taken over {mine}, {Own()} own buildings there, notice {taken} ok={mine && taken}");
            await Wait(a ? 4 : 1);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] towns: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _townsDone = true;
        }
    }
}
