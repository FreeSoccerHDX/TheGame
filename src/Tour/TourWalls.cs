using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox;

// 0.31 walls: joints at corners, T-junctions, diagonal steps, gates and towers; the stone defence (a stone line drawn
// over a palisade replaces it in place, a stone tower and gate join the line); the hero builds a drawn line and a
// line he started by hand to the end. In the test modes the stone defence is built as sites (MainVillage).
public partial class Main
{
    /// <summary>
    /// Tour step "walls" (after workers, village): on open ground an L of palisade with a T branch, a diagonal line,
    /// a gate and a watchtower at the ends (joints checked in the view, "walls_corner"); a stone line dragged in the
    /// build menu over a part of it (palisade replaced, the hero builds all sites one after another,
    /// "walls_stone_line"); a stone line placed directly whose first site the hero builds - he goes on along the line
    /// by himself; a stone tower and a stone gate join it ("walls_stone_done"). Prints "[auto] walls: … ok=…".
    /// </summary>
    async Task TourWalls(string dir)
    {
        var p = _world?.Player;
        var view = _world?.Buildings;
        var menu = _hud?.Build;
        if (p == null || view == null || _authority == null || menu == null || _session?.Village == null)
        {
            GD.Print("[auto] walls: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.AllowDebugCommands = true;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        try
        {
            // Workers off the building jobs: the hero alone builds the stone sites.
            var jobs = new Dictionary<string, int>(jobs0 ?? new Dictionary<string, int>()) { ["build"] = 0 };
            _authority.SetJobPriorities(team, jobs);
            var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 9, 160, noUnits: true);
            if (area == null)
            {
                GD.Print("[auto] walls: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(area.Value.X), oz = (int)Math.Floor(area.Value.Z);
            var clear = new List<(int, int)>();
            for (int z = oz - 11; z <= oz + 11; z++)
            for (int x = ox - 13; x <= ox + 13; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);
            _authority.VillageDeposit(team, "item.wood", 250);
            _authority.VillageDeposit(team, "item.stone", 300);
            _authority.VillageDeposit(team, "item.planks", 120);
            Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);

            // 1) Palisade: an L (corner at (ox+2, oz-6)), a T branch, a diagonal line from the L's end, a gate and a tower.
            _world.TeleportPlayer(ox - 1.5, oz + 1.5);
            await Frames(3);
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, ox - 8, oz - 6, ox + 2, oz - 6));
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, ox + 2, oz - 5, ox + 2, oz + 4));
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, ox - 3, oz - 5, ox - 3, oz - 2));
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, ox + 3, oz + 5, ox + 9, oz + 8));
            _world.TeleportPlayer(ox - 6.5, oz - 3.5);
            await Frames(3);
            _session.Actions.Send(new PlaceBuildingCommand(DefenseRules.Gate, ox - 7, oz - 6, 0)); // over three segments
            _session.Actions.Send(new PlaceBuildingCommand(DefenseRules.Watchtower, ox - 10, oz - 7, 0)); // at the line's west end
            await WaitFor(() => view.AddsWaiting == 0, 10); // 0.40: the models of a line follow over some frames
            await Frames(4);
            var corner = At(DefenseRules.Palisade, ox + 2, oz - 6);
            var tee = At(DefenseRules.Palisade, ox - 3, oz - 6);
            var lEnd = At(DefenseRules.Palisade, ox + 2, oz + 4);
            var step = At(DefenseRules.Palisade, ox + 3, oz + 5);
            var byGate = At(DefenseRules.Palisade, ox - 8, oz - 6);
            var gate = _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.Gate && b.X == ox - 7 && b.Z == oz - 6);
            var tower = _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.Watchtower && b.X == ox - 10 && b.Z == oz - 7);
            int M(Building b) => b == null ? -1 : view.WallMaskOf(b.Id);
            bool cornerOk = M(corner) == (WallJoin.W | WallJoin.S);
            bool teeOk = M(tee) == (WallJoin.W | WallJoin.E | WallJoin.S);
            bool diagOk = M(lEnd) >= 0 && (M(lEnd) & WallJoin.SE) != 0 && M(step) >= 0 && (M(step) & WallJoin.NW) != 0;
            bool gateOk = gate != null && M(byGate) >= 0 && (M(byGate) & WallJoin.E) != 0 && tower != null && (M(byGate) & WallJoin.W) != 0;
            _world.TeleportPlayer(ox - 0.5, oz + 0.5);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(26f, 52f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await WaitFor(() => _world.Terrain.IsSettled, 15);
            await Shot(dir, "walls_corner");
            GD.Print(Inv($"[auto] walls: palisade joints - corner {M(corner)} {cornerOk}, T {M(tee)} {teeOk}, diagonal step {M(lEnd)}/{M(step)} {diagOk}, by the gate and tower {M(byGate)} {gateOk}, joints shown {view.WallJointsShown} ok={cornerOk && teeOk && diagOk && gateOk && view.WallJointsShown >= 4}"));

            // 2) A stone line dragged in the build menu over the L's east side: the palisade goes, the hero builds the line.
            int sx = ox + 2, sz0 = oz - 3, sz1 = oz;
            int stone0 = _session.Village.Count(team, "item.stone"), wood0 = _session.Village.Count(team, "item.wood");
            menu.Open();
            menu.Select(DefenseRules.StoneWall);
            await Frames(2);
            menu.BeginWallLine(sx, sz0);
            string sent = menu.EndWallLine(sx, sz1);
            menu.Close();
            await Frames(4);
            var stones = Enumerable.Range(sz0, sz1 - sz0 + 1).Select(z => At(DefenseRules.StoneWall, sx, z)).ToList();
            bool replaced = stones.All(s => s != null) && Enumerable.Range(sz0, sz1 - sz0 + 1).All(z => At(DefenseRules.Palisade, sx, z) == null);
            int woodBack = _session.Village.Count(team, "item.wood") - wood0;
            var visited = new HashSet<long>();
            bool Track()
            {
                if (p.IsBuilding && p.BuildSiteId != 0) visited.Add(p.BuildSiteId);
                return stones.All(s => s != null && _session.Buildings.Get(s.Id)?.Construction == null);
            }
            // A picture while the hero is on the second site of the line (finished stone, sites, the hero hammering).
            await WaitFor(() => Track() || visited.Count >= 2, 60);
            await Shot(dir, "walls_stone_line");
            bool built = await WaitFor(Track, 120);
            int heroSites = stones.Count(s => s != null && visited.Contains(s.Id));
            GD.Print(Inv($"[auto] walls: stone line drawn ({sent ?? "sent"}): {stones.Count(s => s != null)} sites, palisade replaced {replaced} (+{woodBack} wood back, {stone0 - _session.Village.Count(team, "item.stone")} stone paid), hero built {heroSites} of them one after another, all finished {built} ok={sent == null && replaced && woodBack > 0 && built && heroSites == stones.Count}"));

            // 3) A stone line placed directly (not drawn by the hero): he builds the first site by hand and goes on by himself.
            int lz = oz + 6, lx0 = ox - 9, lx1 = ox - 6;
            _world.TeleportPlayer(ox - 7.5, oz + 3.5);
            await Frames(3);
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.StoneWall, lx0, lz, lx1, lz));
            await Frames(3);
            var line = Enumerable.Range(lx0, lx1 - lx0 + 1).Select(x => At(DefenseRules.StoneWall, x, lz)).ToList();
            int continued0 = WallLineContinued;
            visited.Clear();
            if (line[0] != null) p.StartUsing(line[0]);
            bool lineBuilt = await WaitFor(() =>
            {
                if (p.IsBuilding && p.BuildSiteId != 0) visited.Add(p.BuildSiteId);
                return line.All(s => s != null && _session.Buildings.Get(s.Id)?.Construction == null);
            }, 120);
            int lineHero = line.Count(s => s != null && visited.Contains(s.Id));
            GD.Print(Inv($"[auto] walls: hero builds a line he started by hand: {line.Count(s => s != null)} sites, went on by himself {WallLineContinued - continued0} times, built {lineHero}, all finished {lineBuilt} ok={line.All(s => s != null) && lineBuilt && lineHero == line.Count && WallLineContinued - continued0 >= line.Count - 1}"));

            // 4) A stone tower at the line's east end and a stone gate over the palisade's T: both join; finished by debug work.
            _world.TeleportPlayer(ox - 3.5, oz + 3.5);
            await Frames(3);
            _session.Actions.Send(new PlaceBuildingCommand(DefenseRules.StoneTower, lx1 + 1, lz - 1, 0));
            _world.TeleportPlayer(ox - 2.5, oz - 3.5);
            await Frames(3);
            _session.Actions.Send(new PlaceBuildingCommand(DefenseRules.StoneGate, ox - 2, oz - 6, 0));
            await Frames(3);
            var sTower = _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.StoneTower && b.X == lx1 + 1);
            var sGate = _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.StoneGate && b.X == ox - 2);
            foreach (var b in new[] { sTower, sGate })
                if (b != null) _authority.AddBuildWork(b.Id, 999);
            await Frames(4);
            int towerArm = M(line[^1]);
            int gateArm = M(At(DefenseRules.Palisade, ox - 3, oz - 6));
            bool towerJoin = sTower != null && towerArm >= 0 && (towerArm & WallJoin.E) != 0;
            bool gateJoin = sGate != null && gateArm == (WallJoin.W | WallJoin.E | WallJoin.S) && At(DefenseRules.Palisade, ox - 2, oz - 6) == null && At(DefenseRules.Palisade, ox, oz - 6) == null;
            _world.TeleportPlayer(ox - 3.5, oz + 0.5);
            _world.Rig.RotateTo(0.5f);
            _world.Rig.ZoomTo(30f, 48f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await Shot(dir, "walls_stone_done");
            GD.Print(Inv($"[auto] walls: stone tower #{sTower?.Id ?? 0} joins the stone line ({towerArm}) {towerJoin}, stone gate #{sGate?.Id ?? 0} over the palisade joins the T ({gateArm}) {gateJoin}, tower slots {BuildingDatabase.Get(DefenseRules.StoneTower).WorkerSlots} ok={towerJoin && gateJoin}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] walls: failed {e.Message} ok=False");
        }
        finally
        {
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            _authority.AllowDebugCommands = debug0;
        }
        GD.Print("[auto] walls: done");
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step "walls" (roles "a" and "walk"): a palisade line, a stone line dragged over it in the build menu
    /// (replaced in place, stone defence sites in the test modes), the hero builds the drawn line to the end; then a
    /// stone line placed directly whose first site he builds by hand - he goes on by himself. Prints "[mp] walls: …"
    /// and "[mp] walls-line: …"; observers log "[mp] stonewall #id … done=True" (MpWatchWalls).
    /// </summary>
    async Task MpWalls()
    {
        var p = _world.Player;
        var jobs0 = _session.Village?.JobsOf(VillageRules.LocalTeam) is { } j ? new Dictionary<string, int>(j) : null;
        _session.Actions.Send(new JobPriorityCommand("build", 0));
        _session.Actions.Send(new DebugGrantCommand("item.wood", 60));
        _session.Actions.Send(new DebugGrantCommand("item.stone", 60));
        _session.Actions.Send(new DebugGrantCommand("item.planks", 20));
        // A wolf or raider left over from an earlier step would bite the hero to the ground while he builds.
        _session.Actions.Send(new DebugSpawnEnemyCommand(null, p.WorldX, p.WorldZ, 0));
        await Wait(0.5);
        if (!InGame) return;
        var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 6, 90, noUnits: true);
        int hx = (int)Math.Floor(area?.X ?? p.WorldX), hz = (int)Math.Floor(area?.Z ?? p.WorldZ);
        if (area != null)
        {
            p.WalkTo(hx + 0.5, hz - 1.5);
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, hx + 0.5, hz - 1.5) < 1.5, 20);
        }
        Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);
        int wz = hz + 2;
        // 0.33: every one of the five cells must be free (OpenGround samples a 3 m grid; a wild sapling between its
        // points refused one palisade cell in a long run): else try the rows in front and behind.
        var palDef = BuildingDatabase.Get(DefenseRules.Palisade);
        foreach (int dz in new[] { 2, -3, 4, -5, 6 })
            if (Enumerable.Range(hx - 2, 5).All(x => _hud.Build.CheckPlacement(palDef, x, hz + dz, 0, true, 0) == null)) { wz = hz + dz; break; }
        _session.Actions.Send(new DebugSpawnEnemyCommand(null, hx, hz, 0));
        // 0.33: a worker walking over a cell refuses that one; in a long run the village is busy, so try up to three times
        // (cells already placed are skipped by the authority).
        for (int attempt = 0; attempt < 3; attempt++)
        {
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, hx - 2, wz, hx + 2, wz));
            if (await WaitFor(() => !InGame || Enumerable.Range(hx - 2, 5).All(x => At(DefenseRules.Palisade, x, wz) != null), 5)) break;
            _session.Actions.Send(new DebugSpawnEnemyCommand(null, hx, hz, 0));
            await Wait(1.5);
        }
        if (!InGame) return;
        int palisades = Enumerable.Range(hx - 2, 5).Count(x => At(DefenseRules.Palisade, x, wz) != null);
        var menu = _hud.Build;
        menu.Open();
        menu.Select(DefenseRules.StoneWall);
        await Frames(2);
        menu.BeginWallLine(hx - 2, wz);
        string sent = menu.EndWallLine(hx, wz);
        menu.Close();
        await WaitFor(() => !InGame || Enumerable.Range(hx - 2, 3).All(x => At(DefenseRules.StoneWall, x, wz) != null), 5);
        if (!InGame) return;
        var stones = Enumerable.Range(hx - 2, 3).Select(x => At(DefenseRules.StoneWall, x, wz)).ToList();
        int replaced = Enumerable.Range(hx - 2, 3).Count(x => At(DefenseRules.Palisade, x, wz) == null);
        var visited = new HashSet<long>();
        bool built = await WaitFor(() =>
        {
            if (!InGame) return true;
            if (p.IsBuilding && p.BuildSiteId != 0) visited.Add(p.BuildSiteId);
            return stones.All(s => s != null && _session.Buildings.Get(s.Id)?.Construction == null);
        }, 90);
        if (!InGame) return;
        int heroSites = stones.Count(s => s != null && visited.Contains(s.Id));
        GD.Print(Inv($"[mp] walls: palisade={palisades} stone={stones.Count(s => s != null)} replaced={replaced} ids={string.Join(",", stones.Select(s => s?.Id ?? 0))} hero-sites={heroSites} finished={built} ok={sent == null && palisades == 5 && replaced == 3 && built && heroSites == 3}"));

        // The hero starts a placed line by hand and goes on by himself.
        int lz = hz + 5;
        _session.Actions.Send(new PlaceWallCommand(DefenseRules.StoneWall, hx - 2, lz, hx, lz));
        await WaitFor(() => !InGame || Enumerable.Range(hx - 2, 3).All(x => At(DefenseRules.StoneWall, x, lz) != null), 5);
        if (!InGame) return;
        var line = Enumerable.Range(hx - 2, 3).Select(x => At(DefenseRules.StoneWall, x, lz)).ToList();
        int continued0 = WallLineContinued;
        visited.Clear();
        if (line[0] != null) p.StartUsing(line[0]);
        bool lineBuilt = await WaitFor(() =>
        {
            if (!InGame) return true;
            if (p.IsBuilding && p.BuildSiteId != 0) visited.Add(p.BuildSiteId);
            return line.All(s => s != null && _session.Buildings.Get(s.Id)?.Construction == null);
        }, 90);
        if (!InGame) return;
        int lineHero = line.Count(s => s != null && visited.Contains(s.Id));
        GD.Print(Inv($"[mp] walls-line: stone={line.Count(s => s != null)} ids={string.Join(",", line.Select(s => s?.Id ?? 0))} continued={WallLineContinued - continued0} hero-sites={lineHero} finished={lineBuilt} ok={line.All(s => s != null) && lineBuilt && lineHero == 3 && WallLineContinued - continued0 >= 2}"));
        _session.Actions.Send(new JobPriorityCommand("build", jobs0 != null && jobs0.TryGetValue("build", out int b0) ? b0 : 0));
    }

    readonly HashSet<long> _mpStoneDone = new();

    /// <summary>Observer side: stone defence sites that got finished ("[mp] stonewall #id def done=True").</summary>
    void MpWatchWalls()
    {
        if (!MpRuns("walls")) return;
        void Log(Building b)
        {
            if (b == null || b.Construction != null || DefenseRules.TierOf(BuildingDatabase.Get(b.Def)) < 1 || !_mpStoneDone.Add(b.Id)) return;
            GD.Print($"[mp] stonewall #{b.Id} {b.Def} at ({b.X}, {b.Z}) done=True");
        }
        _session.Buildings.Added += Log;
        _session.Buildings.Changed += Log;
    }
}
