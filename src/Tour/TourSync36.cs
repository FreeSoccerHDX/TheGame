using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.36 multiplayer checks of the sync fixes (agent C): a drawn wall line arrives as ONE event with one place sound
// (BuildingsPlacedEvent), and enemies beyond FastSyncRadius are still reported five times a second, so a guest sees
// them move smoothly. Research (controls group) and the well's sips (towncentre group) are checked in their steps.
public partial class Main
{
    /// <summary>
    /// MP step "syncfix" (roles "a" and "walk"): the guest places a five-cell palisade line and counts what comes back
    /// (one line event with five segments, no single upserts, one sound), then a raiding bandit ~100 m away is watched on
    /// the guest's mirror: its position must arrive about five times a second. Prints "[mp] syncfix-line: … ok=…" and
    /// "[mp] syncfix-enemy: … ok=…".
    /// </summary>
    async Task MpSync36()
    {
        var p = _world.Player;
        string line = "not run", enemy = "not run";
        bool okLine = false, okEnemy = false;
        var events = new List<GameEvent>();
        void OnEvent(GameEvent e)
        {
            if (e is BuildingsPlacedEvent || e is BuildingUpsertEvent) events.Add(e);
        }
        _session.Actions.EventReceived += OnEvent;
        var placedIds = new List<long>();
        var known = _session.Units.All.Select(u => u.Id).ToHashSet();
        try
        {
            _session.Actions.Send(new DebugGrantCommand("item.wood", 20));
            _session.Actions.Send(new DebugSpawnEnemyCommand(null, p.WorldX, p.WorldZ, -40)); // leftovers of earlier steps (not the bandit of the step "combat", which a later player must get)
            await Wait(0.5);
            if (!InGame) return;
            // A free row of five cells near the hero (on his level).
            var palDef = BuildingDatabase.Get(DefenseRules.Palisade);
            var area = OpenGround(palDef, p.WorldX, p.WorldZ, 4, 60, noUnits: true);
            int hx = (int)Math.Floor(area?.X ?? p.WorldX), hz = (int)Math.Floor(area?.Z ?? p.WorldZ);
            int wz = hz;
            foreach (int dz in new[] { 0, 2, -2, 4, -4 })
                if (Enumerable.Range(hx - 2, 5).All(x => _hud.Build.CheckPlacement(palDef, x, hz + dz, 0, true, 0) == null)) { wz = hz + dz; break; }
            p.WalkTo(hx + 0.5, wz - 2.5);
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, hx + 0.5, wz - 2.5) < 1.5, 20);
            if (!InGame) return;
            await Wait(0.3);
            events.Clear();
            int sounds0 = _hud.Build.LineSounds;
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, hx - 2, wz, hx + 2, wz));
            bool placed = await WaitFor(() => !InGame || events.OfType<BuildingsPlacedEvent>().Any(), 6);
            await Wait(0.5);
            if (!InGame) return;
            var lineEvents = events.OfType<BuildingsPlacedEvent>().ToList();
            int segs = lineEvents.Sum(e => e.Buildings?.Count ?? 0);
            var lineIds = lineEvents.SelectMany(e => e.Buildings).Select(b => b.Id).ToHashSet();
            int singles = events.TakeWhile(e => e is not BuildingsPlacedEvent).OfType<BuildingUpsertEvent>().Count(e => e.Building != null && lineIds.Contains(e.Building.Id)); // per-segment upserts before the line event (the old way)
            placedIds.AddRange(lineEvents.SelectMany(e => e.Buildings).Select(b => b.Id));
            int mirrored = placedIds.Count(id => _session.Buildings.Get(id) != null);
            int sounds = _hud.Build.LineSounds - sounds0;
            okLine = placed && lineEvents.Count == 1 && segs >= 1 && mirrored == segs && singles == 0 && sounds == 1;
            line = Inv($"line ({hx - 2},{wz})-({hx + 2},{wz}): line events {lineEvents.Count} with {segs} segments, mirrored {mirrored}, single upserts {singles}, place sounds {sounds}");

            // A raiding bandit ~100 m away walks towards the village: the guest gets its position ~5 times a second.
            double ang = 0.7, ex = p.WorldX + Math.Cos(ang) * 100, ez = p.WorldZ + Math.Sin(ang) * 100;
            known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugRaidCommand(ex, ez, 1));
            Unit bandit = null;
            await WaitFor(() => !InGame || (bandit = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && CombatRules.IsHostile(u))) != null, 6);
            if (!InGame) return;
            var changes = new List<double>();
            double lx = double.NaN, lz = double.NaN, minD = double.MaxValue, maxD = 0;
            double t0 = SimMsec() / 1000.0;
            while (InGame && bandit != null && SimMsec() / 1000.0 - t0 < 4.0)
            {
                await Frames(1);
                var u = _session.Units.Get(bandit.Id);
                if (u == null) break;
                double d = Dist(u.X, u.Z, p.WorldX, p.WorldZ);
                if (d < UnitLod.FastSyncRadius + 6) continue; // only beyond the old fast radius
                minD = Math.Min(minD, d);
                maxD = Math.Max(maxD, d);
                if (u.X != lx || u.Z != lz)
                {
                    if (!double.IsNaN(lx)) changes.Add(SimMsec() / 1000.0);
                    lx = u.X;
                    lz = u.Z;
                }
            }
            double mean = changes.Count >= 2 ? (changes[^1] - changes[0]) / (changes.Count - 1) : double.NaN;
            okEnemy = bandit != null && changes.Count >= 6 && mean < 0.45;
            enemy = Inv($"bandit #{bandit?.Id ?? 0} at {minD:0}-{maxD:0} m: {changes.Count} position updates in 4 s, mean interval {mean:0.00} s (before 0.36: 1 s beyond {UnitLod.FastSyncRadius} m)");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            if (InGame)
            {
                // Clean up: the line and the bandit (only this one: the bandit of the step "combat" stays for a later player).
                foreach (long id in placedIds)
                    if (_session.Buildings.Get(id) != null) _session.Actions.Send(new RemoveBuildingCommand(id, false, false));
                foreach (var u in _session.Units.All.Where(u => CombatRules.IsHostile(u) && !known.Contains(u.Id)).ToList())
                    _session.Actions.Send(new DebugSpawnEnemyCommand(u.Kind, u.X, u.Z, -8));
                GD.Print($"[mp] syncfix-line: {line} ok={okLine}");
                GD.Print($"[mp] syncfix-enemy: {enemy} ok={okEnemy}");
            }
        }
    }
}
