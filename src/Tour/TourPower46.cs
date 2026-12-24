using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.46 (package B): required power, the Kraftwerk and the power overview ("power46", single-player tour and multiplayer).
// No shipped building has to need power for these steps: the sawmill (tour) and the bench (multiplayer, both sides through
// the debug op "requirepower") get the data fields while the step runs.
public partial class Main
{
    /// <summary>
    /// Single-player tour step "power46" (works alone after workers,village): a sawmill that needs 40 kW stands still with a
    /// sign, the reason at the worker, in the window and in the warning column; a Kraftwerk with coal starts it; with eight
    /// of them six run and two stand still (one warning line); the town centre's tab "Strom" shows the network and its
    /// button pans there. Prints "[auto] power46: … ok=…".
    /// </summary>
    async Task TourPower46(string dir)
    {
        var p = _world?.Player;
        const int team = VillageRules.DefaultTeam;
        var store = _authority?.Buildings;
        var tc = store?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || tc == null || Warnings == null)
        {
            GD.Print("[auto] power46: setup ok=False");
            return;
        }
        var sawDef = BuildingDatabase.Get(SawmillRules.Sawmill);
        var (use0, need0) = (sawDef.PowerUse, sawDef.RequiresPower);
        string tab0 = GameSettings.Current.TownCentreTab;
        double hx = p.WorldX, hz = p.WorldZ;
        var clock = _authority.Clock;
        var placed = new List<Building>();
        var spawned = new List<long>();
        int sawn = 0;
        void OnSawn(Building b, int n) => sawn += n;
        _authority.PlanksSawn += OnSawn;
        try
        {
            _hud.Storage.Close();
            _hud.Build.Close();
            _world.Units?.Select(null);
            CancelAutoBuild();
            _authority.ClearEnemies();
            if (clock != null) clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 34; // ten in the morning
            (sawDef.PowerUse, sawDef.RequiresPower) = (40, true);
            var houseDef = BuildingDatabase.Get(VillageRules.House);
            foreach (var c in houseDef.Cost) _authority.VillageDeposit(team, c.Item, c.Amount); // OpenGround also checks the price
            if (OpenGround(houseDef, tc.X + 30, tc.Z + 30, half: 16, maxR: 320, noUnits: true) is not { } s)
            {
                GD.Print("[auto] power46: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(s.X), oz = (int)Math.Floor(s.Z);
            Building Put(string def, int x, int z)
            {
                var b = new Building { Def = def, X = x, Z = z, Owner = "tour", Team = team };
                if (BuildingDatabase.Get(def).StorageSlots > 0) b.Storage = new List<SlotData>();
                b = store.Add(b);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }
            void Look(double x, double z, float zoom, float pitch, bool front = false)
            {
                _world.TeleportPlayer(x, z);
                _world.Rig.RotateTo(front ? Mathf.Pi : 0f);
                _world.Rig.ZoomTo(zoom, pitch);
                _world.Rig.SnapToTarget();
            }
            bool Sign(long id) => World.PowerView.SignsShown(id);

            // Sawmills of earlier steps change with the type: only the own ones want power.
            bool all = false;
            _authority.RegisterPowerWish(SawmillRules.Sawmill, (_, b) => placed.Contains(b) && (all || GameAuthority.StoredCount(b, SawmillRules.Wood) > 0));

            // 1) No power: the sawmill with logs and a worker stands still and says why, everywhere.
            Warnings.Log.Clear();
            BindPower46();
            _authority.SetJobPriorities(team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = JobRules.MaxPriority });
            var saw = Put(SawmillRules.Sawmill, ox - 10, oz - 3);
            var plant = Put(PowerRules.PowerPlant, ox + 2, oz - 3);
            Put(PowerRules.Pole, ox - 2, oz + 3);
            _authority.InsertInto(saw, SawmillRules.Wood, 30);
            var sf = saw.GetFootprint();
            Look(sf.CenterX + 4, sf.Z0 - 5, 22f, 48f);
            var man = _authority.Units.Get(_authority.SpawnWorker(team, sf.CenterX, sf.Z0 - 1.5));
            spawned.Add(man.Id);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { man.Id }, UnitOrder.Build, 0, 0, null, saw.Id));
            bool waits = await WaitFor(() => man.WaitReason == PowerNeedRules.TextNoPower && Sign(saw.Id)
                && Warnings.Log.Entries.Any(e => e.Kind == WarningRules.KindPower), 40);
            var line = Warnings.Log.Entries.FirstOrDefault(e => e.Kind == WarningRules.KindPower);
            Look(sf.CenterX + 2, sf.Z0 - 2, 20f, 42f, front: true);
            await Wait(0.5);
            UseBuildingNow(saw);
            await Wait(0.8);
            string detail = PowerSection.Last?.DetailText ?? "";
            await Shot(dir, "power46_stopped");
            bool off = waits && sawn == 0 && _hud.Storage.BuildingId == saw.Id && line?.Text == WarningRules.TextPower(false, 1, sawDef.Name) && detail.StartsWith(PowerNeedRules.TextNoPower) && detail.Contains("kein Erzeuger");
            GD.Print($"[auto] power46: without power worker '{man.WaitReason}', sign {Sign(saw.Id)}, warning '{line?.Text}', window '{detail}', sawn {sawn} ok={off}");
            _hud.Storage.Close();

