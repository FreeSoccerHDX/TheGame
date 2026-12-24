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

// 0.40 caves and boss fight (playtest): tour step "cavefight40".
public partial class Main
{
    /// <summary>
    /// Tour step "cavefight40": inside the nearest cave the puddles show neither sun nor sky; the crosshair (and a click
    /// from above) hits the troll on every part of his body; the keys 1 and 2 use the abilities against him. Prints
    /// "[auto] cavefight40: … ok=…".
    /// </summary>
    async Task TourCaveFight40(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var site = p != null ? NearestMouth(out _, out _) : null;
        var hud = _hud != null ? CaveHud.Ensure(_hud) : null;
        if (site == null || _caveView == null || _caveFirstPerson == null || hud == null || _authority == null || _dayNight == null)
        {
            GD.Print("[auto] cavefight40: setup ok=False");
            return;
        }
        int id = site.Id, me = NetConst.HostNetId;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        void Heal()
        {
            var v = _authority.VitalsOf(me);
            v?.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
        }
        void Aim(Vector3 at)
        {
            var d = at - rig.Camera.GlobalPosition;
            float flat = Mathf.Max(0.05f, new Vector2(d.X, d.Z).Length());
            rig.Look(Mathf.Wrap(Mathf.Atan2(-d.X, -d.Z) - rig.Yaw, -Mathf.Pi, Mathf.Pi), Mathf.RadToDeg(Mathf.Atan2(d.Y, flat)) - rig.LookPitch);
        }
        try
        {
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            _session.Actions.Send(new CaveCommand(id, CaveAction.Enter));
            bool inside = await WaitFor(() => _caveView.HeroCave == id && _caveFirstPerson.Active, 6);
            await WaitFor(() => _caveView.ShellReady, 20);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            _session.Actions.Send(new DebugCaveCommand(id, "kill"));
            Heal();
            GD.Print($"[auto] cavefight40: inside {inside} ok={inside}");

            await CaveWater40(dir, site, p, rig);
            await CavePick40(dir, site, p, rig, Heal, Aim);
            await CaveAbilities40(dir, site, p, rig, Heal, Aim);
            await CaveSteps40(site, p, rig, Heal, Aim);
            await CaveAttacks40(dir, site, p, rig, Heal, Aim);
            await CaveMeal40(dir, p);
            await CaveLeave40(dir, site, p, rig);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cavefight40: failed {e} ok=False");
        }
        finally
        {
            p.StopAttack();
            p.AimOverride = null;
            if (_world.Generator.Caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => !p.InCave, 5);
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            await ResetHeroProgress();
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            _authority.EnemyMode = mode0;
            Heal();
        }
        GD.Print("[auto] cavefight40: done");
    }

    /// <summary>A free spot <paramref name="d"/> metres from (x, z) with a clear line, or null.</summary>
    (double X, double Z)? CaveStand40(CaveSite site, double x, double z, double d)
    {
        var caves = _world.Generator.Caves;
        for (int i = 0; i < 32; i++)
        {
            double a = i * Math.PI / 16;
            bool free = true;
            for (double t = 0.4; t <= d && free; t += 0.4) free = site.FloorAt(x + Math.Cos(a) * t, z + Math.Sin(a) * t) && !caves.WallAt(x + Math.Cos(a) * t, z + Math.Sin(a) * t, 0.5);
            if (free) return (x + Math.Cos(a) * d, z + Math.Sin(a) * d);
        }
        return null;
    }

    /// <summary>Stands d metres from the boss and waits until both are drawn there.</summary>
    async Task<bool> CaveAtBoss40(CaveSite site, double d, Action heal)
    {
        var boss = _authority.CaveBoss(site.Id);
        if (boss == null || CaveStand40(site, boss.X, boss.Z, d) is not { } s) return false;
        _world.TeleportPlayer(s.X, s.Z);
        _authority.UpdatePosition(NetConst.HostNetId, s.X, s.Z, false);
        heal();
        await Frames(4);
        return _world.Units.EnemyModelOf(boss.Id) != null;
    }

    // ---------------------------------------------------------------- 1) water

