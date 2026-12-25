using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.46 package E: drones (src/Game/Drones46.cs). Tour step "drones46"; multiplayer group "drones46" (host "dr6a", guest "dr6b"
// of the same clan, a second clan without players; tools/mp_test.ps1).
public partial class Main
{
    bool _drones46Done;

    /// <summary>A finished building right there, whatever stands around (placing rules are not what these steps check).</summary>
    Building PutNow46(string def, double x, double z, int team, List<Building> placed)
    {
        var b = new Building { Def = def, X = (int)Math.Floor(x), Z = (int)Math.Floor(z), Owner = "tour", Team = team };
        if (BuildingDatabase.Get(def).StorageSlots > 0) b.Storage = new List<SlotData>();
        b = _authority.Buildings.Add(b);
        _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        placed?.Add(b);
        return b;
    }

    void Learn46(int team, params string[] techs)
    {
        var tech = _authority.Tech.Team(team);
        foreach (string id in techs)
            if (!tech.Researched.Contains(id)) tech.Researched.Add(id);
        _authority.Tech.Raise(team);
    }

    static string Phases46(Building port) => string.Join(" ", (port.Drones ?? new()).Select(d => d.Loaded ? $"{d.Phase}({d.Count})" : $"{d.Phase}"));

    /// <summary>
    /// Tour step "drones46" (works alone after workers,village): a Drohnenhafen without power stands still; with a Kraftwerk its
    /// drones bring grain to a mill, then build a house; the plant goes and they land with their load; the three levels; the
    /// cost of the picture with 200 drones in the air. Prints "[auto] drones46: … ok=…".
    /// </summary>
    Task TourDrones46(string dir) => CraftStep45("drones46", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        var a = _authority;
        var tech = a.Tech.Team(team);
        var researched = tech.Researched.ToList();
        var minds = a.Units.All.ToDictionary(u => u.Id, u => u.Mind);
        var portDef = BuildingDatabase.Get(DroneRules.Port);
        var (use0, need0) = (portDef.PowerUse, portDef.RequiresPower);
        double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
        try
        {
            foreach (string id in new[] { "tech.drone_port", "tech.drone_build", "tech.drone_net" }) tech.Researched.Remove(id);
            foreach (var u in a.Units.All) u.Mind = IntelligenceRules.MindOf(0); // the workers of earlier steps take no jobs: what happens here the drones did
            Learn46(team, "tech.drone_port");
            a.Clock.SetHourOfDay(10);
            var houseDef = BuildingDatabase.Get(VillageRules.House);
            foreach (var c in houseDef.Cost) a.VillageDeposit(team, c.Item, c.Amount); // OpenGround also checks the price
            if (OpenGround(houseDef, hx + 30, hz + 30, half: 20, maxR: 320, noUnits: true) is not { } s)
            {
                GD.Print("[auto] drones46: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(s.X), oz = (int)Math.Floor(s.Z);
            a.VillageDeposit(team, FoodRules.Grain, 200);
            PutNow46(VillageRules.Storehouse, ox - 16, oz - 3, team, placed);
            long portId = PutNow46(DroneRules.Port, ox - 4, oz - 3, team, placed).Id, plantId = PutNow46(PowerRules.PowerPlant, ox + 7, oz - 3, team, placed).Id, millId = PutNow46(FoodRules.Mill, ox - 4, oz + 12, team, placed).Id;
            Building Port() => a.Buildings.Get(portId); // the store may replace the object when it changes
            Building Mill() => a.Buildings.Get(millId);
            PutNow46(PowerRules.Pole, ox + 5, oz + 5, team, placed);
            int carried = 0;
            int hammered = 0;
            a.Drones.Carried += OnCarried;
            a.Drones.Built += OnBuilt;
            void OnBuilt(Building b, Building site, bool done) => hammered++;
            void OnCarried(Building b, long at, string item, int n, bool taken) { if (b.Id == portId && !taken && at == millId) carried += n; }
            a.SetJobPriorities(team, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key is "transport" or "build" ? JobRules.VeryHigh : 0));
            try
            {
                // 1. No power: they stay on their pads, the sign is up.
                await CloseUp45(Port(), dir, "drones46_port", 17f, 30f);
                await Wait(3);
                bool still = Port().Drones?.Count == DroneRules.BaseDrones && Port().Drones.All(d => d.Phase == DronePhase.Docked) && GameAuthority.StoredCount(Mill(), FoodRules.Grain) == 0;
                bool sign = await WaitFor(() => World.PowerView.SignsShown(portId), 15);
                int drawn = DroneView46.Current?.Count ?? -1;
                GD.Print($"[auto] drones46: without power {Phases46(Port())}, sign {sign}, {drawn} drawn ok={still && sign && drawn >= DroneRules.BaseDrones}");

                await WaitFor(() => !a.Units.All.Any(u => u.Order == UnitOrder.Carry), 40); // a worker may have been on his way
                a.ExtractFrom(Mill(), it => it == FoodRules.Grain, 100);
                // 2. A Kraftwerk with coal: they carry.
                var plant = a.Buildings.Get(plantId);
                var pf = plant.GetFootprint();
                a.InsertInto(plant, "item.coal", 40);
                long stoker = a.SpawnWorker(team, pf.CenterX, pf.Z0 - 1.5);
                spawned.Add(stoker);
                _session.Actions.Send(new UnitOrderCommand(new List<long> { stoker }, UnitOrder.Build, 0, 0, null, plantId));
                bool flies = await WaitFor(() => Port().Drones.Any(d => d.Phase == DronePhase.Bring && d.Loaded && d.T > 2 && d.T < d.Time * 0.6), 90);
                if (Port().Drones.FirstOrDefault(d => d.Phase == DronePhase.Bring && d.Loaded) is { } on)
                {
                    var (fx, fz) = DroneRules.At(on, on.T + 0.3);
                    _world.TeleportPlayer(fx, fz + 14);
                    _world.Rig.ZoomTo(24f, 28f);
                    _world.Rig.SnapToTarget();
                }
                await Wait(0.3);
                await Shot(dir, "drones46_flying");
                bool loads = (DroneView46.Current?.Loads ?? 0) > 0;
                int i0 = Port().Drones.FindIndex(d => d.Flying);
                string pic = "-";
                bool near = i0 < 0;
                if (i0 >= 0 && DroneView46.Current?.PositionOf(portId, i0) is { } at)
                {
                    var (x, z) = DroneRules.At(Port().Drones[i0], Port().Drones[i0].T);
                    double off = Math.Sqrt(Math.Pow(at.X + _world.OriginX - x, 2) + Math.Pow(at.Z + _world.OriginZ - z, 2));
                    near = off < 4;
                    pic = Invariant($"{off:0.0} m");
                }
                bool brought = await WaitFor(() => carried >= 10, 60);
                GD.Print($"[auto] drones46: with power {Phases46(Port())}, picture off by {pic}, load drawn {loads}, {carried} grain brought, plant {a.Buildings.Get(plantId)?.Power}, port powered {a.HasRequiredPower(Port())} draws {Port().PowerDraw}, mill {GameAuthority.StoredCount(Mill(), FoodRules.Grain)}, stock {_session.Village.Count(team, FoodRules.Grain)} ok={flies && near && brought}");
                var front = Port().GetFootprint();
                _world.TeleportPlayer(front.CenterX, front.Z0 - 1.5);
                await Wait(0.3);
                OpenBuildingWindow(Port(), portDef); // as a click does
                await Wait(0.8);
                bool open = _hud.Storage.IsOpen && DroneSection.Last?.IsVisibleInTree() == true;
                string text = DroneSection.Last?.Text ?? "";
                await Shot(dir, "drones46_window");
                _hud.Storage.Close();
                GD.Print($"[auto] drones46: window '{text.Replace("\n", " / ")}', open {open} ok={open && text.Contains("Reichweite 60 m") && text.Contains("Waren")}");

                // 3. They build.
                Learn46(team, "tech.drone_build");
                var site = new Building { Def = VillageRules.House, X = ox - 16, Z = oz + 12, Owner = "tour", Team = team, Construction = 0 };
                site = a.Buildings.Add(site);
                placed.Add(site);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(site.Clone(), 0));
                bool builds = await WaitFor(() => Port().Drones.Any(d => d.Phase == DronePhase.Build), 40);
                await CloseUp45(site, dir, "drones46_building", 17f, 30f);
                bool built = await WaitFor(() => a.Buildings.Get(site.Id) is { Construction: null }, 150);
                GD.Print($"[auto] drones46: at the site {builds}, worked {hammered} times, finished {built} ok={builds && built && hammered > 0}");

                // 4. The plant goes: they land and keep their load.
                a.ExtractFrom(Mill(), it => it == FoodRules.Grain, 100);
                await WaitFor(() => Port().Drones.Any(d => d.Loaded), 40);
                int held = Port().Drones.Sum(d => d.Count);
                a.Buildings.Remove(plantId);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(plantId, 0));
                bool landed = await WaitFor(() => Port().Drones.All(d => d.Phase == DronePhase.Docked), 40);
                int kept = Port().Drones.Sum(d => d.Count);
                await CloseUp45(Port(), dir, "drones46_outage", 17f, 30f);
                GD.Print($"[auto] drones46: power gone: {Phases46(Port())}, held {held}, kept {kept} ok={landed && held > 0 && kept > 0}");
            }
            finally
            {
                a.Drones.Carried -= OnCarried;
                a.Drones.Built -= OnBuilt;
            }

            // 5. The looks of the levels.
            for (int tier = 1; tier <= 2; tier++)
            {
                Port().Tier = tier;
                a.MarkBuildingDirty(Port());
                a.Buildings.Upsert(Port());
                await Wait(1);
                await CloseUp45(Port(), dir, $"drones46_level{tier + 1}", 17f, 34f);
            }
            GD.Print($"[auto] drones46: level 3 with {Port().Drones.Count} drones ok={Port().Drones.Count == DroneRules.MaxDrones}");

            // 6. 200 drones in the air: 25 ports whose drones fly home.
            a.SetJobPriorities(team, JobRules.OffPriorities);
            var many = new List<Building>();
            for (int i = 0; i < 25; i++)
            {
                var b = PutNow46(DroneRules.Port, ox - 70 + i % 5 * 30, oz - 70 + i / 5 * 30, team, placed);
                b.Tier = 2;
                many.Add(b);
            }
            await Wait(2.5);
            many = many.Select(b => a.Buildings.Get(b.Id)).ToList();
            foreach (var b in many)
            {
                var f = b.GetFootprint();
                for (int i = 0; i < b.Drones.Count; i++)
                {
                    var d = b.Drones[i];
                    double w = i * Math.PI / 4;
                    (d.Phase, d.T, d.X0, d.Z0, d.H0) = (DronePhase.Home, 0, f.CenterX + Math.Cos(w) * 150, f.CenterZ + Math.Sin(w) * 150, 4);
                    (d.X1, d.Z1) = DroneRules.Pad(b, f, i);
                    d.Time = DroneRules.FlightSeconds(150, false);
                }
            }
            _world.TeleportPlayer(ox, oz - 20);
            _world.Rig.ZoomTo(45f, 45f);
            _world.Rig.SnapToTarget();
            await Wait(4);
            var view = DroneView46.Current;
            double ms = double.MaxValue; // the cheapest of 60 frames: load of other processes only makes single frames dearer
            int most = 0;
            for (int i = 0; i < 60; i++)
            {
                await Frames(1);
                ms = Math.Min(ms, view.LastMs);
                most = Math.Max(most, view.Count);
            }
            await Shot(dir, "drones46_many");
            GD.Print(Invariant($"[auto] drones46: {most} drones drawn, {ms:0.00} ms in the cheapest frame, flying {a.Drones.Counts(team).Flying} ok={most >= 200 && ms < 3}"));
            foreach (var b in many) b.Drones = null;
        }
        finally
        {
            (portDef.PowerUse, portDef.RequiresPower) = (use0, need0);
            tech.Researched.Clear();
            foreach (string id in researched) tech.Researched.Add(id);
            foreach (var u in a.Units.All)
                if (minds.TryGetValue(u.Id, out byte mind)) u.Mind = mind;
            a.Tech.Raise(team);
            foreach (var b in placed)
                if (a.Buildings.Get(b.Id) is { } live) live.Drones = null; // no piles from their loads
            _world.TeleportPlayer(hx, hz);
            await Wait(0.3);
        }
    });

    /// <summary>
    /// MP group "drones46": a port of the players' clan and one of another clan, side by side. The guest sees the drones of both
    /// fly, where the server has them; each clan's drones serve only their own mill.
    /// </summary>
    async Task MpDrones46(string role, IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam, other = 77;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            Building Port(int t) => _session.Buildings.All.FirstOrDefault(b => b.Def == DroneRules.Port && VillageRules.TeamOf(b) == t);
            Building Mill(int t) => _session.Buildings.All.FirstOrDefault(b => b.Def == FoodRules.Mill && VillageRules.TeamOf(b) == t);
            int Grain(int t) => Mill(t) is { } m ? GameAuthority.StoredCount(m, FoodRules.Grain) : -1;
            if (role == "dr6a")
            {
                var a = _authority;
                PowerNeedRules.SetForTest(DroneRules.Port, 0); // power is the matter of "power46"
                double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
                foreach (var (t, z) in new[] { (team, hz + 14), (other, hz - 22) })
                {
                    Learn46(t, "tech.drone_port");
                    PutNow46(VillageRules.Storehouse, hx - 30, z, t, null);
                    PutNow46(DroneRules.Port, hx - 4, z, t, null);
                    PutNow46(FoodRules.Mill, hx + 26, z, t, null);
                }
                foreach (int t in new[] { team, other })
                    a.SetJobPriorities(t, JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key == "transport" ? JobRules.VeryHigh : 0));
                await Wait(3);
                a.VillageDeposit(team, FoodRules.Grain, 100); // only this clan has grain: the others must not touch it
                bool mine = await WaitFor(() => !InGame || Grain(team) >= 10, 60);
                bool alone = Grain(other) == 0 && Port(other)?.Drones?.All(d => d.Phase == DronePhase.Docked) == true;
                await Wait(6);
                a.VillageDeposit(other, FoodRules.Grain, 100);
                bool theirs = await WaitFor(() => !InGame || Grain(other) >= 10, 60);
                GD.Print($"[mp] drones46: host: own mill {Grain(team)}, the others waited {alone}, their mill {Grain(other)} ok={mine && alone && theirs && InGame}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                async Task<(bool Flew, double Off)> Watch(int t)
                {
                    double off = 99;
                    bool flew = await WaitFor(() =>
                    {
                        if (!InGame) return true;
                        if (Port(t) is not { Drones: not null } p) return false;
                        int i = p.Drones.FindIndex(d => d.Phase == DronePhase.Bring && d.Loaded);
                        if (i < 0 || DroneView46.Current?.PositionOf(p.Id, i) is not { } at) return false;
                        // Beside the line between start and goal (m).
                        var d = p.Drones[i];
                        double px = at.X + _world.OriginX - d.X0, pz = at.Z + _world.OriginZ - d.Z0, lx = d.X1 - d.X0, lz = d.Z1 - d.Z0;
                        double s = Math.Clamp((px * lx + pz * lz) / Math.Max(lx * lx + lz * lz, 1), 0, 1);
                        off = Math.Sqrt(Math.Pow(px - lx * s, 2) + Math.Pow(pz - lz * s, 2));
                        return true;
                    }, 90);
                    return (flew && InGame, off);
                }
                var own = await Watch(team);
                var theirs = await Watch(other);
                bool full = await WaitFor(() => !InGame || Grain(team) >= 10 && Grain(other) >= 10, 60);
                int none = _session.Units.All.Count(u => u.Order == UnitOrder.Carry);
                GD.Print(Invariant($"[mp] drones46: guest: own drones fly {own.Flew} ({own.Off:0.0} m beside the line), those of the other clan {theirs.Flew} ({theirs.Off:0.0} m), mills {Grain(team)}/{Grain(other)}, {none} carriers ok={own.Flew && theirs.Flew && own.Off < 5 && theirs.Off < 5 && full && InGame}"));
                await Wait(1);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] drones46: {role} failed {MpWhy(e)} ok=False");
        }
        finally
        {
            _drones46Done = true;
        }
    }
}
