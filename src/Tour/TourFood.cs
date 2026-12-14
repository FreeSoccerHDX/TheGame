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

// Automated checks of the food chain and forestry (0.12, stage 32): single-player tour step and
// multiplayer test step. Workers are employed by the job board (priority "Nahrung"), carriers by
// "Transport"; growth is sped up by moving the growth timers (DebugFoodAdvance).
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), after TourJobs: at a shore the player places a fisher's hut,
    /// field, mill, hunting lodge and gatherer's hut with the build menu ("Nahrung" tab, screenshot
    /// "food_menu"), a storehouse and a forester. Idle workers next to them are employed by the job board
    /// ("Nahrung" and "Transport" on): the field is sown and (time jump) ripens, carriers bring its grain
    /// into the mill, the mill bakes bread with a turning sail, carriers take fish, Jagdfleisch and apples
    /// to the store (screenshots "food", "food_produce"). Then carriers bring saplings from the store and the
    /// forester plants them in his area (screenshot "forester"); they grow into trees (0.13). Priorities go back to "Aus". Prints "[auto] food: … ok=…".
    /// </summary>
    async Task TourFood(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        if (p == null || store == null || _authority == null)
        {
            GD.Print("[auto] food: setup ok=False (no player, village or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var produced = new List<(long Building, string Item, int Count)>();
        void OnProduced(Building b, string item, int n) => produced.Add((b.Id, item, n));
        _authority.FoodProduced += OnProduced;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 80);
            _authority.VillageDeposit(team, "item.planks", 60); // 0.13: school and mill need planks

            // 1) A shore: the fisher's hut must stand close to water.
            var fisherDef = BuildingDatabase.Get(FoodRules.Fisher);
            // Water near the spawn, then the nearest allowed hut cell on its bank.
            // In woods or grassland: the gatherer needs apple trees, the field good ground.
            bool Mild(double x, double z) => _world.Generator.Biomes.At(x, z) is Biome.Forest or Biome.Grassland
                && Broadleaves(x, z) >= 6;
            int Broadleaves(double x, double z)
            {
                int n = 0;
                const int g = Vegetation.TreeGrid;
                long cx = (long)Math.Floor(x / g), cz = (long)Math.Floor(z / g);
                for (long gx = cx - 40 / g; gx <= cx + 40 / g; gx++)
                for (long gz = cz - 40 / g; gz <= cz + 40 / g; gz++)
                    if (Vegetation.TryPlant(_world.Generator, gx, gz, out var plant) && plant.Kind == TreeKind.Broadleaf) n++;
                return n;
            }
            // A dry bank on one side and deeper water on the other: the hut stands there, its boat needs a channel.
            var tried = new List<(double X, double Z)>();
            bool Around(double x, double z, double r, Func<float, bool> ok) =>
                Enumerable.Range(0, 8).Any(i => ok(_world.Generator.Height(x + Math.Cos(i * Math.PI / 4) * r, z + Math.Sin(i * Math.PI / 4) * r)));
            bool Shore(double x, double z) => !tried.Any(t => Dist(t.X, t.Z, x, z) < 40)
                && Around(x, z, 14, h => h > 0.4f) && Around(x, z, 20, h => h < -1.2f) && Mild(x, z);
            var water = FindPlace(h => h < -0.4f, near: (p.WorldX, p.WorldZ), where: Shore);
            (int X, int Z)? fisherCell = null;
            for (int tries = 0; tries < 30 && water is { } wa && fisherCell == null; tries++)
            {
                _world.TeleportPlayer(wa.X, wa.Z);
                await Wait(0.2);
                fisherCell = FoodCell(fisherDef, wa.X, wa.Z, 14);
                tried.Add(wa);
                if (fisherCell == null) water = FindPlace(h => h < -0.4f, near: wa, where: Shore);
            }
            if (fisherCell is not { } fc)
            {
                GD.Print("[auto] food: no shore spot for the fisher's hut ok=False");
                return;
            }
            string farProblem = FoodRules.PlacementProblem(fisherDef, Footprint.Of(fisherDef, fc.X, fc.Z, 0), (x, z) => x < fc.X - 40 ? -2f : 3f, 0f)
                                ?? "allowed far from water";

            // 2) Place the buildings with the build menu ("Nahrung" tab).
            var placed = new Dictionary<string, Building>();
            async Task<Building> Place(string def, double nearX, double nearZ, int radius = 14)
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
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000); // "Dorf" buildings are sites in the tour
                placed[def] = b;
                return b;
            }
            var fisher = await Place(FoodRules.Fisher, fc.X + 1, fc.Z + 1, 2);
            double cx = fc.X + 1, cz = fc.Z + 1;
            // Away from the water: the direction from the shore towards higher ground.
            double best = -1e9, ax = 0, az = 1;
            for (int i = 0; i < 16; i++)
            {
                double a = i * Math.PI / 8, h = _world.Generator.Height(cx + Math.Cos(a) * 10, cz + Math.Sin(a) * 10);
                if (h > best) (best, ax, az) = (h, Math.Cos(a), Math.Sin(a));
            }
            double ox = -az, oz = ax; // sideways
            var field = await Place(FoodRules.Field, cx + ax * 7 + ox * 3, cz + az * 7 + oz * 3);
            var mill = await Place(FoodRules.Mill, cx + ax * 7 - ox * 4, cz + az * 7 - oz * 4);
            var hunter = await Place(FoodRules.Hunter, cx + ax * 13 + ox * 6, cz + az * 13 + oz * 6);
            // The gatherer next to broadleaf trees (apples), as close to the others as possible.
            // 0.13: several candidates (in dense forest on flat land the nearest tree may have no free cell around it).
            double gx0 = cx + ax * 13 - ox * 6, gz0 = cz + az * 13 - oz * 6;
            Building gatherer = null;
            foreach (var apple in _world.Resources.Near(gx0, gz0, 150)
                         .Where(n => n.IsTree && n.Def?.Id == ResourceDatabase.BroadleafTree && !_session.Changes.IsDepleted(n.Id))
                         .OrderBy(n => Dist(n.X, n.Z, gx0, gz0)).Take(40).ToList())
                if ((gatherer = await Place(FoodRules.Gatherer, apple.X, apple.Z + 4, 10)) != null) break;
            menu.Open();
            menu.Select(FoodRules.Field);
            await Frames(2);
            bool tab = menu.Category == FoodRules.Category;
            await Shot(dir, "food_menu");
            menu.Close();
            bool allPlaced = placed.Values.All(b => b != null) && placed.Count == 5;
            GD.Print($"[auto] food: placed {string.Join(", ", placed.Select(kv => $"{kv.Key}=#{kv.Value?.Id.ToString() ?? "-"}"))}, tab '{menu.Category}', far from water '{farProblem}' ok={allPlaced && tab && farProblem == FoodRules.TextNeedsWater}");
            if (!allPlaced) return;

            // 3) A storehouse next to them (drop-off for the carriers) and the forester among trees nearby.
            var lager = await Place(VillageRules.Storehouse, cx + ax * 4 - ox * 11, cz + az * 4 - oz * 11, 16);
            placed.Remove(VillageRules.Storehouse);
            var forestPlace = FindPlace(h => h > 2f && h < 12f, biome: "Wald", near: (cx, cz)) ?? (cx, cz);
            var forDef = BuildingDatabase.Get(FoodRules.Forester);
            var forester = await Place(FoodRules.Forester, forestPlace.X, forestPlace.Z, 16);
            placed.Remove(FoodRules.Forester);
            if (forester == null || lager == null)
            {
                GD.Print($"[auto] food: forester #{forester?.Id} or storehouse #{lager?.Id} not placed ok=False");
                return;
            }
            var ff = forester.GetFootprint(forDef);

            // 4) Real employment through the job board: idle workers next to the buildings, then "Nahrung" and
            // "Transport" on.
            var known = _authority.Units.All.Where(u => u.Team == team && u.Kind == UnitRules.Worker).Select(u => u.Id).ToList();
            var fresh = new List<long>();
            foreach (var b in placed.Values)
            {
                var bf = b.GetFootprint();
                fresh.Add(_authority.SpawnWorker(team, bf.CenterX, bf.Z0 - 1.5));
            }
            fresh.Add(_authority.SpawnWorker(team, ff.CenterX, ff.Z0 - 1.5));
            var lf = lager.GetFootprint();
            for (int i = 0; i < 5; i++) fresh.Add(_authority.SpawnWorker(team, lf.CenterX - 3 + i * 1.5, lf.Z0 - 1.5)); // carriers
            // The older workers (far away at the first village) get a player order: they chop wood there, so the
            // board staffs the new buildings with the idle ones here (it would also send far workers on long trips).
            foreach (var u in _authority.Units.All.Where(u => known.Contains(u.Id)).ToList())
            {
                var tree = _authority.Nodes.Near(u.X, u.Z, 40).Where(n => n.Id.Kind == ResourceKind.Tree && n.Facts.Def != null && !_session.Changes.IsDepleted(n.Id))
                                       .OrderBy(n => Dist(n.Facts.X, n.Facts.Z, u.X, u.Z)).Select(n => (ResourceId?)n.Id).FirstOrDefault();
                var order = tree is { } t && _authority.Nodes.TryGet(t, out var tf)
                    ? new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Gather, tf.X, tf.Z, t)
                    : new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, u.X, u.Z);
                _authority.OrderUnits(NetConst.HostNetId, order);
            }
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = JobRules.MaxPriority,
            });
            var workplaces = placed.Values.Append(forester).ToList();
            await WaitUntil(() => workplaces.All(b => _authority.WorkersAt(b.Id) > 0), 40);
            int staffed = workplaces.Count(b => _authority.WorkersAt(b.Id) > 0);
            var staff = _authority.Units.All.Where(u => u.Order == UnitOrder.Work && workplaces.Any(b => b.Id == u.Target)).ToList();
            bool board = staff.Count > 0 && staff.All(u => u.Auto);
            GD.Print($"[auto] food: job board employed workers at {staffed}/{workplaces.Count} workplaces ({string.Join(", ", staff.Select(u => Inv($"#{u.Id}@{u.Target} {_session.Buildings.Get(u.Target)?.GetFootprint().DistanceTo(u.X, u.Z):0.0} m {u.Activity}{(u.Resting ? " rest" : "")}")))}), automatic {board}, "
                     + $"{staff.Count(u => fresh.Contains(u.Id))} of them the ones next to the buildings, {known.Count} older workers elsewhere ok={staffed == workplaces.Count && board}");

            // 5) The field is sown and grows (time jump), the huts bring their produce home.
            double mx = (cx + mill.X + field.X) / 3 + ax * 3, mz = (cz + mill.Z + field.Z) / 3 + az * 3;
            _world.TeleportPlayer(mx + ax * 6, mz + az * 6);
            rig.RotateTo((float)Math.Atan2(ax, az));
            rig.ZoomTo(30f, 48f);
            rig.SnapToTarget();
            await WaitUntil(() => field.Food?.Stage >= 1, 40);
            bool sown = field.Food?.Stage >= 1;
            _authority.DebugFoodAdvance(field.Id, FoodRules.GrowSeconds * 0.4);
            await Wait(1.5);
            int midStage = FoodModels.CropStageOf(_world.Buildings.GetNodeOrNull<Node3D>($"Building{field.Id}"));
            await Shot(dir, "food_growing");
            GD.Print($"[auto] food: field sown {sown} by the employed farmer (stage now {field.Food?.Stage}, model {midStage}) ok={sown && midStage == field.Food?.Stage && midStage >= 2}");

            // 6) Ripe field; carriers bring the grain into the mill (its "inputs"), the miller bakes with a
            // turning sail, carriers take bread, fish, Jagdfleisch and apples to the store.
            int Made(Building b, string item) => produced.Where(e => e.Building == b?.Id && e.Item == item).Sum(e => e.Count);
            var carriedIn = new HashSet<string>();
            var carriedOut = new HashSet<string>();
            void WatchCarriers()
            {
                foreach (var u in _authority.Units.All)
                {
                    if (u.Order != UnitOrder.Carry || u.CarryCount <= 0 || u.Carry == null) continue;
                    if (u.Target == mill.Id) carriedIn.Add(u.Carry);
                    else if (u.Target == 0 && placed.Values.Any(b => b.Id == u.Source && b.Id != field.Id)) carriedOut.Add(u.Carry);
                }
            }
            // Carriers come when an output is full: one more piece fills each of them.
            foreach (var (b, item) in new[] { (fisher, FoodRules.Fish), (hunter, FoodRules.Venison), (gatherer, FoodRules.Apple), (mill, FoodRules.Bread) })
                if (b != null) _authority.InsertInto(b, item, Math.Max(0, TransportRules.OutputCap(b, BuildingDatabase.Get(b.Def)) - 1 - GameAuthority.StoredCount(b, item)));
            _authority.DebugFoodAdvance(field.Id, FoodRules.GrowSeconds);
            await WaitUntil(() => field.Food?.Stage == FoodRules.RipeStage, 5);
            await Wait(0.6); // the view follows with the next building flush
            int ripeModel = FoodModels.CropStageOf(_world.Buildings.GetNodeOrNull<Node3D>($"Building{field.Id}"));
            await Wait(1.0);
            await Shot(dir, "food");
            bool sails = false;
            int food0 = store.Count(team, VillageRules.Food);
            await WaitUntil(() =>
            {
                WatchCarriers();
                sails |= mill.Food?.Working == true && FoodModels.SailsTurning(_world.Buildings.GetNodeOrNull<Node3D>($"Building{mill.Id}"));
                return carriedIn.Contains(FoodRules.Grain) && sails && produced.Any(e => e.Building == mill.Id && e.Item == FoodRules.Bread)
                       && carriedOut.Count >= 2 && store.Count(team, VillageRules.Food) > food0;
            }, 150);
            string Name(string item) => ItemDatabase.NameOf(item);
            bool chain = carriedIn.Contains(FoodRules.Grain) && sails && Made(mill, FoodRules.Bread) > 0;
            // Carriers serve the outputs one after another: two kinds in the store within the time are enough here.
            bool outs = carriedOut.Count >= 2 && store.Count(team, VillageRules.Food) > food0;
            GD.Print($"[auto] food: ripe model stage {ripeModel}; produced: grain {Made(field, FoodRules.Grain)}, bread {Made(mill, FoodRules.Bread)}, fish {Made(fisher, FoodRules.Fish)} ({_authority.FoodStatus(fisher)}), "
                     + $"Jagdfleisch {Made(hunter, FoodRules.Venison)}, apples {Made(gatherer, FoodRules.Apple)}; carriers into the mill: {string.Join(", ", carriedIn.Select(Name))}, mill working with turning sails {sails}; "
                     + $"carried to the store: {string.Join(", ", carriedOut.Select(Name))}; Nahrung {food0} -> {store.Count(team, VillageRules.Food)} ok={chain && outs && ripeModel == FoodRules.RipeStage}");
            await Shot(dir, "food_produce");

            // 7) 0.13: carriers bring saplings from the store to the forester, who plants them on free ground in
            // his area; they grow into trees (planted trees: WorldChanges, PlantedTreeView).
            // The forester here stands far from any drop-off, so the saplings go straight into his store (the
            // carrier path is covered by the forestry step).
            _authority.InsertInto(forester, ForestryRules.SaplingBroadleaf, 2);
            _authority.InsertInto(forester, ForestryRules.SaplingConifer, 1);
            var (acx, acz) = ForestryRules.AreaCentre(forester);
            List<ResourceId> Planted() => _session.Changes.Find((id, s) => ForestryRules.IsSapling(s) && Dist(s.Plant.X, s.Plant.Z, acx, acz) <= FoodRules.ForestRange + 0.5).Select(kv => kv.Key).ToList();
            _world.TeleportPlayer(ff.CenterX, ff.Z1 + 7);
            rig.RotateTo(0f);
            rig.ZoomTo(24f, 50f);
            rig.SnapToTarget();
            await WaitUntil(() => Planted().Count >= 2, 90);
            var plantedIds = Planted();
            _authority.DebugForestAdvance(FoodRules.SaplingGrowSeconds * 0.55);
            await Wait(2.5);
            var view = _world.Buildings.GetNodeOrNull<PlantedTreeView>("PlantedTrees");
            await Shot(dir, "forester");
            GD.Print($"[auto] food: forester #{forester.Id} (worker employed {_authority.WorkersAt(forester.Id)}) planted {plantedIds.Count} saplings from the store ({_authority.FoodStatus(forester)}), drawn {view?.SaplingCount} ok={plantedIds.Count >= 2 && view?.SaplingCount >= plantedIds.Count}");
            _authority.DebugForestAdvance(FoodRules.SaplingGrowSeconds);
            await WaitUntil(() => plantedIds.All(id => _session.Changes.TryGet(id, out var st) && st.Plant?.Grown == true), 8);
            bool grown = plantedIds.Count > 0 && plantedIds.All(id => _session.Changes.TryGet(id, out var st) && st.Plant?.Grown == true && !_session.Changes.IsDepleted(id));
            await Wait(1.0);
            await Shot(dir, "forester_grown");
            GD.Print($"[auto] food: saplings grew into trees {grown} ({string.Join(", ", plantedIds)}), drawn trees {view?.TreeCount} ok={grown && view?.TreeCount >= plantedIds.Count}");
        }
        finally
        {
            _authority.FoodProduced -= OnProduced;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            menu.Close();
        }
    }

    /// <summary>The free origin cell nearest to (x, z) within <paramref name="radius"/> m that the build menu allows, or null.</summary>
    (int X, int Z)? FoodCell(BuildingDef def, double x, double z, int radius)
    {
        var f0 = Footprint.Of(def, 0, 0, 0);
        int bx = (int)Math.Round(x - f0.W * 0.5), bz = (int)Math.Round(z - f0.D * 0.5);
        for (int r = 0; r <= radius; r++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            var f = Footprint.Of(def, bx + dx, bz + dz, 0);
            // Keep a 1 m gap to other buildings, so workers can walk around.
            if (_session.Buildings.All.Any(o => o.GetFootprint().Overlaps(new Footprint(f.X0 - 1, f.Z0 - 1, f.W + 2, f.D + 2)))) continue;
            if (def.Id == FoodRules.Fisher && _world.Fishers.Preview(def, bx + dx, bz + dz, 0).Site == null) continue; // 0.40: water for his boat
            if (CheckPlacementNoReach(def, bx + dx, bz + dz) == null) return (bx + dx, bz + dz);
        }
        return null;
    }

    string CheckPlacementNoReach(BuildingDef def, int x, int z) =>
        GameAuthority.PlacementProblem(def, x, z, 0, (px, pz) => _world.Generator.Height(px, pz), _authority.Nodes, _session.Changes, _session.Buildings);

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, string> _mpFoodSeen = new();

    /// <summary>Logs fields and their growth stage and grain (tools/mp_test.ps1): "[mp] food= / food~ #id building.field stage=N grain=K".</summary>
    void MpWatchFood()
    {
        void Log(Building b, string what)
        {
            if (b.Def != FoodRules.Field) return;
            string text = $"stage={b.Food?.Stage ?? 0} grain={GameAuthority.StoredCount(b, FoodRules.Grain)}";
            if (_mpFoodSeen.TryGetValue(b.Id, out var last) && last == text) return;
            _mpFoodSeen[b.Id] = text;
            GD.Print($"[mp] food{what} #{b.Id} {b.Def} {text}");
        }
        foreach (var b in _session.Buildings.All) Log(b, "=");
        _session.Buildings.Added += b => Log(b, "~");
        _session.Buildings.Changed += b => Log(b, "~");
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"), after MpJobs: gathers wood if needed, places a field
    /// (paid from stockpile/inventory), raises "Nahrung" (JobPriorityCommand) so the job board employs an idle
    /// worker there, waits until it is sown, jumps the growth ahead (DebugFoodCommand) and waits for the harvest
    /// in the field's storage. Sets "Nahrung" back to "Aus". Prints "[mp] food: …".
    /// </summary>
    async Task MpFood()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(FoodRules.Field);
        int need = def?.Cost.FirstOrDefault(c => c.Item == "item.wood")?.Amount ?? 10;
        string result = "no field";
        bool ok = false;
        try
        {
            for (int tries = 0; tries < 3 && InGame && inv.Count("item.wood") + store.Count(team, "item.wood") < need; tries++)
            {
                var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 60);
                if (tree == null) break;
                p.StartGathering(tree);
                await WaitFor(() => !InGame || !p.IsGathering || _session.Changes.IsDepleted(tree.Id), 30);
                if (p.IsGathering) p.StopGathering();
                await Wait(0.5);
            }
            if (!InGame) return;
            // The field is paid from the village stockpile: top it up (debug command) so the step also runs alone (--mp-only).
            if (store.Count(team, "item.wood") < need)
            {
                _session.Actions.Send(new DebugGrantCommand("item.wood", need - store.Count(team, "item.wood")));
                await WaitFor(() => !InGame || store.Count(team, "item.wood") >= need, 5);
            }
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            string problem = "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            // The server may still refuse a spot the client thinks free (e.g. trees the forestry step just grew
            // there reach the client a moment later): then the next candidate.
            foreach (var (dx, dz) in new[] { (3, 3), (-7, 2), (2, -7), (-7, -7), (6, -3) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot is not { } sp) continue;
                problem = menu.PlaceAt(sp.X, sp.Z) ?? "sent, not placed by the server";
                if (await WaitFor(() => !InGame || Found() != null, 4)) break;
            }
            menu.Close();
            var field = Found();
            if (field == null)
            {
                result = $"field not placed: {problem}";
                return;
            }
            // Employment through the job board: an idle worker (from MpJobs, or a new one) and "Nahrung" on.
            if (!_session.Units.All.Any(u => u.Team == team && u.Kind == UnitRules.Worker && u.Order == UnitOrder.Idle))
                _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ + 1.5));
            _session.Actions.Send(new JobPriorityCommand("food", JobRules.MaxPriority));
            Unit Farmer() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == field.Id);
            bool employed = await WaitFor(() => !InGame || Farmer()?.Auto == true, 30);
            long farmer = Farmer()?.Id ?? 0;
            if (!employed)
                foreach (var w in _session.Units.All.Where(u => u.Team == team && u.Kind == UnitRules.Worker))
                    GD.Print(Inv($"[mp] food-worker #{w.Id} order={w.Order} target={w.Target} auto={w.Auto} activity={w.Activity} resting={w.Resting} wait='{w.WaitReason}' hunger={w.Hunger:0} food={w.FoodTrip} home={w.Home} mind={w.Mind} at ({w.X:0.0}, {w.Z:0.0})"));
            bool sown = await WaitFor(() => !InGame || (_session.Buildings.Get(field.Id)?.Food?.Stage ?? 0) >= 1, 60);
            if (!InGame) return;
            _session.Actions.Send(new DebugFoodCommand(field.Id, FoodRules.GrowSeconds));
            bool ripe = await WaitFor(() => !InGame || (_session.Buildings.Get(field.Id)?.Food?.Stage ?? 0) == FoodRules.RipeStage
                                                   || GameAuthority.StoredCount(_session.Buildings.Get(field.Id), FoodRules.Grain) > 0, 15);
            bool harvested = await WaitFor(() => !InGame || GameAuthority.StoredCount(_session.Buildings.Get(field.Id), FoodRules.Grain) > 0, 60);
            if (!InGame) return;
            int grain = GameAuthority.StoredCount(_session.Buildings.Get(field.Id), FoodRules.Grain);
            ok = employed && sown && ripe && harvested && grain == FoodRules.GrainPerHarvest;
            result = $"field #{field.Id} employed={employed} (worker #{farmer} by the job board) sown={sown} ripe={ripe} grain={grain}";
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("food", 0));
                GD.Print($"[mp] food: {result} ok={ok}");
                await Wait(1.0);
                // The field's cost and maybe a new worker changed the stockpile line the observers compare with (mp_test.ps1).
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