            // 2) Coal and a stoker: the Kraftwerk runs, the sawmill works, the sign goes.
            var pf = plant.GetFootprint();
            _authority.InsertInto(plant, "item.coal", 40);
            var stoker = _authority.Units.Get(_authority.SpawnWorker(team, pf.CenterX, pf.Z0 - 1.5));
            spawned.Add(stoker.Id);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { stoker.Id }, UnitOrder.Build, 0, 0, null, plant.Id));
            bool runs = await WaitFor(() => plant.Power > 0.99f && _authority.HasRequiredPower(saw) && sawn > 0 && !Sign(saw.Id), 60);
            var net = _authority.PowerNetwork(saw);
            for (int tier = 0; tier < 3; tier++)
            {
                plant.Tier = tier;
                _authority.MarkBuildingDirty(plant);
                store.Upsert(plant);
                Look(pf.CenterX, pf.Z0 - 5, 17f, 24f, front: true);
                await Wait(0.8);
                await Shot(dir, $"power46_plant{tier + 1}");
            }
            await Wait(0.5);
            var net3 = _authority.PowerNetwork(saw);
            plant.Tier = 0;
            _authority.MarkBuildingDirty(plant);
            store.Upsert(plant);
            GD.Print(Invariant($"[auto] power46: Kraftwerk runs {runs}, net {net.Supply:0}/{net.Demand:0} kW, level 3 {net3.Supply:0} kW, sawn {sawn} ok={runs && net.Supply == 250 && net3.Supply == 450}"));

            // 3) Eight of them want 320 kW: six run, two stand still, one line in the column.
            all = true;
            for (int i = 0; i < 7; i++)
            {
                Put(SawmillRules.Sawmill, ox - 14 + i % 4 * 7, oz + 7 + i / 4 * 7);
                if (i < 4) Put(PowerRules.Pole, ox - 12 + i * 7, oz + 5);
                if (i is >= 4) Put(PowerRules.Pole, ox - 12 + (i - 4) * 7, oz + 12);
            }
            var saws = placed.Where(b => b.Def == SawmillRules.Sawmill).ToList();
            bool split = await WaitFor(() => saws.Count(_authority.HasRequiredPower) == 6 && saws.Count(b => Sign(b.Id)) == 2, 40);
            _powerWarnedAt = double.NegativeInfinity; // the pause between two warnings is not waited for
            bool warned = await WaitFor(() => Warnings.Log.Entries.Any(e => e.Text == WarningRules.TextPower(true, 2, null)), 12);
            int lines = Warnings.Log.Entries.Count(e => e.Kind == WarningRules.KindPower);
            int flips = 0;
            var state = saws.Select(_authority.HasRequiredPower).ToList();
            for (int i = 0; i < 12; i++)
            {
                await Wait(0.5);
                var nowState = saws.Select(_authority.HasRequiredPower).ToList();
                flips += nowState.Zip(state).Count(x => x.First != x.Second);
                state = nowState;
            }
            Look(ox, oz + 2, 34f, 55f);
            await Wait(0.8);
            await Shot(dir, "power46_shortage");
            GD.Print($"[auto] power46: shortage {saws.Count(_authority.HasRequiredPower)} of {saws.Count} run, changes in 6 s {flips}, warning '{Warnings.Log.Entries.FirstOrDefault(e => e.Kind == WarningRules.KindPower)?.Text}' in {lines} line ok={split && warned && lines == 1 && flips == 0}");

            // 4) The tab "Strom" of the town centre, and its way to the place.
            var tf = tc.GetFootprint();
            Look(tf.CenterX, tf.Z0 - 2, 18f, 50f);
            await Wait(0.5);
            UseBuildingNow(tc);
            await Frames(4);
            var w = VillageWindow.Find(_hud);
            Click(w.TabRect(VillageWindow.TabPower).GetCenter());
            await Wait(1.2);
            var rows = w.Power.Rows;
            var row = rows.FirstOrDefault();
            await Shot(dir, "power46_overview");
            bool tab = w.Tab == VillageWindow.TabPower && row.Problem?.Contains("2× Sägewerk stehen still") == true && row.Numbers.Contains("Erzeugung 250 kW") && row.Numbers.Contains("Pflicht 320 kW");
            LastWarningJump = (double.NaN, double.NaN);
            if (row.Show != null) Click(row.Show.GetGlobalRect().GetCenter());
            await Wait(0.6);
            bool jumped = Dist(LastWarningJump.X, LastWarningJump.Z, ox, oz) < 40;
            GD.Print($"[auto] power46: overview '{w.Power.SumText}' rows {rows.Count}: '{row.Title}' / '{row.Numbers}' / '{row.Problem}', 'Zeigen' pans there {jumped} ok={tab && jumped}");
            w.Close();
        }
        finally
        {
            _authority.PlanksSawn -= OnSawn;
            _authority.RegisterPowerWish(SawmillRules.Sawmill, null);
            foreach (long id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
            {
                store.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            (sawDef.PowerUse, sawDef.RequiresPower) = (use0, need0);
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            GameSettings.Current.TownCentreTab = tab0;
            VillageWindow.Find(_hud)?.Close();
            _hud.Storage.Close();
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }

    const string MpPowerDef = "building.deco_bench";
    readonly Dictionary<long, string> _mpPower46Seen = new();

    /// <summary>Every client logs the synced power state of the step's buildings: "[mp] power46~ #id def power=1.00 draws=True".</summary>
    void MpWatchPower46()
    {
        if (!MpRuns("power46")) return;
        void On(Building b)
        {
            if (b?.Def is not (MpPowerDef or PowerRules.PowerPlant)) return;
            string line = Invariant($"#{b.Id} {b.Def} power={b.Power:0.00} draws={b.PowerDraw}");
            if (_mpPower46Seen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpPower46Seen[b.Id] = line;
            GD.Print($"[mp] power46~ {line}");
        }
        foreach (var b in _session.Buildings.All) On(b);
        _session.Buildings.Added += On;
        _session.Buildings.Changed += On;
    }

    /// <summary>
    /// Multiplayer step "power46" (role "a"): a bench that needs 40 kW (debug op "requirepower" on the server, the same data
    /// here), a pole and a cold Kraftwerk: the client sees it stand still (sign, warning, cause). Coal and stokers: it is
    /// supplied, the overview counts the same numbers; switched off: it stops again. Prints "[mp] power46: … ok=…".
    /// </summary>
    /// 0.49: at least 90 m away: a net of its own, the engines of "generator" and "industry" near the village would supply the bench.
    Task MpPower46() => MpInRoom49("power46", 16, MpPower46Here, minR: 90);

    async Task MpPower46Here()
    {
        try
        {
            var actions = _session.Actions;
            var p = _world.Player;
            PowerNeedRules.SetForTest(MpPowerDef, 40);
            actions.Send(new DebugTroopsCommand("requirepower", MpPowerDef, Value: 40));
            async Task<Building> Put(string defId, int x, int z, int margin = 0, int front = 0)
            {
                if (Spot38(BuildingDatabase.Get(defId), x, z, margin, front) is not { } s) return null;
                actions.Send(new DebugTroopsCommand("building", defId, s.X, s.Z));
                Building At() => _session.Buildings.All.FirstOrDefault(b => b.Def == defId && b.X == s.X && b.Z == s.Z);
                await WaitFor(() => !InGame || At() != null, 8);
                return At();
            }
            foreach (var job in new[] { "transport", "build", "wood", "stone", "food" }) actions.Send(new JobPriorityCommand(job, 0));
            actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority));
            var plant = await Put(PowerRules.PowerPlant, (int)Math.Floor(p.WorldX) + 10, (int)Math.Floor(p.WorldZ) + 8, 3, 3);
            var f = plant?.GetFootprint() ?? default;
            var pole = plant == null ? null : await Put(PowerRules.Pole, (int)f.X0 - 2, (int)f.CenterZ);
            var bench = pole == null ? null : await Put(MpPowerDef, pole.X - 2, pole.Z + 2);
            if (bench != null) await Put(VillageRules.Storehouse, (int)f.X1 + 3, (int)f.Z0); // the carriers fetch the coal here (alone, the step has no other store)
            if (bench == null || !InGame)
            {
                GD.Print($"[mp] power46: not placed (plant {plant != null}, pole {pole != null}) ok=False");
                return;
            }
            var def = BuildingDatabase.Get(MpPowerDef);
            Building B() => _session.Buildings.Get(bench.Id);
            Building G() => _session.Buildings.Get(plant.Id);
            int Members() => PowerInfo.Graph(_session.Buildings.All).NetworkIds(bench.Id)?.Length ?? 0;
            bool stopped = await WaitFor(() => !InGame || B() is { } b && PowerNeedRules.Stopped(b, def) && World.PowerView.SignsShown(bench.Id)
                && Warnings.Log.Entries.Any(e => e.Kind == WarningRules.KindPower), 30);
            var cause = PowerNeedRules.Problem(B(), def, Members());
            actions.Send(new DebugGrantCommand("item.coal", 30));
            actions.Send(new JobPriorityCommand("transport", JobRules.MaxPriority));
            actions.Send(new DebugSpawnWorkersCommand(4, f.CenterX, f.Z0 - 2));
            bool on = await WaitFor(() => !InGame || G()?.Power > 0.99f && PowerNeedRules.Powered(B(), def) && !World.PowerView.SignsShown(bench.Id), 240);
            if (!InGame) return;
            var net = PowerOverview.Of(VillageRules.LocalTeam, _session.Buildings.All).FirstOrDefault(n => n.Ids.Contains(bench.Id));
            bool numbers = net is { Level: 0, Supply: 250, Required: 40 };
            actions.Send(new SetGeneratorCommand(plant.Id, false));
            bool off = await WaitFor(() => !InGame || G()?.Off == true && PowerNeedRules.Stopped(B(), def) && World.PowerView.SignsShown(bench.Id), 15);
            actions.Send(new SetGeneratorCommand(plant.Id, true));
            bool again = await WaitFor(() => !InGame || PowerNeedRules.Powered(B(), def), 20);
            GD.Print($"[mp] power46: #{bench.Id} stands still {stopped} ({cause}), Kraftwerk #{plant.Id} supplies it {on}, overview {(net == null ? "-" : PowerOverview.Numbers(net))}, off stops it {off}, on again {again} ok={stopped && cause == PowerProblem.NoSupply && on && numbers && off && again}");
            // 0.49 (M5 of 2026-12-23): the job board had sent the stokers; with "Handwerk" off they left, the Kraftwerk went cold with 27
            // coal in it and the late joiner saw no power. Sent by the player they stay.
            var stokers = _session.Units.All.Where(u => u.Order == UnitOrder.Work && u.Target == plant.Id).Select(u => u.Id).ToList();
            if (stokers.Count > 0) actions.Send(new UnitOrderCommand(stokers, UnitOrder.Build, f.CenterX, f.CenterZ, null, plant.Id));
            bool stay = await WaitFor(() => !InGame || stokers.Count > 0 && stokers.All(id => _session.Units.Get(id) is { Auto: false, Order: UnitOrder.Work } u && u.Target == plant.Id), 10);
            if (InGame && !stay) PrintUnits47("power46", stokers.ToArray());
            actions.Send(new JobPriorityCommand("craft", 0));
            // The bench and its requirement on the server stay: a player who joins later must see it powered.
        }
        catch (Exception e)
        {
            GD.Print($"[mp] power46: failed {e.Message} ok=False");
        }
        finally
        {
            PowerNeedRules.SetForTest(MpPowerDef, 0);
        }
    }
}
