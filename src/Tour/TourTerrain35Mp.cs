using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.35 terrain levels, multiplayer checks (group "terrain35", tools/mp_test.ps1): every role logs the ground around the
// world spawn (generator 3 plus the synced terrain edits) so the test can compare host and clients; the guest walks
// to a cliff, the build menu snaps a mine into it (authority command as usual), and every role logs the mine it sees
// with its turn and whether its view sets it into the rock.
public partial class Main
{
    readonly HashSet<long> _mpCliffMines = new();

    /// <summary>All roles: the ground checksum near the spawn once, then every mine set into a cliff ("[mp] terrain35= / ~").</summary>
    void MpWatchTerrain35()
    {
        if (!MpRuns("terrain35") || _world?.Generator is not { } gen || _world.Player == null) return;
        MpLogGround35();
        void Check(string what)
        {
            foreach (var b in _session.Buildings.All)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (!MineRules.IsMine(def) || _mpCliffMines.Contains(b.Id)) continue;
                var node = _world.Buildings.NodeOf(b.Id);
                if (node == null) continue;
                bool set = node.FindChild("CliffSet", true, false) != null;
                if (!set) continue;
                _mpCliffMines.Add(b.Id);
                GD.Print(Invariant($"[mp] terrain35{what} #{b.Id} at {b.X},{b.Z} turn {b.Rotation} cliffset=True"));
            }
        }
        Check("=");
        _session.Buildings.Added += _ => CallDeferred(nameof(MpCheckCliffMinesLater));
        _mpCheckCliffMines = () => Check("~");
    }

    /// <summary>Ground checksum around the world spawn, points under player edits left out (at join and when leaving).</summary>
    void MpLogGround35()
    {
        if (!MpRuns("terrain35") || _world?.Generator is not { } gen || _world.Player == null || _session == null) return;
        var (sx, sz) = gen.FindSpawn();
        double sum = 0;
        int steep = 0;
        var p = _world.Player;
        // Points under a player's edit (a ramp drawn before a later joiner came) are left out: the check is about the
        // generated ground being the same everywhere.
        var edits = _session.Terrain.All.Select(RampRules.Bounds).ToList();
        bool Edited(double x, double z) => edits.Any(e => x >= e.Item1 - 2 && x <= e.Item3 + 2 && z >= e.Item2 - 2 && z <= e.Item4 + 2);
        for (int j = -40; j <= 40; j++)
        for (int i = -40; i <= 40; i++)
        {
            double x = Math.Floor(sx) + i * 3, z = Math.Floor(sz) + j * 3;
            if (Edited(x, z)) continue;
            float h = p.GroundAt(x, z);
            sum += h;
            if (Math.Abs(p.GroundAt(x + 1, z) - h) > WalkRules.MaxGrade) steep++;
        }
        GD.Print(Invariant($"[mp] terrain35 ground: spawn ({sx:0}, {sz:0}) sum={sum:0.0} steep={steep} limit={WalkRules.MaxGrade:0.00}"));
    }

    Action _mpCheckCliffMines;

    async void MpCheckCliffMinesLater()
    {
        await Frames(3); // the view builds the model after the store event
        _mpCheckCliffMines?.Invoke();
    }

    /// <summary>Roles "a" and "walk" (key "terrain35"): walk to a cliff near the hero, let the build menu snap a mine into it, place it.</summary>
    async Task MpTerrain35()
    {
        var p = _world.Player;
        var gen = _world.Generator;
        const int team = VillageRules.DefaultTeam;
        var store = _session.Village;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var menu = _hud.Build;
        string result = "no cliff";
        bool ok = false;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        try
        {
            foreach (var cost in def.Cost)
                if (store.Count(team, cost.Item) < cost.Amount)
                {
                    _session.Actions.Send(new DebugGrantCommand(cost.Item, cost.Amount - store.Count(team, cost.Item)));
                    await WaitFor(() => !InGame || store.Count(team, cost.Item) >= cost.Amount, 5);
                }
            // 0.43 fix: when nothing snapped, a second cliff whose foot has no trees or rocks where the mine goes (as in the
            // tour step). From another start the search found a cliff one cell off whose only snap spot touched a node
            // (r43c and a quiet rerun of that shard: "Hier ist kein Platz" at (604, -434)). The first try stays the nearest
            // cliff: the steps after it in a shard are used to the world it leaves.
            var lookup = _world.Resources != null ? new ResourceFieldLookup(_world.Resources) : null;
            bool Clear(double x, double z)
            {
                if (lookup == null) return true;
                foreach (var (id, facts) in lookup.Near(x, z, 7))
                    if (facts.Def != null && !_session.Changes.IsDepleted(id)) return false;
                return true;
            }
            string firstTry = null;
            for (int attempt = 0; attempt < 2 && !ok; attempt++)
            {
                if (!InGame || FindCliff(gen, p.WorldX, p.WorldZ, attempt == 0 ? null : Clear) is not { } c) return;
                double sx = c.X - c.DX * 7, sz = c.Z - c.DZ * 7;
                p.WalkTo(sx, sz);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, sx, sz) < 1.5, 90);
                if (!InGame) return;
                // The hero is sent up the face: he never climbs steeper than the walking limit (client movement).
                float steepest = 0f;
                double lx = p.WorldX, lz = p.WorldZ;
                float ly = p.Elevation;
                p.WalkTo(c.X + c.DX * 7, c.Z + c.DZ * 7);
                double until = SimMsec() + 12000;
                while (InGame && p.HasTarget && SimMsec() < until)
                {
                    await Frames(1);
                    double step = Dist(p.WorldX, p.WorldZ, lx, lz);
                    if (step < 0.25) continue;
                    steepest = Math.Max(steepest, (float)((p.Elevation - ly) / step));
                    lx = p.WorldX;
                    lz = p.WorldZ;
                    ly = p.Elevation;
                }
                // 0.37 fix: the hero waits 10 m from the foot (the flat ground FindCliff checked), not 7 m: the bigger 0.37 mine
                // (5 deep) reaches out to about 6 m, and its cliff spot under a hero is refused (r37a/r37c: the only spot of this
                // cliff was (68, -24) with the hero at (72.3, -23.3) inside it, so nothing snapped).
                double bx = c.X - c.DX * 10, bz = c.Z - c.DZ * 10;
                p.WalkTo(bx, bz);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, bx, bz) < 1.5, 60);
                if (!InGame) return;
                await Frames(2);
                menu.Open();
                menu.Select(def.Id);
                menu.SetRotation(0); // 0.44: no Rotate() loop: a snapped mine preview turns back to the cliff at every update (endless loop, r44a)
                menu.PointerOverride = GroundScreen(c.X - c.DX * 3.5, c.Z - c.DZ * 3.5);
                await Frames(4);
                var snap = menu.MineSnap;
                var cell = menu.Cell;
                string why = "";
                if (snap == null && cell is { } dc)
                {
                    // Diagnostics: the cliff spot without the free/vein filters and why the menu refused it.
                    var raw = MineRules.SnapToCliff(def, dc.X, dc.Z, 0, (gx, gz) => gen.Height(gx, gz));
                    why = raw is { } r
                        ? Invariant($"; raw spot ({r.X}, {r.Z}) turn {r.Rotation}: {menu.CheckPlacement(def, r.X, r.Z, r.Rotation, true, 0) ?? "free"}, hero ({p.WorldX:0.0}, {p.WorldZ:0.0}), others {string.Join(" ", _world.Remotes?.Positions.Select(q => Invariant($"({q.X:0.0}, {q.Z:0.0})")) ?? Array.Empty<string>())}")
                        : Invariant($"; no raw spot near cell ({dc.X}, {dc.Z})");
                    if (raw is { } rn && lookup != null) // 0.43: the trees and rocks next to that spot
                        why += Invariant($", nodes near: {string.Join(" ", lookup.Near(rn.X, rn.Z, 8).Where(n => n.Item2.Def != null && !_session.Changes.IsDepleted(n.Item1)).Select(n => Invariant($"{n.Item2.Def.Id}@({n.Item2.X:0},{n.Item2.Z:0})")))}");
                }
                string problem = cell is { } pc ? menu.PlaceAt(pc.X, pc.Z) : "no cell";
                menu.PointerOverride = null;
                Building Found() => cell is { } fc ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == fc.X && b.Z == fc.Z) : null;
                await WaitFor(() => !InGame || Found() != null, 5);
                menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
                menu.Close();
                var mine = Found();
                bool set = await WaitFor(() => !InGame || mine != null && _world.Buildings.NodeOf(mine.Id)?.FindChild("CliffSet", true, false) != null, 5);
                ok = snap != null && mine != null && mine.Rotation == snap.Value.Rotation && set && steepest <= WalkRules.MaxGrade * 1.15f;
                result = Invariant($"mine #{mine?.Id.ToString() ?? "-"} at {mine?.X},{mine?.Z} turn {mine?.Rotation} snapped {snap != null} ({problem ?? "ok"}), set into the rock {set}, hero steepest climb {steepest:0.00}{why}{firstTry}");
                if (mine != null) break; // placed: no second cliff
                firstTry = Invariant($"; first cliff ({c.X:0}, {c.Z:0}) refused ({problem}{why}), second one with a clear foot");
            }
        }
        finally
        {
            if (_hud?.Build != null) _hud.Build.PointerOverride = null;
            if (InGame)
            {
                GD.Print($"[mp] terrain35: {result} ok={ok}");
                // 0.49: back where he came from. The cliff can be 150 m away on uneven ground: the steps after this one found no
                // room for a wall with stairs there ("ways") and no store near enough ("industry").
                _session.Actions.Send(new DebugInterestCommand("teleport", homeX, homeZ));
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, homeX, homeZ) < 3, 10);
                await Wait(2);
            }
        }
    }
}
