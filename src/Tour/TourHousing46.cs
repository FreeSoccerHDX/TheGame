using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.46 late dwellings (rules: src/Game/Housing45.cs, models: HouseModels46.cs): tour step "housing46" and multiplayer group
// "housing46" (tools/mp_test.ps1).
public partial class Main
{
    bool _housing46Done;

    /// <summary>A pole beside the house and a fuelled Holzgenerator behind it (finished, no age lock).</summary>
    (Building Pole, Building Generator) PowerFor46(Building house)
    {
        Building Add(string def, int x, int z, List<SlotData> storage = null)
        {
            var b = _authority.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = VillageRules.TeamOf(house), Owner = house.Owner, Storage = storage });
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            return b;
        }
        var f = house.GetFootprint();
        var generator = Add(PowerRules.BurnerGenerator, f.X1 + 3, f.Z0 + 1, new List<SlotData> { new() { Slot = 0, Item = "item.wood", Count = 40 } });
        return (Add(PowerRules.Pole, f.X1 + 1, f.Z0 + 1), generator);
    }

    /// <summary>
    /// Tour step "housing46": pictures of the three levels of Mietshaus and Wohnblock (front, side, night); the needs with
    /// electricity in the window (none, then a net); the upgrade with its age lock; at night one worker sleeps in the
    /// Mietshaus and one 200 m away rests where he is; the card "Wohnhaus" with five types. Prints "[auto] housing46: … ok=…".
    /// </summary>
    async Task TourHousing46(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var clock = _authority?.Clock;
        if (clock == null || _world?.Player == null || SizesArea(_world.Player.WorldX + 90, _world.Player.WorldZ) is not { } area)
        {
            GD.Print("[auto] housing46: setup ok=False");
            return;
        }
        var made = new List<Building>();
        var units = new List<long>();
        var p = _world.Player;
        double hx0 = p.WorldX, hz0 = p.WorldZ, h0 = clock.TotalHours;
        bool frozen0 = clock.Frozen, rest0 = _authority.NightRestEnabled;
        string age0 = _session.Tech.Team(team).Age;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        int gx = (int)Math.Floor(area.X) - 8, gz = (int)Math.Floor(area.Z);
        Building Put(string def, int x, int z, int tier = 0)
        {
            var b = _authority.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team, Tier = tier, Owner = GameSettings.Current.PlayerId });
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            made.Add(b);
            return b;
        }
        void Age(string age)
        {
            _session.Tech.Team(team).Age = age;
            _session.Tech.Raise(team);
        }
        async Task Look(Building b, string name, float zoom)
        {
            var f = b.GetFootprint();
            _world.TeleportPlayer(f.CenterX, f.Z0 - 1.6);
            foreach (var (yaw, suffix) in new[] { (Mathf.Pi, ""), (Mathf.Pi - 0.9f, "_side") })
            {
                _world.Rig.RotateTo(yaw);
                _world.Rig.ZoomTo(zoom, 30f);
                _world.Rig.SnapToTarget();
                await WaitUntil(() => _world.Terrain.IsSettled, 15);
                await Wait(0.6);
                await Shot(dir, name + suffix);
            }
        }
        async Task Window(Building b)
        {
            _world.TeleportPlayer(b.GetFootprint().CenterX, b.GetFootprint().Z0 - 1.4);
            await Frames(3);
            UseBuildingNow(b);
            await WaitFor(() => HousingSection.Last?.BuildingId == b.Id, 5);
            await Wait(0.8);
        }
        void CloseWindow()
        {
            _hud.Storage.Close();
            CloseWindows49();
        }
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies();
            clock.Frozen = true;
            clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 36; // noon
            CloseWindows49();
            var clear = new List<(int, int)>();
            for (int z = gz - 14; z <= gz + 24; z++)
            for (int x = gx - 16; x <= gx + 28; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);

            // 1) The looks: three levels of both types.
            var houses = new List<Building>();
            for (int t = 0; t < 3; t++) houses.Add(Put(HousingRules.Tenement, gx - 12 + t * 12, gz - 4, t));
            for (int t = 0; t < 3; t++) houses.Add(Put(HousingRules.ApartmentBlock, gx - 12 + t * 12, gz + 12, t));
            await Frames(4);
            Node3D Model(Building b) => _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model");
            bool models = houses.All(b => Model(b) != null && Math.Abs(Model(b).Scale.X - 1f) < 0.01f && (int)Model(b).GetMeta("houseTier", -1) == UpgradeRules.Tier(b));
            GD.Print($"[auto] housing46: all six looks have their model at scale 1 ok={models}");
            await Look(houses[1], "housing46_tenements", 26f);
            await Look(houses[4], "housing46_blocks", 30f);
            for (int t = 0; t < 3; t++)
            {
                await Look(houses[t], $"housing46_tenement{t + 1}", 15f);
                await Look(houses[3 + t], $"housing46_block{t + 1}", 18f);
            }
            clock.TotalHours += 11;
            await Wait(1);
            await Look(houses[4], "housing46_night", 30f);
            clock.TotalHours -= 11;

            // 2) The needs: everything but electricity, then a net.
            var house = houses[0];
            var def = BuildingDatabase.Get(house.Def);
            foreach (var item in new[] { "item.stone_brick", "item.planks", "item.steel", "item.gear", "item.coil", "item.cloth" }) _authority.VillageDeposit(team, item, 100);
            foreach (var item in VillageRules.FoodItems().Take(4)) _authority.VillageDeposit(team, item, 5);
            Put(VillageRules.Well, gx - 4, gz + 4);
            Age("age.steam");
            await Window(house);
            string needs0 = HousingSection.Last?.NeedsText ?? "", bonus0 = HousingSection.Last?.BonusText ?? "";
            await Shot(dir, "housing46_no_power");
            var (pole, generator) = PowerFor46(houses[2]);
            made.Add(pole);
            made.Add(generator);
            foreach (int x in new[] { gx + 18, gx + 10, gx + 2, gx - 3 }) Put(PowerRules.Pole, x, gz - 6); // a line to the first house, beside the doors
            bool net = await WaitFor(() => HousingRules.HasPower(_session.Buildings.Get(house.Id)), 10);
            await Wait(1);
            string needs1 = HousingSection.Last?.NeedsText ?? "", bonus1 = HousingSection.Last?.BonusText ?? "";
            await Shot(dir, "housing46_power");
            bool needsOk = net && needs0.Contains("✗ Strom (0 %") && needs0.Split('✓').Length == 3 && bonus0.EndsWith("es fehlt: Strom")
                && !needs1.Contains('✗') && needs1.Contains("✓ Strom (") && bonus1.StartsWith("Hausbonus");
            GD.Print($"[auto] housing46: needs '{needs0.Replace('\n', '|')}' / '{bonus0}' -> '{needs1.Replace('\n', '|')}' / '{bonus1}' ok={needsOk}");

            // 3) The upgrade: level 2 in the Dampfzeit, level 3 locked until the Elektrozeit.
            int cap0 = VillageRules.Capacity(_session.Buildings.All, team);
            _session.Actions.Send(new UpgradeBuildingCommand(house.Id));
            await WaitFor(() => house.Upgrade != null, 5);
            _session.Actions.Send(new DebugUpgradeCommand(house.Id, 1000));
            bool up = await WaitFor(() => UpgradeRules.Level(house) == 2 && house.Upgrade == null, 5);
            await Wait(0.8);
            int cap1 = VillageRules.Capacity(_session.Buildings.All, team);
            var section = FindUpgrade45(_hud);
            string locked = section?.DetailText ?? "-";
            bool upOk = up && cap1 == cap0 + 10 && (int)(Model(house)?.GetMeta("houseTier", -1) ?? -1) == 1
                && section is { Visible: true } && section.UpgradeButton.Disabled && locked.Contains("Zeitalter Elektrozeit");
            await Shot(dir, "housing46_level2");
            GD.Print($"[auto] housing46: level 2 '{HousingRules.NameOf(house, def)}', capacity {cap0} -> {cap1}, then '{locked.Split('\n')[0]}' ok={upOk}");
            CloseWindow();

            // 4) The night: the near worker goes to bed, the one 200 m away rests where he is.
            clock.Frozen = false;
            _authority.NightRestEnabled = true;
            clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 22;
            var f = house.GetFootprint();
            units.Add(_authority.SpawnWorker(team, f.CenterX + 1.5, f.Z0 - 3));
            var u = _authority.Units.Get(units[0]);
            bool noHouse(double x, double z) => !_session.Buildings.All.Any(b => SleepRules.IsHouse(BuildingDatabase.Get(b.Def)) && b.GetFootprint().DistanceTo(x, z) <= _authority.HomeReach + 5);
            var (fx, fz) = Enumerable.Range(0, 40).SelectMany(i => new[] { 200.0, 300.0, 400.0, 500.0 }.Select(r => (X: f.CenterX + Math.Cos(i * 0.157) * r, Z: f.CenterZ + Math.Sin(i * 0.157) * r)))
                .First(s => noHouse(s.X, s.Z) && _world.Generator.Height((int)Math.Floor(s.X), (int)Math.Floor(s.Z)) > GameAuthority.WaterLevel + 0.5f);
            units.Add(_authority.SpawnWorker(team, fx, fz));
            var away = _authority.Units.Get(units[1]);
            bool inside = await WaitFor(() => u.Home == house.Id && u.Activity == UnitActivity.Inside, 40);
            bool rests = await WaitFor(() => _authority.NightResting(away.Id), 10);
            await Wait(5);
            bool stays = away.Home == 0 && Math.Abs(away.X - fx) + Math.Abs(away.Z - fz) < 2;
            clock.TotalHours += 10;
            bool awake = await WaitFor(() => u.Home == 0 && !_authority.NightResting(away.Id), 90);
            bool night = inside && rests && stays && awake && u.Rested && !away.Rested;
            GD.Print($"[auto] housing46: slept in the Mietshaus {inside}, rested {u.Rested}; worker {Math.Sqrt((fx - f.CenterX) * (fx - f.CenterX) + (fz - f.CenterZ) * (fz - f.CenterZ)):0} m away rests in place {rests && stays} ok={night}");

            // 5) Five types behind one card.
            Age("age.electric");
            _world.TeleportPlayer(f.CenterX, f.Z0 - 4);
            var menu = _hud.Build;
            menu.Open();
            menu.ShowCategory(VillageRules.Category);
            await Wait(7); // the age banner goes
            var variants = menu.GroupVariants(VillageRules.House);
            Click(menu.GroupArrowRect(VillageRules.House).GetCenter());
            await Frames(3);
            bool drop = menu.GroupOpen(VillageRules.House)
                && variants.SequenceEqual(new[] { VillageRules.House, HousingRules.Longhouse, HousingRules.StoneHouse, HousingRules.Tenement, HousingRules.ApartmentBlock });
            await Shot(dir, "housing46_menu");
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            GD.Print($"[auto] housing46: card Wohnhaus with {string.Join(", ", variants)} ok={drop}");
            GD.Print($"[auto] housing46: all ok={models && needsOk && upOk && night && drop}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] housing46: failed {e.Message} ok=False");
        }
        finally
        {
            CloseWindow();
            _authority.NightRestEnabled = rest0;
            foreach (long id in units) _authority.RemoveUnit(id);
            foreach (var b in made)
            {
                _authority.Buildings.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            Age(age0);
            clock.TotalHours = h0;
            clock.Frozen = frozen0;
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            _world.TeleportPlayer(hx0, hz0);
            await Frames(2);
        }
    }

    // ---------------------------------------------------------------- multiplayer ("housing46")

    /// <summary>
    /// MP group "housing46": the guest (same clan) orders level 2 of the host's Mietshaus and sees 40 places and the look; he
    /// sees the need for electricity turn green when the host connects the house; at night a worker sleeps there and is
    /// rested, one 300 m away rests where he is. Prints "[mp] housing46: host …" / "[mp] housing46: guest …".
    /// </summary>
    async Task MpHousing46(string role, IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            Building Of(string id) => _session.Buildings.All.FirstOrDefault(b => b.Def == id && b.Construction == null && VillageRules.TeamOf(b) == team);
            if (role == "ho6a")
            {
                var a = _authority;
                a.Clock.Frozen = true;
                a.Clock.TotalHours = Math.Floor(a.Clock.TotalHours / 24) * 24 + 36; // noon
                a.SetJobPriorities(team, JobRules.OffPriorities);
                a.Tech.Team(team).Age = "age.steam";
                a.Tech.Raise(team);
                foreach (var item in new[] { "item.stone_brick", "item.planks", "item.steel", "item.gear", "item.coil", "item.cloth" }) a.VillageDeposit(team, item, 100);
                foreach (var item in VillageRules.FoodItems().Take(3)) a.VillageDeposit(team, item, 5);
                var house = SpawnNow45(HousingRules.Tenement, _world.Player.WorldX + 10, _world.Player.WorldZ, null);
                var f = house.GetFootprint();
                SpawnNow45(VillageRules.Well, f.CenterX, f.Z1 + 8, null);
                bool ordered = await WaitFor(() => !InGame || house.Upgrade != null, 90);
                a.Handle(NetConst.HostNetId, new DebugUpgradeCommand(house.Id, 1000));
                if (UpgradeRules.Level(house) < 2)
                {
                    a.SupplyUpgradeNow(house);
                    a.AddUpgradeWork(house, 1000);
                }
                GD.Print($"[mp] housing46: host upgrade ordered by the guest {ordered}, level {UpgradeRules.Level(house)} ok={ordered && UpgradeRules.Level(house) == 2}");
                await MpMeet49("housing46 need", dir); // the guest has looked at the unmet need
                PowerFor46(house);
                await WaitFor(() => !InGame || HousingRules.HasPower(house), 10);
                var u = a.Units.Get(a.SpawnWorker(team, f.CenterX, f.Z0 - 2));
                var away = a.Units.Get(a.SpawnWorker(team, f.CenterX + 300, f.CenterZ));
                a.NightRestEnabled = true;
                a.Clock.Frozen = false;
                a.Clock.TotalHours = Math.Floor(a.Clock.TotalHours / 24) * 24 + 24 + 22;
                bool inside = await WaitFor(() => !InGame || u.Home != 0 && u.Activity == UnitActivity.Inside, 40);
                bool rests = await WaitFor(() => !InGame || a.NightResting(away.Id), 10) && away.Home == 0;
                await Wait(5);
                a.Clock.TotalHours += 10;
                bool rested = await WaitFor(() => !InGame || u.Rested, 90);
                GD.Print($"[mp] housing46: host worker slept {inside} in {BuildingDatabase.Get(a.Buildings.Get(u.SleptAt)?.Def)?.Name}, rested {rested}; far worker rests in place {rests} ok={inside && rested && rests && InGame}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                await WaitFor(() => !InGame || Of(HousingRules.Tenement) != null && Of(VillageRules.Well) != null && _session.Village.Count(team, "item.steel") >= 10, 60);
                var def = BuildingDatabase.Get(HousingRules.Tenement);
                long id = Of(HousingRules.Tenement).Id;
                Building House() => _session.Buildings.Get(id);
                // 0.49: the capacity comes with a message of its own, after the houses: read before it, "+10" was counted from the old one.
                await WaitFor(() => !InGame || _session.Village.Population(team).Capacity == VillageRules.Capacity(_session.Buildings.All, team), 30);
                int cap0 = _session.Village.Population(team).Capacity;
                _session.Actions.Send(new UpgradeBuildingCommand(id));
                bool up = await WaitFor(() => !InGame || UpgradeRules.Level(House()) == 2, 60);
                bool cap = await WaitFor(() => !InGame || _session.Village.Population(team).Capacity == cap0 + 10, 10);
                await Wait(1);
                int tier = (int)(_world.Buildings.NodeOf(id)?.GetNodeOrNull<Node3D>("Model")?.GetMeta("houseTier", -1) ?? -1);
                GD.Print($"[mp] housing46: guest upgrade {up}, {HousingRules.Places(House(), def)} places, capacity +10 {cap}, look {tier} ok={up && cap && tier == 1 && InGame}");
                string Needs() => string.Join(",", HousingRules.Needs(House(), def, _session.Buildings.All, _session.Village).Select(n => n.Met));
                string before = Needs();
                await MpMeet49("housing46 need", dir); // now the host brings the power
                bool met = await WaitFor(() => !InGame || Needs() == "True,True,True", 60);
                GD.Print($"[mp] housing46: guest needs '{before}' -> '{Needs()}' ok={before == "True,True,False" && met && InGame}");
                bool rested = await WaitFor(() => !InGame || _session.Units.All.Any(u => HousingRules.IsRested(u, _session.Clock.Day)), 150);
                GD.Print($"[mp] housing46: guest sees the rested worker ok={rested && InGame}");
                await Wait(1);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] housing46: failed {e.Message} ok=False");
        }
        finally
        {
            _housing46Done = true;
        }
    }
}
