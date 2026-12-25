using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.40 (agent W): MP group "ships40" on its own dedicated server (tools/mp_test.ps1). Silke (sha) has a ship built in a
// harbour and goes aboard with two workers; Hauke (shb) boards the same ship, both sail out, Hauke's game ends at sea; he
// joins again (shc, same player) and sits in the ship; back at the coast everybody gets off; a sinking ship puts its
// people ashore.
public partial class Main
{
    bool _shipsDone;

    async Task MpShips40(string role, IPlayerDirectory dir)
    {
        try
        {
            if (role == "sha") await MpShipOwner(dir);
            else await MpShipGuest(role == "shc", dir);
        }
        finally
        {
            _shipsDone = true;
        }
    }

    Boat MpShip() => _session?.Boats?.All.Where(b => b.Spec.Orderable).OrderBy(b => b.Id).FirstOrDefault();

    bool HeroOnLand() => TileBuilder.SurfaceHeight(_world.Generator, _world.Player.WorldX, _world.Player.WorldZ) > ShoreRules.Wade - 0.1f;

    async Task MpShipOwner(IPlayerDirectory dir)
    {
        var p = _world.Player;
        var actions = _session.Actions;
        int team = VillageRules.LocalTeam;
        var def = BuildingDatabase.Get(HarbourRules.Harbour);
        actions.Send(new DebugTroopsCommand("age", "age.craft"));
        if (ShoreCell(def, ShoreNeeds.Harbour, p.WorldX, p.WorldZ) is not { } shore)
        {
            GD.Print("[mp] ships: harbour no shore ok=False");
            return;
        }
        var (fx, fz) = LevelRules.Front(shore.Rotation);
        double bx = shore.Spot.ShoreX - fx * 4, bz = shore.Spot.ShoreZ - fz * 4;
        actions.Send(new DebugInterestCommand("teleport", bx, bz));
        await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, bx, bz) < 5, 10);
        await Wait(1);
        actions.Send(new BoatCommand("debug-building", X: shore.X, Z: shore.Z, Kind: def.Id, Index: shore.Rotation));
        Building yard = null;
        await WaitFor(() => !InGame || (yard = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id)) != null, 8);
        foreach (var c in BoatRules.Get(BoatRules.Small).Cost) actions.Send(new DebugGrantCommand(c.Item, c.Amount + 20));
        await Wait(1);
        actions.Send(new BoatCommand("build", Building: yard?.Id ?? 0, Kind: BoatRules.Small));
        bool queued = await WaitFor(() => !InGame || _session.Buildings.Get(yard?.Id ?? 0)?.Ships?.Queue.Count == 1, 6);
        actions.Send(new BoatCommand("debug-work", Building: yard?.Id ?? 0));
        bool launched = await WaitFor(() => !InGame || MpShip() != null, 8);
        if (!InGame || MpShip() is not { } ship)
        {
            GD.Print($"[mp] ships: harbour queued {queued}, launched {launched} ok=False");
            return;
        }
        long id = ship.Id;
        GD.Print($"[mp] ships: harbour queued {queued}, ship #{id} launched {launched} ok={queued && launched}");

        // Aboard: two workers and her hero. Sent like the clicks do (UnitView.OrderShips, PlayerCharacter.BoardShip).
        var before = _session.Units.All.Select(u => u.Id).ToHashSet();
        actions.Send(new DebugSpawnWorkersCommand(2, bx, bz));
        await WaitFor(() => !InGame || _session.Units.All.Count(u => !before.Contains(u.Id) && u.Team == team) >= 2, 8);
        var crew = _session.Units.All.Where(u => !before.Contains(u.Id) && u.Team == team).Select(u => u.Id).Take(2).ToList();
        actions.Send(new BoatCommand("board", id, Units: crew));
        bool workers = await WaitFor(() => !InGame || MpShip()?.Crew?.Count == 2, 60);
        bool vanished = crew.Count == 2 && crew.All(u => _session.Units.Get(u) == null);
        p.BoardShip(MpShip());
        bool hero = await WaitFor(() => !InGame || p.Ship?.Id == id, 45);
        if (!InGame) return;
        GD.Print($"[mp] ships: aboard workers {workers} (no longer on land {vanished}), hero {hero} ok={workers && vanished && hero}");

        // Out to sea once the guest is aboard too.
        bool guest = await WaitFor(() => !InGame || MpShip()?.Heroes?.Count == 2, 150);
        await Wait(1);
        double sx = p.WorldX, sz = p.WorldZ;
        double gx = shore.Spot.LaunchX + fx * 60, gz = shore.Spot.LaunchZ + fz * 60;
        p.SailTo(gx, gz);
        await Wait(1);
        bool arrived = await WaitFor(() => !InGame || MpShip()?.Order == BoatOrder.Idle, 60);
        double way = Dist(sx, sz, p.WorldX, p.WorldZ);
        await Wait(1);
        double off0 = MpShip() is { } at0 ? Dist(p.WorldX, p.WorldZ, at0.X, at0.Z) : 999;
        if (!InGame) return;
        GD.Print(Invariant($"[mp] ships: voyage with guest {guest}, sailed {way:0} m, arrived {arrived}, hero with the ship {off0:0.0} m ok={guest && arrived && way > 25 && off0 < 2}"));

        // The guest's connection ends: his seat stays; he comes back into it.
        bool seat = await WaitFor(() => !InGame || MpShip()?.Heroes is { Count: 2 } h && h.Any(x => x.Net == 0 && x.Name == "Hauke"), 120);
        GD.Print($"[mp] ships: seat kept for the player who left {seat} ok={seat}");
        bool back = await WaitFor(() => !InGame || MpShip()?.Heroes is { Count: 2 } h && h.All(x => x.Net != 0), 150);
        // His seat is taken as soon as the server knows him, his game still loads: not home before he has looked round.
        back &= await MpMeet49("ships40 back", dir);

        // Home: "Alle aussteigen" near the coast.
        actions.Send(new BoatCommand("sail", id, shore.Spot.ShoreX, shore.Spot.ShoreZ));
        await Wait(1);
        await WaitFor(() => !InGame || MpShip()?.Order == BoatOrder.Idle, 60);
        actions.Send(new BoatCommand("off", id));
        bool off = await WaitFor(() => !InGame || (p.Ship == null && MpShip()?.Aboard == 0), 10);
        bool there = await WaitFor(() => !InGame || crew.All(u => _session.Units.Get(u) != null), 5);
        await Wait(0.5);
        if (!InGame) return;
        GD.Print($"[mp] ships: home guest back {back}, all off {off}, on land {HeroOnLand()}, workers back {there} ok={back && off && HeroOnLand() && there}");

        // A ship goes down with her aboard.
        await Wait(3);
        p.BoardShip(MpShip());
        bool again = await WaitFor(() => !InGame || p.Ship?.Id == id, 45);
        p.SailTo(gx, gz);
        await Wait(5);
        actions.Send(new BoatCommand("debug-sink", id));
        bool gone = await WaitFor(() => !InGame || (_session.Boats.Get(id) == null && p.Ship == null), 8);
        await Wait(0.5);
        if (!InGame) return;
        GD.Print(Invariant($"[mp] ships: sunk aboard again {again}, gone {gone}, on land {HeroOnLand()} ({p.WorldX:0.0}, {p.WorldZ:0.0}, height {TileBuilder.SurfaceHeight(_world.Generator, p.WorldX, p.WorldZ):0.00}, ground {p.GroundAt(p.WorldX, p.WorldZ):0.00}), alive {!p.Downed} ok={again && gone && HeroOnLand() && !p.Downed}"));
        actions.Send(new BoatCommand("debug-spawn", X: shore.Spot.LaunchX, Z: shore.Spot.LaunchZ, Kind: BoatRules.Large)); // for the save check
        await WaitFor(() => !InGame || MpShip()?.Kind == BoatRules.Large, 5);
        await Wait(1);
    }

    async Task MpShipGuest(bool rejoined, IPlayerDirectory dir)
    {
        var p = _world.Player;
        if (rejoined)
        {
            bool aboard = await WaitFor(() => !InGame || p.Ship != null, 15);
            await Wait(1);
            if (!InGame) return;
            var now = p.Ship;
            bool with = now != null && Dist(p.WorldX, p.WorldZ, now.X, now.Z) < 3;
            GD.Print(Invariant($"[mp] ships: rejoined aboard {aboard}, with the ship {with} ({p.WorldX:0}, {p.WorldZ:0}), depth {_world.Generator.Height(p.WorldX, p.WorldZ):0.0} ok={aboard && with}"));
            await MpMeet49("ships40 back", dir); // now Silke sails home and all get off
            bool off = await WaitFor(() => !InGame || p.Ship == null, 90);
            await Wait(1);
            if (!InGame) return;
            GD.Print($"[mp] ships: guest off {off}, on land {HeroOnLand()}, figure {p.Visible} ok={off && HeroOnLand()}");
            return;
        }
        await WaitFor(() => !InGame || MpShip()?.Heroes?.Count == 1, 60);
        if (!InGame || MpShip() is not { } ship || ShoreRules.Landing(ship.Spec, ship.X, ship.Z, (x, z) => TileBuilder.SurfaceHeight(_world.Generator, x, z), null) is not { } at)
        {
            GD.Print("[mp] ships: guest sees no ship with a landing place ok=False");
            return;
        }
        _session.Actions.Send(new DebugInterestCommand("teleport", at.X, at.Z));
        await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, at.X, at.Z) < 4, 10);
        await Wait(1.5);
        p.BoardShip(MpShip());
        bool on = await WaitFor(() => !InGame || p.Ship != null, 30);
        double x0 = p.WorldX, z0 = p.WorldZ;
        bool carried = await WaitFor(() => !InGame || Dist(x0, z0, p.WorldX, p.WorldZ) > 25, 60);
        await WaitFor(() => !InGame || MpShip()?.Order == BoatOrder.Idle, 60);
        await Wait(2);
        if (!InGame) return;
        GD.Print($"[mp] ships: guest aboard {on} with {MpShip()?.Aboard} people, carried out to sea {carried} ok={on && carried && MpShip()?.Aboard == 4}");
    }
}
