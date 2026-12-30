using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 look of the 3D world: tour step "optics49". --optics=<part,part> runs only some parts (village, hover, meadow,
// figures, cave, snow, swim, ice). Pictures "optics49_…".
public partial class Main
{
    bool OpticsRuns(string part) => (_args.Get("optics") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries) is var l && (l.Length == 0 || l.Contains(part));

    async Task TourOptics49(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        if (p == null || rig == null || _authority == null || _dayNight == null)
        {
            GD.Print("[auto] optics49: setup ok=False");
            return;
        }
        double homeX = p.WorldX, homeZ = p.WorldZ, hours0 = _session.Clock.TotalHours;
        float yaw0 = rig.TargetYaw;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Off;
        var built = new List<long>();
        try
        {
            var place = FindPlace(h => h > 3f && h < 20f, biome: "Grasland", where: (x, z) => Dist(x, z, homeX, homeZ) > 250 && Flat49(x, z, 26)) ?? (homeX, homeZ);
            _world.TeleportPlayer(place.X, place.Z);
            rig.RotateTo(0.5f);
            await OpticsView(30f, 50f);
            if (OpticsRuns("meadow")) await OpticsMeadow(dir, place);
            if (OpticsRuns("village") || OpticsRuns("hover"))
            {
                built = OpticsVillage(place.X, place.Z);
                _world.TeleportPlayer(place.X + 4.5, place.Z + 0.5);
                foreach (long id in built.Where(i => SleepRules.IsHouse(BuildingDatabase.Get(_session.Buildings.Get(i)?.Def))).Skip(1)) _world.Buildings.AlwaysLit.Add(id);
                await WaitUntil(() => _world.Buildings.Settled && _world.Buildings.Count >= _session.Buildings.All.Count && _world.Buildings.PathChunksPending == 0, 30);
                await Wait(1);
                if (OpticsRuns("village")) await OpticsVillageLight(dir);
                if (OpticsRuns("hover")) await OpticsHover(dir, built);
                foreach (long id in built) _authority.Buildings.Remove(id);
                built.Clear();
                await Wait(0.5);
            }
            if (OpticsRuns("figures")) await OpticsFigures(dir, place);
            if (OpticsRuns("snow")) await OpticsSnow(dir);
            if (OpticsRuns("swim")) await OpticsSwim(dir);
            if (OpticsRuns("ice")) await OpticsIce(dir);
            _world.TeleportPlayer(homeX, homeZ);
            await Frames(5);
            if (OpticsRuns("cave")) await OpticsCave(dir);
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] optics49 failed: {e}");
            GD.Print($"[auto] optics49: exception ok=False {e.Message}");
        }
        finally
        {
            foreach (long id in built) _authority.Buildings.Remove(id);
            _world.Buildings.AlwaysLit.Clear();
            _authority.EnemyMode = mode0;
            _session.Actions.Send(new DebugSeasonCommand("hours", Hours: hours0));
            SetTourTime(10.0, WeatherKind.Clear);
            _seasonLook?.Refresh();
            _world.TeleportPlayer(homeX, homeZ);
            rig.RotateTo(yaw0);
            await OpticsView(34f, 42f);
        }
        GD.Print("[auto] optics49: done");
    }

    bool Flat49(double x, double z, int half)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int dz = -half; dz <= half; dz += 4)
        for (int dx = -half; dx <= half; dx += 4)
        {
            float h = _world.Generator.Height(x + dx, z + dz);
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        return lo > 2f && hi - lo < 1.5f;
    }

    async Task OpticsView(float distance, float pitch, float? yaw = null)
    {
        if (yaw is { } y) _world.Rig.RotateTo(y);
        _world.Rig.ZoomTo(distance, pitch);
        _world.Rig.SnapToTarget();
        await Frames(4);
        await WaitUntil(() => _world.Terrain.IsSettled, 30);
        await Wait(0.4);
    }

    /// <summary>Mean brightness (0..255) of the middle of the picture.</summary>
    async Task<float> OpticsBrightness()
    {
        var img = await Picture40();
        double sum = 0;
        int n = 0;
        for (int y = img.GetHeight() * 3 / 10; y < img.GetHeight() * 7 / 10; y += 7)
        for (int x = img.GetWidth() * 3 / 10; x < img.GetWidth() * 7 / 10; x += 7, n++)
            sum += img.GetPixel(x, y).Luminance;
        return (float)(sum / n * 255);
    }

    // ---------------------------------------------------------------- meadow

    async Task OpticsMeadow(string dir, (double X, double Z) at)
    {
        SetTourTime(10.0);
        foreach (var (d, pitch) in new[] { (9f, 28f), (22f, 42f), (60f, 50f), (140f, 55f), (250f, 45f) })
        {
            await OpticsView(d, pitch);
            await WaitUntil(() => _world.Meadow.Settled, 20);
            await Shot(dir, $"optics49_wiese_{d:0}m");
            bool grows = GraphicsQuality.Current.Meadow > 0f && d < 50f, meadowOk = grows ? _world.Meadow.Visible && _world.Meadow.Shown > 200 : d < 95f || !_world.Meadow.Visible;
            GD.Print(Inv($"[auto] optics49: meadow at {d:0} m: {(_world.Meadow.Visible ? _world.Meadow.Shown : 0)} plants and stones ok={meadowOk}"));
            var (gpu, frame, draws) = await MeasureRender(1.5);
            GD.Print(Inv($"[auto] optics49: meadow at {d:0} m: GPU {gpu:0.00} ms, frame {frame:0.00} ms, {draws} draw calls"));
        }
        // Dusk is brighter than night, warm; clouds soften the shadows.
        await OpticsView(22f, 42f);
        var light = new Dictionary<double, float>();
        foreach (double h in new[] { 12.0, 6.0, 6.4, 17.5, 18.1, 18.6, 19.2, 20.0, 23.5 })
        {
            SetTourTime(h);
            await Wait(0.3);
            light[h] = await OpticsBrightness();
            if (h is 18.1 or 18.6 or 19.2 or 6.0 or 23.5) await Shot(dir, FormattableString.Invariant($"optics49_licht_{h:00.0}").Replace('.', '_'));
        }
        float night = light[23.5];
        bool ok = light.All(kv => kv.Value >= night * 0.97f);
        GD.Print($"[auto] optics49: brightness {string.Join(", ", light.Select(kv => Inv($"{kv.Key:0.0} h {kv.Value:0}")))}; nothing darker than midnight ok={ok}");
        SetTourTime(16.0, WeatherKind.Storm);
        await Wait(0.8);
        await Shot(dir, "optics49_sturm");
        GD.Print(Inv($"[auto] optics49: storm: strength of the shadows {_dayNight.ShadowStrength:0.00} ok={_dayNight.ShadowStrength < 0.5f}"));
        SetTourTime(10.0);
    }

    // ---------------------------------------------------------------- village

    List<long> OpticsVillage(double cx, double cz)
    {
        var ids = new List<long>();
        int team = _authority.TeamOf(NetConst.HostNetId);
        void Put(string def, int dx, int dz, int rot = 0, int tier = 0)
        {
            var d = BuildingDatabase.Get(def);
            if (d == null) return;
            for (int r = 0; r < 5; r++)
            for (int ox = -r; ox <= r; ox++)
            for (int oz = -r; oz <= r; oz++)
            {
                if (Math.Max(Math.Abs(ox), Math.Abs(oz)) != r) continue;
                int x = (int)cx + dx + ox, z = (int)cz + dz + oz;
                if (GameAuthority.PlacementProblem(d, x, z, rot, (px, pz) => _world.Generator.Height(px, pz), _authority.Nodes, _session.Changes, _session.Buildings) != null) continue;
                ids.Add(_authority.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rot, Tier = tier, Team = team }).Id);
                return;
            }
        }
        for (int i = -16; i <= 16; i++) Put(WayRules.Path, i, 0);
        for (int i = 1; i <= 12; i++) Put(WayRules.Path, 0, i);
        for (int i = 1; i <= 7; i++) Put(WayRules.Path, -8 + i, -i);
        for (int i = 0; i < 4; i++)
        {
            Put("building.house", -15 + i * 8, 2, 0, i % 3);
            Put("building.house", -15 + i * 8, -9, 2, (i + 1) % 3);
        }
        Put("building.stone_house", 3, 10);
        Put("building.longhouse", -14, 11);
        Put("building.storehouse", 12, 10);
        Put("building.mill", 17, -8, 2);
        Put("building.weapon_smith", -22, -8, 2);
        Put("building.tenement", 18, 2);
        foreach (int x in new[] { -11, -2, 6, 14 }) Put("building.deco_lantern", x, -1);
        Put("building.campfire", 3, -4);
        for (int i = -20; i <= -12; i++) Put("building.stone_wall", i, -16);
        return ids;
    }

    async Task OpticsVillageLight(string dir)
    {
        foreach (var (name, hour) in new[] { ("tag", 12.0), ("abend", 18.4), ("nacht", 22.5) })
        {
            SetTourTime(hour);
            await OpticsView(30f, 40f);
            await Wait(1.5);
            bool dark = name != "tag", lit = dark ? NightGlass.Night > 0.9f && (GraphicsQuality.Current.NightLights == 0 || _world.Buildings.NightLights > 0) : NightGlass.Night < 0.01f && _world.Buildings.NightLights == 0;
            GD.Print(Inv($"[auto] optics49: village {name}: {_world.Buildings.NightLights} lights, windows {NightGlass.Night:0.00} ok={lit}"));
            foreach (var (d, pitch) in new[] { (12f, 24f), (30f, 40f), (90f, 48f), (220f, 45f) })
            {
                await OpticsView(d, pitch);
                await Shot(dir, $"optics49_dorf_{name}_{d:0}m");
                if (name == "abend") continue;
                var (gpu, frame, draws) = await MeasureRender(1.5);
                GD.Print(Inv($"[auto] optics49: village {name} at {d:0} m: GPU {gpu:0.00} ms, frame {frame:0.00} ms, {draws} draw calls"));
            }
        }
        SetTourTime(10.0);
        await OpticsView(14f, 60f);
        await WaitUntil(() => _world.Meadow.Settled, 20);
        int wrong = _world.Meadow.OnBuildings();
        GD.Print($"[auto] optics49: grass under buildings and on paths: {wrong} of {_world.Meadow.Shown} ok={wrong == 0}");
        await Shot(dir, "optics49_wege_14m");
        await OpticsView(40f, 65f);
        await Shot(dir, "optics49_wege_40m");
    }

    async Task OpticsHover(string dir, List<long> ids)
    {
        SetTourTime(10.0);
        var view = _world.Buildings;
        foreach (var (def, name, d) in new[] { ("building.house", "haus", 16f), ("building.storehouse", "lager", 25f), ("building.storehouse", "lager_nah", 9f), ("building.stone_wall", "mauer", 14f), (WayRules.Path, "weg", 12f), ("building.mill", "muehle", 60f) })
        {
            var b = ids.Select(i => _session.Buildings.Get(i)).Where(x => x?.Def == def).OrderBy(x => def == WayRules.Path ? -x.Z : 0).FirstOrDefault();
            if (b == null) continue;
            var f = b.GetFootprint();
            _world.TeleportPlayer(f.CenterX + 1.5, f.Z1 + 1.5);
            await OpticsView(d, 40f);
            foreach (bool remove in new[] { false, true })
            {
                for (int i = 0; i < 20; i++)
                {
                    view.SetHighlight(b, remove);
                    await Frames(1);
                }
                view.SetHighlight(b, remove);
                bool path = def == WayRules.Path, ok = path ? view.GroundRimShown && view.OutlinedParts == 0 : view.OutlinedParts > 0 && !view.GroundRimShown;
                GD.Print($"[auto] optics49: mouse over {name}{(remove ? " (tear down)" : "")}: {view.OutlinedParts} parts outlined, rim on the ground {view.GroundRimShown}, no box ok={ok}");
                await Shot(dir, $"optics49_maus_{name}{(remove ? "_abriss" : "")}");
            }
            view.SetHighlight(null, false);
        }
    }

    // ---------------------------------------------------------------- figures

    async Task OpticsFigures(string dir, (double X, double Z) at)
    {
        SetTourTime(10.0);
        var models = new List<Node3D>();
        EnemyModel Put(string kind, double dx, double dz, float yaw = 0f)
        {
            var m = EnemyModel.For(kind);
            _world.AddChild(m);
            double x = at.X + dx, z = at.Z + dz;
            m.Position = new Vector3((float)(x - _world.OriginX), p49(x, z), (float)(z - _world.OriginZ));
            m.Rotation = new Vector3(0f, yaw, 0f);
            models.Add(m);
            return m;
        }
        float p49(double x, double z) => TileBuilder.SurfaceHeight(_world.Generator, x, z);
        try
        {
            _world.TeleportPlayer(at.X, at.Z);
            var list = new List<EnemyModel>
            {
                Put("cave_troll", -4.5, -3), Put(CombatRules.Bandit, -2, -2.5), Put(WarbandRules.BanditWarrior, -0.8, -2.5), Put(WarbandRules.BanditArcher, 0.4, -2.5),
                Put(WarbandRules.BanditCrossbow, 1.6, -2.5), Put(MilitaryRules.Cavalry, 3.6, -2.5), Put("skeleton", 5.6, -2.5), Put(CombatRules.Wolf, 6.8, -2.5),
            };
            // Before them, beside the hero: a worker, a loaded one, three soldiers.
            var gnomes = new List<WorkerModel>();
            foreach (var (kind, tool, dx) in new[] { (null, "axe", -2.6), (null, "basket", -1.7), (MilitaryRules.Warrior, "sword", 1.0), (MilitaryRules.Archer, "bow", 1.9), (MilitaryRules.Knight, "sword", 2.8) })
            {
                var g = new WorkerModel();
                _world.AddChild(g);
                double x = at.X + dx, z = at.Z;
                g.Position = new Vector3((float)(x - _world.OriginX), p49(x, z), (float)(z - _world.OriginZ));
                g.SetTeamColor(SoldierLook.TeamColor(1));
                g.SetTool(tool);
                if (dx < -2) g.SetLoad(null);
                else if (kind == null) g.SetLoad("resource.wood");
                SoldierLook.Apply(g, kind, 1, 2);
                gnomes.Add(g);
                models.Add(g);
            }
            foreach (var (yaw, name) in new[] { (Mathf.Pi, "vorn"), (0f, "hinten"), (Mathf.Pi * 0.65f, "seite") })
            {
                foreach (var m in models) m.Rotation = new Vector3(0f, yaw, 0f);
                foreach (var g in gnomes) for (int i = 0; i < 30; i++) g.Animate(1 / 30f, 0f, false);
                for (int i = 0; i < 30; i++) { foreach (var m in list) m.Animate(1 / 30f, 0f, false, 1f); }
                await OpticsView(9f, 22f, 0f);
                await Shot(dir, $"optics49_figuren_{name}");
            }
            // Close views of three figures each.
            foreach (var (dx, name) in new[] { (-4.5, "troll"), (-0.4, "banditen"), (3.6, "reiter"), (-2.1, "arbeiter"), (1.9, "soldaten") })
            {
                foreach (var m in models) m.Rotation = new Vector3(0f, Mathf.Pi * 0.85f, 0f);
                _world.TeleportPlayer(at.X + dx, at.Z + (name is "arbeiter" or "soldaten" ? 0.8 : -1.2));
                _world.Player.Visible = false;
                await OpticsView(name == "troll" ? 5.5f : name is "arbeiter" or "soldaten" ? 3.4f : 4.4f, 14f, 0f);
                await Shot(dir, $"optics49_figur_{name}");
                _world.Player.Visible = true;
            }
            _world.TeleportPlayer(at.X, at.Z);
            for (int i = 0; i < 50; i++) foreach (var m in list) m.Animate(1 / 30f, 3.5f, false, 1f);
            for (int i = 0; i < 50; i++) foreach (var g in gnomes) g.Animate(1 / 30f, 1.2f, false);
            foreach (var m in models) m.Rotation = new Vector3(0f, Mathf.Pi * 0.65f, 0f);
            await OpticsView(9f, 22f, 0f);
            await Shot(dir, "optics49_figuren_lauf");
            await OpticsView(30f, 45f, 0f);
            await Shot(dir, "optics49_figuren_30m");
        }
        finally
        {
            foreach (var m in models) m.QueueFree();
        }
        await OpticsFight(dir, at);
    }

    /// <summary>Riders and spearmen against bandits: the figures do not stand inside each other.</summary>
    async Task OpticsFight(string dir, (double X, double Z) at)
    {
        var ids = new List<long>();
        try
        {
            int team = _authority.TeamOf(NetConst.HostNetId);
            _authority.EnemyMode = EnemyMode.Normal;
            _world.TeleportPlayer(at.X, at.Z + 9);
            await OpticsView(11f, 35f, Mathf.Pi * 0.4f);
            for (int i = 0; i < 3; i++)
            {
                if (_authority.SpawnSoldier(team, i == 1 ? MilitaryRules.Spearman : MilitaryRules.Cavalry, at.X - 4 + i * 3.5, at.Z + 5) is { } own) ids.Add(own.Id);
                ids.Add(_authority.SpawnEnemy(i == 2 ? WarbandRules.BanditWarrior : CombatRules.Bandit, at.X - 4 + i * 3.5, at.Z + 1, at.X, at.Z + 5));
            }
            foreach (var u in ids.Select(i => _authority.Units.Get(i)).Where(u => u != null)) u.HealthScale = 40; // a long fight
            bool fight = await WaitFor(() => ids.Count(i => _session.Units.Get(i)?.Activity == UnitActivity.Work) >= 4, 20);
            await Wait(1.5);
            double worst = 1;
            for (int k = 0; k < 40; k++)
            {
                await Frames(3);
                worst = Math.Min(worst, _world.Units.ClosestFight());
            }
            await Shot(dir, "optics49_nahkampf");
            GD.Print(Inv($"[auto] optics49: melee: fighting {fight}, room between opponents at least {worst:P0} of their bodies ok={fight && worst > 0.7}"));
        }
        finally
        {
            _authority.EnemyMode = EnemyMode.Off;
            foreach (long id in ids) _authority.Units.Remove(id);
        }
    }

    // ---------------------------------------------------------------- snow, water, ice

    async Task OpticsSnow(string dir)
    {
        await ToMildGround();
        int days = _session.Clock.SeasonDays, day = SeasonRules.Winter * days + (days + 1) / 2;
        _session.Actions.Send(new DebugSeasonCommand("hours", Hours: (day - 1) * 24.0 + 11.0));
        _session.Actions.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Snow));
        _session.Clock.Frozen = true;
        _dayNight.Refresh();
        _seasonLook.Refresh();
        await Wait(1.5);
        foreach (var (d, pitch) in new[] { (10f, 25f), (25f, 42f), (90f, 55f) })
        {
            await OpticsView(d, pitch);
            await Wait(1);
            await Shot(dir, $"optics49_schnee_{d:0}m");
        }
        _session.Actions.Send(new DebugSeasonCommand("hours", Hours: 10));
        SetTourTime(10.0);
        _seasonLook.Refresh();
        await Wait(1);
    }

    async Task OpticsSwim(string dir)
    {
        if (FindPlace(h => h > -3.5f && h < -2.2f) is not { } s)
        {
            GD.Print("[auto] optics49: swimming not checked, no water 2.2 to 3.5 m deep found ok=False");
            return;
        }
        _world.TeleportPlayer(s.X, s.Z);
        await OpticsView(7f, 40f);
        await Wait(1);
        await Shot(dir, "optics49_schwimmen_still");
        Input.ActionPress("move_forward");
        await Wait(0.9);
        await Shot(dir, "optics49_schwimmen");
        GD.Print($"[auto] optics49: swimming: {_world.Rings.Count} rings in the water ok={_world.Rings.Count >= 1}");
        Input.ActionRelease("move_forward");
        await OpticsView(25f, 45f);
        await Shot(dir, "optics49_schwimmen_25m");
        if (FindPlace(h => h > -0.4f && h < 0.5f) is not { } c) return;
        _world.TeleportPlayer(c.X, c.Z);
        await OpticsView(18f, 45f);
        await Shot(dir, "optics49_ufer_18m");
    }

    async Task OpticsIce(string dir)
    {
        if (IceSpot() is not { } ice)
        {
            GD.Print("[auto] optics49: no ice found ok=False");
            return;
        }
        _world.TeleportPlayer(ice.X, ice.Z);
        foreach (var (d, pitch) in new[] { (25f, 40f), (60f, 48f), (200f, 60f) })
        {
            await OpticsView(d, pitch);
            await Shot(dir, $"optics49_eis_{d:0}m");
        }
    }

    // ---------------------------------------------------------------- cave

    async Task OpticsCave(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var site = NearestMouth(out _, out _);
        if (site == null)
        {
            GD.Print("[auto] optics49: cave not checked, no cave in this world ok=False");
            return;
        }
        int id = site.Id;
        _session.Actions.Send(new DebugCaveCommand(id, "reset"));
        _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
        await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
        await OpticsView(12f, 25f);
        await Shot(dir, "optics49_hoehle_eingang");
        SetTourTime(22.5);
        await OpticsView(16f, 30f);
        await Shot(dir, "optics49_hoehle_eingang_nacht");
        SetTourTime(10.0);
        _session.Actions.Send(new CaveCommand(id, CaveAction.Enter));
        await WaitFor(() => _caveView.HeroCave == id && _caveFirstPerson.Active, 6);
        await WaitFor(() => _caveView.ShellReady, 20);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        _session.Actions.Send(new DebugCaveCommand(id, "kill"));
        await Wait(1);
        async Task LookAt(double x, double z, float up, double back, string name)
        {
            for (int i = 0; i < 24; i++)
            {
                double a = i * Math.PI / 12, sx = x + Math.Cos(a) * back, sz = z + Math.Sin(a) * back;
                if (!site.FloorAt(sx, sz) || _world.Generator.Caves.WallAt(sx, sz, 0.5)) continue;
                _world.TeleportPlayer(sx, sz);
                await Frames(4);
                var to = new Vector3((float)(x - _world.OriginX), site.FloorHeight(x, z) + up, (float)(z - _world.OriginZ)) - rig.Camera.GlobalPosition;
                rig.Look(Mathf.Wrap(Mathf.Atan2(-to.X, -to.Z) - rig.Yaw, -Mathf.Pi, Mathf.Pi), Mathf.RadToDeg(Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length())) - rig.LookPitch);
                await Wait(0.5);
                await Shot(dir, name);
                return;
            }
        }
        try
        {
            var (tx, tz) = site.World(site.Layout.Torches[0].Item1, site.Layout.Torches[0].Item2);
            await LookAt(tx, tz, 1.3f, 1.6, "optics49_fackel_nah");
            await LookAt(tx, tz, 1.2f, 5, "optics49_fackel");
            int k = 0;
            foreach (var d in site.Shape.Decor.Items.Where(d => d.Kind == CaveDecoKind.Puddle)
                .OrderBy(d => site.Layout.Torches.Min(t => { var w = site.World(t.Item1, t.Item2); return Dist(site.OriginX + d.X, site.OriginZ + d.Z, w.X, w.Z); })).Take(3))
                await LookAt(site.OriginX + d.X, site.OriginZ + d.Z, 0f, 2.4, $"optics49_pfuetze_{++k}");
            var (gpu, frame, draws) = await MeasureRender(1.5);
            GD.Print(Inv($"[auto] optics49: cave: GPU {gpu:0.00} ms, frame {frame:0.00} ms, {draws} draw calls"));
        }
        finally
        {
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => !p.InCave, 5);
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
        }
    }
}