    /// <summary>The picture now as an image (after the frame was drawn).</summary>
    async Task<Image> Picture40()
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return GetViewport().GetTexture().GetImage();
    }

    static float Change40(Image a, Image b, Rect2I area)
    {
        float max = 0f;
        for (int y = Math.Max(0, area.Position.Y); y < Math.Min(a.GetHeight(), area.End.Y); y++)
            for (int x = Math.Max(0, area.Position.X); x < Math.Min(a.GetWidth(), area.End.X); x++)
                max = Math.Max(max, Math.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance));
        return max;
    }

    async Task CaveWater40(string dir, CaveSite site, PlayerCharacter p, CameraRig rig)
    {
        var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
        var sun = FindChildren("*", "DirectionalLight3D", true, false).OfType<DirectionalLight3D>().FirstOrDefault(l => l.Name != "Moon");
        var puddles = site.Shape.Decor.Items.Where(d => d.Kind == CaveDecoKind.Puddle).OrderByDescending(d => d.Size).ToList();
        if (env == null || sun == null || puddles.Count == 0)
        {
            GD.Print($"[auto] cavefight40: water: {puddles.Count} puddles, environment {env != null}, sun {sun != null} ok=False");
            return;
        }
        // Look along the sun's light at a puddle, so its glint comes straight into the camera.
        var ray = -sun.GlobalTransform.Basis.Z;
        var flat = new Vector2(ray.X, ray.Z).Normalized();
        (double X, double Z, CaveDeco D)? spot = null;
        foreach (var d in puddles)
        {
            double wx = site.OriginX + d.X, wz = site.OriginZ + d.Z;
            float back = (CameraRig.EyeHeight) / Math.Max(0.2f, -ray.Y / new Vector2(ray.X, ray.Z).Length());
            double sx = wx + flat.X * back, sz = wz + flat.Y * back;
            if (site.FloorAt(sx, sz) && !_world.Generator.Caves.WallAt(sx, sz, 0.4)) { spot = (sx, sz, d); break; }
        }
        if (spot is not { } s)
        {
            GD.Print("[auto] cavefight40: water: no puddle with room to stand ok=False");
            return;
        }
        _world.TeleportPlayer(s.X, s.Z);
        await Frames(4);
        var at = new Vector3((float)(site.OriginX + s.D.X - _world.OriginX), s.D.Y + site.Floor, (float)(site.OriginZ + s.D.Z - _world.OriginZ));
        var to = at - rig.Camera.GlobalPosition;
        rig.Look(Mathf.Wrap(Mathf.Atan2(-to.X, -to.Z) - rig.Yaw, -Mathf.Pi, Mathf.Pi), Mathf.RadToDeg(Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length())) - rig.LookPitch);
        await Wait(0.3);
        await Shot(dir, "cavefight40_water");
        // For the eye: the puddle nearest to a torch, seen towards the torch (its light may still glint).
        var lit = puddles.SelectMany(d => site.Layout.Torches.Select(t => (Puddle: d, Torch: site.World(t.Item1, t.Item2))))
            .OrderBy(x => Dist(site.OriginX + x.Puddle.X, site.OriginZ + x.Puddle.Z, x.Torch.X, x.Torch.Z)).First();
        var pose = (p.WorldX, p.WorldZ, rig.Yaw, rig.LookPitch);
        double lx = site.OriginX + lit.Puddle.X, lz = site.OriginZ + lit.Puddle.Z, ld = Math.Max(0.1, Dist(lx, lz, lit.Torch.X, lit.Torch.Z));
        double ex = lx + (lx - lit.Torch.X) / ld * 1.8, ez = lz + (lz - lit.Torch.Z) / ld * 1.8;
        if (site.FloorAt(ex, ez))
        {
            _world.TeleportPlayer(ex, ez);
            await Frames(4);
            var look = new Vector3((float)(lx - _world.OriginX), site.Floor, (float)(lz - _world.OriginZ)) - rig.Camera.GlobalPosition;
            rig.Look(Mathf.Wrap(Mathf.Atan2(-look.X, -look.Z) - rig.Yaw, -Mathf.Pi, Mathf.Pi), Mathf.RadToDeg(Mathf.Atan2(look.Y, new Vector2(look.X, look.Z).Length())) - rig.LookPitch);
            await Wait(0.3);
            await Shot(dir, "cavefight40_water_torch");
            _world.TeleportPlayer(pose.WorldX, pose.WorldZ);
            await Frames(4);
            rig.Look(Mathf.Wrap(pose.Yaw - rig.Yaw, -Mathf.Pi, Mathf.Pi), pose.LookPitch - rig.LookPitch);
            await Frames(2);
        }
        await Wait(0.3); // the camera has arrived
        var c = GetViewport().GetTexture().GetSize() * 0.5f;
        var area = new Rect2I((int)c.X - 60, (int)c.Y - 30, 120, 60);
        float spec0 = sun.LightSpecular;
        var src0 = env.ReflectedLightSource;
        GetTree().Paused = true; // the torches and the hand stand still between the pictures
        float sunShare = 1f, skyShare = 1f, drift = 1f;
        try
        {
            // Only a picture that stands still can be compared: the last one, with everything as before, must match the first.
            for (int round = 0; round < 10 && drift >= 0.01f; round++)
            {
                var with = await Picture40();
                sun.LightSpecular = 0f;
                var noSun = await Picture40();
                sun.LightSpecular = spec0;
                env.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
                var noSky = await Picture40();
                env.ReflectedLightSource = src0;
                var again = await Picture40();
                drift = Change40(with, again, area);
                sunShare = Change40(with, noSun, area);
                skyShare = Change40(with, noSky, area);
            }
        }
        finally
        {
            sun.LightSpecular = spec0;
            env.ReflectedLightSource = src0;
            GetTree().Paused = false;
        }
        GD.Print(Inv($"[auto] cavefight40: water: {puddles.Count} puddles, sun glint on one {sunShare:0.000}, sky reflection {skyShare:0.000}, picture still {drift:0.000} (brightness 0..1) ok={sunShare < 0.02f && skyShare < 0.02f && drift < 0.01f}"));
    }

    // ---------------------------------------------------------------- 2) picking

    async Task CavePick40(string dir, CaveSite site, PlayerCharacter p, CameraRig rig, Action heal, Action<Vector3> aim)
    {
        if (!await CaveAtBoss40(site, 3.2, heal))
        {
            GD.Print("[auto] cavefight40: pick: no boss ok=False");
            return;
        }
        var boss = _authority.CaveBoss(site.Id);
        var model = _world.Units.EnemyModelOf(boss.Id);
        var centre = GetViewport().GetVisibleRect().Size * 0.5f;
        int parts = 0, hit = 0;
        var missed = new List<string>();
        var meshes = model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
        foreach (var m in meshes)
        {
            heal();
            // The crosshair on the middle of the part (he moves: aim again right before the pick).
            for (int i = 0; i < 2; i++)
            {
                await Frames(1);
                aim(m.GlobalTransform * m.Mesh.GetAabb().GetCenter());
                rig.Camera.Rotation = new Vector3(Mathf.DegToRad(rig.LookPitch), rig.Yaw, 0f);
            }
            parts++;
            if (_world.Units.PickUnit(centre)?.Id == boss.Id) hit++;
            else missed.Add(Inv($"{(m.GlobalTransform * m.Mesh.GetAabb().GetCenter()).Y - model.GlobalPosition.Y:0.0} m"));
        }
        aim(model.GlobalPosition + new Vector3(0f, 2.4f, 0f));
        p.AimOverride = centre;
        bool red = await WaitFor(() =>
        {
            heal();
            aim(model.GlobalPosition + new Vector3(0f, 2.4f, 0f));
            return CaveHud.Ensure(_hud).CrosshairOnEnemy;
        }, 2);
        await Shot(dir, "cavefight40_aim_head");
        // A click there attacks him.
        Click(centre);
        bool attacks = await WaitFor(() => p.AttackTargetId == boss.Id, 2);
        bool ring = _world.Units.EnemyRingVisible;
        p.StopAttack();
        p.AimOverride = null;
        GD.Print($"[auto] cavefight40: crosshair on the chest: red {red}, a click attacks {attacks}, no red ring on the ground {!ring} ok={red && attacks && !ring}");
        // 0.49: the troll is one smooth mesh per moving part (body, head, arms, legs), no longer dozens of boxes.
        GD.Print(Inv($"[auto] cavefight40: pick: crosshair on the troll's parts {hit}/{parts}, missed at heights {string.Join(" ", missed)} ok={hit == parts && parts >= 5}"));
    }

    // ---------------------------------------------------------------- 5) abilities

    async Task CaveAbilities40(string dir, CaveSite site, PlayerCharacter p, CameraRig rig, Action heal, Action<Vector3> aim)
    {
        const int me = NetConst.HostNetId;
        await ResetHeroProgress();
        _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(8)));
        await WaitFor(() => _session.Progress.Level >= 8, 3);
        foreach (var node in new[] { "fighter.strength", "fighter.whirl", "builder.hands", "builder.foreman", "builder.warcry" })
        {
            _session.Actions.Send(new LearnSkillCommand(node));
            await WaitFor(() => _session.Progress.Has(node), 3);
        }
        bool learned = SkillRules.Unlocked(_session.Progress.Skills, AbilityDef.Whirl) && SkillRules.Unlocked(_session.Progress.Skills, AbilityDef.WarCry);
        bool there = await CaveAtBoss40(site, 2.2, heal);
        var boss = _authority.CaveBoss(site.Id);
        var used = new List<(string Ability, int Hits)>();
        void OnUsed(int netId, string ability, int hits) => used.Add((ability, hits));
        _authority.AbilityUsed += OnUsed;
        try
        {
            float before = boss?.Damage ?? 0f;
            await Frames(2);
            PressKey(Key.F3);
            await WaitFor(() => used.Any(u => u.Ability == AbilityDef.WarCry), 1);
            PressKey(Key.F4);
            await WaitFor(() => used.Any(u => u.Ability == AbilityDef.Whirl), 1);
            bool cry = used.Any(u => u.Ability == AbilityDef.WarCry), whirl = used.Any(u => u.Ability == AbilityDef.Whirl && u.Hits == 1);
            bool hurt = boss != null && boss.Damage > before;
            // Again at once: told that it is not ready. Far from every enemy: told that nobody is there, nothing is used up.
            var notices = new List<string>();
            void OnNotice(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
            _session.Actions.EventReceived += OnNotice;
            PressKey(Key.F4);
            bool cooling = await WaitFor(() => notices.Any(t => t.Contains(SkillRules.TextAbilityCooldown)), 2);
            await Frames(2);
            await Shot(dir, "cavefight40_abilities");
            var (fx, fz) = site.InsidePos(0);
            _world.TeleportPlayer(fx, fz);
            _authority.UpdatePosition(me, fx, fz, false);
            heal();
            await WaitFor(() => _authority.AbilityCooldown(me, AbilityDef.Whirl) <= 0, 20);
            int used0 = used.Count;
            PressKey(Key.F4);
            bool nobody = await WaitFor(() => notices.Any(t => t.Contains(SkillRules.TextAbilityNoEnemy)), 2);
            bool free = used.Count == used0 && _authority.AbilityCooldown(me, AbilityDef.Whirl) <= 0;
            Unwatch(OnNotice);
            GD.Print($"[auto] cavefight40: ability messages: cooldown {cooling}, no enemy {nobody}, nothing used up {free} ok={cooling && nobody && free}");
            GD.Print(Inv($"[auto] cavefight40: abilities: learned {learned}, at the boss {there}, first person {_caveFirstPerson.Active}, F3 Kampfschrei {cry}, F4 Wirbelschlag {whirl}, troll hurt {hurt} ok={learned && there && cry && whirl && hurt}"));
        }
        finally
        {
            _authority.AbilityUsed -= OnUsed;
        }
    }

    // ---------------------------------------------------------------- 4) steps

    async Task CaveSteps40(CaveSite site, PlayerCharacter p, CameraRig rig, Action heal, Action<Vector3> aim)
    {
        var sounds = new List<(string Id, bool Positional)>();
        void OnSound(string sound, bool positional) => sounds.Add((sound, positional));
        Core.AudioManager.Started += OnSound;
        try
        {
            // The hero walks with the keys through the entrance room.
            var (x0, z0) = site.InsidePos(0);
            var goal = CaveStand40(site, x0, z0, 5) ?? (x0, z0);
            _world.TeleportPlayer(x0, z0);
            await Frames(3);
            var steps = _caveFirstPerson.Footsteps;
            int own0 = steps.OwnSteps;
            double way = 0, lx = p.WorldX, lz = p.WorldZ;
            aim(new Vector3((float)(goal.X - _world.OriginX), rig.Camera.GlobalPosition.Y, (float)(goal.Z - _world.OriginZ)));
            Input.ActionPress("move_forward");
            await WaitFor(() =>
            {
                way += Dist(p.WorldX, p.WorldZ, lx, lz);
                (lx, lz) = (p.WorldX, p.WorldZ);
                return way >= 4.6;
            }, 5);
            Input.ActionRelease("move_forward");
            await Frames(2);
            int own = steps.OwnSteps - own0, heard = sounds.Count(s => s.Id == Core.Sfx.StepRock && !s.Positional);
            await Wait(0.6); // standing: silence
            int still = steps.OwnSteps;
            await Wait(0.6);
            bool silent = steps.OwnSteps == still;
            GD.Print(Inv($"[auto] cavefight40: own steps: {own} on {way:0.0} m, sounds {heard}, silent when standing {silent} ok={own is >= 3 and <= 6 && heard == own && silent}"));

            // Another hero walking past is heard where he is.
            const int ghost = 940;
            int others0 = steps.OtherSteps, at0 = sounds.Count(s => s.Id == Core.Sfx.StepRock && s.Positional);
            bool others = _world.Remotes != null;
            if (others)
            {
                _world.Remotes.Add(new PlayerInfo(ghost, "tour-ghost", "Gast", 2));
                uint seq = 0;
                double walk0 = SimMsec() / 1000.0;
                await WaitFor(() =>
                {
                    double t = Math.Min(1, (SimMsec() / 1000.0 - walk0) / 2.5);
                    _world.Remotes.Apply(ghost, new MoveState(x0 + (goal.Item1 - x0) * t, z0 + (goal.Item2 - z0) * t, site.Floor, 0f, 2f, false, null, 0f, ++seq));
                    return false;
                }, 3.2);
                _world.Remotes.Remove(ghost);
                await Frames(2);
            }
            int heardOthers = steps.OtherSteps - others0, positional = sounds.Count(s => s.Id == Core.Sfx.StepRock && s.Positional) - at0;
            GD.Print($"[auto] cavefight40: steps of another hero {heardOthers}, positional sounds {positional} ok={others && heardOthers is >= 2 and <= 6 && positional == heardOthers}");

            // The troll comes: heavy steps, the view shakes a little when he is near.
            await CaveAtBoss40(site, 5.5, heal);
            int boss0 = _world.Units.BossStepsHeard;
            float shake = 0f;
            bool walked = await WaitFor(() =>
            {
                heal(); // he stops farther away since 0.49 (reach 1.7)
                shake = Mathf.Max(shake, rig.ShakeNow);
                if (_authority.CaveBoss(site.Id) is { } b && Dist(b.X, b.Z, p.WorldX, p.WorldZ) < 3.4 && CaveStand40(site, b.X, b.Z, 6) is { } away) _world.TeleportPlayer(away.X, away.Z);
                return _world.Units.BossStepsHeard >= boss0 + 4;
            }, 25);
            int troll = sounds.Count(s => s.Id == Core.Sfx.TrollStep && s.Positional);
            GD.Print(Inv($"[auto] cavefight40: troll steps {_world.Units.BossStepsHeard - boss0}, positional sounds {troll}, strongest shake {shake * 100:0.0} cm ok={walked && troll >= 4 && shake > 0.002f && shake <= 0.1f}"));
        }
        finally
        {
            Input.ActionRelease("move_forward");
            Core.AudioManager.Started -= OnSound;
        }
    }

    // ---------------------------------------------------------------- 3) special attacks

    async Task CaveAttacks40(string dir, CaveSite site, PlayerCharacter p, CameraRig rig, Action heal, Action<Vector3> aim)
    {
        var hud = CaveHud.Ensure(_hud);
        var sounds = new HashSet<string>();
        void OnSound(string sound, bool positional) { if (positional) sounds.Add(sound); }
        var landed = new List<(BossSlamEvent E, int Hits, float Shown)>();
        void OnLanded(BossSlamEvent e, int hits) => landed.Add((e, hits, _caveView.Warning?.Progress ?? 1f));
        _authority.BossAttackLanded += OnLanded;
        Core.AudioManager.Started += OnSound;
        try
        {
            foreach (var kind in new[] { BossAttack.Slam, BossAttack.Sweep })
            {
                bool sweep = kind == BossAttack.Sweep;
                foreach (bool dodge in new[] { false, true })
                {
                    sounds.Clear();
                    await CaveAtBoss40(site, 2.4, heal);
                    var boss = _authority.CaveBoss(site.Id);
                    bool seen = await WaitFor(() =>
                    {
                        heal();
                        if (_caveView.SlamCount == 0) sounds.Clear(); // only this attack's sounds
                        if (Dist(boss.X, boss.Z, p.WorldX, p.WorldZ) > 3 && _caveView.Warning == null && CaveStand40(site, boss.X, boss.Z, 2.4) is { } s) _world.TeleportPlayer(s.X, s.Z);
                        return _caveView.Warning is { } w && w.Kind == kind && w.Progress < 0.3f;
                    }, 40);
                    var t = _caveView.Warning;
                    if (!seen || t == null)
                    {
                        GD.Print($"[auto] cavefight40: attack {kind}: never announced ok=False");
                        continue;
                    }
                    var e = t.Event;
                    // Where to wait: in the area in front of him, or just outside (behind him for the sweep).
                    double a = e.Facing + (sweep && dodge ? Math.PI : 0), r = dodge && !sweep ? e.Radius + 0.4 : 2.6;
                    double px = e.X - Math.Sin(a) * r, pz = e.Z - Math.Cos(a) * r;
                    for (int i = 0; i < 16 && dodge && !sweep && (!site.FloorAt(px, pz) || _world.Generator.Caves.WallAt(px, pz, 0.5)); i++)
                    {
                        a += Math.PI / 8;
                        (px, pz) = (e.X - Math.Sin(a) * r, e.Z - Math.Cos(a) * r);
                    }
                    _world.TeleportPlayer(px, pz);
                    _authority.UpdatePosition(NetConst.HostNetId, px, pz, false);
                    heal();
                    await Frames(2);
                    aim(new Vector3((float)(e.X - _world.OriginX), site.Floor + 1.0f, (float)(e.Z - _world.OriginZ)));
                    string shown = hud.AttackShown, pose = _world.Units.EnemyModelOf(boss.Id)?.Special ?? "";
                    await WaitFor(() => hud.AttackFill >= 0.45f || t.Landed, 3); // the bar itself: it is drawn a frame after the progress
                    float fill = hud.AttackFill;
                    if (!dodge) await Shot(dir, $"cavefight40_{(sweep ? "sweep" : "slam")}");
                    int n = landed.Count;
                    double hp = _authority.VitalsOf(NetConst.HostNetId).Health;
                    bool down = await WaitFor(() => landed.Count > n, 3);
                    await Frames(3);
                    var l = down ? landed[^1] : default;
                    bool gone = hud.AttackShown == "";
                    bool heard = sounds.Contains(sweep ? Core.Sfx.TrollSweepWindup : Core.Sfx.TrollSlamWindup) && sounds.Contains(sweep ? Core.Sfx.TrollSweepHit : Core.Sfx.TrollSlamHit)
                                 && !sounds.Contains(sweep ? Core.Sfx.TrollSlamWindup : Core.Sfx.TrollSweepWindup);
                    bool ok = down && l.Hits == (dodge ? 0 : 1) && l.Shown > 0.85f && shown == BossAttackRules.Label(kind) && pose == (sweep ? "sweep" : "slam") && fill is > 0.4f and < 0.75f && gone && heard;
                    GD.Print(Inv($"[auto] cavefight40: attack {kind}, hero {(dodge ? "outside" : "inside")}: '{shown}', pose {pose}, bar {fill:0.00}, hit {l.Hits}, drawn fill at the impact {l.Shown:0.00}, own sounds {heard}, hint gone {gone} ok={ok}"));
                }
            }
        }
        finally
        {
            _authority.BossAttackLanded -= OnLanded;
            Core.AudioManager.Started -= OnSound;
        }
    }

    // ---------------------------------------------------------------- 6) meal

    async Task CaveMeal40(string dir, PlayerCharacter p)
    {
        int me = NetConst.HostNetId;
        _session.Actions.Send(new DebugHeroItemsCommand("item.dried_meat", 2));
        var inv = _session.Inventory;
        int Slot() => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == "item.dried_meat", -1);
        await WaitFor(() => Slot() >= 0, 3);
        if (_authority.Caves.SiteAt(p.WorldX, p.WorldZ) is { } site)
        {
            var (x, z) = site.InsidePos(0); // away from the troll
            _world.TeleportPlayer(x, z);
            _authority.UpdatePosition(me, x, z, false);
        }
        var v = _authority.VitalsOf(me);
        v.Set(40, 60, 30);
        ulong t0 = SimMsec();
        await Wait(3);
        float plain = v.Health - 30;
        v.Set(40, 60, 30);
        _session.Actions.Send(new ConsumeSlotCommand(Slot()));
        await WaitFor(() => _hud.Vitals.MealText != "", 2);
        string text = _hud.Vitals.MealText;
        v.Set(40, 60, 30);
        t0 = SimMsec();
        await Wait(3);
        double seconds = (SimMsec() - t0) / 1000.0;
        float gained = v.Health - 30, want = (float)(MealRules.Of(ItemDatabase.Get("item.dried_meat")).Regen * seconds);
        var tip = new ItemTooltip { Name = "Meal40Tip", Position = new Vector2(420, 160) };
        _hud.AddChild(tip);
        tip.SetItem(new ItemStack("item.dried_meat", 1));
        tip.Visible = true;
        await Frames(3);
        bool row = LabelsOf(tip).Any(t => t.Contains("Heilung")) && LabelsOf(tip).Any(t => t.Contains("Leben/s"));
        await Shot(dir, "cavefight40_meal");
        tip.QueueFree();
        var window = GetWindow();
        var size0 = window.Size;
        bool fits = true;
        foreach (float scale in new[] { 1.5f, 0.8f })
        {
            if (scale > 1f) window.Size = new Vector2I(1280, 720);
            UiScale.TestFactor = scale;
            UiScale.Refresh();
            await Frames(6);
            var view = GetViewport().GetVisibleRect();
            var r = _hud.Vitals.Panel.GetGlobalRect();
            fits &= view.Encloses(r) && _hud.Vitals.MealText != "" && !r.Intersects(HeroBar.Ensure(_hud, _session).PanelRect);
            if (scale > 1f) await Shot(dir, "cavefight40_meal_720p");
        }
        UiScale.TestFactor = null;
        window.Size = size0;
        UiScale.Refresh();
        await Frames(3);
        bool over = await WaitFor(() => v.MealSeconds <= 0 && _hud.Vitals.MealText == "", 35);
        GD.Print(Inv($"[auto] cavefight40: meal: '{text}', {seconds:0.0} s: +{gained:0.00} health (expected {want:0.00}, without a meal {plain:0.00}), tooltip {row}, fits at other scales {fits}, over in time {over} ok={text.Contains("Gute Mahlzeit") && Math.Abs(gained - want) < 0.15f && plain < 0.05f && row && fits && over}"));
    }

    // ---------------------------------------------------------------- outside again: water, the other enemies

    async Task CaveLeave40(string dir, CaveSite site, PlayerCharacter p, CameraRig rig)
    {
        _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
        await WaitFor(() => !p.InCave && !rig.FirstPerson, 5);
        var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
        bool water = env?.ReflectedLightSource == Godot.Environment.ReflectionSource.Sky && TerrainMaterials.Water is ShaderMaterial sm && sm.Shader.ResourcePath.EndsWith("water.gdshader");
        GD.Print($"[auto] cavefight40: outside again: sky reflections and the sea's own material as before {water} ok={water}");

        // Every kind of enemy and the big units from above: the pointer on the middle of each part of the body.
        _authority.EnemyMode = EnemyMode.Peaceful;
        rig.RotateTo(0f);
        rig.ZoomTo(14f, 45f);
        rig.SnapToTarget();
        await Wait(0.8);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        int all = 0, hits = 0, old = 0;
        var notes = new List<string>();
        foreach (string kind in EnemyDatabase.Data.Kinds.Select(k => k.Id))
        {
            long id = _authority.SpawnEnemy(kind, p.WorldX + 2, p.WorldZ + 3, p.WorldX + 2, p.WorldZ + 3);
            await WaitFor(() => _world.Units.EnemyModelOf(id) is { Visible: true }, 3);
            await Frames(6);
            var model = _world.Units.EnemyModelOf(id);
            int parts = 0, hit = 0, was = 0;
            if (model != null)
                foreach (var m in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                {
                    if (!m.IsVisibleInTree() || m.Mesh == null) continue;
                    var at = m.GlobalTransform * m.Mesh.GetAabb().GetCenter();
                    if (rig.Camera.IsPositionBehind(at)) continue;
                    var screen = rig.Camera.UnprojectPosition(at);
                    parts++;
                    if (_world.Units.PickUnit(screen)?.Id == id) hit++;
                    // The rule before 0.40: a circle around a point 0.55 m above the feet.
                    var c = model.GlobalPosition + new Vector3(0f, 0.55f, 0f);
                    var sp = rig.Camera.UnprojectPosition(c);
                    if ((sp - screen).Length() <= Mathf.Max(14f, (rig.Camera.UnprojectPosition(c + new Vector3(0f, 0.7f, 0f)) - sp).Length() * 0.95f)) was++;
                }
            (all, hits, old) = (all + parts, hits + hit, old + was);
            notes.Add($"{kind} {hit}/{parts} (before {was})");
            if (parts == 0) notes.Add(kind + " not drawn!");
            if (kind == EnemyDatabase.Data.Kinds.Last().Id) await Shot(dir, "cavefight40_outside");
            _authority.ClearEnemies();
            await Frames(3);
        }
        GD.Print($"[auto] cavefight40: pick from above: {string.Join(", ", notes)}; {hits}/{all} parts, old rule {old} ok={hits == all && all > 40 && !notes.Any(t => t.EndsWith('!'))}");
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// MP step "cavefight40" (roles "a" and "walk"): as a client in a cave the hero sees the sweep and the slam announced
    /// (name, shape) and is hit exactly when he stands in the drawn area; key 2 hits the boss; a meal heals. Prints
    /// "[mp] cavefight40: attacks/ability/meal … ok=…".
    /// </summary>
    async Task MpCaveFight40()
    {
        var p = _world.Player;
        var site = _world.Generator?.Caves?.Open.OrderBy(s => s.Id).LastOrDefault(); // not the nearest: MpCaves leaves that one cleared for the save check
        if (site == null || _caveView == null)
        {
            GD.Print("[mp] cavefight40: attacks no cave ok=False");
            return;
        }
        int id = site.Id, me = _session.Actions.LocalNetId;
        double homeX = p.WorldX, homeZ = p.WorldZ; // the later steps play in the village: he goes back there
        string bossKind = CaveThemes.BossKind(null, site.Theme);
        Unit Boss() => _session.Units.All.FirstOrDefault(u => u.Kind == bossKind && site.Contains(u.X, u.Z));
        // The skill first (outside), strong enough to stand in front of the troll for a while.
        _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(12)));
        await WaitFor(() => !InGame || _session.Progress.Level >= 12, 5);
        foreach (var node in new[] { "fighter.strength", "fighter.whirl", "fighter.toughness", "fighter.hardened" })
        {
            _session.Actions.Send(new LearnSkillCommand(node));
            await WaitFor(() => !InGame || _session.Progress.Has(node), 5);
        }
        _session.Actions.Send(new DebugHeroItemsCommand("item.dried_meat", 2));
        _session.Actions.Send(new DebugCaveCommand(id, "reset"));
        await Wait(0.3);
        _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
        await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 2, 8);
        await Wait(1.0);
        _session.Actions.Send(new CaveCommand(id, CaveAction.Enter));
        await WaitFor(() => !InGame || (site.Contains(p.WorldX, p.WorldZ) && Boss() != null), 10);
        if (!InGame) return;
        _session.Actions.Send(new DebugCaveCommand(id, "kill"));
        _session.Actions.Send(new DebugVitalsCommand(100, 100, 100)); // MpCaves leaves him hurt
        await Wait(0.5);
        var hits = new List<(long Tick, float Amount)>();
        (int Hits, bool Seen) whirl = default;
        void OnEvent(GameEvent e)
        {
            if (e is CombatHitEvent h && h.TargetNet == me) hits.Add((h.Tick, h.Amount));
            if (e is HeroAbilityEvent a && a.NetId == me && a.Ability == AbilityDef.Whirl) whirl = (a.Hits, true);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            if (Boss() is not { } first) { GD.Print("[mp] cavefight40: attacks no boss ok=False"); return; }
            await WalkCave(site, first.X, first.Z, 3, 45, () => Boss() is not { } b || Dist(p.WorldX, p.WorldZ, b.X, b.Z) < 3.4);
            bool ok = true;
            var notes = new List<string>();
            foreach (var kind in new[] { BossAttack.Sweep, BossAttack.Slam })
            {
                if (kind == BossAttack.Slam)
                {
                    // Between the attacks: F4.
                    float before = Boss()?.Damage ?? 0f;
                    PressKey(Key.F4);
                    bool used = await WaitFor(() => !InGame || (whirl.Seen && (Boss()?.Damage ?? 0f) > before), 4);
                    double cd = _session.Progress.Cooldowns.GetValueOrDefault(AbilityDef.Whirl);
                    GD.Print(Inv($"[mp] cavefight40: ability first person {_caveFirstPerson.Active}, Wirbelschlag used {whirl.Seen}, hits {whirl.Hits}, boss damage {before:0.0} -> {Boss()?.Damage ?? 0f:0.0}, cooldown {cd:0} s ok={used && whirl.Hits == 1 && cd > 10 && _caveFirstPerson.Active}"));
                }
                _session.Actions.Send(new DebugVitalsCommand(100, 100, 100)); // the troll strikes between his attacks: the hero must live through both
                _session.Actions.Send(new DebugCaveCommand(id, kind == BossAttack.Sweep ? "sweep" : "slam"));
                bool seen = await WaitFor(() => !InGame || _caveView.Warning?.Kind == kind, 12);
                if (!InGame) return;
                var t = _caveView.Warning;
                if (!seen || t == null)
                {
                    ok = false;
                    notes.Add($"{kind} never announced");
                    continue;
                }
                await Frames(2);
                string shown = CaveHud.Ensure(_hud).AttackShown;
                var e = t.Event;
                long land = e.Tick + TicksOf(e.Seconds);
                await WaitFor(() => t.Landed || !InGame, 5);
                bool inside = BossAttackRules.InArea(e.X, e.Z, e.Facing, e.Radius, e.Arc, p.WorldX, p.WorldZ);
                await Wait(0.4);
                // The authority's damage comes at the announced tick.
                var hit = hits.FirstOrDefault(h => Math.Abs(h.Tick - land) <= 2);
                bool good = shown == BossAttackRules.Label(kind) && inside == (hit.Amount > 0);
                ok &= good;
                notes.Add(Inv($"{kind} '{shown}' in the area {inside}, damage {hit.Amount:0.0} at tick {hit.Tick - land:+0;-0;0}"));
            }
            GD.Print($"[mp] cavefight40: attacks {string.Join("; ", notes)} ok={ok && notes.Count == 2}");

            // Out of the fight, then eat.
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => !InGame || !p.InCave, 6);
            if (!InGame) return;
            _session.Actions.Send(new DebugVitalsCommand(40, 60, 50));
            await WaitFor(() => !InGame || _session.Vitals.Food < 45, 5);
            var inv = _session.Inventory;
            float health = _session.Vitals.Health, food = _session.Vitals.Food;
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == "item.dried_meat", -1);
            bool full = !VitalsRules.HasRoom(food);
            if (slot >= 0) _session.Actions.Send(new ConsumeSlotCommand(slot));
            bool buff = await WaitFor(() => !InGame || _hud.Vitals.MealText != "", 4);
            string text = _hud.Vitals.MealText;
            bool heals = await WaitFor(() => !InGame || _session.Vitals.Health > Math.Min(99.5f, health + 1.2f), 8);
            GD.Print(Inv($"[mp] cavefight40: meal food {food:0.0} (full {full}) '{text}', health {health:0.0} -> {_session.Vitals.Health:0.0} ok={buff && text.Contains("Gute Mahlzeit") && heals}"));
        }
        finally
        {
            Unwatch(OnEvent);
            if (InGame)
            {
                _session.Actions.Send(new DebugVitalsCommand(100, 100, 100));
                _session.Actions.Send(new DebugCaveCommand(id, Inv($"home:{homeX:0.##}:{homeZ:0.##}")));
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, homeX, homeZ) < 3, 8);
                if (InGame) _session.Actions.Send(new DebugCaveCommand(id, "reset"));
                await Wait(1.0);
            }
        }
    }
}
