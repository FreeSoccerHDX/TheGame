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

// 0.46 (package A): tour step "industry46" (Mechanikwerkstatt, Hochofen, Fabrik with the choice of the series) and the
// multiplayer group "factory46" (tools/mp_test.ps1). Code: src/Game/Industry46.cs, src/Net/GameAuthority.Factory46.cs.
public partial class Main
{
    /// <summary>Tour step "industry46". Prints "[auto] industry46: … ok=…".</summary>
    Task TourIndustry46(string dir) => CraftStep45("industry46", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        var mine = _session.Tech.Team(team);
        string age0 = mine.Age;
        async Task SetAge(string id)
        {
            mine.Age = id;
            _session.Tech.Raise(team);
            await Frames(3);
            if (_hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { } banner) banner.Dismiss();
        }
        var made = new Dictionary<string, int>();
        var carried = new Dictionary<string, int>();
        void OnMade(Building x, string item, int n) => made[item] = made.GetValueOrDefault(item) + n;
        void OnCarry(Unit u, Building x, string item, int n, bool o)
        {
            if (o) carried[item] = carried.GetValueOrDefault(item) + n;
        }
        _authority.Smelted += OnMade;
        _authority.GoodsCarried += OnCarry;
        try
        {
            await SetAge("age.steam");
            SetTourTime(11, WeatherKind.Clear); // everybody works by day
            foreach (var t in new[] { "tech.gearing", "tech.steelmaking", "tech.mass_production" }) _session.Actions.Send(new DebugTroopsCommand("unlock", t));
            Stock45((IronRules.Bar, 60), (SawmillRules.Planks, 60), (SmeltRules.Coal, 40), (CraftRules45.Brick, 30), (IndustryRules46.Gear, 0), (IndustryRules46.Steel, 0), (IndustryRules46.Coil, 0));

            // 1) Each workshop: at rest, working, on level 3 (its machines are shown).
            foreach (var (id, product, key) in new[]
            {
                (IndustryRules46.Mechanics, IndustryRules46.Gear, "mechanics"), (IndustryRules46.BlastFurnace, IndustryRules46.Steel, "furnace"), (IndustryRules46.Factory, IndustryRules46.Gear, "factory"),
            })
            {
                made.Clear();
                var b = await BuildHere45(id, -22, 16, placed);
                if (b == null)
                {
                    GD.Print($"[auto] industry46: {id} not placed ok=False");
                    continue;
                }
                long bid = b.Id;
                Building B() => _session.Buildings.Get(bid);
                Node3D Model() => _world.Buildings.GetNodeOrNull<Node3D>($"Building{bid}/Model");
                await CloseUp45(B(), dir, $"industry46_{key}_rest", 15f);
                var p = SmeltRules.Of(B());
                foreach (var i in p.Inputs) _authority.InsertInto(B(), i.Item, i.Amount * 2);
                _authority.SetJobPriorities(team, CraftPriorities45());
                SpawnAt45(B(), 3, spawned);
                if (id == IndustryRules46.Factory) await PowerForFactory46(dir, B, made, placed, spawned);
                bool inside = await WaitFor(() => WorkerOf45(bid) is { Activity: UnitActivity.Inside } && B().Food?.Working == true, 90);
                await CloseUp45(B(), dir, $"industry46_{key}_working", 15f);
                bool ran = IndustryModels46.Ran(Model()) > 0;
                bool done = await WaitFor(() => made.GetValueOrDefault(product) >= p.OutputCount, 120);
                B().Tier = 2;
                _session.Buildings.Upsert(B().Clone());
                await Frames(3);
                bool level = IndustryModels46.LevelShown(Model()) == 3;
                await CloseUp45(B(), dir, $"industry46_{key}_level3", 15f);
                GD.Print($"[auto] industry46: {key}: inside {inside}, the model runs {ran}, {made.GetValueOrDefault(product)} {product}, machines of level 3 {level} ok={inside && ran && done && level}");
                if (id != IndustryRules46.Factory)
                {
                    _authority.SetJobPriorities(team, JobRules.OffPriorities);
                    foreach (long u in spawned) _authority.RemoveUnit(u);
                    spawned.Clear();
                    _hud.Build.RemoveBuilding(B());
                    placed.RemoveAll(x => x.Id == bid);
                    await Frames(3);
                    continue;
                }

                // 2) The window of the Fabrik: coils locked in the Dampfzeit, a click chooses steel, coils from the Elektrozeit.
                await Place38(VillageRules.Storehouse, B().X + 9, B().Z - 4, placed);
                bool open = await OpenNear45(bid);
                var s = FactorySection.Last;
                bool locked = s is { Visible: true } && s.BuildingId == bid && s.ButtonOf(IndustryRules46.Coil) is { Disabled: true };
                s?.ButtonOf(IndustryRules46.Steel)?.EmitSignal(BaseButton.SignalName.Pressed);
                bool steel = await WaitFor(() => B().Product == IndustryRules46.Steel, 5);
                await Wait(0.4);
                await Shot(dir, "industry46_window");
                var panel = _hud.Storage.GetGlobalRect();
                await SetAge("age.electric");
                await WaitFor(() => s?.ButtonOf(IndustryRules46.Coil)?.Disabled == false, 5);
                s?.ButtonOf(IndustryRules46.Coil)?.EmitSignal(BaseButton.SignalName.Pressed);
                bool coil = await WaitFor(() => B().Product == IndustryRules46.Coil && s?.ButtonOf(IndustryRules46.Coil)?.ButtonPressed == true, 5);
                await Wait(0.4);
                await Shot(dir, "industry46_window_coil");
                string recipe = WorkRecipe.Of(B(), BuildingDatabase.Get(id)).Text;
                _hud.Storage.Close();
                GD.Print($"[auto] industry46: window open {open}, coils locked in the Dampfzeit {locked}, steel chosen {steel}, coils in the Elektrozeit {coil} ('{recipe}') ok={open && locked && steel && coil}");

                Stock45((IronRules.Bar, 40), (CraftRules45.Brick, 20)); // the buildings above were paid from the store
                // 3) Coils are made of what carriers bring; leftover planks go back.
                int left = FoodStored46(B(), SawmillRules.Planks);
                bool coils = await WaitFor(() => made.GetValueOrDefault(IndustryRules46.Coil) >= 3 && FoodStored46(B(), SawmillRules.Planks) == 0, 400);
                GD.Print($"[auto] industry46: {made.GetValueOrDefault(IndustryRules46.Coil)} coils made, {FoodStored46(B(), IndustryRules46.Coil)} lie in the Fabrik, planks in the Fabrik {left} -> {FoodStored46(B(), SawmillRules.Planks)} ok={coils}");
            }
            await Wiki45(dir, "industry46_wiki", IndustryRules46.Factory, "Fabrik");
        }
        finally
        {
            _authority.Smelted -= OnMade;
            _authority.GoodsCarried -= OnCarry;
            await SetAge(age0);
        }
    });

    /// <summary>The Fabrik with material and workers makes nothing without power; then a steam engine (the power of its age) with coal and a pole are put next to it.</summary>
    async Task PowerForFactory46(string dir, Func<Building> fab, Dictionary<string, int> made, List<Building> placed, List<long> spawned)
    {
        var def = BuildingDatabase.Get(fab().Def);
        bool there = await WaitFor(() => WorkerOf45(fab().Id) != null, 60);
        double t0 = _authority.Changes.Now;
        await WaitFor(() => _authority.Changes.Now > t0 + 30, 60); // longer than a batch takes
        bool still = made.Count == 0 && fab().Food?.Working != true && PowerNeedRules.Stopped(fab(), def) && World.PowerView.SignsShown(fab().Id);
        await CloseUp45(fab(), dir, "industry46_factory_nopower", 15f);
        Building Put(string id, int x, int z)
        {
            var b = new Building { Def = id, X = x, Z = z, Owner = "tour", Team = VillageRules.DefaultTeam };
            if (BuildingDatabase.Get(id).StorageSlots > 0) b.Storage = new List<SlotData>();
            b = _session.Buildings.Add(b);
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            placed.Add(b);
            return b;
        }
        var f = fab().GetFootprint();
        var engine = Put("building.steam_engine", (int)f.X0 - 8, (int)f.Z0);
        Put(PowerRules.Pole, (int)f.X0 - 2, (int)f.Z0 + 1);
        _authority.InsertInto(engine, SmeltRules.Coal, 20);
        SpawnAt45(engine, 3, spawned); // a stoker, a fourth worker for the Fabrik, a carrier
        bool on = await WaitFor(() => PowerNeedRules.Powered(fab()) && _session.Buildings.Get(engine.Id)?.Power > 0.99f, 120);
        GD.Print($"[auto] industry46: worker there {there}, nothing made without power {still}, the steam engine supplies the Fabrik {on} ok={there && still && on}");
    }

    static int FoodStored46(Building b, string item) => (b?.Storage ?? new List<SlotData>()).Where(x => x != null && x.Item == item).Sum(x => x.Count);

    /// <summary>
    /// Multiplayer step "factory46" (role "a"): a Fabrik (debug building), the client chooses steel; her workers make it of
    /// bars and coal. A coil is refused by the server (wrong age). MpWatchSmelt39 logs the choice at the others.
    /// Prints "[mp] factory46: … ok=…".
    /// </summary>
    async Task MpFactory46()
    {
        double homeX = double.NaN, homeZ = 0;
        try
        {
            var p = _world.Player;
            async Task<Building> Put(string defId, int x, int z)
            {
                if (Spot38(BuildingDatabase.Get(defId), x, z) is not { } s) return null;
                _session.Actions.Send(new DebugTroopsCommand("building", defId, s.X, s.Z));
                Building At() => _session.Buildings.All.FirstOrDefault(b => b.Def == defId && b.X == s.X && b.Z == s.Z);
                await WaitFor(() => !InGame || At() != null, 8);
                return At();
            }
            foreach (var job in new[] { "build", "wood", "stone", "food" }) _session.Actions.Send(new JobPriorityCommand(job, 0));
            _session.Actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority));
            _session.Actions.Send(new JobPriorityCommand("transport", 1)); // the Fabrik has four places: one worker stokes, one carries
            // A net of its own: engines of other steps near the village would supply the Fabrik.
            (homeX, homeZ) = (p.WorldX, p.WorldZ);
            _session.Actions.Send(new DebugInterestCommand("teleport", homeX, homeZ + 90));
            await WaitFor(() => !InGame || Math.Abs(p.WorldZ - homeZ) > 60, 10);
            await Wait(2); // terrain and nodes of the new place
            var hall = await Put(IndustryRules46.Factory, (int)Math.Floor(p.WorldX) + 9, (int)Math.Floor(p.WorldZ) + 7);
            if (hall == null || !InGame)
            {
                GD.Print("[mp] factory46: no Fabrik ok=False");
                return;
            }
            var f = hall.GetFootprint();
            await Put(VillageRules.Storehouse, (int)f.X0 - 8, (int)f.Z0);
            long id = hall.Id;
            int team = VillageRules.TeamOf(hall);
            Building B() => _session.Buildings.Get(id);
            string refused = null;
            void OnNotice(GameEvent e)
            {
                if (e is NoticeEvent n && n.Text.Contains(ItemDatabase.NameOf(IndustryRules46.Coil))) refused = n.Text;
            }
            _session.Actions.EventReceived += OnNotice;
            _session.Actions.Send(new BuildingSettingsCommand(id, Product: IndustryRules46.Coil));
            await WaitFor(() => !InGame || refused != null, 8);
            _session.Actions.EventReceived -= OnNotice;
            bool stayed = B()?.Product == null;
            _session.Actions.Send(new BuildingSettingsCommand(id, Product: IndustryRules46.Steel));
            bool set = await WaitFor(() => !InGame || B()?.Product == IndustryRules46.Steel, 8);
            _session.Actions.Send(new DebugGrantCommand(IronRules.Bar, 20));
            _session.Actions.Send(new DebugGrantCommand(SmeltRules.Coal, 15));
            await Wait(1);
            int Steel() => _session.Village.Count(team, IndustryRules46.Steel) + (B() is { } x ? FoodStored46(x, IndustryRules46.Steel) : 0); // it stays in the Fabrik until carriers fetch it
            int had = Steel();
            _session.Actions.Send(new DebugSpawnWorkersCommand(8, f.CenterX, f.Z0 - 3));
            // Without power: workers and material are there, nothing happens.
            var def = BuildingDatabase.Get(hall.Def);
            bool ready = await WaitFor(() => !InGame || B() is { } b && FoodStored46(b, IronRules.Bar) >= 6 && FoodStored46(b, SmeltRules.Coal) >= 4
                && _session.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == id), 240);
            double day0 = _session.Clock.TotalHours;
            await Wait(30); // longer than a batch takes
            bool still = ready && _session.Clock.TotalHours > day0 && Steel() == had && PowerNeedRules.Stopped(B(), def);
            _session.Actions.Send(new DebugGrantCommand(SmeltRules.Coal, 30));
            var plant = await Put(PowerRules.PowerPlant, (int)f.X0, (int)f.Z1 + 5);
            var pole = plant == null ? null : await Put(PowerRules.Pole, (int)f.X0 + 2, (int)f.Z1 + 2);
            bool powered = pole != null && await WaitFor(() => !InGame || PowerNeedRules.Powered(B()) && _session.Buildings.Get(plant.Id)?.Power > 0.99f, 240);
            int looks = 0;
            bool inside = false;
            bool made = await WaitFor(() =>
            {
                var men = _session.Units.All.Where(u => u.Order == UnitOrder.Work && u.Target == id).ToList();
                if (++looks % 300 == 0 && men.Count > 0 && !_session.Units.All.Any(u => u.Order == UnitOrder.Carry && u.PorterAt == id)) _session.Actions.Send(new TransportCommand(TransportCommand.Send, id));
                inside |= men.Any(u => u.Activity == UnitActivity.Inside) && B()?.Food?.Working == true;
                return !InGame || inside && Steel() > had;
            }, 400);
            if (!InGame) return;
            GD.Print(Invariant($"[mp] factory46: hall #{id}: coil refused '{refused}' {stayed}, steel chosen {set}, nothing without power {still} (ready {ready}), powered {powered}, works inside {inside}, steel {had} -> {Steel()} ok={refused != null && stayed && set && inside && made && still && powered}"));
            _session.Actions.Send(new JobPriorityCommand("craft", 0));
            _session.Actions.Send(new JobPriorityCommand("transport", 0));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] factory46: failed {e.Message} ok=False");
        }
        finally
        {
            if (InGame && !double.IsNaN(homeX)) _session.Actions.Send(new DebugInterestCommand("teleport", homeX, homeZ));
        }
    }
}
