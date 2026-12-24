using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Automated checks of the 0.14 animal husbandry (rules in src/Game/Herds.cs, authority in
// src/Net/GameAuthority.Herds.cs, view in src/World/HerdModels.cs): single-player tour step and
// multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "animals"; list village,jobs,food before it): places a chicken coop and a
    /// pasture with the build menu ("Nahrung" tab), workers next to them, "Nahrung" and "Transport" on. Each comes with
    /// two animals; the herd is raised (debug) so the herders shear, collect eggs and slaughter the surplus; the drawn
    /// animals match the count and wander (screenshots "animals", "animals_coop"); the building window shows the herd
    /// (screenshot "animals_window"); wool reaches the stockpile; the hero works at the coop. Prints "[auto] animals: … ok=…".
    /// </summary>
    async Task TourAnimals(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] animals: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var produced = new List<(long Building, string Item, int Count)>();
        void OnProduced(Building b, string item, int n) => produced.Add((b.Id, item, n));
        _authority.FoodProduced += OnProduced;
        var tech = _authority.Tech.Team(team);
        string age0 = tech.Age;
        try
        {
            if (TechRules.AgeIndex(tech) < TechDatabase.AgeIndex("age.craft")) // 0.49: the pasture
            {
                tech.Age = "age.craft";
                _authority.Tech.Raise(team);
            }
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.planks", 30);

            // 1) Coop and pasture with the build menu, side by side.
            async Task<Building> Place(string def, double nearX, double nearZ, int radius)
            {
                var d = BuildingDatabase.Get(def);
                var cell = FoodCell(d, nearX, nearZ, radius);
                if (cell is not { } c) return null;
                var f = Footprint.Of(d, c.X, c.Z, 0);
                _world.TeleportPlayer(f.CenterX, f.Z0 - 2.0);
                await Frames(2);
                menu.Open();
                menu.Select(def);
                await Frames(2);
                menu.PlaceAt(c.X, c.Z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def && o.X == c.X && o.Z == c.Z);
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                return b;
            }
            Building pasture = null, coop = null;
            // On open ground near the town centre: where the step before left the hero (after "mine" at the foot of a cliff)
            // the coop came to stand on the cliff: the henwife went the right way around, 87 s for 8 m as the crow flies.
            var home = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team)?.GetFootprint();
            double nearX = home?.CenterX ?? p.WorldX, nearZ = home?.CenterZ ?? p.WorldZ;
            var starts = new List<(double X, double Z)>();
            if (OpenGround(BuildingDatabase.Get(HerdRules.Pasture), nearX + 24, nearZ + 6, 12, 240, noUnits: true) is { } wide) starts.Add((wide.X, wide.Z));
            starts.Add((p.WorldX + 10, p.WorldZ + 6));
            if (FindPlace(h => h > 1.5f && h < 8f, near: (p.WorldX, p.WorldZ)) is { } flat) starts.Add(flat);
            foreach (var (sx, sz) in starts)
            {
                pasture = await Place(HerdRules.Pasture, sx, sz, 24);
                if (pasture == null) continue;
                var pf0 = pasture.GetFootprint();
                coop = await Place(HerdRules.Coop, pf0.X1 + 3, pf0.Z0 + 1.5, 12);
                if (coop != null) break;
            }
            // A storehouse next to them: the carriers' drop-off (the town centre may be far away after the food step).
            var lager = pasture != null ? await Place(VillageRules.Storehouse, pasture.GetFootprint().X0 - 4, pasture.GetFootprint().CenterZ, 16) : null;
            menu.Open();
            menu.Select(HerdRules.Pasture);
            await Frames(2);
            bool tab = menu.Category == FoodRules.Category;
            menu.Close();
            if (pasture == null || coop == null)
            {
                GD.Print($"[auto] animals: pasture #{pasture?.Id} coop #{coop?.Id} not placed ok=False");
                return;
            }
            await WaitUntil(() => pasture.Construction == null && coop.Construction == null && _authority.HerdOf(pasture) != null && _authority.HerdOf(coop) != null, 10);
            var ph = _authority.HerdOf(pasture);
            var ch = _authority.HerdOf(coop);
            GD.Print($"[auto] animals: placed pasture #{pasture.Id} and coop #{coop.Id}, storehouse #{lager?.Id} (tab '{menu.Category}'), herds {ph?.Count} sheep, {ch?.Count} hens ({_authority.FoodStatus(pasture)}) ok={tab && ph?.Count == HerdRules.Sheep.Start && ch?.Count == HerdRules.Chickens.Start}");
            if (ph == null || ch == null) return;

            // 2) Herders and carriers through the job board.
            var pf = pasture.GetFootprint();
            var cf = coop.GetFootprint();
            _authority.SpawnWorker(team, pf.CenterX, pf.Z0 - 1.5);
            _authority.SpawnWorker(team, cf.CenterX, cf.Z0 - 1.5);
            for (int i = 0; i < 3; i++) _authority.SpawnWorker(team, pf.X0 - 1.5, pf.Z0 + 2 + i * 1.5);
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = JobRules.MaxPriority,
            });
            await WaitUntil(() => _authority.WorkersAt(pasture.Id) > 0 && _authority.WorkersAt(coop.Id) > 0, 40);
            Unit HerderAt(Building b) => _authority.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == b.Id);
            var shepherd = HerderAt(pasture);
            var henwife = HerderAt(coop);
            // Employed is not enough: they must have arrived (WorkersAt), or the herd below waits for somebody on his way.
            bool atWork = _authority.WorkersAt(pasture.Id) > 0 && _authority.WorkersAt(coop.Id) > 0;
            string Where(Unit u, Building b) => u == null ? "nobody" : Inv($"#{u.Id} {Dist(u.X, u.Z, b.GetFootprint().CenterX, b.GetFootprint().CenterZ):0} m away, {u.Activity}, resting {u.Resting}, '{UnitRules.JobText(u)}'");
            GD.Print($"[auto] animals: herders at work: pasture {Where(shepherd, pasture)}, coop {Where(henwife, coop)} ok={shepherd != null && henwife != null && atWork}");
            if (shepherd == null || henwife == null) return;

            // 3) A full herd plus one (surplus) and wool / eggs ready: the herders shear, collect and slaughter.
            int meat0 = GameAuthority.StoredCount(pasture, HerdRules.Meat);
            _authority.DebugHerd(pasture.Id, 0, HerdRules.Sheep.Capacity + 1);
            _authority.DebugHerd(coop.Id, 0, HerdRules.Chickens.Capacity);
            _authority.DebugHerd(pasture.Id, 60);
            _authority.DebugHerd(coop.Id, 40);
            _world.TeleportPlayer(pf.CenterX, pf.CenterZ + 1.0); // inside the pasture (it is walkable)
            rig.RotateTo(0f);
            rig.ZoomTo(15f, 48f);
            rig.SnapToTarget();
            await Wait(1.0);
            var pView = HerdModels.ViewOf(_world.Buildings.GetNodeOrNull<Node3D>($"Building{pasture.Id}"));
            var cView = HerdModels.ViewOf(_world.Buildings.GetNodeOrNull<Node3D>($"Building{coop.Id}"));
            var tasks = new HashSet<string>();
            bool countMatch = true, someWalk = false, someStand = false;
            ulong t0 = SimMsec();
            bool shot = false;
            int Made(Building b, string item) => produced.Where(e => e.Building == b.Id && e.Item == item).Sum(e => e.Count);
            // Until the herders have done all of it, not for a fixed time; at least 8 s, so that the animals are seen walking and grazing.
            bool Done() => someWalk && someStand && Made(pasture, HerdRules.Wool) >= 3 && Made(coop, HerdRules.Egg) >= 2 && ph.Count <= HerdRules.Sheep.Capacity
                && GameAuthority.StoredCount(pasture, HerdRules.Meat) - meat0 >= HerdRules.Sheep.MeatPerAnimal && tasks.Contains("Schafe scheren") && tasks.Contains("Eier einsammeln");
            while ((SimMsec() - t0) / 1000.0 is var s && s < 90 && (s < 8 || !Done()))
            {
                foreach (var u in new[] { shepherd, henwife })
                    if (HerdRules.TaskText(u.Want) is { } text) tasks.Add(text);
                if (pView != null)
                {
                    someWalk |= pView.Walking > 0;
                    someStand |= pView.Walking < pView.AnimalCount;
                }
                if (!shot && (SimMsec() - t0) > 6000 && shepherd.Want is HerdRules.Shear && shepherd.Activity == UnitActivity.Work)
                {
                    _world.Units?.Select(new[] { shepherd.Id });
                    await Shot(dir, "animals");
                    shot = true;
                }
                await Wait(0.1);
            }
            if (!shot) await Shot(dir, "animals");
            await Wait(0.6);
            countMatch = pView != null && pView.AnimalCount == _session.Buildings.Get(pasture.Id)?.Food?.Herd?.Count;
            int meat = GameAuthority.StoredCount(pasture, HerdRules.Meat) - meat0;
            int wool = produced.Where(e => e.Building == pasture.Id && e.Item == HerdRules.Wool).Sum(e => e.Count);
            int eggs = produced.Where(e => e.Building == coop.Id && e.Item == HerdRules.Egg).Sum(e => e.Count);
            if (!Done()) GD.Print($"[auto] animals: after 90 s: shepherd {Where(shepherd, pasture)}, henwife {Where(henwife, coop)}");
            GD.Print($"[auto] animals: sheep drawn {pView?.AnimalCount} (herd {ph.Count}), walking and grazing {someWalk}/{someStand}, tasks ({string.Join(", ", tasks)}), wool {wool}, eggs {eggs}, surplus slaughtered: meat {meat} ({ph.Slaughtered} sheep), {_authority.FoodStatus(pasture)} ok={pView != null && countMatch && someWalk && someStand && wool >= 3 && eggs >= 2 && meat == HerdRules.Sheep.MeatPerAnimal && ph.Count == HerdRules.Sheep.Capacity && tasks.Contains("Schafe scheren") && tasks.Contains("Eier einsammeln")}");

            // 4) The coop close up.
            _world.TeleportPlayer(cf.X1 + 1.2, cf.Z0 - 1.2); // beside the run (not under the pointer), the camera looks over it to the henhouse
            rig.RotateTo(Mathf.Pi);
            rig.ZoomTo(6f, 48f);
            rig.SnapToTarget();
            await Wait(1.5);
            await Shot(dir, "animals_coop");
            GD.Print($"[auto] animals: hens drawn {cView?.AnimalCount} (herd {ch.Count}), sounds played: sheep {pView?.Sounds}, hens {cView?.Sounds} ok={cView?.AnimalCount == ch.Count && (pView?.Sounds ?? 0) + (cView?.Sounds ?? 0) > 0}");

            // 5) The building window of the pasture (second click: storage and herd).
            _world.TeleportPlayer(pf.CenterX, pf.Z0 - 1.2);
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 45f);
            rig.SnapToTarget();
            await Frames(2);
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _hud.Storage.Open(pasture.Id);
            await Wait(1.0);
            string countText = _hud.Storage.Herd.CountText, detail = _hud.Storage.Herd.DetailText;
            await Shot(dir, "animals_window");
            _hud.Storage.Close();
            CloseWindows49();
            GD.Print($"[auto] animals: window '{countText}' / '{detail.Replace('\n', '|')}' slaughter switch {_hud.Storage.Herd.SlaughterOn} ok={countText == $"Schafe {ph.Count} / {HerdRules.Sheep.Capacity}" && detail.Contains("Weide") && _hud.Storage.Herd.SlaughterOn}");

            // 6) Carriers take the wool to the stockpile (it stays a resource there).
            int stock0 = _authority.VillageCount(team, HerdRules.Wool);
            _authority.DebugHerd(pasture.Id, 120);
            bool carried = false;
            await WaitUntil(() =>
            {
                carried |= _authority.Units.All.Any(u => u.Order == UnitOrder.Carry && u.Source == pasture.Id && u.Carry == HerdRules.Wool);
                return _authority.VillageCount(team, HerdRules.Wool) > stock0;
            }, 150); // the job may fall to a carrier at the town centre about 130 m away: 60 s was just his way there
            int stock = _authority.VillageCount(team, HerdRules.Wool);
            GD.Print($"[auto] animals: wool in the stockpile {stock0} -> {stock} (a carrier took it from the pasture {carried}, pasture holds {GameAuthority.StoredCount(pasture, HerdRules.Wool)}) ok={stock > stock0}");

            // 7) 0.34: the hero does not work at the coop (only on the field); the command is refused.
            _world.TeleportPlayer(cf.CenterX, cf.Z0 - 1.2);
            await Frames(2);
            int done0 = _authority.HeroWorkDone;
            _session.Actions.Send(new HeroWorkCommand(coop.Id));
            await Wait(0.5);
            bool refused = _authority.HeroWorkOf(NetConst.HostNetId) == 0 && !p.IsHeroWorking && _authority.HeroWorkDone == done0;
            GD.Print($"[auto] animals: hero work at the coop refused (only on the field) {refused} ok={refused}");
        }
        finally
        {
            _authority.FoodProduced -= OnProduced;
            tech.Age = age0;
            _authority.Tech.Raise(team);
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _world?.Units?.Select(null);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, string> _mpHerdSeen = new();

    static string HerdLine(Building b)
    {
        var h = b.Food?.Herd;
        return Inv($"#{b.Id} {b.Def} count={h?.Count ?? -1} slaughter={h?.Slaughter} egg={GameAuthority.StoredCount(b, HerdRules.Egg)} meat={GameAuthority.StoredCount(b, HerdRules.Meat)} wool={GameAuthority.StoredCount(b, HerdRules.Wool)}");
    }

    /// <summary>Logs what a player sees of the herds (tools/mp_test.ps1): "[mp] herd= / herd~ #id def count=N slaughter=B egg=E meat=M wool=W".</summary>
    void MpWatchHerds()
    {
        void OnBuilding(Building b, char mark)
        {
            if (!HerdRules.IsHerd(b.Def) || b.Food?.Herd == null) return;
            string line = HerdLine(b);
            if (_mpHerdSeen.TryGetValue(b.Id, out var last) && last == line) return;
            _mpHerdSeen[b.Id] = line;
            GD.Print($"[mp] herd{mark} {line}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b, '=');
        _session.Buildings.Added += b => OnBuilding(b, '~');
        _session.Buildings.Changed += b => OnBuilding(b, '~');
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"): places a chicken coop with the build menu (wood granted), a worker
    /// and "Nahrung" on; one hen above the capacity (debug) is slaughtered by the herder (meat), eggs (debug time jump)
    /// are collected into the coop's storage; "Überschuss schlachten" off and one hen bought for Nahrung (HerdCommand).
    /// Everything is checked on the mirror. "Nahrung" back to "Aus". Prints "[mp] animals: …".
    /// </summary>
    async Task MpAnimals()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(HerdRules.Coop);
        var k = HerdRules.Chickens;
        int need = def?.Cost.FirstOrDefault(c => c.Item == "item.wood")?.Amount ?? 15;
        string result = "no coop";
        bool ok = false;
        try
        {
            if (store.Count(team, "item.wood") < need)
            {
                _session.Actions.Send(new DebugGrantCommand("item.wood", need - store.Count(team, "item.wood")));
                await WaitFor(() => !InGame || store.Count(team, "item.wood") >= need, 5);
            }
            if (!InGame) return;
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (5, -6), (-9, -6), (7, 9), (-6, 10), (11, -1), (-11, 3) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var coop = Found();
            if (coop == null)
            {
                result = $"coop not placed: {problem}";
                return;
            }
            HerdState Herd() => _session.Buildings.Get(coop.Id)?.Food?.Herd;
            int Stored(string item) => GameAuthority.StoredCount(_session.Buildings.Get(coop.Id), item);
            bool started = await WaitFor(() => !InGame || Herd() != null, 20); // finished (a site in some worlds) with its two hens
            int start = Herd()?.Count ?? -1;
            // A herder: a worker of its own, then "Nahrung" on.
            int before = _session.Units.Count;
            var cf = coop.GetFootprint();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, cf.CenterX, cf.Z0 - 1.5));
            await WaitFor(() => !InGame || _session.Units.Count > before, 5);
            _session.Actions.Send(new JobPriorityCommand("food", JobRules.MaxPriority));
            Unit Herder() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == coop.Id);
            bool employed = await WaitFor(() => !InGame || Herder() != null, 30);
            if (!InGame) return;
            // Surplus: one hen above the capacity → slaughtered, meat in the coop.
            _session.Actions.Send(new DebugHerdCommand(coop.Id, 0, k.Capacity + 1));
            bool slaughtered = await WaitFor(() => !InGame || (Herd()?.Count == k.Capacity && Stored(HerdRules.Meat) >= k.MeatPerAnimal), 40);
            // Eggs: a time jump, the herder collects them.
            _session.Actions.Send(new DebugHerdCommand(coop.Id, 40));
            bool laid = await WaitFor(() => !InGame || Stored(HerdRules.Egg) >= 2, 40);
            string seenTask = HerdRules.TaskText(Herder()?.Want) ?? "-";
            if (!laid && Herder() is { } hu) // diagnostics: where the herder is and what he does
                seenTask += FormattableString.Invariant($" (herder at ({hu.X:0.0}, {hu.Z:0.0}) {hu.Activity}, coop {cf.X0},{cf.Z0}..{cf.X1},{cf.Z1}, product {Herd()?.Product:0.0})");
            if (!InGame) return;
            // The switch and buying one hen for Nahrung.
            _session.Actions.Send(new HerdCommand(coop.Id, Slaughter: false));
            _session.Actions.Send(new DebugHerdCommand(coop.Id, 0, 3));
            _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, k.BuyCost));
            bool off = await WaitFor(() => !InGame || (Herd()?.Slaughter == false && Herd()?.Count == 3 && store.Count(team, VillageRules.Food) >= k.BuyCost), 10);
            int food0 = store.Count(team, VillageRules.Food);
            _session.Actions.Send(new HerdCommand(coop.Id, Buy: true));
            bool bought = await WaitFor(() => !InGame || (Herd()?.Count == 4 && store.Count(team, VillageRules.Food) == food0 - k.BuyCost), 10);
            if (!InGame) return;
            ok = started && start == k.Start && employed && slaughtered && laid && off && bought;
            result = $"coop #{coop.Id} herder #{Herder()?.Id} start={start} employed={employed} slaughtered={slaughtered} laid={laid} task={seenTask} off={off} bought={bought} final: {HerdLine(_session.Buildings.Get(coop.Id))}";
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("food", 0));
                GD.Print($"[mp] animals: {result} ok={ok}");
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
