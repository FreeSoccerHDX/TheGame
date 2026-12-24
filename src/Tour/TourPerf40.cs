using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.40 performance (agent L): tour step "perf40" and multiplayer step "piles40" (group in tools/mp_test.ps1). What they check
// is counted (checks made, models per frame, chunk meshes built), not timed; the times come from --bench-perf40.
public partial class Main
{
    const string PileItem40 = "item.stone_pickaxe"; // no goods: the workers of the village leave it lying

    /// <summary>
    /// Tour step "perf40" (list workers,village before it): the remembered checks of the preview equal the real ones on the
    /// real terrain and nothing is checked again while the pointer rests; a wall line of 24 is there at once and its models
    /// follow a few per frame; 300 piles are drawn in a few chunk meshes, merge without losing an item and go again.
    /// Pictures "perf40_line", "perf40_piles", "perf40_merged". Prints "[auto] perf40: … ok=…".
    /// </summary>
    async Task TourPerf40(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var piles = new HashSet<long>();
        var walls = new List<long>();
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(DefenseRules.Palisade);
            if ((OpenGround(def, p.WorldX, p.WorldZ, 14, 150, noUnits: true) ?? OpenGround(def, p.WorldX, p.WorldZ, 14, 300)) is not { } o)
            {
                GD.Print("[auto] perf40: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);
            _world.TeleportPlayer(ox + 0.5, oz + 3.5);
            _world.Rig.RotateTo(0f); // looking north: the line lies above the menu on the screen
            _world.Rig.ZoomTo(34f, 50f);
            _world.Rig.SnapToTarget();
            await WaitUntil(() => _world.Terrain.IsSettled, 15);

            // 1) Remembered checks: the same answers as the real check, for several buildings around, asked twice.
            var gen = _world.Generator;
            var cache = menu.Cache;
            var rng = new Random(40);
            int different = 0, free = 0, asked = 0;
            foreach (var d in new[] { DefenseRules.Palisade, DefenseRules.Gate, VillageRules.House, VillageRules.TownCenter, MineRules.Mine }.Select(BuildingDatabase.Get))
                for (int i = 0; i < 120; i++)
                {
                    int x = ox + rng.Next(-60, 60), z = oz + rng.Next(-60, 60), r = rng.Next(4);
                    string real = GameAuthority.PlacementProblem(d, x, z, r, (hx, hz) => gen.Height(hx, hz), _authority.Nodes, _session.Changes, _session.Buildings, info: new SpotInfo(true)); // 0.49: sites clear trees and rocks
                    if (cache.Problem(d, x, z, r, 0) != real || cache.Problem(d, x, z, r, 0) != real) different++;
                    if (real == null) free++;
                    asked++;
                }
            GD.Print($"[auto] perf40: remembered checks: {asked} spots, {free} free, {different} answers differ from the real check ok={different == 0 && free > 20 && free < asked}");

            // 2) A line in the hand with the pointer at rest: no check at all; then placed: all in the store at once, the models follow.
            foreach (var c in def.Cost)
                if (_session.Village.Count(team, c.Item) < 24 * c.Amount) _session.Village.Add(team, c.Item, 24 * c.Amount - _session.Village.Count(team, c.Item));
            menu.Open();
            menu.Select(def.Id);
            menu.BeginWallLine(ox - 12, oz);
            menu.PointerOverride = _world.Rig.Camera.UnprojectPosition(new Vector3((float)(ox + 11.5 - _world.OriginX), gen.Height(ox + 11.5, oz + 0.5), (float)(oz + 0.5 - _world.OriginZ)));
            await Frames(10);
            // A worker of an earlier step who finishes a site changes the layout: then one new check of the line is right. Look at
            // 30 frames in which nothing was built or torn down.
            int checks0 = 0, hits0 = 0, looks = 0;
            (int, long) layout;
            do
            {
                layout = cache.Revision;
                (checks0, hits0) = (cache.Checks, cache.Hits);
                await Frames(30);
            }
            while (cache.Revision != layout && ++looks < 20);
            bool rested = ReferenceEquals(menu.Cache, cache) && cache.Checks == checks0 && cache.Hits > hits0;
            GD.Print($"[auto] perf40: line in the hand, pointer at rest for 30 frames: {cache.Checks - checks0} checks, {cache.Hits - hits0} from memory (building went on {looks}x) ok={rested}");
            // What the real check allows (a tree may stand between the points OpenGround looked at).
            int expected = Enumerable.Range(ox - 12, 24).Count(x => GameAuthority.PlacementProblem(def, x, oz, 0, (hx, hz) => gen.Height(hx, hz), _authority.Nodes, _session.Changes, _session.Buildings, new[] { (p.WorldX, p.WorldZ) }) == null);
            var before = _session.Buildings.All.Select(b => b.Id).ToHashSet();
            string sent = menu.EndWallLine(ox + 11, oz);
            menu.PointerOverride = null;
            menu.Close();
            walls.AddRange(_session.Buildings.All.Where(b => !before.Contains(b.Id) && b.Def == def.Id).Select(b => b.Id));
            int placed = walls.Count;
            int Shown() => walls.Count(id => _world.Buildings.NodeOf(id) != null);
            int first = Shown(), most = 0, frames = 0;
            for (int last = first; frames < 60 && Shown() < placed; frames++)
            {
                await Frames(1);
                most = Math.Max(most, Shown() - last);
                last = Shown();
            }
            bool lineOk = sent == null && placed == expected && placed >= 10 && Shown() == placed && first < placed && most <= World.BuildingView.AddsPerFrame * 2;
            await Frames(5);
            await Shot(dir, "perf40_line");
            GD.Print($"[auto] perf40: line of {placed} placed, {expected} of 24 cells free ({sent ?? "sent"}): {first} models at once, at most {most} a frame, all after {frames} frames ok={lineOk}");
            foreach (var id in walls) _session.Buildings.Remove(id);
            walls.Clear();

            // 3) 300 piles as an older save holds them, then the merge rounds.
            await WaitTicks40(5);
            var view = _world.Piles;
            long Total() => _session.Piles.All.SelectMany(x => x.Items).Where(e => e.Item == PileItem40).Sum(e => (long)e.Count);
            long had = Total();
            int all0 = _session.Piles.All.Count, children0 = view.GetChildCount();
            for (int i = 0; i < 300; i++)
            {
                double a = rng.NextDouble() * Math.Tau, r = 9 + rng.NextDouble() * 16;
                piles.Add(_session.Piles.PutApart(ox + 0.5 + Math.Cos(a) * r, oz + 3.5 + Math.Sin(a) * r, new[] { new ItemStack(PileItem40, 1) }).Id);
            }
            await Frames(12);
            int drawn = view.Count, nodes = view.ChunkNodes;
            await Shot(dir, "perf40_piles");
            bool drawnOk = view.Known == _session.Piles.All.Count && drawn >= 150 && view.IconsShown is > 0 and <= World.ItemPileView.MaxIcons && view.GetChildCount() - children0 <= World.ItemPileView.MaxIcons + 12;
            GD.Print($"[auto] perf40: 300 piles more ({all0} before): {drawn} drawn in {nodes} chunk meshes, {view.IconsShown} icons, {view.GetChildCount() - children0} nodes more ok={drawnOk}");
            bool paused = await WaitFor(() => _session.Piles.MergeRoundDone, 90);
            await Frames(12);
            int left = _session.Piles.All.Count - all0;
            bool mergedOk = paused && left < 150 && Total() == had + 300 && view.Known == _session.Piles.All.Count;
            int builds = view.ChunkBuilds;
            await Frames(40);
            bool calm = view.ChunkBuilds == builds;
            await Shot(dir, "perf40_merged");
            GD.Print($"[auto] perf40: merged to {left} piles, {Total() - had} of 300 items there, nothing rebuilt while nothing changes {calm} ok={mergedOk && calm}");
            foreach (var x in _session.Piles.All.Where(x => piles.Contains(x.Id)).ToList()) _session.Piles.Remove(x.Id);
            piles.Clear();
            await Frames(20);
            GD.Print($"[auto] perf40: removed: {view.Known} piles known, {_session.Piles.All.Count} in the world ok={view.Known == _session.Piles.All.Count && _session.Piles.All.Count <= all0 + 1}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] perf40 failed: {e}");
            GD.Print("[auto] perf40: exception ok=False");
        }
        finally
        {
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
            foreach (var id in walls) _session?.Buildings.Remove(id);
            foreach (var id in piles) _session?.Piles.Remove(id);
        }
    }

    /// <summary>Waits this many simulation ticks.</summary>
    async Task WaitTicks40(int n)
    {
        long end = _authority.SimTick + n;
        await WaitFor(() => _authority == null || _authority.SimTick >= end, 30);
    }

    /// <summary>
    /// Multiplayer step "piles40" (client "a"): five piles the server puts 1.1 m apart become one with all five items in the
    /// guest's mirror, one 12 m away stays alone, and the guest draws what he knows. Prints "[mp] piles40: … ok=…".
    /// </summary>
    async Task MpPiles40()
    {
        try
        {
            var p = _world.Player;
            // Flat and free, 8 m or more from the hero (he picks up what he touches).
            (double X, double Z)? spot = null;
            var def = BuildingDatabase.Get(DefenseRules.Palisade);
            for (int i = 0; i < 400 && spot == null; i++)
            {
                double a = i * 2.4, r = 9 + i * 0.06;
                int x = (int)Math.Floor(p.WorldX + Math.Cos(a) * r), z = (int)Math.Floor(p.WorldZ + Math.Sin(a) * r);
                bool free = true;
                for (int k = -1; free && k <= 15; k++) free = _hud.Build.CheckSpot(def, x + k, z, 0, true, 0, null) == null;
                if (free && Math.Abs(p.WorldZ - z) > 5) spot = (x + 0.5, z + 0.5);
            }
            if (spot is not { } s)
            {
                GD.Print("[mp] piles40: no free row ok=False");
                return;
            }
            var known = _session.Piles.All.Select(x => x.Id).ToHashSet();
            List<ItemPile> Mine() => _session.Piles.All.Where(x => !known.Contains(x.Id) && x.Items.Any(e => e.Item == PileItem40)).ToList();
            int most = 0;
            for (int i = 0; i < 5; i++) _session.Actions.Send(new DebugInterestCommand("pileapart", s.X + i % 3 * 1.1, s.Z + (i > 2 ? 0.2 : 0), 2));
            _session.Actions.Send(new DebugInterestCommand("pileapart", s.X + 14, s.Z, 3));
            bool merged = await WaitFor(() =>
            {
                if (!InGame) return true;
                var now = Mine();
                most = Math.Max(most, now.Count);
                return now.Count == 2 && now.Sum(x => x.Items.Sum(e => e.Count)) == 13;
            }, 60);
            if (!InGame) return;
            var end = Mine();
            bool counts = end.Select(x => x.Items.Where(e => e.Item == PileItem40).Sum(e => e.Count)).OrderBy(n => n).SequenceEqual(new[] { 3, 10 });
            await Frames(5);
            bool drawn = _world.Piles.Known == _session.Piles.All.Count;
            GD.Print($"[mp] piles40: 6 piles put down, at most {most} seen, {end.Count} left with {string.Join(" + ", end.Select(x => x.Items.Sum(e => e.Count)))} items, drawn {drawn} ok={merged && counts && drawn}");
            foreach (var x in end) _session.Actions.Send(new DebugInterestCommand("take", x.X, x.Z));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] piles40: failed {e.Message} ok=False");
        }
    }
}
