using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.35 terrain levels, single-player tour step (key "terrain35"; after workers, village): a cliff near the start,
// the mine snapping into it from the build menu, then the one-time conversion of an "older" world (generator
// version set back to 2 in the save, reloaded): backup, pads, the worker standing on the cliff face moved, notice.
public partial class Main
{
    async Task TourTerrain35(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        var menu = _hud?.Build;
        if (p == null || gen == null || _authority == null || menu == null || _save == null)
        {
            GD.Print("[auto] terrain35: setup ok=False (no player, generator, authority or save)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        try
        {
            _overlay.Close();
            // 1) A cliff near the start: a flat foot and a rise of 5 m or more within 6 m.
            // 0.43 fix: a foot without trees or rocks where the mine goes. Run alone after workers,village the nearest cliff
            // stood in a forest: every snap spot was refused ("Hier ist kein Platz") for the trees, not for the cliff.
            var lookup = _world.Resources != null ? new ResourceFieldLookup(_world.Resources) : null;
            bool Clear(double x, double z)
            {
                // 0.49: nor a mine or another building of an earlier step at that foot.
                if (_session.Buildings.All.Any(b => b.GetFootprint().DistanceTo(x, z) < 9)) return false;
                if (lookup == null) return true;
                foreach (var (id, facts) in lookup.Near(x, z, 7))
                    if (facts.Def != null && !_session.Changes.IsDepleted(id)) return false;
                return true;
            }
            var cliff = FindCliff(gen, p.WorldX, p.WorldZ, Clear);
            if (cliff is not { } c)
            {
                GD.Print("[auto] terrain35: no cliff near the start ok=False");
                return;
            }
            float rise = gen.Height(c.X + c.DX * 7, c.Z + c.DZ * 7) - gen.Height(c.X, c.Z);
            double standX = c.X - c.DX * 9, standZ = c.Z - c.DZ * 9;
            _world.TeleportPlayer(standX, standZ);
            float yaw = Mathf.Atan2((float)-c.DX, (float)-c.DZ);
            _world.Rig.RotateTo(yaw);
            _world.Rig.ZoomTo(22f, 32f);
            _world.Rig.SnapToTarget();
            await Frames(3);
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
            await Wait(0.5);
            await Shot(dir, "gelaende35_kante");
            // The hero is sent to the top: he either stays below or takes a passage, but never climbs the face
            // (the climb per metre walked, sampled every frame, stays below the walking limit).
            float top = gen.Height(c.X + c.DX * 7, c.Z + c.DZ * 7);
            float h0 = p.Elevation, steepClimb = 0f;
            double lx = p.WorldX, lz = p.WorldZ;
            float ly = p.Elevation;
            p.WalkTo(c.X + c.DX * 7, c.Z + c.DZ * 7);
            double until = SimMsec() + 20000;
            while (p.HasTarget && SimMsec() < until)
            {
                await Frames(1);
                double step = Math.Sqrt((p.WorldX - lx) * (p.WorldX - lx) + (p.WorldZ - lz) * (p.WorldZ - lz));
                if (step >= 0.25)
                {
                    steepClimb = Math.Max(steepClimb, (float)((p.Elevation - ly) / step));
                    lx = p.WorldX;
                    lz = p.WorldZ;
                    ly = p.Elevation;
                }
            }
            p.WalkTo(p.WorldX, p.WorldZ);
            bool fair = steepClimb <= WalkRules.MaxGrade * 1.15f;
            GD.Print(Invariant($"[auto] terrain35: cliff at ({c.X:0}, {c.Z:0}) rises {rise:0.0} m; hero sent up: rose {p.Elevation - h0:0.0} of {top - h0:0.0} m, steepest climb {steepClimb:0.00} (limit {WalkRules.MaxGrade:0.00}) ok={fair && rise >= 5f}"));

            // 2) The mine snaps into the face.
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 100);
            var def = BuildingDatabase.Get(MineRules.Mine);
            _world.TeleportPlayer(standX, standZ);
            _world.Rig.ZoomTo(26f, 38f);
            _world.Rig.SnapToTarget();
            await Frames(3);
            menu.Open();
            menu.Select(def.Id);
            menu.SetRotation(0); // 0.44: no Rotate() loop: a snapped mine preview turns back to the cliff at every update (endless loop, r44a)
            menu.PointerOverride = GroundScreen(c.X - c.DX * 3.5, c.Z - c.DZ * 3.5);
            await Frames(4);
            var snap = menu.MineSnap;
            var cell = menu.Cell;
            await Shot(dir, "gelaende35_mine_vorschau");
            string problem = cell is { } pc ? menu.PlaceAt(pc.X, pc.Z) : "no cell";
            menu.PointerOverride = null;
            await Frames(3);
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            var mine = cell is { } mc ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == mc.X && b.Z == mc.Z) : null;
            if (mine?.Construction != null) _authority.AddBuildWork(mine.Id, 1000);
            await Wait(0.5);
            float faceRise = mine != null ? MineRules.FaceRise(mine, def, (x, z) => gen.Height(x, z)) : 0f;
            _world.Rig.ZoomTo(18f, 26f);
            await Wait(0.8);
            await Shot(dir, "gelaende35_mine");
            GD.Print(Invariant($"[auto] terrain35: mine snapped {(snap is { } s ? $"to ({s.X}, {s.Z}) turn {s.Rotation}, face {s.Rise:0.0} m" : "nowhere")}, placed #{mine?.Id.ToString() ?? "-"} ({problem ?? "ok"}), set {faceRise:0.0} m into the rock ok={snap != null && mine != null && mine.Rotation == snap.Value.Rotation && faceRise >= MineRules.MinFaceRise}"));

            // 3) A world of another generator version: a worker on the cliff face, a felled tree, the version in the save changed, reload.
            double faceX = c.X, faceZ = c.Z;
            float steepest = 0f;
            for (double d = 0; d <= 7; d += 0.25)
            {
                double x = c.X + c.DX * d, z = c.Z + c.DZ * d;
                float g = Mathf.Abs(gen.Height(x + c.DX * 0.5, z + c.DZ * 0.5) - gen.Height(x - c.DX * 0.5, z - c.DZ * 0.5));
                if (g > steepest)
                {
                    steepest = g;
                    faceX = x;
                    faceZ = z;
                }
            }
            long wid = _authority.SpawnWorker(team, faceX, faceZ);
            var worker = _authority.Units.Get(wid);
            if (worker != null)
            {
                worker.X = faceX; // exactly on the face (SpawnWorker looks for a free spot)
                worker.Z = faceZ;
                worker.GoalX = faceX;
                worker.GoalZ = faceZ;
                _authority.Units.Touch(worker);
            }
            string folder = _save.FolderPath;
            var tree = new ResourceId(ResourceKind.Tree, 1, 1);
            _authority.Changes.ApplyState(tree, new ResourceState(0, 3, NodeStatus.Depleted, _authority.Changes.Now));
            SaveNow(quiet: true);
            SaveSystem.WaitForWrites("tour");
            string metaPath = Path.Combine(folder, "metadata.json");
            File.WriteAllText(metaPath, File.ReadAllText(metaPath).Replace($"\"generatorVersion\": {WorldGenerator.Version}", "\"generatorVersion\": 1"));
            EnterMenu();
            await Wait(0.3);
            var old = SaveSystem.ListWorlds().First(sv => sv.FolderPath == folder);
            bool wasOld = old.Meta.GeneratorVersion == 1;
            LoadWorld(old);
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(0.3);
            var report = NewGround;
            bool forgotten = !_authority.Changes.TryGet(tree, out _);
            var w2 = _authority?.Units.Get(wid);
            var mineNow = mine != null ? _session.Buildings.Get(mine.Id) : null;
            bool inFill = w2 != null && mineNow != null && MineBodyRules.InBody(mineNow, BuildingDatabase.Get(mineNow.Def), _authority.GroundAt, w2.X, w2.Z, UnitRules.Radius); // 0.38: never left in the rock fill
            bool moved = w2 != null && StandSpots.Standable(_authority.GroundAt, w2.X, w2.Z) && !inFill;
            var mine2 = mine != null ? _session.Buildings.Get(mine.Id) : null;
            bool padFlat = false;
            if (mine2 != null)
            {
                var f = mine2.GetFootprint();
                padFlat = Mathf.Abs(_authority.GroundAt(f.X0 + 0.5, f.Z0 + 0.5) - _authority.GroundAt(f.X1 - 0.5, f.Z1 - 0.5)) < 0.05f;
            }
            GD.Print(Invariant($"[auto] terrain35: world of generator 1 ({wasOld}) on the new ground: {report?.ToString() ?? "no"}; worker off the face {moved} ({w2?.X:0.0}, {w2?.Z:0.0}, in the mine's rock fill {inFill}); mine on a flat pad {padFlat}; felled tree forgotten {forgotten}; save now generator {_save?.Meta.GeneratorVersion} ok={wasOld && report is { Pads: >= 1 } && moved && padFlat && forgotten && _save?.Meta.GeneratorVersion == WorldGenerator.Version}"));
            _newGroundNotice = report != null;
            ShowNewGroundNotice(always: true);
            await Wait(0.4);
            await Shot(dir, "gelaende35_hinweis");
            bool told = _overlay.IsOpen && _overlay.ShownText.Contains("Landschaft");
            OnOverlayAcknowledged();
            GD.Print($"[auto] terrain35: the player reads one notice {told}, then plays {!_overlay.IsOpen} ok={told && !_overlay.IsOpen}");
            // A second load changes nothing.
            SaveNow(quiet: true);
            SaveSystem.WaitForWrites("tour");
            EnterMenu();
            await Wait(0.3);
            LoadWorld(SaveSystem.ListWorlds().First(sv => sv.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(0.8);
            GD.Print($"[auto] terrain35: loaded again, new ground again {NewGround != null} ok={NewGround == null}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] terrain35 failed: {e}");
            GD.Print("[auto] terrain35: exception ok=False");
        }
        finally
        {
            if (_hud?.Build != null) _hud.Build.PointerOverride = null;
        }
    }

    /// <summary>
    /// 0.35: a walk target <paramref name="dist"/> m from (x, z) on the same level (the straight line stays within 0.5 m
    /// of the start height, on land), tried in 16 directions from <paramref name="angle"/>; else the first direction.
    /// For tour steps that need the hero to walk (or sprint) somewhere without a cliff in the way.
    /// </summary>
    (double X, double Z) FlatWalkTarget(double x, double z, double dist, double angle)
    {
        var p = _world.Player;
        float h0 = p.GroundAt(x, z);
        for (int k = 0; k < 16; k++)
        {
            double a = angle + k * Math.PI / 8, dx = Math.Cos(a), dz = Math.Sin(a);
            bool ok = true;
            for (double d = 1; d <= dist && ok; d += 1)
            {
                float h = p.GroundAt(x + dx * d, z + dz * d);
                ok = h > 0.3f && Math.Abs(h - h0) < 0.5f;
            }
            if (ok) return (x + dx * dist, z + dz * dist);
        }
        return (x + Math.Cos(angle) * dist, z + Math.Sin(angle) * dist);
    }

    /// <summary>
    /// 0.35: a forest spot (h 2–12 m, biome "Wald") near <paramref name="start"/> whose disc of <paramref name="radius"/> m is
    /// one level (at least 92 % of 64 samples within 1 m of its height, on land): tour steps that spawn many workers
    /// around the hero must not straddle a cliff (the far side means long detours through a passage). Null if none.
    /// </summary>
    (double X, double Z)? OneLevelPlace((double X, double Z) start, double radius)
    {
        var gen = _world.Generator;
        for (double r = 0; r <= 2000; r += 48)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2 * r / 48));
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples, x = start.X + Math.Cos(a) * r, z = start.Z + Math.Sin(a) * r;
                if (!gen.InBounds(x, z)) continue;
                float h = gen.Height(x, z);
                if (h < 2f || h > 12f || gen.BiomeName(x, z) != "Wald") continue;
                int same = 0;
                for (int k = 0; k < 64; k++)
                {
                    double b = k * 2.399963, d = radius * Math.Sqrt((k + 0.5) / 64.0); // sunflower disc
                    float q = gen.Height(x + Math.Cos(b) * d, z + Math.Sin(b) * d);
                    if (q > 0.5f && Math.Abs(q - h) < 1f) same++;
                }
                if (same >= 59) return (x, z);
            }
        }
        return null;
    }

    /// <summary>A flat cliff foot near (cx, cz) with a rise of 5 m or more within 6 m in direction (DX, DZ); with
    /// <paramref name="clear"/> also free ground (no trees or rocks) 3.5 m in front of the face, where the mine goes.</summary>
    static (double X, double Z, double DX, double DZ)? FindCliff(WorldGenerator gen, double cx, double cz, Func<double, double, bool> clear = null)
    {
        for (double r = 20; r < 1500; r += 6)
        {
            int samples = Math.Max(8, (int)(Math.PI * 2 * r / 6));
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples;
                double x = Math.Floor(cx + Math.Cos(a) * r), z = Math.Floor(cz + Math.Sin(a) * r);
                if (!gen.InBounds(x, z)) continue;
                float h = gen.Height(x, z);
                if (h < 3f || h > 90f) continue;
                for (int k = 0; k < 8; k++)
                {
                    double dx = Math.Cos(k * Math.PI / 4), dz = Math.Sin(k * Math.PI / 4);
                    if (gen.Height(x + dx * 6, z + dz * 6) - h < 5f) continue;
                    // A flat foot behind (where the hero stands and the mine goes).
                    bool flat = true;
                    for (double d = 1; d <= 10 && flat; d += 1) flat = Math.Abs(gen.Height(x - dx * d, z - dz * d) - h) < 0.4f;
                    if (flat && (clear == null || clear(x - dx * 3.5, z - dz * 3.5))) return (x, z, dx, dz);
                }
            }
        }
        return null;
    }
}
