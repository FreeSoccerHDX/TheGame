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

// 0.49 tour step "caves49" (alone after workers,village): finding a cave with the "?" on the map, the themed caves with their
// guardians, the hero's hand in first person (really on the screen, in every phase of a blow), sparks and numbers of a hit,
// the abilities' own keys and the late gear in the crafting window. Prints "[auto] caves49: … ok=…".
public partial class Main
{
    async Task TourCaves49(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var hud = _hud != null ? CaveHud.Ensure(_hud) : null;
        if (p == null || hud == null || _authority == null || _caveView == null || _caveFirstPerson == null || !(_world.Generator?.Caves?.Open.Any() ?? false))
        {
            GD.Print("[auto] caves49: setup ok=False");
            return;
        }
        int me = NetConst.HostNetId;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var mode0 = _authority.EnemyMode;
        var gear0 = Enumerable.Range(0, GearRules.SlotCount).Select(i => _authority.InventoryOf49(me).Gear(i)).ToList();
        _authority.EnemyMode = EnemyMode.Normal;
        var touched = new HashSet<int>();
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
            await CavesFound49(dir, p, rig, touched);
            await CavesThemes49(dir, p, rig, touched, Heal, Aim);
            await CavesHand49(dir, p, rig, touched, Heal, Aim);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] caves49: failed {e} ok=False");
        }
        finally
        {
            p.StopAttack();
            if (p.InCave && _world.Generator.Caves.SiteAt(p.WorldX, p.WorldZ) is { } last) _session.Actions.Send(new DebugCaveCommand(last.Id, "teleport"));
            await WaitFor(() => !p.InCave, 5);
            foreach (int id in touched) _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            var inv = _authority.InventoryOf49(me);
            for (int i = 0; i < gear0.Count; i++) inv.SetGear(i, gear0[i]);
            await ResetHeroProgress();
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            _authority.EnemyMode = mode0;
            Heal();
            await Frames(3);
        }
        GD.Print("[auto] caves49: done");
    }

    // ---------------------------------------------------------------- 1) finding a cave

    async Task CavesFound49(string dir, PlayerCharacter p, CameraRig rig, HashSet<int> touched)
    {
        int team = VillageRules.LocalTeam;
        var known = _session.CavesKnown;
        var finds = _authority.CaveStates.Finds;
        // Own state: nobody knows any cave.
        finds.Clear();
        finds.Ready = true;
        bool hinted = await WaitFor(() => known.Found.Count == 0 && known.Hint >= 0 && known.Hint == finds.Hint(team), 6);
        var site = _world.Generator.Caves.Get(known.Hint);
        var map = MapWindow.Find(_hud);
        async Task Map(string shot)
        {
            PressKey(Key.M);
            await Frames(3);
            map.SetLayer("caves", true);
            map.View.Follow = false;
            map.View.ZoomTo(6f);
            map.View.CenterOn((site.EntranceX + p.WorldX) / 2, (site.EntranceZ + p.WorldZ) / 2);
            await WaitUntil(() => map.Terrain != null && !map.Terrain.Busy, 20);
            await Shot(dir, shot);
            PressKey(Key.M);
            await Frames(3);
        }
        await Map("caves49_map_hint");
        GD.Print($"[auto] caves49: nothing found yet, the map shows '?' at cave {known.Hint} ok={hinted && site != null}");

        string feed = "";
        _world.TeleportPlayer(site.EntranceX + 40, site.EntranceZ);
        _authority.UpdatePosition(NetConst.HostNetId, site.EntranceX + 40, site.EntranceZ, false);
        bool found = await WaitFor(() => known.Has(site.Id) && (feed = _hud.Feed.LastMessage).Contains(site.Name), 6);
        bool next = known.Hint != site.Id && known.Hint >= 0;
        await Map("caves49_map_found");
        GD.Print($"[auto] caves49: near the mouth: found {found}, feed '{feed}', the '?' moved on {next} ok={found && next && feed.StartsWith("Höhle entdeckt")}");

        // The mouth of a cave: the torches burn.
        touched.Add(site.Id);
        _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
        await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
        rig.RotateTo(site.EntranceFacing + Mathf.Pi);
        rig.ZoomTo(11f, 38f);
        rig.SnapToTarget();
        await WaitUntil(() => _world.Terrain.IsSettled, 30);
        await Wait(0.4);
        await Shot(dir, "caves49_mouth");
    }

    // ---------------------------------------------------------------- 2) themes

    async Task<bool> EnterCave49(CaveSite site, PlayerCharacter p, HashSet<int> touched, Action heal)
    {
        touched.Add(site.Id);
        if (p.InCave)
        {
            _session.Actions.Send(new DebugCaveCommand(_world.Generator.Caves.SiteAt(p.WorldX, p.WorldZ).Id, "teleport"));
            await WaitFor(() => !p.InCave, 5);
        }
        _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
        _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
        await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
        _session.Actions.Send(new CaveCommand(site.Id, CaveAction.Enter));
        bool inside = await WaitFor(() => _caveView.HeroCave == site.Id && _caveFirstPerson.Active, 6);
        await WaitFor(() => _caveView.ShellReady, 20);
        _session.Actions.Send(new DebugCaveCommand(site.Id, "kill"));
        heal();
        return inside;
    }

    async Task CavesThemes49(string dir, PlayerCharacter p, CameraRig rig, HashSet<int> touched, Action heal, Action<Vector3> aim)
    {
        var open = _world.Generator.Caves.Open.ToList();
        var themes = CaveDatabase.Data.Themes;
        int seen = 0;
        foreach (var t in themes)
        {
            if (open.FirstOrDefault(s => s.Theme == t) is not { } site) continue;
            seen++;
            bool inside = await EnterCave49(site, p, touched, heal);
            await Wait(0.4);
            await Shot(dir, $"caves49_{t.Id}");
            var notices = new List<string>();
            void OnNotice(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
            _session.Actions.EventReceived += OnNotice;
            bool there = await CaveAtBoss40(site, 4.2, heal);
            var boss = _authority.CaveBoss(site.Id);
            bool awake = false, kind = false;
            if (boss != null)
            {
                float height = _world.Units.EnemyModelOf(boss.Id)?.Height ?? 2f;
                aim(_world.Units.EnemyModelOf(boss.Id).GlobalPosition + Vector3.Up * height * 0.55f);
                string word = EnemyDatabase.Get(boss.Kind).Awake;
                awake = await WaitFor(() => notices.Contains(word), 4);
                kind = boss.Kind == t.Boss;
                heal();
                await Frames(2);
                await Shot(dir, $"caves49_{t.Id}_boss");
            }
            _session.Actions.EventReceived -= OnNotice;
            GD.Print($"[auto] caves49: theme {t.Id}: {site.Name}, inside {inside}, guardian {boss?.Kind} at him {there}, '{string.Join(" | ", notices)}' ok={inside && there && awake && kind}");
        }
        GD.Print($"[auto] caves49: {seen} of {themes.Count} themes in this world ok={seen >= 2}");
    }

    // ---------------------------------------------------------------- 3) the hand, hits, keys

    async Task CavesHand49(string dir, PlayerCharacter p, CameraRig rig, HashSet<int> touched, Action heal, Action<Vector3> aim)
    {
        int me = NetConst.HostNetId;
        var site = _world.Generator.Caves.Open.FirstOrDefault(s => s.Theme == null) ?? _world.Generator.Caves.Open.First();
        bool inside = await EnterCave49(site, p, touched, heal);
        var inv = _authority.InventoryOf49(me);
        var bar = _hud.GetChildren().OfType<GearHotbar>().FirstOrDefault();
        async Task<FirstPersonHand49> Hold(int slot, string item)
        {
            inv.SetGear(slot, new ItemStack(item, 1));
            await Frames(2);
            PressKey(Key.Key1 + slot);
            await WaitFor(() => bar.Selected == slot && bar.Hand?.Item == item, 3);
            await Frames(3);
            return bar.Hand;
        }
        var bad = new List<string>();
        foreach (var (slot, item) in new[]
                 {
                     (GearRules.Weapon, GearRules.Sword), (GearRules.Weapon, GearRules.SteelSword), (GearRules.Weapon, GearRules.CrystalBlade), (GearRules.Weapon, GearRules.Spear), (GearRules.Weapon, GearRules.Bow),
                     (GearRules.Axe, "item.stone_axe"), (GearRules.Axe, "item.iron_axe"), (GearRules.Pickaxe, "item.steel_pickaxe"), (GearRules.Tool, "item.stone_rake"),
                 })
        {
            var hand = await Hold(slot, item);
            float see = hand?.OnScreen() ?? 0f, arm = hand?.OnScreen(arm: true) ?? 0f;
            if (see < 0.6f || arm < 0.4f) bad.Add(Inv($"{item} {see:0.00}/{arm:0.00}"));
            await Shot(dir, $"caves49_hand_{item[5..]}");
        }
        GD.Print($"[auto] caves49: inside {inside}, hand and item on the screen, out of view: [{string.Join(", ", bad)}] ok={inside && bad.Count == 0}");

        // A blow against the guardian: wind-up, hit, follow through; sparks and a number, the picture stays clear.
        await Hold(GearRules.Weapon, GearRules.Sword);
        bool there = await CaveAtBoss40(site, 1.9, heal);
        var boss = _authority.CaveBoss(site.Id);
        int sparks = _world.Effects?.Sparks ?? 0;
        float before = boss?.Damage ?? 0f;
        aim(_world.Units.EnemyModelOf(boss.Id).GlobalPosition + Vector3.Up * 1.5f);
        p.StartAttack(boss.Id);
        float worst = 1f;
        foreach (var (name, from, to) in new[] { ("windup", 0.32f, 0.45f), ("hit", 0.55f, 0.66f), ("follow", 0.7f, 0.85f) })
        {
            heal();
            bool phase = await WaitFor(() => p.IsWorking && p.WorkPhase >= from && p.WorkPhase <= to, 6);
            float see = bar.Hand?.OnScreen() ?? 0f;
            worst = Math.Min(worst, phase ? see : 0f);
            await Shot(dir, $"caves49_strike_{name}");
        }
        bool hurt = await WaitFor(() => boss.Damage > before && (_world.Effects?.Sparks ?? 0) > sparks, 4);
        p.StopAttack();
        GD.Print(Inv($"[auto] caves49: at the guardian {there}, sword in view during the blow (least {worst:0.00}), hit with sparks {hurt} ok={there && worst >= 0.5f && hurt}"));

        // Keys: the abilities have their own, 1-4 stay the gear.
        foreach (string node in new[] { "fighter.warcry", "fighter.whirl" }) await LearnTo49(node);
        var hint = DigitKeyHint.Find(_hud);
        bool free = InputSetup.DefaultBindings("ability_1").Concat(InputSetup.DefaultBindings("ability_2")).All(k => !k.StartsWith("key:") || k.Length > 5);
        await Frames(4);
        PressKey(Key.Key2);
        bool axe = await WaitFor(() => bar.Selected == GearRules.Axe, 2);
        PressKey(Key.Key1);
        bool weapon = await WaitFor(() => bar.Selected == GearRules.Weapon, 2);
        var window = GetWindow();
        var size0 = window.Size;
        window.Size = new Vector2I(1280, 720);
        await Wait(0.5);
        float small = bar.Hand?.OnScreen() ?? 0f;
        await Shot(dir, "caves49_hand_720p");
        window.Size = size0;
        await Wait(0.3);
        GD.Print(Inv($"[auto] caves49: abilities learned, keys 1 and 2 still choose the gear {weapon && axe}, hint '{hint?.Text}', hand at 1280x720 {small:0.00} ok={free && axe && weapon && hint?.Text == "1–4: Waffe und Werkzeug" && small >= 0.6f}"));
    }

    /// <summary>Learns a skill with everything it needs.</summary>
    async Task LearnTo49(string node)
    {
        _session.Actions.Send(new DebugHeroXpCommand(20000));
        await Frames(3);
        async Task Learn(string id)
        {
            foreach (string need in SkillDatabase.Node(id)?.Requires ?? new List<string>())
                if (!_session.Progress.Has(need)) await Learn(need);
            _session.Actions.Send(new LearnSkillCommand(id));
            await WaitFor(() => _session.Progress.Has(id), 3);
        }
        await Learn(node);
    }
}
