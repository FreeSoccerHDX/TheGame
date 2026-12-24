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

// 0.45 housing (rules: src/Game/Housing45.cs): tour step "housing45" and multiplayer group "housing45" (tools/mp_test.ps1).
public partial class Main
{
    bool _housing45Done;

    /// <summary>
    /// Tour step "housing45": pictures of the house levels, Langhaus and Steinhaus (front, side); the house is upgraded to
    /// level 3 (model, places, age lock); the house window with met and unmet needs; a worker sleeps in the Steinhaus and
    /// has the bonus in his window; the variants of the "Wohnhaus" card. Prints "[auto] housing45: … ok=…".
    /// </summary>
    async Task TourHousing45(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var clock = _authority?.Clock;
        if (clock == null || _world?.Player == null || SizesArea(_world.Player.WorldX + 90, _world.Player.WorldZ) is not { } area)
        {
            GD.Print("[auto] housing45: setup ok=False");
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
            _world.TeleportPlayer(f.X1 + 0.8, f.Z0 - 1.4);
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
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies();
            clock.Frozen = true;
            clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 36; // noon
            CloseWindows49();
            var clear = new List<(int, int)>();
            for (int z = gz - 14; z <= gz + 16; z++)
            for (int x = gx - 12; x <= gx + 24; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);

            // 1) The looks: three levels side by side, then each type.
            var house = Put(VillageRules.House, gx - 8, gz);
            var l2 = Put(VillageRules.House, gx - 3, gz, 1);
            var l3 = Put(VillageRules.House, gx + 2, gz, 2);
            var lh = Put(HousingRules.Longhouse, gx + 8, gz);
            var sh = Put(HousingRules.StoneHouse, gx + 18, gz);
            await Frames(4);
            Node3D Model(Building b) => _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model");
            bool models = made.All(b => Model(b) != null) && made.All(b => Math.Abs(Model(b).Scale.X - 1f) < 0.01f);
            GD.Print($"[auto] housing45: all five looks have a model at scale 1 ok={models}");
            await Look(l2, "housing45_levels", 20f);
            await Look(house, "housing45_hut", 10f);
            await Look(l2, "housing45_house", 10f);
            await Look(l3, "housing45_big", 11f);
            await Look(lh, "housing45_longhouse", 13f);
            await Look(sh, "housing45_stonehouse", 14f);

            // 2) The upgrade on the same house: locked in the first age, then level 2 and 3 with a new look.
            foreach (var item in new[] { "item.wood", "item.planks", "item.stone", "item.cloth" }) _authority.VillageDeposit(team, item, 100);
            foreach (var item in VillageRules.FoodItems().Take(3)) _authority.VillageDeposit(team, item, 5);
            Age("age.settlement");
            _world.TeleportPlayer(house.GetFootprint().CenterX, house.GetFootprint().Z0 - 1.4);
            await Frames(3);
            UseBuildingNow(house);
            await Wait(0.8);
            var up = FindUpgrade45(_hud);
            string locked = up?.DetailText ?? "-";
            bool lockOk = up is { Visible: true } && up.UpgradeButton.Disabled && locked.Contains("Zeitalter Dorf") && up.EffectsText.Contains("5");
            await Shot(dir, "housing45_locked");
            GD.Print($"[auto] housing45: Siedlung: upgrade locked '{locked.Split('\n')[0]}', effect '{up?.EffectsText}' ok={lockOk}");
            Age("age.craft");
            int cap0 = VillageRules.Capacity(_session.Buildings.All, team);
            for (int level = 2; level <= 3; level++)
            {
                _session.Actions.Send(new UpgradeBuildingCommand(house.Id));
                await WaitFor(() => house.Upgrade != null, 5);
                _session.Actions.Send(new DebugUpgradeCommand(house.Id, 1000));
                int want = level;
                bool done = await WaitFor(() => UpgradeRules.Level(house) == want && house.Upgrade == null, 5);
                await Wait(0.8);
                var def = BuildingDatabase.Get(house.Def);
                int tier = (int)(Model(house)?.GetMeta("houseTier", -1) ?? -1);
                int cap = VillageRules.Capacity(_session.Buildings.All, team);
                bool ok = done && tier == level - 1 && cap == cap0 + 2 * (level - 1) && (HousingSection.Last?.PlacesText ?? "").Contains($"/ {HousingRules.Places(house, def)} ");
                GD.Print($"[auto] housing45: upgraded to level {level} '{HousingRules.NameOf(house, def)}', look {tier}, '{HousingSection.Last?.PlacesText}', capacity {cap0} -> {cap} ok={ok}");
            }
            await Wait(6); // the age banner goes
            await Shot(dir, "housing45_window_level3");

            // 3) The needs in the window: no well near the Steinhaus, then one.
            _world.TeleportPlayer(sh.GetFootprint().CenterX, sh.GetFootprint().Z0 - 1.4);
            await Frames(3);
            UseBuildingNow(sh);
            await WaitFor(() => HousingSection.Last?.BuildingId == sh.Id, 5);
            await Wait(0.8);
            string needs0 = HousingSection.Last?.NeedsText ?? "", bonus0 = HousingSection.Last?.BonusText ?? "";
            await Shot(dir, "housing45_needs_missing");
            Put(VillageRules.Well, gx + 18, gz + 9);
            await Wait(1);
            string needs1 = HousingSection.Last?.NeedsText ?? "", bonus1 = HousingSection.Last?.BonusText ?? "";
            await Shot(dir, "housing45_needs_met");
            bool needsOk = needs0.Contains("✓ 3 Sorten") && needs0.Contains("✗ Brunnen") && bonus0.Contains("es fehlt: Brunnen") && !needs1.Contains('✗') && bonus1.StartsWith("Hausbonus");
            GD.Print($"[auto] housing45: needs '{needs0.Replace('\n', '|')}' / '{bonus0}' -> '{needs1.Replace('\n', '|')}' / '{bonus1}' ok={needsOk}");
            _hud.Storage.Close();
            CloseWindows49();

            // 4) A night in the Steinhaus: the worker goes in, comes out rested, the window shows it.
            clock.Frozen = false;
            _authority.NightRestEnabled = true;
            clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 22;
            var sf = sh.GetFootprint();
            long id = _authority.SpawnWorker(team, sf.CenterX + 1.5, sf.Z0 - 3);
            units.Add(id);
            var u = _authority.Units.Get(id);
            bool inside = await WaitFor(() => u.Home == sh.Id && u.Activity == UnitActivity.Inside, 40);
            await Wait(5);
            clock.TotalHours += 10;
            bool awake = await WaitFor(() => u.Home == 0, 90);
            _world.Units.SelectOnly(id);
            bool shown = await WaitFor(() => _world.Units.Panel.RestedText.Length > 0, 5);
            await Shot(dir, "housing45_rested");
            string text = _world.Units.Panel.RestedText;
            bool rested = inside && awake && shown && Math.Abs(_authority.RestFactor(u) - 1 - HousingRules.WorkBonus) < 1e-6;
            GD.Print($"[auto] housing45: slept in the Steinhaus {inside}, awake {awake}, '{text}', factor {_authority.RestFactor(u)} ok={rested}");
            _world.Units.ClearSelection();

            // 5) The three types behind one card.
            Age("age.castle");
            var menu = _hud.Build;
            menu.Open();
            menu.ShowCategory(VillageRules.Category);
            await Wait(7); // the age banner goes
            var variants = menu.GroupVariants(VillageRules.House);
            Click(menu.GroupArrowRect(VillageRules.House).GetCenter());
            await Frames(3);
            bool drop = menu.GroupOpen(VillageRules.House) && variants.SequenceEqual(new[] { VillageRules.House, HousingRules.Longhouse, HousingRules.StoneHouse });
            await Shot(dir, "housing45_menu");
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            GD.Print($"[auto] housing45: card Wohnhaus with {string.Join(", ", variants)} ok={drop}");
            GD.Print($"[auto] housing45: all ok={models && lockOk && needsOk && rested && drop}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] housing45: failed {e.Message} ok=False");
        }
        finally
        {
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

    static UpgradeSection FindUpgrade45(Node n)
    {
        if (n is UpgradeSection { Visible: true } s && s.IsVisibleInTree()) return s;
        foreach (var c in n.GetChildren())
            if (FindUpgrade45(c) is { } f) return f;
        return null;
    }

    // ---------------------------------------------------------------- multiplayer ("housing45")

    /// <summary>
    /// MP group "housing45": the guest (same clan) orders the upgrade of the host's house and sees level 2 with 7 places; he
    /// sees the Langhaus's needs turn green when the host builds a well, and a worker rested after the night.
    /// Prints "[mp] housing45: host …" / "[mp] housing45: guest …".
    /// </summary>
    async Task MpHousing45(string role, IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            Building Of(string def) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.Construction == null && VillageRules.TeamOf(b) == team);
            if (role == "ho5a")
            {
                var a = _authority;
                double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
                a.SetJobPriorities(team, JobRules.OffPriorities);
                a.Tech.Team(team).Age = "age.craft";
                a.Tech.Raise(team);
                foreach (var item in new[] { "item.wood", "item.planks", "item.stone", "item.cloth" }) a.VillageDeposit(team, item, 100);
                foreach (var item in VillageRules.FoodItems().Take(2)) a.VillageDeposit(team, item, 5);
                var tc = Of(VillageRules.TownCenter) ?? SpawnNow45(VillageRules.TownCenter, hx + 8, hz, null);
                var f = tc.GetFootprint();
                var lh = SpawnNow45(HousingRules.Longhouse, f.CenterX + 14, f.CenterZ + 4, null);
                var house = SpawnNow45(VillageRules.House, f.CenterX - 14, f.CenterZ + 4, null);
                bool ordered = await WaitFor(() => !InGame || house.Upgrade != null, 90);
                a.Handle(NetConst.HostNetId, new DebugUpgradeCommand(house.Id, 1000));
                if (UpgradeRules.Level(house) < 2)
                {
                    a.SupplyUpgradeNow(house);
                    a.AddUpgradeWork(house, 1000);
                }
                GD.Print($"[mp] housing45: host upgrade ordered by the guest {ordered}, level {UpgradeRules.Level(house)} ok={ordered && UpgradeRules.Level(house) == 2}");
                await MpMeet49("housing45 need", dir); // the guest has looked at the unmet need
                SpawnNow45(VillageRules.Well, f.CenterX + 14, f.CenterZ + 14, null);
                var lf = lh.GetFootprint();
                var u = a.Units.Get(a.SpawnWorker(team, lf.CenterX, lf.Z0 - 2));
                a.NightRestEnabled = true;
                a.Clock.Frozen = false;
                a.Clock.TotalHours = Math.Floor(a.Clock.TotalHours / 24) * 24 + 24 + 22;
                bool inside = await WaitFor(() => !InGame || u.Home != 0 && u.Activity == UnitActivity.Inside, 40);
                await Wait(5);
                a.Clock.TotalHours += 10;
                bool rested = await WaitFor(() => !InGame || u.Rested, 90);
                GD.Print($"[mp] housing45: host worker slept {inside} in {BuildingDatabase.Get(a.Buildings.Get(u.SleptAt)?.Def)?.Name}, rested {rested} ok={inside && rested && InGame}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                await WaitFor(() => !InGame || Of(VillageRules.House) != null && Of(HousingRules.Longhouse) != null && _session.Village.Count(team, "item.wood") >= 25, 60);
                var house = Of(VillageRules.House);
                var def = BuildingDatabase.Get(VillageRules.House);
                // 0.49: the capacity comes with a message of its own, after the houses: read before it, "+2" was counted from the old one.
                await WaitFor(() => !InGame || _session.Village.Population(team).Capacity == VillageRules.Capacity(_session.Buildings.All, team), 30);
                int cap0 = _session.Village.Population(team).Capacity;
                _session.Actions.Send(new UpgradeBuildingCommand(house.Id));
                bool up = await WaitFor(() => !InGame || UpgradeRules.Level(_session.Buildings.Get(house.Id)) == 2, 60);
                bool cap = await WaitFor(() => !InGame || _session.Village.Population(team).Capacity == cap0 + 2, 10);
                await Wait(1);
                int tier = (int)(_world.Buildings.NodeOf(house.Id)?.GetNodeOrNull<Node3D>("Model")?.GetMeta("houseTier", -1) ?? -1);
                GD.Print($"[mp] housing45: guest upgrade {up}, {HousingRules.Places(_session.Buildings.Get(house.Id), def)} places, capacity +2 {cap}, look {tier} ok={up && cap && tier == 1 && InGame}");
                var lh = Of(HousingRules.Longhouse);
                var ldef = BuildingDatabase.Get(HousingRules.Longhouse);
                string Needs() => string.Join(",", HousingRules.Needs(lh, ldef, _session.Buildings.All, _session.Village).Select(n => n.Met));
                string before = Needs();
                await MpMeet49("housing45 need", dir); // now the host builds the well
                bool met = await WaitFor(() => !InGame || Needs() == "True,True", 60);
                GD.Print($"[mp] housing45: guest needs '{before}' -> '{Needs()}' ok={before == "True,False" && met && InGame}");
                bool rested = await WaitFor(() => !InGame || _session.Units.All.Any(u => HousingRules.IsRested(u, _session.Clock.Day)), 150);
                var r = _session.Units.All.FirstOrDefault(u => u.Rested);
                GD.Print($"[mp] housing45: guest sees the rested worker '{HousingRules.RestedText(r, _session.Clock.Day)}' ok={rested && InGame}");
                await Wait(1);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] housing45: failed {e.Message} ok=False");
        }
        finally
        {
            _housing45Done = true;
        }
    }
}
