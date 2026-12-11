using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.32 combat timing (playtest: "the cave troll hurt me at the start of its swing"): the single-player tour step
// "strike" and the multiplayer check inside MpCombat (TourCombat.cs).
public partial class Main
{
    /// <summary>
    /// Tour step "strike": a wolf and a cave troll attack the hero (debug spawns on open ground, mode Normal). Each blow
    /// starts with a UnitStrikeEvent and its damage (CombatHitEvent) arrives one wind-up later; the enemy model's swing is
    /// then at its hit (ImpactPhase). A boss slam (BossSlamEvent) makes the troll slam with both arms. Prints
    /// "[auto] strike: … ok=…". Leaves no enemies and full health behind.
    /// </summary>
    async Task TourStrike(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        if (p == null || units == null || _authority == null)
        {
            GD.Print("[auto] strike: setup ok=False (no player, units or authority)");
            return;
        }
        var me = NetConst.HostNetId;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        var rig = _world.Rig;
        // 0.37: in simulation ticks (GameEvent.Tick of the strike and of the damage); the swing phase of the model at the
        // damage tick from its swing anchored at the strike tick (EnemyModel.PhaseAtTick) - no frame or wall time.
        var strikeAt = new Dictionary<long, long>();
        var samples = new List<(string Kind, long Gap, float Phase, float Impact, bool Swinging)>();
        void OnEvent(GameEvent e)
        {
            if (e is UnitStrikeEvent s) strikeAt[s.Unit] = s.Tick;
            else if (e is CombatHitEvent h && h.TargetNet == me && h.By != 0 && strikeAt.TryGetValue(h.By, out long t0))
            {
                var m = units.EnemyModelOf(h.By);
                samples.Add((_session.Units.Get(h.By)?.Kind ?? "?", h.Tick - t0, m?.PhaseAtTick(h.Tick) ?? -1f, m?.ImpactPhase ?? 0f, m != null && m.StrikeTick == t0));
            }
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            _authority.ClearEnemies();
            // Open ground: no workers, buildings or trees near (the full tour leaves a village around the town centre).
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
            double bx = tc?.GetFootprint().CenterX ?? p.WorldX, bz = tc?.GetFootprint().CenterZ ?? p.WorldZ;
            double sx = bx + 70, sz = bz;
            for (int i = 0; i < 24; i++)
            {
                double a = i * Math.Tau / 24, x = bx + Math.Cos(a) * 75, z = bz + Math.Sin(a) * 75;
                if (_world.Generator.Height(x, z) > 0.8f && !_world.Resources.Near(x, z, 8).Any(n => !_session.Changes.IsDepleted(n.Id))
                    && !_session.Units.All.Any(u => !CombatRules.IsHostile(u) && Dist(u.X, u.Z, x, z) < 30)
                    && !_session.Buildings.All.Any(b => b.GetFootprint().DistanceTo(x, z) < 12))
                {
                    (sx, sz) = (x, z);
                    break;
                }
            }
            _world.TeleportPlayer(sx, sz);
            rig.RotateTo(0f);
            rig.ZoomTo(12f, 45f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var v = _authority.VitalsOf(me);

            foreach (string kind in new[] { CombatRules.Wolf, "cave_troll" })
            {
                v?.Set(v.Food, v.Water, 100);
                int before = samples.Count;
                _authority.Handle(me, new DebugSpawnEnemyCommand(kind, p.WorldX + 2.2, p.WorldZ - 1.5, 1));
                var enemy = _session.Units.All.Where(u => CombatRules.IsHostile(u) && u.Kind == kind).OrderByDescending(u => u.Id).FirstOrDefault();
                bool shot = false;
                await WaitFor(() =>
                {
                    if (v != null && v.Health < 40) v.Set(v.Food, v.Water, 100); // stays standing
                    var m = enemy != null ? units.EnemyModelOf(enemy.Id) : null;
                    if (!shot && kind != CombatRules.Wolf && m != null && m.Striking && m.SwingPhase > 0.3f) shot = true;
                    return samples.Count - before >= 2;
                }, 20);
                if (kind != CombatRules.Wolf) await Shot(dir, "strike_troll_swing");
                var mine = samples.Skip(before).ToList();
                float windup = CombatRules.WindupSeconds(EnemyDatabase.Get(kind));
                bool timed = mine.Count >= 2 && mine.All(s => TicksMatch(s.Gap, windup));
                // within the phase of two ticks (TicksMatch lets the damage tick lie up to two ticks past the exact wind-up)
                bool inSwing = mine.Count >= 2 && mine.All(s => s.Swinging && s.Phase >= 0f && Math.Abs(s.Phase - s.Impact) <= s.Impact * 2 * GameAuthority.TickSeconds / Math.Max(0.15, windup) + 1e-3);
                GD.Print(Inv($"[auto] strike: {kind} blows {mine.Count}, wind-up {windup:0.00} s = {Math.Ceiling(windup / GameAuthority.TickSeconds - 1e-6):0} ticks, damage after {string.Join("/", mine.Select(s => s.Gap))} ticks, swing phase at the hit {string.Join("/", mine.Select(s => s.Phase.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)))} (hit {mine.FirstOrDefault().Impact:0.00}) ok={timed && inSwing}"));
                _authority.ClearEnemies();
                await Wait(0.3);
            }

            // The boss slam: the warning circle's end and the troll's two-handed slam come together.
            _authority.Handle(me, new DebugSpawnEnemyCommand("cave_troll", p.WorldX + 6, p.WorldZ + 6, 1));
            var troll = _session.Units.All.Where(u => CombatRules.IsHostile(u) && u.Kind == "cave_troll").OrderByDescending(u => u.Id).FirstOrDefault();
            await WaitFor(() => troll != null && units.EnemyModelOf(troll.Id) != null, 5);
            var tm = troll != null ? units.EnemyModelOf(troll.Id) : null;
            int shown0 = tm?.StrikesShown ?? 0;
            float slamSeconds = 1.4f;
            if (troll != null) _authority.Sink?.Send(me, new BossSlamEvent(troll.Id, troll.X, troll.Z, 3.6f, slamSeconds)); // the event alone (no cave here)
            await Wait(slamSeconds * 0.5f);
            // 0.37: the phase half-way through the slam in ticks (from the slam event's tick), not after a frame-timed wait
            float mid = tm != null ? tm.PhaseAtTick(tm.StrikeTick + TicksOf(slamSeconds * 0.5)) : -1f;
            bool slamOk = tm != null && tm.StrikesShown > shown0 && tm.StrikeTick >= 0 && mid > 0.15f && mid < 0.5f;
            GD.Print(Inv($"[auto] strike: boss slam swing started {tm?.StrikesShown - shown0}, phase half-way {mid:0.00} ok={slamOk}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] strike: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _authority.ClearEnemies();
            _authority.EnemyMode = mode0;
            var v = _authority.VitalsOf(me);
            if (v != null) v.Set(v.Food, v.Water, 100);
        }
        GD.Print("[auto] strike: done");
    }
}
