using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.45 (agent C): caves are harder the farther from the start. Tour step "caves45".
public partial class Main
{
    /// <summary>
    /// Tour step "caves45": the cave nearest to the spawn is level 1; the hardest cave shows its level at the mouth, in the
    /// prompt, on the map and in the text when the hero walks in; its boss has the level's health and there are more monsters
    /// than the layout alone has. The ore map's explored chunks are written with the world and read back the same. Prints
    /// "[auto] caves45: … ok=…".
    /// </summary>
    async Task TourCaves45(string dir)
    {
        var p = _world?.Player;
        var caves = _world?.Generator?.Caves;
        var hud = _hud != null ? CaveHud.Ensure(_hud) : null;
        if (p == null || caves == null || hud == null || _authority == null || _caveView == null || !caves.Open.Any())
        {
            GD.Print("[auto] caves45: setup ok=False");
            return;
        }
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        var rig = _world.Rig;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var (sx, sz) = _world.Generator.FindSpawn();
        var byWay = caves.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, sx, sz)).ToList();
        CaveSite near = byWay[0], far = byWay.OrderByDescending(s => s.Level).First();
        try
        {
            bool rising = byWay.Skip(1).Zip(byWay.Skip(2)).All(x => x.First.Level <= x.Second.Level);
            int want = CaveRules.CountFor(CaveDatabase.Data, _world.Generator.Width, _world.Generator.Depth);
            GD.Print(Inv($"[auto] caves45: {byWay.Count} of {want} caves, levels by distance {string.Join(",", byWay.Select(s => s.Level))}, nearest {Dist(near.EntranceX, near.EntranceZ, sx, sz):0} m level {near.Level} ok={near.Level == 1 && rising && far.Level > 1}"));

            // The mouth and the prompt of the hardest cave.
            string level = CaveRules.LevelText(far.Level);
            _session.Actions.Send(new DebugCaveCommand(far.Id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(far.Id, "teleport"));
            var (ox, oz) = far.OutsidePos;
            bool there = await WaitFor(() => Dist(p.WorldX, p.WorldZ, ox, oz) < 1.5, 5);
            rig.RotateTo(far.EntranceFacing + Mathf.Pi);
            rig.ZoomTo(14f, 40f);
            rig.SnapToTarget();
            await Wait(0.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
            string mouth = "";
            bool sign = await WaitFor(() => (mouth = _caveView.GetNodeOrNull($"Mouth{far.Id}")?.FindChildren("*", "Label3D", true, false).OfType<Label3D>().FirstOrDefault()?.Text ?? "").Contains(level), 10);
            bool prompt = await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 5);
            await Shot(dir, "caves45_mouth");
            GD.Print($"[auto] caves45: at the mouth {there}, sign '{mouth}', prompt {prompt} ok={there && sign && prompt}");

            // The map: levels beside the entrances.
            var map = MapWindow.Find(_hud);
            if (map != null)
            {
                PressKey(Key.M);
                await Frames(3);
                map.SetLayer("caves", true);
                map.View.Follow = false;
                map.View.ZoomTo(8f);
                map.View.CenterOn((far.EntranceX + sx) / 2, (far.EntranceZ + sz) / 2);
                await WaitUntil(() => map.Terrain != null && !map.Terrain.Busy, 20);
                await Shot(dir, "caves45_map");
                PressKey(Key.M);
                await Frames(3);
            }

            // Inside: the text, more and stronger monsters.
            hud.Press();
            bool inside = await WaitFor(() => far.Contains(p.WorldX, p.WorldZ), 5);
            bool text = await WaitFor(() => _hud.Feed.LastMessage.Contains(level), 3);
            string said = _hud.Feed.LastMessage;
            await WaitFor(() => _authority.CaveBoss(far.Id) != null, 3);
            var lv = CaveRules.LevelDef(null, far.Level);
            var boss = _authority.CaveBoss(far.Id);
            float full = boss != null ? CombatRules.MaxHealth(boss) : 0f, plain = EnemyDatabase.Get(CaveThemes.BossKind(null, far.Theme)).Health;
            int awake = _authority.CaveUnits(far.Id).Count();
            bool strong = full > plain * lv.Health * 0.98f && awake == far.Layout.Spawns.Count + lv.Extra;
            await Wait(0.5);
            await Shot(dir, "caves45_inside");
            GD.Print(Inv($"[auto] caves45: inside {inside}, feed '{said}', boss {full:0} health (level 1: {plain:0}), {awake} monsters (layout {far.Layout.Spawns.Count}) ok={inside && text && strong}"));

            // The explored chunks of the ore map go into the save.
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gw_caves45_" + Guid.NewGuid().ToString("N")[..8]);
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                int team = VillageRules.LocalTeam;
                var file = _session.OreExplored?.CaptureSave(folder);
                file?.WriteNow();
                var back = new OreExplored();
                back.Load(folder);
                bool same = _session.OreExplored == _authority.OreExplored && back.LastError == null && back.Count(team) > 0
                            && back.Chunks(team).ToHashSet().SetEquals(_authority.OreExplored.Chunks(team));
                GD.Print($"[auto] caves45: explored chunks saved and read back: {back.Count(team)} ok={same}");
            }
            finally
            {
                System.IO.Directory.Delete(folder, true);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] caves45: failed {e.Message} ok=False");
        }
        finally
        {
            if (caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(far.Id, "teleport"));
            await Wait(0.3);
            _session.Actions.Send(new DebugCaveCommand(far.Id, "reset"));
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            _authority.EnemyMode = mode0;
            _authority.VitalsOf(NetConst.HostNetId)?.Set(100, 100, 100);
        }
        GD.Print("[auto] caves45: done");
    }
}
