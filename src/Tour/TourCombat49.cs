using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 tour step "combat49" (alone after workers,village): the standing hero fights back and takes the next enemy, an order
// of the player goes first, the hit shows its side; the dodge roll and a wall; the raid banner with countdown, count, alarm
// and pause; defeat with killer, marker and picking up. Prints "[auto] combat49: … ok=…".
public partial class Main
{
    /// <summary>An open spot at least <paramref name="away"/> m from the town centre and from trees, near it.</summary>
    (double X, double Z)? OpenSpot49(double away)
    {
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Team == VillageRules.LocalTeam);
        if (tc == null) return null;
        var f = tc.GetFootprint();
        for (double d = away; d < away + 90; d += 8)
            for (int i = 0; i < 16; i++)
            {
                double x = f.CenterX + Math.Cos(i * Math.Tau / 16) * d, z = f.CenterZ + Math.Sin(i * Math.Tau / 16) * d;
                float h = _world.Generator.Height(x, z);
                if (h < 0.8f || Math.Abs(_world.Generator.Height(x + 8, z) - h) > 1.5f || Math.Abs(_world.Generator.Height(x, z + 8) - h) > 1.5f) continue;
                if (_world.Resources.Near(x, z, 10).Any(n => !_session.Changes.IsDepleted(n.Id)) || _session.Buildings.Near(x, z, 14).Any()) continue;
                if (_session.Units.All.Any(u => Dist(u.X, u.Z, x, z) < 25)) continue;
                return (x, z);
            }
        return null;
    }

    async Task TourCombat49(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || OpenSpot49(45) is not { } spot)
        {
            GD.Print("[auto] combat49: setup ok=False");
            return;
        }
        int me = NetConst.HostNetId;
        var a = _authority;
        var mode0 = a.EnemyMode;
        var back = (p.WorldX, p.WorldZ);
        var vitals = a.VitalsOf(me);
        void Heal() => vitals.Set(100, 100, 100);
        try
        {
            a.EnemyMode = EnemyMode.Normal;
            _world.TeleportPlayer(spot.X, spot.Z);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(13f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            a.ClearEnemies(p.WorldX, p.WorldZ, 120);

            await TourDefend49(dir, p, me, Heal);
            a.ClearEnemies(p.WorldX, p.WorldZ, 120);
            await TourDodge49(dir, p);
            await TourRaid49(dir, p, me);
            await TourDeath49(dir, p, me, vitals);
        }
        finally
        {
            p.DefendAllowed = false;
            if (_state == State.Paused) Resume();
            a.ClearRaiders();
            a.ClearEnemies(p.WorldX, p.WorldZ, 160);
            if (a.AlarmActive(VillageRules.LocalTeam)) a.Alarm(VillageRules.LocalTeam, false);
            a.EnemyMode = mode0;
            await WaitFor(() => !p.Downed, 20);
            Heal();
            _world.TeleportPlayer(back.WorldX, back.WorldZ);
            _world.Rig.SnapToTarget();
        }
    }

    async Task TourDefend49(string dir, PlayerCharacter p, int me, Action heal)
    {
        // 1) Standing and bitten: he turns on the wolf, then on the second one, by himself.
        p.DefendAllowed = true;
        int fx0 = p.HitFx?.Shown ?? 0, own0 = p.DefendsStarted;
        _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 3, p.WorldZ, 1));
        _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 4.5, p.WorldZ + 1, 1));
        float edge = 0f;
        var side = Vector2.Zero;
        bool shot = false;
        bool WolvesGone() => !_session.Units.All.Any(u => u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, p.WorldX, p.WorldZ) < 40);
        double end = TestClock + 60;
        while (TestClock < end && !WolvesGone())
        {
            heal();
            if (p.HitFx is { } f && f.Strength > edge) (edge, side) = (f.Strength, f.Side);
            if (!shot && p.HitFx?.Strength > 0.35f)
            {
                shot = true;
                await Shot(dir, "combat49_hit");
            }
            await Frames(1);
        }
        bool won = WolvesGone();
        GD.Print(Inv($"[auto] combat49: standing hero bitten: fights begun by himself {p.DefendsStarted - own0}, both wolves beaten {won}, red edge {edge:0.00} side ({side.X:0.0}, {side.Y:0.0}) shown {p.HitFx?.Shown - fx0} ok={won && p.DefendsStarted - own0 >= 1 && edge > 0.3f && side.Length() > 0.9f}"));

        // 2) Walking on the player's order: he does not turn back. Switched off: he never does.
        await Wait(0.5);
        own0 = p.DefendsStarted;
        _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX - 2, p.WorldZ, 1));
        int bites = 0;
        void OnEvent(GameEvent e)
        {
            if (e is CombatHitEvent h && h.TargetNet == me) bites++;
        }
        _session.Actions.EventReceived += OnEvent;
        double x0 = p.WorldX, z0 = p.WorldZ;
        p.WalkTo(x0 + 9, z0);
        await WaitFor(() => { heal(); return !p.HasTarget; }, 8);
        bool walked = Dist(p.WorldX, p.WorldZ, x0 + 9, z0) < 2 && p.DefendsStarted == own0;
        bool setting = GameSettings.Current.HeroFightsBack;
        GameSettings.Current.HeroFightsBack = false;
        bites = 0;
        await WaitFor(() => { heal(); return bites >= 2; }, 20);
        bool passive = bites >= 2 && p.DefendsStarted == own0 && !p.IsAttacking;
        GameSettings.Current.HeroFightsBack = setting;
        _session.Actions.EventReceived -= OnEvent;
        p.DefendAllowed = false;
        GD.Print($"[auto] combat49: an order goes first {walked}; setting off: bitten {bites}x and stands {passive} ok={walked && passive}");
    }

    async Task TourDodge49(string dir, PlayerCharacter p)
    {
        await Wait(DodgeRules.Cooldown + 0.3);
        p.StopAttack();
        int rolls = p.RollsSeen;
        double x0 = p.WorldX, z0 = p.WorldZ;
        p.Facing = 0f; // north
        bool asked = p.RequestDodge();
        await WaitFor(() => p.Rolling, 2);
        await WaitFor(() => !p.Rolling || Dist(p.WorldX, p.WorldZ, x0, z0) > 1.4, 2);
        Engine.TimeScale = 0.02; // the picture shows the middle of the roll, whatever the frame rate
        await Shot(dir, "combat49_roll");
        Engine.TimeScale = 1;
        await WaitFor(() => !p.Rolling, 2);
        await Wait(0.4);
        double way = Dist(p.WorldX, p.WorldZ, x0, z0);
        bool again = p.RequestDodge(); // too early
        bool upright = p.GetNode<Node3D>("Model").Rotation.Length() < 0.01f && p.GetNode<Node3D>("Model").Scale.IsEqualApprox(Vector3.One);
        GD.Print(Inv($"[auto] combat49: roll asked {asked}, seen {p.RollsSeen - rolls}, {way:0.0} m to the north {p.WorldZ < z0 - 2}, second one refused {!again}, upright {upright} ok={asked && p.RollsSeen == rolls + 1 && way is > 2.4 and < 4.8 && p.WorldZ < z0 - 2 && !again && upright}"));

        // Against a building: it stops him.
        var tc = _session.Buildings.All.First(b => b.Def == VillageRules.TownCenter && b.Team == VillageRules.LocalTeam);
        var f = tc.GetFootprint();
        var at = (X: p.WorldX, Z: p.WorldZ);
        _world.TeleportPlayer(f.CenterX, f.Z1 + 1.2);
        await Wait(DodgeRules.Cooldown);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        p.Facing = 0f;
        rolls = p.RollsSeen;
        p.RequestDodge();
        await WaitFor(() => p.RollsSeen > rolls, 2);
        double deepest = double.MaxValue;
        await WaitFor(() => { deepest = Math.Min(deepest, f.DistanceTo(p.WorldX, p.WorldZ)); return !p.Rolling; }, 2);
        GD.Print(Inv($"[auto] combat49: roll at the town centre's wall {p.RollsSeen - rolls}, nearest {deepest:0.00} m outside ok={p.RollsSeen == rolls + 1 && deepest > 0.05}"));
        _world.TeleportPlayer(at.X, at.Z);
        await Wait(0.5);
    }

    async Task TourRaid49(string dir, PlayerCharacter p, int me)
    {
        var a = _authority;
        var banner = RaidHud.Find(_hud);
        int team = VillageRules.LocalTeam;
        var tc = _session.Buildings.All.First(b => b.Def == VillageRules.TownCenter && b.Team == team).GetFootprint();
        a.ClearRaiders();
        a.Handle(me, new DebugTroopsCommand("camp-raid", X: tc.CenterX + 120, Z: tc.CenterZ, Value: 40));
        bool shown = await WaitFor(() => banner.Showing && banner.Shown.Announced, 5);
        string ahead = banner.Text;
        double s0 = banner.Shown.Seconds, t0 = TestClock;
        await Wait(3);
        double ran = s0 - banner.Shown.Seconds, passed = TestClock - t0;
        await Shot(dir, "combat49_announced");
        banner.AlarmButton.EmitSignal(BaseButton.SignalName.Pressed);
        bool alarm = await WaitFor(() => a.AlarmActive(team) && banner.AlarmButton.Text == "Entwarnung", 3);
        banner.AlarmButton.EmitSignal(BaseButton.SignalName.Pressed);
        bool clear = await WaitFor(() => !a.AlarmActive(team) && banner.AlarmButton.Text == "Alarm", 3);
        GD.Print(Inv($"[auto] combat49: banner '{ahead}', counts down {ran:0.0} s in {passed:0.0} s, alarm {alarm}, all-clear {clear} ok={shown && ahead.StartsWith("Überfall aus ") && Math.Abs(ran - passed) < 0.7 && alarm && clear}"));

        // The pause menu: the countdown and the swings stand still.
        double before = banner.Shown.Seconds;
        Pause();
        await Frames(2);
        double held = banner.Shown.Seconds;
        await Frames(40);
        bool still = Math.Abs(banner.Shown.Seconds - held) < 1e-6 && UnitView.SimRate == 0;
        Resume();
        await Wait(1);
        bool goes = banner.Shown.Seconds < held - 0.4 && UnitView.SimRate > 0;
        GD.Print(Inv($"[auto] combat49: pause at {before:0.0} s: stands {still}, goes on {goes} ok={still && goes}"));

        // Under way: how many are left; a click looks there.
        a.ClearRaiders();
        await WaitFor(() => !banner.Showing, 5);
        bool gone = !banner.Showing;
        a.Handle(me, new DebugTroopsCommand("warband", X: tc.CenterX + 70, Z: tc.CenterZ, Count: 2, Value: 1));
        await WaitFor(() => banner.Shown.Running, 5);
        string running = banner.Text;
        int left0 = banner.Shown.Left;
        Click(banner.GetGlobalRect().Position + new Vector2(24, banner.Size.Y * 0.5f));
        await Frames(3);
        bool looked = _world.Rig.LookingAway && Dist(LastWarningJump.X, LastWarningJump.Z, banner.From.X, banner.From.Z) < 8;
        await Wait(1.2);
        await Shot(dir, "combat49_running");
        _world.Rig.ReturnToHero();
        long first = a.RaidOf(team).Units.FirstOrDefault();
        if (a.Units.Get(first) is { } r) a.ClearEnemies(r.X, r.Z, 0.6);
        bool fewer = await WaitFor(() => banner.Shown.Left < left0 || !banner.Showing, 5);
        bool music = await WaitFor(() => AudioManager.Instance?.Mood == MusicMood.Danger, 6);
        string later = banner.Text;
        a.ClearRaiders();
        bool over = await WaitFor(() => !banner.Showing, 5);
        GD.Print($"[auto] combat49: called off {gone}, under way '{running}', click looks there {looked}, then '{later}' {fewer}, danger music {music}, over {over} ok={gone && running.StartsWith("Überfall: noch 3 von 3") && looked && fewer && music && over}");
    }

    async Task TourDeath49(string dir, PlayerCharacter p, int me, PlayerVitals vitals)
    {
        await Wait(0.5);
        int wood = _session.Inventory.Count("item.wood");
        _session.Inventory.Add("item.wood", 7);
        vitals.Set(100, 100, 2);
        double x = p.WorldX, z = p.WorldZ;
        _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 2, p.WorldZ, 1));
        bool down = await WaitFor(() => p.Downed, 25);
        await WaitFor(() => p.DeathTextShown, 5);
        await Shot(dir, "combat49_death");
        string hint = p.DeathHint;
        _authority.ClearEnemies(x, z, 120);
        bool text = hint.Contains("Besiegt von: Wolf") && hint.Contains("markiert");
        bool up = await WaitFor(() => !p.Downed, 25);
        bool marked = await WaitFor(() => PileMarker != null, 3);
        var pile = _authority.HeroPileOf(me);
        bool there = pile != null && marked && Dist(PileMarker.X, PileMarker.Z, pile.X, pile.Z) < 0.1;
        if (pile != null)
        {
            _world.TeleportPlayer(pile.X + 6, pile.Z + 3);
            _world.Rig.SnapToTarget();
            await Wait(1.5);
            await Shot(dir, "combat49_marker");
            _world.TeleportPlayer(pile.X + 0.6, pile.Z);
            await Wait(0.3);
            _session.Actions.Send(new TakePileCommand(pile.Id));
        }
        bool taken = await WaitFor(() => PileMarker == null, 5);
        GD.Print($"[auto] combat49: defeated {down}, '{hint.Replace("\n", " / ")}' {text}, stands again {up}, goods marked {there}, picked up and marker gone {taken} (wood {wood} -> {_session.Inventory.Count("item.wood")}) ok={down && text && up && there && taken && _session.Inventory.Count("item.wood") >= 7}");
    }
}
