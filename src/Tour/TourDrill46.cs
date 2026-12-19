using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.46 package C: the Bohrturm (src/Game/Drill46.cs). Tour step "drill46"; multiplayer group "drill46" (host "d6a", guest
// "d6b" of the same clan; tools/mp_test.ps1).
public partial class Main
{
    bool _drill46Done;

    /// <summary>The nearest free spot for a drill around (x, z) whose site passes <paramref name="want"/>, with room for the workers in front.</summary>
    (int X, int Z, DrillSite Site)? DrillSpot46(int team, double x, double z, int maxR, Func<DrillSite, bool> want, int step = 5)
    {
        var def = BuildingDatabase.Get(DrillRules.Drill);
        var gen = _world.Generator;
        var lookup = _world.Resources != null ? new ResourceFieldLookup(_world.Resources) : null;
        for (int r = step * 2; r <= maxR; r += step)
        for (int dz = -r; dz <= r; dz += step)
        for (int dx = -r; dx <= r; dx += step)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            int cx = (int)Math.Floor(x) + dx, cz = (int)Math.Floor(z) + dz;
            var f = Footprint.Of(def, cx, cz, 0);
            if (_session.Buildings.All.Any(o => o.GetFootprint().DistanceTo(f.CenterX, f.CenterZ) < 12)) continue;
            if (gen.Caves?.BlocksMouth(f.X0, f.Z0, f.X1, f.Z1) == true || gen.Factions?.Touching(f, _ => true) != null) continue;
            if (GameAuthority.PlacementProblem(def, cx, cz, 0, (gx, gz) => gen.Height(gx, gz), lookup, _session.Changes, _session.Buildings, null) != null) continue;
            float h = gen.Height(f.CenterX, f.Z0);
            if (Math.Abs(gen.Height(f.CenterX, f.Z0 - 3) - h) > 1 || Math.Abs(gen.Height(f.CenterX, f.Z0 - 6) - h) > 1.5) continue;
            var site = _authority != null ? _authority.DrillSiteAt(team, f) : default;
            if (want(site)) return (cx, cz, site);
        }
        return null;
    }

    /// <summary>The text at the pointer for a drill at this cell (the hero stands beside it).</summary>
    async Task<string> DrillHint46(int x, int z, string dir, string shot)
    {
        var def = BuildingDatabase.Get(DrillRules.Drill);
        var f = Footprint.Of(def, x, z, 0);
        _world.TeleportPlayer(f.X1 + 2.5, f.Z0 - 2.0);
        await Wait(1.2); // the area counts as explored with the next scan
        var menu = _hud.Build;
        menu.Open();
        menu.Select(def.Id);
        _world.Rig.RotateTo(Mathf.Pi); // earlier steps may have turned the camera
        _world.Rig.ZoomTo(26f, 50f);
        _world.Rig.SnapToTarget();
        await Frames(2);
        menu.PointerOverride = CellScreen(def, x, z, 0);
        await Wait(0.5);
        string text = menu.CursorHintText.Replace("\n", " / ");
        await Shot(dir, shot);
        menu.PointerOverride = null;
        menu.Close();
        return text;
    }

    /// <summary>The player's order to work there: those workers and no others, whatever the priorities and earlier steps left.</summary>
    void SendToWork46(Building b, List<long> workers)
    {
        var f = b.GetFootprint();
        _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(workers, UnitOrder.Build, f.CenterX, f.CenterZ, Target: b.Id));
    }

    /// <summary>
    /// Tour step "drill46": on flat ground the preview refuses the Bohrturm until "Bodenkunde", then says what lies there and how
    /// fast; at a rock wall with ore it is built, two gnomes drill, the rod turns, ore lies in its store; the window; the looks
    /// of all three levels; a used up deposit stops it. Prints "[auto] drill46: … ok=…".
    /// </summary>
    Task TourDrill46(string dir) => CraftStep45("drill46", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        var tech = _authority.Tech.Team(team);
        string age = tech.Age;
        var researched = tech.Researched.ToList();
        double hx = _world.Player.WorldX, hz = _world.Player.WorldZ;
        try
        {
            _session.Actions.Send(new DebugTroopsCommand("age", "age.mechanics"));
            foreach (string id in new[] { "tech.soil_survey", "tech.deep_drilling", "tech.drill_rods", "tech.steam_drill" }) tech.Researched.Remove(id);
            _authority.Tech.Raise(team);
            Stock45(("item.planks", 200), ("item.stone", 200), ("item.iron_bar", 60), ("item.gear", 40));
            // 1. Flat ground: only with the research.
            if (DrillSpot46(team, hx, hz, 200, s => !s.Wall) is not { } flat)
            {
                GD.Print("[auto] drill46: no flat spot ok=False");
                return;
            }
            string before = await DrillHint46(flat.X, flat.Z, dir, "drill46_locked");
            _session.Actions.Send(new DebugTroopsCommand("unlock", "tech.soil_survey"));
            string after = await DrillHint46(flat.X, flat.Z, dir, "drill46_survey");
            string want = DrillRules.NameOf(flat.Site.Kind);
            bool texts = before.Contains(DrillRules.TextNeedsWall) && after.Contains(want + " (") && after.Contains("je Minute") && !after.Contains(DrillRules.TextNeedsWall);
            GD.Print($"[auto] drill46: flat ground '{before}' → '{after}' ok={texts}");
            // The looks of the three levels, on open ground.
            var show = await Place38(DrillRules.Drill, flat.X, flat.Z, placed);
            int looks = 0;
            for (int tier = 0; show != null && tier <= 2; tier++)
            {
                var live = _authority.Buildings.Get(show.Id);
                live.Tier = tier;
                _authority.MarkBuildingDirty(live);
                await Wait(0.6);
                await CloseUp45(live, dir, $"drill46_level{tier + 1}", 15f, 22f);
                if (DrillModels.TierOf(_world.Buildings.NodeOf(live.Id)) == tier) looks++;
            }
            GD.Print($"[auto] drill46: {looks} looks for 3 levels ok={looks == 3}");
            tech.Researched.Remove("tech.soil_survey");
            _authority.Tech.Raise(team);

            // 2. At a rock wall with ore.
            if (DrillSpot46(team, hx, hz, 400, s => s.Wall && s.Kind is VeinKind.Iron or VeinKind.Coal, 4) is not { } at)
            {
                GD.Print("[auto] drill46: no ore at a wall ok=False");
                return;
            }
            string hint = await DrillHint46(at.X, at.Z, dir, "drill46_wall");
            var b = await Place38(DrillRules.Drill, at.X, at.Z, placed);
            bool kind = b != null && b.Ore == at.Site.Kind && hint.Contains(DrillRules.NameOf(at.Site.Kind));
            GD.Print($"[auto] drill46: at the wall '{hint}', placed {b != null}, digs {b?.Ore} ok={kind}");
            if (b == null) return;
            long bid = b.Id;
            Building B() => _authority.Buildings.Get(bid);
            string item = VeinRules.ItemOf(at.Site.Kind);
            _authority.Clock.SetHourOfDay(10); // nobody sleeps
            SpawnAt45(B(), 2, spawned);
            SendToWork46(B(), spawned);
            bool runs = await WaitFor(() => B().Drilling && DrillModels.Turning(_world.Buildings.NodeOf(bid)), 60);
            float a0 = DrillModels.Angle(_world.Buildings.NodeOf(bid));
            await CloseUp45(B(), dir, "drill46_working", 15f, 22f);
            float turn = DrillModels.Angle(_world.Buildings.NodeOf(bid)) - a0;
            _authority.DebugMineAdvance(bid, 240);
            bool ore = await WaitFor(() => B().Storage.Any(s => s.Item == item && s.Count > 0), 20);
            bool only = B().Storage.All(s => s.Count <= 0 || s.Item == item);
            GD.Print(Invariant($"[auto] drill46: drilling {runs}, rod turned {turn:0.0} rad, {item} in its store {ore}, nothing else {only} ok={runs && turn > 0.5f && ore && only}"));

            UseBuildingNow(B());
            await Wait(0.6);
            string status = Workplace45()?.StatusText ?? "";
            await Shot(dir, "drill46_window");
            _hud.Storage.Close();
            GD.Print($"[auto] drill46: window '{status.Replace("\n", " / ")}' ok={status.Contains("Bohrt") && status.Contains("je Minute")}");

            // 3. Used up.
            var f = B().GetFootprint();
            int all = (int)Math.Min(int.MaxValue, _authority.OreDug.Left(f.CenterX, f.CenterZ, item, _authority.OreDeposits));
            _authority.OreDug.Take(f.CenterX, f.CenterZ, item, all, _authority.OreDeposits);
            _authority.DebugMineAdvance(bid, 600);
            bool stopped = await WaitFor(() => !B().Drilling && B().OreLeft == 0 && !DrillModels.Turning(_world.Buildings.NodeOf(bid)), 30);
            bool told = await WaitFor(() => _authority.Units.All.Any(u => u.WaitReason == DrillRules.TextEmpty), 3) || WorkerOf45(bid) == null;
            _authority.OreDug.Refresh(1, _authority.OreDeposits, _ => true);
            GD.Print($"[auto] drill46: used up: stops {stopped}, worker says so or left {told} ok={stopped && told}");
        }
        finally
        {
            tech.Age = age;
            tech.Researched.Clear();
            foreach (string id in researched) tech.Researched.Add(id);
            _authority.Tech.Raise(team);
            _world.TeleportPlayer(hx, hz);
            await Wait(0.3);
        }
    });

    /// <summary>
    /// MP group "drill46": the guest of the same clan knows the clan's explored area, sees in his preview what a drill finds and
    /// places one; it digs exactly that. The host's gnomes work it: the guest sees it turn and the ore in its store.
    /// </summary>
    async Task MpDrill46(string role, IPlayerDirectory dir)
    {
        var def = BuildingDatabase.Get(DrillRules.Drill);
        Building Drill() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id);
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            if (role == "d6a")
            {
                var a = _authority;
                int team = a.TeamOf(dir.LocalNetId);
                a.SetJobPriorities(team, JobRules.OffPriorities);
                foreach (var (item, n) in new[] { ("item.planks", 300), ("item.stone", 300), ("item.iron_bar", 100), ("item.gear", 60) }) _session.Actions.Send(new DebugGrantCommand(item, n));
                _session.Actions.Send(new DebugTroopsCommand("age", "age.steam"));
                _session.Actions.Send(new DebugTroopsCommand("unlock", "tech.soil_survey"));
                bool placed = await WaitFor(() => !InGame || Drill() != null, 90);
                var b = Drill();
                var site = b == null ? default : a.DrillSiteAt(team, b.GetFootprint());
                if (b != null)
                {
                    if (b.Construction != null) a.AddBuildWork(b.Id, 1000);
                    a.Clock.SetHourOfDay(10);
                    var f = b.GetFootprint();
                    SendToWork46(b, Enumerable.Range(0, 2).Select(i => a.SpawnWorker(team, f.CenterX + i, f.Z0 - 2)).ToList());
                }
                bool runs = b != null && await WaitFor(() => !InGame || b.Drilling, 60);
                if (b != null) a.DebugMineAdvance(b.Id, 600);
                GD.Print($"[mp] drill46: host: drill of the guest {placed}, digs {b?.Ore} of {site.Kind}, drilling {runs} ok={placed && runs && b.Ore == site.Kind}");
                await Wait(35); // the guest looks meanwhile
            }
            else
            {
                await WaitFor(() => !InGame || _session.Tech?.Modifier(VillageRules.LocalTeam, DrillRules.KeySurvey) > 0, 60);
                var p = _world.Player;
                bool area = await WaitFor(() => OreMapWatch45.IsSeen(p.WorldX, p.WorldZ), 15) && !OreMapWatch45.IsSeen(p.WorldX + 5000, p.WorldZ);
                var menu = _hud.Build;
                (int X, int Z)? spot = null;
                for (int r = 4; r <= 9 && spot == null; r++)
                    for (int dz = -r; dz <= r && spot == null; dz++)
                        for (int dx = -r; dx <= r && spot == null; dx++)
                            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == r && menu.CheckPlacement(def, (int)p.WorldX + dx, (int)p.WorldZ + dz, 0) == null) spot = ((int)p.WorldX + dx, (int)p.WorldZ + dz);
                string text = "";
                if (spot is { } s)
                {
                    menu.Open();
                    menu.Select(def.Id);
                    menu.PointerOverride = CellScreen(def, s.X, s.Z, 0);
                    await Wait(0.6);
                    text = menu.DrillHere() ?? "";
                    menu.PointerOverride = null;
                    menu.Close();
                    _session.Actions.Send(new PlaceBuildingCommand(def.Id, s.X, s.Z, 0));
                }
                bool there = await WaitFor(() => !InGame || Drill() != null, 20);
                bool same = there && text.StartsWith(DrillRules.NameOf(Drill().Ore ?? VeinKind.None), StringComparison.Ordinal);
                bool turns = there && await WaitFor(() => !InGame || Drill() is { Drilling: true } d && DrillModels.Turning(_world.Buildings.NodeOf(d.Id)), 70);
                string item = there ? VeinRules.ItemOf(Drill().Ore ?? VeinKind.None) : null;
                bool ore = there && await WaitFor(() => !InGame || Drill()?.Storage?.Any(x => x.Item == item && x.Count > 0) == true, 30);
                GD.Print($"[mp] drill46: guest: knows the clan's area {area}, preview '{text}', placed {there}, digs the same {same}, sees it turn {turns}, {item} in its store {ore} ok={area && same && turns && ore}");
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] drill46: {role} failed {e.Message} ok=False");
        }
        finally
        {
            _drill46Done = true;
        }
    }
}
