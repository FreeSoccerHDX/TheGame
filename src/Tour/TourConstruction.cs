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

// Automated checks of the 0.13 construction flow: single-player tour step "construction" and the
// multiplayer step "construction" (tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "construction": build menu shows only the reached age (hint for the next), a site placed
    /// with a click is built by the hero at once (hammer swing, bar above the site, hit sounds, finished
    /// sound), a Shift series goes on to the next site, walking away ends the work, houses offer no use,
    /// a workplace refuses items, and idle workers nearby start on a new site at once.
    /// Prints "[auto] construction: …".
    /// </summary>
    async Task TourConstruction(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        var fieldDef = BuildingDatabase.Get(FoodRules.Field);
        if (p == null || store == null || lagerDef == null || houseDef == null || fieldDef == null || _authority == null)
        {
            GD.Print("[auto] construction: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        var prios0 = new Dictionary<string, int>(JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value)));
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        int hits0 = WorkSounds.BuildHits, done0 = WorkSounds.Finished;
        var cleanup = new List<long>();
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 60);
            _authority.VillageDeposit(team, "item.planks", 60);
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
            if (tc != null)
            {
                // Earlier steps leave the village crowded: go to an open patch near the town centre where all
                // sites of this step fit around the hero.
                var f = tc.GetFootprint();
                var open = OpenGround(lagerDef, f.CenterX + 8, f.Z0 + f.D + 8);
                _world.TeleportPlayer(open?.X ?? f.CenterX + 8, open?.Z ?? f.Z0 + f.D + 8);
            }
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.6);

            // 1) Build menu: only buildings of reached ages, a hint for the next one.
            menu.Open();
            menu.ShowCategory(VillageRules.Category);
            await Frames(3);
            var techTeam = _session.Tech?.Of(team);
            bool schoolLater = TechDatabase.AgeIndex("age.village") > TechRules.AgeIndex(techTeam);
            bool schoolNext = TechDatabase.AgeIndex("age.village") == TechRules.AgeIndex(techTeam) + 1; // 0.44: the next age is greyed, not hidden
            bool schoolHidden = menu.CardHidden("building.school") && !menu.VisibleCards.Contains("building.school");
            bool schoolGrey = !schoolHidden && menu.CardLock("building.school") == BuildMenuGroups.NextAgeText(TechRules.AgeName("age.village"));
            bool hidingOk = schoolNext ? schoolGrey : schoolLater ? schoolHidden && menu.AgeHintShown : !schoolHidden;
            bool houseShown = menu.VisibleCards.Contains(VillageRules.House);
            await Shot(dir, "construction_menu");
            GD.Print($"[auto] construction: menu age {TechRules.CurrentAge(techTeam)?.Id}, school hidden {schoolHidden} (later age {schoolLater}), hint {menu.AgeHintShown}, house shown {houseShown}, cards {string.Join(",", menu.VisibleCards)} ok={hidingOk && houseShown}");

            // 2) Place a storehouse with a click: the hero walks there and hammers at once.
            menu.Select(lagerDef.Id);
            await Frames(2);
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 4, (int)Math.Floor(p.WorldZ) - 1);
            int strikes0 = p.BuildStrikeCount, cycles0 = HeroBuildCycles;
            string problem = spot is { } sp ? menu.PlaceClick(sp.X, sp.Z, false) : "no free spot";
            Building Found(BuildingDef d, (int X, int Z)? at) => at is { } a ? _session.Buildings.All.FirstOrDefault(b => b.Def == d.Id && b.X == a.X && b.Z == a.Z) : null;
            await WaitFor(() => Found(lagerDef, spot) != null, 3);
            var site = Found(lagerDef, spot);
            bool started = await WaitFor(() => p.IsBuilding, 8);
            await Wait(2.2);
            float bar = site != null ? _world.Buildings.SiteBarValue(site.Id) ?? -1f : -1f;
            string barText = site != null ? _world.Buildings.SiteBarText(site.Id) : null;
            string tool = p.GetNodeOrNull<CharacterModel>("Model")?.ToolClass ?? "?";
            bool workHidden = !_hud.Interaction.WorkVisible;
            await Shot(dir, "construction_hero");
            GD.Print(Inv($"[auto] construction: click places #{site?.Id} '{problem ?? "ok"}', hero starts by itself {started}, tool {tool}, bar {bar:0.00} '{barText}', no HUD bar {workHidden} ok={site != null && started && tool == "hammer" && bar > 0f && workHidden}"));
            bool finished = site != null && await WaitFor(() => _session.Buildings.Get(site.Id)?.Construction == null, VillageRules.BuildSeconds(lagerDef) + 15);
            await Wait(0.4);
            int strikes = p.BuildStrikeCount - strikes0, cycles = HeroBuildCycles - cycles0;
            bool barGone = site != null && _world.Buildings.SiteBarValue(site.Id) == null;
            GD.Print($"[auto] construction: hero finished it {finished}, swings {strikes}, commands {cycles}, bar gone {barGone}, idle again {!p.IsBuilding} ok={finished && strikes > 0 && cycles == strikes && barGone && !p.IsBuilding}");

            // 3) Shift series of two houses: the hero builds the first, then goes on to the second.
            menu.Open();
            menu.Select(houseDef.Id);
            await Frames(2);
            var h1 = FreeCell(houseDef, (int)Math.Floor(p.WorldX) - 4, (int)Math.Floor(p.WorldZ) + 3);
            if (h1 is { } a1) menu.PlaceClick(a1.X, a1.Z, true);
            await WaitFor(() => Found(houseDef, h1) != null, 3);
            var h2 = FreeCell(houseDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) + 4);
            if (h2 is { } a2) menu.PlaceClick(a2.X, a2.Z, true);
            await WaitFor(() => Found(houseDef, h2) != null, 3);
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            var house1 = Found(houseDef, h1);
            var house2 = Found(houseDef, h2);
            bool series = false;
            if (house1 != null && house2 != null)
            {
                float total = VillageRules.BuildSeconds(houseDef);
                _authority.AddBuildWork(house1.Id, total - 3); // shortens the wait; the last cycles are the hero's
                _authority.AddBuildWork(house2.Id, total - 3);
                bool first = await WaitFor(() => p.IsBuilding && p.BuildSiteId == house1.Id, 8);
                bool firstDone = await WaitFor(() => _session.Buildings.Get(house1.Id)?.Construction == null, 15);
                bool second = await WaitFor(() => p.IsBuilding && p.BuildSiteId == house2.Id, 10);
                bool secondDone = await WaitFor(() => _session.Buildings.Get(house2.Id)?.Construction == null, 15);
                series = first && firstDone && second && secondDone;
                GD.Print($"[auto] construction: Shift series #{house1.Id} then #{house2.Id}: first {first}/{firstDone}, on to the second {second}/{secondDone} ok={series}");
            }
            else GD.Print($"[auto] construction: Shift series not placed ({h1}, {h2}) ok=False");

            // 4) Walking away ends the work and the queue.
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            var s3 = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) - 1, (int)Math.Floor(p.WorldZ) - 5);
            if (s3 is { } a3) menu.PlaceClick(a3.X, a3.Z, false);
            await WaitFor(() => Found(lagerDef, s3) != null, 3);
            var site3 = Found(lagerDef, s3);
            bool started3 = await WaitFor(() => p.IsBuilding, 8);
            p.WalkTo(p.WorldX + 3, p.WorldZ + 3);
            await Wait(0.5);
            bool stopped = !p.IsBuilding && AutoBuildSites.Count == 0;
            await Wait(1.0);
            bool stays = !p.IsBuilding;
            GD.Print($"[auto] construction: walking away ends the work: started {started3}, stopped {stopped}, stays stopped {stays} ok={site3 != null && started3 && stopped && stays}");
            if (site3 != null) cleanup.Add(site3.Id);

            // 5) Hover of a finished house: "<name> – ansehen | Linksklick: Ansehen"; the click opens its info window
            //    (who sleeps inside) instead of doing nothing.
            string hover = "-";
            bool houseOk = false, opened = false;
            if (house1 != null && _session.Buildings.Get(house1.Id) is { } hb)
            {
                // 0.39: the hero stands still and the camera rests before the aim point is taken (it pointed beside the house).
                await WaitFor(() => !p.HasTarget, 8);
                rig.SnapToTarget();
                await Frames(3);
                var screen = CellScreen(houseDef, hb.X, hb.Z, hb.Rotation, 1.2f);
                p.AimOverride = screen;
                await Wait(0.3);
                hover = $"{p.HoverTitle} | {p.HoverDetail}";
                bool hoverOk = p.HoverBuilding?.Id == hb.Id && p.HoverTitle.StartsWith(houseDef.Name) && p.HoverDetail.Contains("Ansehen");
                await Shot(dir, "construction_hover_house");
                p.AimOverride = null;
                if (_hud.Storage.IsOpen) _hud.Storage.Close();
                opened = await OpenByClick(hb) && await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == hb.Id, 15);
                if (_hud.Storage.IsOpen) _hud.Storage.Close();
                houseOk = hoverOk && opened;
            }
            GD.Print($"[auto] construction: house hover '{hover}', click opens its window {opened} ok={houseOk}");

            // 6) A workplace refuses items from the player (authority), its window says so.
            menu.Open();
            menu.Select(fieldDef.Id);
            await Frames(2);
            var fs = FreeCell(fieldDef, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ) - 6);
            if (fs is { } af) menu.PlaceAt(af.X, af.Z);
            await WaitFor(() => Found(fieldDef, fs) != null, 3);
            menu.Close();
            var field = Found(fieldDef, fs);
            bool refused = false;
            if (field != null)
            {
                if (field.Construction != null) _authority.AddBuildWork(field.Id, 1000);
                await Frames(3);
                // A real click path: walk to the field (0.15: a click opens its window; the hero works only after "Mitarbeiten").
                p.WalkToAndOpen(field);
                await WaitFor(() => _hud.Storage.Visible && _hud.Storage.BuildingId == field.Id, 10);
                var inv = _authority.InventoryOf(NetConst.HostNetId);
                inv.Add("item.wood", 3);
                await Frames(2);
                int slot = _session.Inventory.ToData().FirstOrDefault(s => s != null && s.Item == "item.wood")?.Slot ?? -1;
                notices.Clear();
                bool windowSays = !_hud.Storage.AcceptsItems;
                _session.Actions.Send(new StorageTransferCommand(field.Id, true, slot, -1, 0));
                await Frames(3);
                var fb = _session.Buildings.Get(field.Id);
                bool empty = (fb?.Storage ?? new List<SlotData>()).All(s => s == null || s.Count == 0);
                refused = windowSays && empty && notices.Contains(BuildingUseRules.TextNoPutIn);
                await Shot(dir, "construction_field_window");
                _hud.Storage.Close();
                CloseWindows49();
                cleanup.Add(field.Id);
            }
            GD.Print($"[auto] construction: field #{field?.Id} refuses items {refused} (notices: {string.Join(" / ", notices)}) ok={refused}");

            // 7) Idle workers nearby start on a new site at once ("Bauen" on); one far away does not.
            var near = new List<long> { _authority.SpawnWorker(team, p.WorldX + 5, p.WorldZ + 2), _authority.SpawnWorker(team, p.WorldX + 6, p.WorldZ + 3) };
            long far = _authority.SpawnWorker(team, p.WorldX + 120, p.WorldZ);
            _authority.SetJobPriorities(team, new Dictionary<string, int>(JobRules.OffPriorities) { ["build"] = 2 });
            await Wait(0.3);
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            var s4 = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 1, (int)Math.Floor(p.WorldZ) + 7);
            if (s4 is { } a4) menu.PlaceAt(a4.X, a4.Z);
            ulong t0 = SimMsec();
            await WaitFor(() => Found(lagerDef, s4) != null, 3);
            menu.Close();
            var site4 = Found(lagerDef, s4);
            // 0.15: resting idle workers wake for open construction work within JobRules.BuildWakeSeconds, and in a full run other
            // idle village workers may take the slots first: any idle worker of the team on the site counts.
            bool dispatched = site4 != null && await WaitFor(() => _session.Units.All.Any(u => u.Team == team && u.Order == UnitOrder.Build && u.Target == site4.Id), 20);
            double secs = (SimMsec() - t0) / 1000.0;
            bool farIdle = true; // 0.15: idle workers may help anywhere (JobLogic: up to twice the build slots); only reported
            bool farBuilds = _session.Units.Get(far)?.Order == UnitOrder.Build;
            int hitsW0 = WorkSounds.BuildHits;
            bool workersDone = site4 != null && await WaitFor(() => _session.Buildings.Get(site4.Id)?.Construction == null, VillageRules.BuildSeconds(lagerDef) + 20);
            GD.Print(Inv($"[auto] construction: site #{site4?.Id}: nearby idle workers building after {secs:0.0} s {dispatched}, far one builds too {farBuilds}, workers finished it {workersDone} (worker hits heard {WorkSounds.BuildHits - hitsW0}) ok={dispatched && farIdle && workersDone}"));

            int hits = WorkSounds.BuildHits - hits0, dones = WorkSounds.Finished - done0;
            GD.Print($"[auto] construction: sounds: build hits played {hits}, finished sounds {dones}, gather hits {WorkSounds.GatherHits} ok={hits > 0 && dones > 0}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _authority.SetJobPriorities(team, prios0);
            foreach (var id in cleanup)
                if (_session.Buildings.Get(id) is { } b)
                {
                    menu.Open();
                    menu.SetMode(BuildMenu.Mode.Remove);
                    menu.RemoveBuilding(b);
                }
            menu.Close();
            p.AimOverride = null;
        }
    }

    /// <summary>
    /// Centre of an open patch near (x, z) where <paramref name="def"/> fits on every 3 m grid point within
    /// ±<paramref name="half"/> m (reach ignored), searched in rings up to <paramref name="maxR"/> m; null if none.
    /// Tour steps late in the full run use it: the earlier steps leave the village around the town centre crowded.
    /// <paramref name="noUnits"/>: also no worker within the patch (a worker in front of a spot takes the click).
    /// </summary>
    (double X, double Z)? OpenGround(BuildingDef def, double x, double z, int half = 12, double maxR = 150, bool noUnits = false)
    {
        // 0.39: the check also asks for the price; with the doubled wood prices a tour village was often too poor for any spot.
        if (_authority != null && _hud.Build.CheckPlacement(def, (int)x, (int)z, 0, true, 0) != null)
            foreach (var c in def.Cost)
                if (_authority.VillageCount(VillageRules.LocalTeam, c.Item) < c.Amount)
                    _authority.VillageDeposit(VillageRules.LocalTeam, c.Item, c.Amount - _authority.VillageCount(VillageRules.LocalTeam, c.Item));
        var units = noUnits ? _session.Units.All.Select(u => (u.X, u.Z)).ToList() : null;
        for (double r = 0; r <= maxR; r += 6)
        {
            int n = r == 0 ? 1 : Math.Max(6, (int)(2 * Math.PI * r / 6));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                int cx = (int)Math.Floor(x + r * Math.Cos(a)), cz = (int)Math.Floor(z + r * Math.Sin(a));
                bool ok = units == null || !units.Any(u => Math.Abs(u.X - cx) < half + 4 && Math.Abs(u.Z - cz) < half + 4);
                for (int dz = -half; dz <= half && ok; dz += 3)
                for (int dx = -half; dx <= half && ok; dx += 3)
                    ok = _hud.Build.CheckPlacement(def, cx + dx, cz + dz, 0, true, 0) == null;
                if (ok) return (cx + 0.5, cz + 0.5);
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, float> _mpBars = new();
    readonly Dictionary<long, ulong> _mpBarDoneAt = new();

    /// <summary>Observer side: logs the bars of sites near the own figure ("[mp] sitebar …") and when they finish.</summary>
    async void MpWatchConstruction()
    {
        if (!MpRuns("construction")) return;
        while (InGame)
        {
            foreach (var b in _session.Buildings.All.ToList())
            {
                float? v = _world.Buildings.SiteBarValue(b.Id);
                if (b.Construction != null && v is { } value)
                {
                    if (!_mpBars.TryGetValue(b.Id, out float last) || value - last >= 0.1f)
                    {
                        _mpBars[b.Id] = value;
                        GD.Print(Inv($"[mp] sitebar #{b.Id} {b.Def} value={value:0.00} hits={WorkSounds.BuildHits}"));
                    }
                }
                else if (b.Construction == null && _mpBars.ContainsKey(b.Id))
                {
                    // The view drops the bar a frame after the finished upsert: give it up to 2 s before logging.
                    bool gone = _world.Buildings.SiteBarValue(b.Id) == null;
                    _mpBarDoneAt.TryAdd(b.Id, SimMsec());
                    if (gone || SimMsec() - _mpBarDoneAt[b.Id] > 2000)
                    {
                        _mpBars.Remove(b.Id);
                        _mpBarDoneAt.Remove(b.Id);
                        GD.Print($"[mp] sitebar-done #{b.Id} {b.Def} bar={(gone ? "gone" : "shown")} finished-sounds={WorkSounds.Finished}");
                    }
                }
            }
            await Wait(0.25);
        }
    }

    /// <summary>
    /// Multiplayer step "construction" (roles "a" and "walk"): places a storehouse with a click – the hero
    /// builds it by himself; a field (workplace) refuses an item; nearby idle workers start on a new site
    /// at once. Prints "[mp] construction: …", "[mp] construction-refuse: …", "[mp] construction-workers: …".
    /// </summary>
    async Task MpConstruction()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var fieldDef = BuildingDatabase.Get(FoodRules.Field);
        var menu = _hud.Build;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        string result = "not run", refuse = "not run", workers = "not run";
        bool ok = false, okRefuse = false, okWorkers = false;
        Building Found(BuildingDef d, (int X, int Z)? at) => at is { } a ? _session.Buildings.All.FirstOrDefault(b => b.Def == d.Id && b.X == a.X && b.Z == a.Z) : null;
        try
        {
            _session.Actions.Send(new JobPriorityCommand("build", 0)); // the hero alone first
            int need = 100; // 0.39: two storehouses and a field at the doubled wood prices
            if (store.Count(team, "item.wood") < need) _session.Actions.Send(new DebugGrantCommand("item.wood", need - store.Count(team, "item.wood")));
            await WaitFor(() => !InGame || store.Count(team, "item.wood") >= need, 5);
            if (!InGame) return;

            // 1) Click placement: the hero builds it by himself.
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (3, -4), (-6, 3), (4, 4), (-5, -5) })
            {
                spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceClick(sp.X, sp.Z, false) : "no free spot";
            await WaitFor(() => !InGame || Found(lagerDef, spot) != null, 5);
            menu.Close();
            var site = Found(lagerDef, spot);
            if (site == null)
            {
                result = $"storehouse not placed: {problem}";
                return;
            }
            bool started = await WaitFor(() => !InGame || p.IsBuilding, 10);
            bool finished = await WaitFor(() => !InGame || _session.Buildings.Get(site.Id)?.Construction == null, VillageRules.BuildSeconds(lagerDef) + 25);
            if (!InGame) return;
            ok = started && finished && p.BuildStrikeCount > 0;
            result = $"site #{site.Id} hero started by itself {started}, finished {finished}, swings {p.BuildStrikeCount}, hits heard {WorkSounds.BuildHits}";

            // 2) A field refuses items from the player.
            menu.Open();
            menu.Select(fieldDef.Id);
            await Frames(2);
            (int X, int Z)? fs = null;
            string fieldProblem = "no free cell";
            notices.Clear();
            // The server may refuse a cell the client saw free ("Hier ist kein Platz": the walking player stands there
            // by now): try the next one.
            foreach (var (dx, dz) in new[] { (-7, 2), (3, 4), (2, -8), (-7, -7), (6, -3) })
            {
                var cell = FreeCell(fieldDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (cell is not { } c0) continue;
                int n0 = notices.Count;
                fieldProblem = menu.PlaceAt(c0.X, c0.Z) ?? "sent";
                if (fieldProblem != "sent") continue;
                fs = cell;
                await WaitFor(() => !InGame || Found(fieldDef, cell) != null || notices.Count > n0, 5);
                if (Found(fieldDef, cell) != null) break;
                menu.Select(fieldDef.Id);
                await Frames(2);
            }
            menu.Close();
            string fieldNotices = string.Join(" / ", notices);
            var field = Found(fieldDef, fs);
            var slot = _session.Inventory.ToData().FirstOrDefault(s => s != null && s.Count > 0);
            if (field != null && slot != null)
            {
                p.WalkToAndOpen(field); // walk there (the window opens), then try to put an item in
                await WaitFor(() => !InGame || (p.UseTarget == null && field.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 2.0), 15);
                _hud.Storage.Close();
                CloseWindows49();
                notices.Clear();
                _session.Actions.Send(new StorageTransferCommand(field.Id, true, slot.Slot, -1, 0));
                bool said = await WaitFor(() => !InGame || notices.Contains(BuildingUseRules.TextNoPutIn), 4);
                await Wait(0.5);
                bool empty = (_session.Buildings.Get(field.Id)?.Storage ?? new List<SlotData>()).All(s => s == null || s.Count == 0);
                okRefuse = said && empty;
                refuse = $"field #{field.Id} refused {slot.Item} notice {said} storage empty {empty}";
            }
            else refuse = $"no field ({fs}: {fieldProblem}, notices '{fieldNotices}') or empty inventory";

            // 3) Nearby idle workers start on a new site at once.
            int units0 = _session.Units.All.Count();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, p.WorldX + 3, p.WorldZ + 2));
            await WaitFor(() => !InGame || _session.Units.All.Count() >= units0 + 2, 5);
            _session.Actions.Send(new JobPriorityCommand("build", 2));
            await Wait(0.6);
            var idle = _session.Units.All.Where(u => u.Order == UnitOrder.Idle && Math.Abs(u.X - p.WorldX) < 30 && Math.Abs(u.Z - p.WorldZ) < 30).Select(u => u.Id).ToList();
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            (int X, int Z)? s2 = null;
            ulong t0 = SimMsec();
            int hx = (int)Math.Floor(p.WorldX), hz = (int)Math.Floor(p.WorldZ);
            var spots2 = new[] { (-4, -6), (5, -2), (-6, 5), (6, 6) }.Select(o => FreeCell(lagerDef, hx + o.Item1, hz + o.Item2))
                .Append(FreeCellAround(lagerDef, hx, hz, 16)).Where(o => o != null).Distinct().ToList();
            foreach (var cell2 in spots2)
            {
                // 0.47 (r47c): FreeCell also gives a cell the hero stands in himself, PlaceAt refuses it: then the next one.
                // 0.49: the server can refuse it too (Ben or a worker just walked onto it, "Hier ist kein Platz"): then the next one.
                menu.Select(lagerDef.Id);
                await Frames(1);
                if (menu.PlaceAt(cell2.Value.X, cell2.Value.Z) != null) continue;
                s2 = cell2;
                int n1 = notices.Count;
                t0 = SimMsec();
                await WaitFor(() => !InGame || Found(lagerDef, s2) != null || notices.Count > n1, 5);
                if (Found(lagerDef, s2) != null) break;
            }
            menu.Close();
            var site2 = Found(lagerDef, s2);
            bool dispatched = site2 != null && await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Order == UnitOrder.Build && u.Target == site2.Id), 2.5);
            double secs = (SimMsec() - t0) / 1000.0;
            okWorkers = idle.Count > 0 && dispatched;
            string why = site2 == null ? $" (spot {s2}: {menu.CheckPlacement(lagerDef, (int)Math.Floor(p.WorldX) + 6, (int)Math.Floor(p.WorldZ), 0)}; last notice '{notices.LastOrDefault()}')" : "";
            workers = Inv($"site #{site2?.Id}{why} {idle.Count} idle workers near, building after {secs:0.0} s {dispatched}");
            _session.Actions.Send(new JobPriorityCommand("build", 0));
            if (site2 != null) await WaitFor(() => !InGame || _session.Buildings.Get(site2.Id)?.Construction == null, 30);
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            if (InGame)
            {
                GD.Print($"[mp] construction: {result} ok={ok}");
                GD.Print($"[mp] construction-refuse: {refuse} ok={okRefuse}");
                GD.Print($"[mp] construction-workers: {workers} ok={okWorkers}");
            }
        }
    }
}
