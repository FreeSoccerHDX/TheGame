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

// 0.52 the hero's crossbow (Crossbow52.cs, PlayerCrossbow52.cs, CharacterModelCrossbow.cs, GameAuthority.Crossbow52.cs): tour step
// "crossbow52" (alone after workers,village) and multiplayer group "crossbow52" (host "x52a", guest "x52b").
public partial class Main
{
    bool _crossbow52Done;

    /// <summary>
    /// (1) tooltip; (2) shots at an ironclad seen from outside: aims, looses, spans it with his foot in the stirrup and both hands, lays a bolt on, aims again; damage
    /// through armour; (3) breaking off keeps what is left, he spans on standing, not walking; (4) a cave in first person: ring at the crosshair.
    /// </summary>
    async Task TourCrossbow52(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        if (p == null || _authority == null || _caveFirstPerson == null)
        {
            GD.Print("[auto] crossbow52: setup ok=False");
            return;
        }
        int me = NetConst.HostNetId;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var mode0 = _authority.EnemyMode;
        var inv = _authority.InventoryOf49(me);
        var gear0 = Enumerable.Range(0, GearRules.SlotCount).Select(inv.Gear).ToList();
        var bag = MakeBagRoom49(inv, 2);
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
            await CrossbowTooltip52(dir);
            await CrossbowOutside52(dir, p, rig, inv, Heal);
            await CrossbowCave52(dir, p, rig, inv, touched, Heal, Aim);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] crossbow52: failed {e} ok=False");
        }
        finally
        {
            p.StopAttack();
            if (p.InCave && _world.Generator.Caves.SiteAt(p.WorldX, p.WorldZ) is { } last) _session.Actions.Send(new DebugCaveCommand(last.Id, "teleport"));
            await WaitFor(() => !p.InCave, 5);
            foreach (int id in touched) _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            for (int i = 0; i < gear0.Count; i++) inv.SetGear(i, gear0[i]);
            inv.Remove(GearRules.Arrows, inv.Count(GearRules.Arrows));
            GiveBack49(inv, bag);
            _authority.ClearEnemies();
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] crossbow52: done");
    }

    async Task CrossbowTooltip52(string dir)
    {
        var tips = new List<ItemTooltip>();
        foreach (var (item, x) in new[] { (GearRules.Bow, 60), (GearRules.Crossbow, 880) })
        {
            var tip = new ItemTooltip { Position = new Vector2(x, 160) };
            _hud.AddChild(tip);
            tip.SetItem(new ItemStack(item, 1));
            tip.Visible = true;
            tips.Add(tip);
        }
        await Wait(0.3);
        await Shot(dir, "crossbow52_tooltip");
        string text = string.Join(" | ", LabelsOf(tips[1]));
        foreach (var tip in tips) tip.QueueFree();
        GD.Print($"[auto] crossbow52: tooltip '{text.Replace('\n', '/')}' ok={text.Contains("28") && text.Contains("3,0 s") | text.Contains("3.0 s") && text.Contains("14")}");
    }

    async Task CrossbowOutside52(string dir, PlayerCharacter p, CameraRig rig, Inventory inv, Action heal)
    {
        int me = NetConst.HostNetId;
        var (sx, sz) = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX + 16, p.WorldZ, 12, 160, noUnits: true) ?? (p.WorldX, p.WorldZ);
        _world.TeleportPlayer(sx, sz);
        _authority.EnemyMode = EnemyMode.Normal;
        _authority.ClearEnemies();
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Crossbow, 1));
        inv.Add(GearRules.Arrows, 30);
        long id = _authority.SpawnEnemy("bandit_ironclad", sx + 9, sz, sx + 9, sz);
        var foe = _authority.Units.Get(id);
        bool hold = true; // for the pictures; then he comes nearer and the bolts meet him
        void Hold(double _)
        {
            heal();
            if (hold && _authority.Units.Get(id) is { } u) (u.X, u.Z) = (sx + 9, sz);
        }
        int bolts = 0;
        var times = new List<double>();
        void OnBolt(GameEvent e)
        {
            if (e is not TroopArrowEvent { Unit: 0, Bolt: true }) return;
            bolts++;
            times.Add(_authority.Changes.Now);
        }
        _session.Actions.EventReceived += OnBolt;
        using var held = new Holder52(this, Hold);
        rig.RotateTo(-0.9f);
        rig.ZoomTo(4f, 12f);
        rig.SnapToTarget();
        p.StartAttack(id);
        var m = p.HeroModel;
        float worst = 0f;
        var seen = new List<string>();
        float speed0 = (float)Engine.TimeScale;
        foreach (var (name, from, to) in new[] { ("loose", 0.56f, 0.62f), ("hooked", 0.84f, 0.875f), ("pull", 0.95f, 0.99f), ("click", 0.05f, 0.075f), ("bolt", 0.29f, 0.33f), ("aim", 0.46f, 0.54f) })
        {
            bool at = await WaitFor(() => p.IsAttacking && m.Crossbow != null && m.WorkWeight > 0.9f && m.WorkPhase >= from && m.WorkPhase <= to, 8);
            Engine.TimeScale = 0.0001;
            worst = Math.Max(worst, m.CrossbowHandGap);
            if (at) seen.Add(Inv($"{name} string {m.Crossbow.Drawn:0.00} bolt {m.Crossbow.HasBolt}"));
            await Shot(dir, $"crossbow52_{name}");
            rig.RotateTo(1.9f);
            rig.SnapToTarget();
            await Frames(3);
            await Shot(dir, $"crossbow52_{name}_front");
            rig.RotateTo(-0.9f);
            rig.SnapToTarget();
            Engine.TimeScale = speed0;
        }
        hold = false;
        await WaitFor(() => bolts >= 3, 12);
        double pace = times.Count >= 3 ? (times[^1] - times[0]) / (times.Count - 1) : 0;
        bool hurt = await WaitFor(() => foe.Damage >= 27 * 2 - 0.01f, 10);
        GD.Print(Inv($"[auto] crossbow52: {string.Join(", ", seen)}; hands at most {worst:0.000} m off, {bolts} bolts every {pace:0.00} s, ironclad lost {foe.Damage:0} ok={seen.Count == 6 && worst < 0.03f && pace is > 2.8 and < 3.4 && hurt}"));

        // Broken off right after a shot: he does not span while walking, but goes on standing; the next attack aims at once.
        int n = bolts;
        await WaitFor(() => bolts > n, 6);
        p.StopAttack();
        await Frames(2);
        float left = p.ReloadShare;
        p.SetMoveTarget(p.WorldX - 4, p.WorldZ);
        await Wait(0.8);
        float walking = p.ReloadShare;
        await Shot(dir, "crossbow52_walking");
        await WaitFor(() => p.Spanning && p.ReloadShare < 0.5f, 6);
        bool stands = p.Spanning;
        await Shot(dir, "crossbow52_spanning");
        bool ready = await WaitFor(() => p.ReloadShare <= 0f && !p.IsWorking, 5);
        n = bolts;
        double t0 = _authority.Changes.Now;
        p.StartAttack(id);
        await WaitFor(() => bolts > n, 4);
        double first = _authority.Changes.Now - t0;
        p.StopAttack();
        Unwatch(OnBolt);
        GD.Print(Inv($"[auto] crossbow52: broke off with {left:0.00} left, walking {walking:0.00}, spans standing {stands}, ready {ready}, next shot after {first:0.00} s ok={left > 0.7f && walking > left - 0.35f && walking > 0.5f && stands && ready && bolts > n && first < 1.6}"));
        _authority.ClearEnemies();
    }

    async Task CrossbowCave52(string dir, PlayerCharacter p, CameraRig rig, Inventory inv, HashSet<int> touched, Action heal, Action<Vector3> aim)
    {
        var site = _world.Generator.Caves.Open.FirstOrDefault(s => s.Theme == null) ?? _world.Generator.Caves.Open.First();
        bool inside = await EnterCave49(site, p, touched, heal);
        var bar = _hud.GetChildren().OfType<GearHotbar>().FirstOrDefault();
        PressKey(Key.Key1);
        await WaitFor(() => bar.Hand?.Item == GearRules.Crossbow, 3);
        await WaitFor(() => p.ReloadShare <= 0f && !p.IsWorking, 5); // spanned: while he changes his grip a hand is out of the picture
        await Wait(0.5);
        float see = bar.Hand?.OnScreen() ?? 0f, arm = bar.Hand?.OnScreen(arm: true) ?? 0f;
        await Shot(dir, "crossbow52_cave_ready");
        bool there = await CaveAtBoss40(site, 6, heal);
        var boss = _authority.CaveBoss(site.Id);
        float before = boss.Damage;
        aim(_world.Units.EnemyModelOf(boss.Id).GlobalPosition + Vector3.Up * 1.2f);
        p.StartAttack(boss.Id);
        float worst = 1f;
        foreach (var (name, from, to) in new[] { ("loose", 0.55f, 0.62f), ("hooked", 0.84f, 0.875f), ("pull", 0.95f, 0.99f), ("bolt", 0.27f, 0.33f) })
        {
            bool at = await WaitFor(() =>
            {
                heal();
                return p.IsWorking && p.WorkPhase >= from && p.WorkPhase <= to;
            }, 8);
            worst = Math.Min(worst, at ? bar.Hand?.OnScreen() ?? 0f : 0f);
            await Shot(dir, $"crossbow52_cave_{name}");
        }
        bool hurt = await WaitFor(() => boss.Damage > before, 4);
        p.StopAttack();
        GD.Print(Inv($"[auto] crossbow52: cave {inside}, on the screen {see:0.00}/{arm:0.00}, at the guardian {there}, least while shooting {worst:0.00}, hit {hurt} ok={inside && see >= 0.5f && arm >= 0.4f && there && worst >= 0.4f && hurt}"));
    }

    /// <summary>Calls something every frame until it is disposed.</summary>
    sealed class Holder52 : IDisposable
    {
        readonly SceneTree _tree;
        readonly Action _each;

        public Holder52(Main main, Action<double> each)
        {
            _tree = main.GetTree();
            _each = () => each(0);
            _tree.ProcessFrame += _each;
        }

        public void Dispose() => _tree.ProcessFrame -= _each;
    }

    // ---------------------------------------------------------------- multiplayer ("crossbow52")

    /// <summary>
    /// The guest makes a crossbow at the bench after the research, puts it in his hand and shoots an ironclad; commands sent too fast
    /// are ignored; the host sees the crossbow in his hands, being spanned, and the bolts. The store's crossbows stay.
    /// </summary>
    async Task MpCrossbow52(string role, IPlayerDirectory players)
    {
        const int team = VillageRules.DefaultTeam;
        try
        {
            await WaitFor(() => !InGame || players.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            var p = _world.Player;
            if (role == "x52a")
            {
                var a = _authority;
                a.EnemyMode = EnemyMode.Normal;
                a.EnemySpawning = false;
                a.ClearEnemies();
                a.Village.Add(team, GearRules.Crossbow, 3);
                int store = a.Village.Count(team, GearRules.Crossbow);
                int guest = players.Players.First(x => x.NetId != NetConst.HostNetId).NetId;
                var bolts = new List<double>();
                void OnBolt(GameEvent e)
                {
                    if (e is TroopArrowEvent { Unit: 0, Bolt: true }) bolts.Add(a.Changes.Now);
                }
                _session.Actions.EventReceived += OnBolt;
                CharacterModel M() => _world.Remotes.Get(guest)?.Model;
                bool seen = await WaitFor(() => !InGame || M()?.Crossbow != null, 120);
                bool loose = await WaitFor(() => !InGame || M() is { Crossbow.Drawn: < 0.1f, WorkWeight: > 0.5f }, 40);
                bool spans = await WaitFor(() => !InGame || M() is { Crossbow.Drawn: > 0.3f and < 0.95f } m && m.CrossbowHandGap < 0.03f, 10);
                bool drawn = await WaitFor(() => !InGame || M() is { Crossbow.HasBolt: true }, 10);
                await WaitFor(() => !InGame || players.Players.Count < 2, 90);
                Unwatch(OnBolt);
                double least = bolts.Count < 2 ? 0 : bolts.Zip(bolts.Skip(1), (x, y) => y - x).Min();
                GD.Print(Inv($"[mp] crossbow52: host sees the crossbow {seen}, loose {loose}, being spanned {spans}, bolt on it {drawn} ok={seen && loose && spans && drawn}"));
                GD.Print(Inv($"[mp] crossbow52: host counts {bolts.Count} bolts, at least {least:0.00} s apart, store {store} -> {a.Village.Count(team, GearRules.Crossbow)} ok={bolts.Count >= 3 && least >= 2.2 && store == a.Village.Count(team, GearRules.Crossbow)}"));
                return;
            }
            var inv = _session.Inventory;
            var benchDef = BuildingDatabase.Get(WeaponRules.Bench);
            _session.Actions.Send(new DebugTroopsCommand("age", "age.iron"));
            _session.Actions.Send(new DebugTroopsCommand("unlock", WeaponRules.Tech));
            foreach (var c in benchDef.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
            var recipe = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Crossbow);
            await WaitFor(() => !InGame || TechRules.BuildingLock(benchDef, _session.Tech.Of(team)) == null && benchDef.Cost.All(c => inv.Count(c.Item) >= c.Amount), 10);
            var bench = await PlaceWeaponBench(benchDef);
            foreach (var c in recipe.Inputs) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Count));
            _session.Actions.Send(new DebugHeroItemsCommand(GearRules.Arrows, 20));
            await WaitFor(() => !InGame || recipe.Inputs.All(c => inv.Count(c.Item) >= c.Count) && inv.Count(GearRules.Arrows) >= 20, 10);
            if (bench == null || !InGame)
            {
                GD.Print("[mp] crossbow52: guest bench missing ok=False");
                return;
            }
            var bc = StationRules.Center(bench, benchDef);
            p.SetMoveTarget(bc.X, bc.Z + 1.8);
            await WaitFor(() => !InGame || StationRules.Distance(_session.Buildings.Get(bench.Id) ?? bench, p.WorldX, p.WorldZ) < 2.8, 10);
            p.ClearTarget();
            int Orders() => _session.Buildings.Get(bench.Id)?.Crafting?.Orders.Count ?? 0;
            _session.Actions.Send(new StationCraftCommand(bench.Id, recipe.Id, 1));
            await Wait(1);
            bool locked = Orders() == 0;
            _session.Actions.Send(new DebugTroopsCommand("unlock", MilitaryRules.TechCrossbow));
            await WaitFor(() => !InGame || _session.Tech.Of(team)?.Has(MilitaryRules.TechCrossbow) == true, 10);
            _session.Actions.Send(new StationCraftCommand(bench.Id, recipe.Id, 1));
            bool made = await WaitFor(() => !InGame || StationCraftRules.OutputCount(_session.Buildings.Get(bench.Id)?.Crafting, GearRules.Crossbow) >= 1, recipe.CraftSeconds + 15);
            _session.Actions.Send(new UnequipGearCommand(GearRules.Weapon));
            if (_session.Buildings.Get(bench.Id)?.Crafting?.Output?.Find(d => d.Item == GearRules.Crossbow && d.Count > 0) is { } done)
                _session.Actions.Send(new StationTakeCommand(bench.Id, done.Slot, -1, 0));
            await WaitFor(() => !InGame || inv.CountWithGear(GearRules.Crossbow) >= 1, 5);
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == GearRules.Crossbow, -1);
            if (slot >= 0) _session.Actions.Send(new EquipCommand(slot));
            bool held = await WaitFor(() => !InGame || inv.Gear(GearRules.Weapon).Item == GearRules.Crossbow, 5);
            GD.Print($"[mp] crossbow52: guest locked before the research {locked}, made {made}, in his hand {held} ok={locked && made && held && InGame}");

            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnEnemyCommand("bandit_ironclad", p.WorldX + 8, p.WorldZ, 1));
            Unit foe = null;
            await WaitFor(() => !InGame || (foe = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == "bandit_ironclad")) != null, 10);
            int arrows0 = inv.Count(GearRules.Arrows);
            if (foe != null) p.StartAttack(foe.Id);
            double next = 0;
            bool fell = await WaitFor(() =>
            {
                if (!InGame || foe == null || _session.Units.Get(foe.Id) == null) return true;
                if (!p.IsAttacking) p.StartAttack(foe.Id);
                // A cheating client asks four times a second.
                if (SimMsec() / 1000.0 >= next)
                {
                    _session.Actions.Send(new HitEnemyCommand(foe.Id));
                    next = SimMsec() / 1000.0 + 0.25;
                }
                return false;
            }, 45);
            await Wait(1);
            int used = arrows0 - inv.Count(GearRules.Arrows);
            GD.Print($"[mp] crossbow52: guest shoots the ironclad, fell {fell}, arrows used {used} ok={foe != null && fell && used is >= 4 and <= 8 && InGame}");
            await Wait(2);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] crossbow52: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            _crossbow52Done = true;
        }
    }
}
