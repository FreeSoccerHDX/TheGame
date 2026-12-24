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

// 0.34 weapons and hero gear (agent D). Tour step "weapons" (single player) and multiplayer step "weapons"
// (MpWeapons, tools/mp_test.ps1 group "weapons"):
// - research "Waffenhandwerk" unlocks the Waffenwerkbank; the hero places it and crafts a sword, a bow and arrows there,
// - the character window shows the weapon slot and the three tool slots; equipping by the window's button, unequipping,
// - a bow shot at a wolf takes one arrow (the arrow flies from the hero),
// - a Waffenschmiede's smith forges for the stockpile; training a Krieger pays a sword, cancelling refunds it,
// - in a cave (first person) the hotbar shows the four slots; keys 1–4 select, the selected item is in the hand.
public partial class Main
{
    const string TourClub = "item.wood_club";

    /// <summary>0.34: weapons for the stockpile (every soldier costs one: Schwert, Speer, Bogen) – tours that train troops.</summary>
    void TourGrantWeapons(int count = 6)
    {
        foreach (var item in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow })
            _session?.Actions.Send(new DebugGrantCommand(item, count));
    }

    /// <summary>0.34: the hero holds a club in his weapon slot (tours that fight with the club; single player: at once).</summary>
    void TourEquipClub()
    {
        var inv = _session?.Inventory;
        if (inv == null || inv.Gear(GearRules.Weapon).Item == TourClub) return;
        _session.Actions.Send(new DebugGearCommand(GearRules.Weapon, TourClub));
    }

    /// <summary>
    /// Places a Waffenwerkbank next to the hero through the build menu (MpPlace); costs may come from the stockpile, so the
    /// bench is found by its position instead of the paid inventory. Waits until it stands (no construction site).
    /// </summary>
    async Task<Building> PlaceWeaponBench(BuildingDef def)
    {
        var p = _world.Player;
        var ids = _session.Buildings.All.Where(b => b.Def == def.Id).Select(b => b.Id).ToHashSet();
        var b = await MpPlace(def);
        if (b == null)
            await WaitFor(() => !InGame || (b = _session.Buildings.All.FirstOrDefault(x => x.Def == def.Id && !ids.Contains(x.Id) && Dist(x.X, x.Z, p.WorldX, p.WorldZ) < 12)) != null, 5);
        if (b == null && InGame && OpenGround(def, p.WorldX, p.WorldZ, 2, 60) is { } g)
        {
            // Crowded spot next to the hero (late in a full tour): free ground further away, the hero goes there first.
            GD.Print($"[auto] weapons: bench next to the hero refused ('{_hud.Build.CheckPlacement(def, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ), 0)}'), free ground at ({g.X:0}, {g.Z:0})");
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            var f = Footprint.Of(def, gx, gz, 0);
            if (_session.Actions is LocalActions) _world.TeleportPlayer(f.CenterX, f.Z1 + 1.5);
            else
            {
                p.WalkTo(f.CenterX, f.Z1 + 1.5); // 0.36: along a path (cliff faces)
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, f.CenterX, f.Z1 + 1.5) < 1.5, 20);
                p.ClearTarget();
            }
            await Wait(0.5);
            _hud.Build.SetMode(BuildMenu.Mode.None);
            _session.Actions.Send(new PlaceBuildingCommand(def.Id, gx, gz, 0, LevelRules.DefaultLevel(def, p.Level)));
            await WaitFor(() => !InGame || (b = _session.Buildings.All.FirstOrDefault(x => x.Def == def.Id && !ids.Contains(x.Id))) != null, 5);
        }
        if (b == null) return null;
        long id = b.Id;
        await WaitFor(() => !InGame || _session.Buildings.Get(id) is { Construction: null }, 10);
        return _session.Buildings.Get(id);
    }

    /// <summary>A random event card on the right side may cover windows and build spots: closed by its button first.</summary>
    async Task CloseEventCard()
    {
        for (int i = 0; i < 3 && EventPanel.Find(_hud) is { } ev && ev.CloseRect.Size.X > 0; i++)
        {
            Click(ev.CloseRect.GetCenter());
            await Frames(3);
        }
    }

    /// <summary>
    /// Waits until the hero stands (struck down by an enemy left from earlier steps), heals him and returns open ground near
    /// him with no enemy within 40 m (the hero's spot when none is found).
    /// </summary>
    async Task<(double X, double Z)> TourWeaponsSafeSpot(BuildingDef probe)
    {
        var p = _world.Player;
        bool down = _authority.HeroIsDown(NetConst.HostNetId);
        await WaitFor(() => !_authority.HeroIsDown(NetConst.HostNetId), GameAuthority.HeroDownSeconds + 20);
        if (_authority.VitalsOf(NetConst.HostNetId) is { } v) v.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
        var foes = _authority.Units.All.Where(CombatRules.IsHostile).Select(u => (u.X, u.Z)).ToList();
        bool Clear(double x, double z) => !foes.Any(f => Dist(f.X, f.Z, x, z) < 40);
        // Free dry ground: the build check of a small building, whose material the hero need not have.
        bool Ground(int x, int z) => _hud.Build.CheckPlacement(probe, x, z, 0, true, 0) is not { } problem || problem.StartsWith(BuildRules.TextMissing);
        double hx = p.WorldX, hz = p.WorldZ;
        for (double r = 0; r <= 160; r += 10)
        {
            int n = r == 0 ? 1 : Math.Max(8, (int)(2 * Math.PI * r / 10));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                int cx = (int)Math.Floor(hx + r * Math.Cos(a)), cz = (int)Math.Floor(hz + r * Math.Sin(a));
                if (!Clear(cx, cz) || !Clear(cx + 8, cz)) continue;
                if (!Ground(cx, cz) || !Ground(cx + 7, cz)) continue;
                GD.Print(Inv($"[auto] weapons: shooting ground ({cx}, {cz}), {r:0} m away, hero was down {down}, enemies around {foes.Count}"));
                return (cx + 0.5, cz + 0.5);
            }
        }
        GD.Print(Inv($"[auto] weapons: no ground without enemies, hero was down {down}, enemies around {foes.Count}"));
        return (hx, hz);
    }

    /// <summary>Empties the hero's last bag slots until <paramref name="free"/> are free (worn gear stays).</summary>
    void MakeRoomInBag(int free)
    {
        var inv = _session.Inventory;
        for (int i = inv.SlotCount - 1; i >= inv.SlotCount - free; i--)
            if (!inv[i].IsEmpty) inv.Remove(inv[i].Item, inv.Count(inv[i].Item));
        int now = Enumerable.Range(0, inv.SlotCount).Count(i => inv[i].IsEmpty);
        if (now < free) GD.Print($"[auto] bag: only {now} of {free} slots free ok=False");
    }

    async Task TourWeapons(string dir)
    {
        var p = _world?.Player;
        var inv = _session?.Inventory;
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || inv == null || tc == null)
        {
            GD.Print("[auto] weapons: setup (hero, town centre) ok=False");
            return;
        }
        var rig = _world.Rig;
        var placed = new List<long>();
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        var jobs0 = _authority.Village?.JobsOf(team) is { } j ? new Dictionary<string, int>(j) : null;
        var mode0 = _authority.EnemyMode;
        _session.Actions.EventReceived += OnEvent;
        var bag = MakeBagRoom49(inv, 8); // 0.49: room for the bow's material and the arrows
        try
        {
            var tf = tc.GetFootprint();
            _world.TeleportPlayer(tf.CenterX + 6, tf.Z1 + 8);
            rig.SnapToTarget();
            await Wait(0.4);

            await CloseEventCard();
            // A hero struck down in an earlier step (raids) stands up first and starts healed.
            await WaitFor(() => !_authority.HeroIsDown(NetConst.HostNetId), GameAuthority.HeroDownSeconds + 20);
            if (_authority.VitalsOf(NetConst.HostNetId) is { } hv) hv.Set(Math.Max(hv.Food, 80), Math.Max(hv.Water, 80), 100);
            // Attackers of earlier steps or a wolf event would strike him down at the bench (4 sets the mode it needs).
            _authority.EnemyMode = EnemyMode.Off;
            _authority.ClearEnemies();
            MakeRoomInBag(14); // material, weapons and arrows; earlier steps may have filled it
            // 1) Research "Waffenhandwerk" unlocks the Waffenwerkbank (build tab of the player); the hero places it.
            var benchDef = BuildingDatabase.Get(WeaponRules.Bench);
            string lock0 = TechRules.BuildingLock(benchDef, _session.Tech.Of(team));
            _session.Actions.Send(new DebugTroopsCommand("age", "age.village")); // the bench needs the age Dorf (no-op when reached)
            _session.Actions.Send(new DebugTroopsCommand("unlock", WeaponRules.Tech));
            string lock1 = TechRules.BuildingLock(benchDef, _session.Tech.Of(team));
            foreach (var c in benchDef.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
            var bench = await PlaceWeaponBench(benchDef);
            if (bench != null) placed.Add(bench.Id);
            GD.Print($"[auto] weapons: bench locked before '{lock0 ?? "-"}', research unlocks it {lock1 == null}, placed #{bench?.Id} tab '{benchDef.Category}' ok={lock0 != null && lock1 == null && bench != null}");
            if (bench == null) return;

            // 2) Crafting at the bench: a sword (iron), a bow and arrows; taken out, the sword fills an empty weapon slot.
            var sword = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Sword);
            var bow = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Bow);
            var arrows = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Arrows);
            foreach (var r in new[] { sword, bow, arrows, arrows })
                foreach (var c in r.Inputs) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Count));
            _session.Actions.Send(new DebugGearCommand(GearRules.Weapon, null)); // the weapon slot is empty: the sword goes in by itself
            var bc = StationRules.Center(bench, benchDef);
            _world.TeleportPlayer(bc.X, bc.Z + 2.2);
            rig.ZoomTo(10f, 45f);
            rig.SnapToTarget();
            OpenStation(bench.Id);
            await Frames(3);
            _session.Actions.Send(new StationCraftCommand(bench.Id, sword.Id, 1));
            _session.Actions.Send(new StationCraftCommand(bench.Id, bow.Id, 1));
            _session.Actions.Send(new StationCraftCommand(bench.Id, arrows.Id, 2));
            StationState State() => _session.Buildings.Get(bench.Id)?.Crafting;
            await Wait(0.5);
            await Shot(dir, "weapons_bench");
            bool made = await WaitFor(() => StationCraftRules.OutputCount(State(), GearRules.Sword) >= 1 && StationCraftRules.OutputCount(State(), GearRules.Bow) >= 1
                && StationCraftRules.OutputCount(State(), GearRules.Arrows) >= 2 * arrows.Outputs[0].Count, sword.CraftSeconds + bow.CraftSeconds + 2 * arrows.CraftSeconds + 10);
            StationWindow.Find(_hud)?.Close();
            int arrows0 = inv.Count(GearRules.Arrows);
            foreach (var item in new[] { GearRules.Sword, GearRules.Bow, GearRules.Arrows })
                if (State()?.Output?.Find(d => d.Item == item && d.Count > 0) is { } d)
                    _session.Actions.Send(new StationTakeCommand(bench.Id, d.Slot, -1, 0));
            bool equipped = await WaitFor(() => inv.Gear(GearRules.Weapon).Item == GearRules.Sword && inv.Count(GearRules.Bow) >= 1, 3);
            CloseWindows49();
            GD.Print(Inv($"[auto] weapons: bench made sword/bow/arrows {made}, sword in the weapon slot {equipped}, bow in the bag {inv.Count(GearRules.Bow)}, arrows {arrows0} -> {inv.Count(GearRules.Arrows)}, gear {GearRules.LogText(inv)} ok={made && equipped && inv.Count(GearRules.Arrows) >= arrows0 + 10}"));

            // 3) Character window: weapon and tool slots; the bow by the window's button, the sword back into the bag.
            if (inv.Gear(GearRules.Axe).IsEmpty) _session.Actions.Send(new DebugGearCommand(GearRules.Axe, "item.stone_axe"));
            if (inv.Gear(GearRules.Pickaxe).IsEmpty) _session.Actions.Send(new DebugGearCommand(GearRules.Pickaxe, "item.stone_pickaxe"));
            await CloseEventCard();
            var w = CharacterWindow.Find(_hud);
            w?.Open();
            w?.ShowTab(CharacterWindow.TabEquipment);
            await Frames(4);
            var bowRect = w?.ButtonRect("EquipGear_" + GearRules.Bow) ?? new Rect2();
            if (bowRect.Size.X > 0) Click(bowRect.GetCenter());
            bool bowOn = await WaitFor(() => inv.Gear(GearRules.Weapon).Item == GearRules.Bow, 3);
            await Frames(4);
            string fight = w?.RowText("fight") ?? "";
            bool rows = w != null && w.RowText("gear0") == GearRules.Bow && w.RowText("gear1") != "" && w.RowText("gear2") != "";
            await Shot(dir, "weapons_character");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var unequipRect = w?.ButtonRect("UnequipGear" + GearRules.Weapon) ?? new Rect2();
            bool fits = unequipRect.Size.X > 0 && unequipRect.End.X <= screen.X && unequipRect.End.Y <= screen.Y;
            await Shot(dir, "weapons_character_720p");
            window.Size = oldSize;
            await Wait(0.3);
            unequipRect = w?.ButtonRect("UnequipGear" + GearRules.Weapon) ?? new Rect2();
            if (unequipRect.Size.X > 0) Click(unequipRect.GetCenter());
            bool off = await WaitFor(() => inv.Gear(GearRules.Weapon).IsEmpty && inv.Count(GearRules.Bow) >= 1, 3);
            int slotBow = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == GearRules.Bow);
            _session.Actions.Send(new EquipCommand(slotBow));
            bool again = await WaitFor(() => inv.Gear(GearRules.Weapon).Item == GearRules.Bow, 3);
            w?.Close();
            GD.Print(Inv($"[auto] weapons: window rows {rows}, bow by button {bowOn}, fight '{fight}', unequip {off}, equip again {again}, 1280x720 fits {fits} ok={rows && bowOn && off && again && fits && fight.Length > 0}"));

            // 4) A wolf 8 m away: every bow shot takes one arrow, the arrow flies from the hero.
            // Earlier steps (raids, conquest) may leave enemies near the village that strike the hero down: he stands up
            // first, then shoots from open ground without other enemies around.
            var (sx, sz) = await TourWeaponsSafeSpot(benchDef);
            _world.TeleportPlayer(sx, sz);
            rig.SnapToTarget();
            await Wait(0.3);
            _authority.EnemyMode = EnemyMode.Normal;
            int shots = 0, arrowEvents = 0;
            void OnShot(int n, long t, int left) => shots++;
            void OnArrow(GameEvent e)
            {
                if (e is TroopArrowEvent { Unit: 0 }) arrowEvents++;
            }
            _authority.HeroShot += OnShot;
            _session.Actions.EventReceived += OnArrow;
            long wolfId = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX + 8, p.WorldZ, p.WorldX + 8, p.WorldZ);
            int a0 = inv.Count(GearRules.Arrows);
            bool fell = await WaitFor(() =>
            {
                var v = _authority.VitalsOf(NetConst.HostNetId);
                v?.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
                if (_session.Units.Get(wolfId) is not { } wolf) return true;
                _session.Actions.Send(new HitEnemyCommand(wolfId));
                return false;
            }, 15);
            _authority.HeroShot -= OnShot;
            _session.Actions.EventReceived -= OnArrow;
            int used = a0 - inv.Count(GearRules.Arrows);
            GD.Print(Inv($"[auto] weapons: bow against a wolf: fell {fell}, shots {shots}, arrows used {used}, arrow events {arrowEvents}, bow wear {inv.Gear(GearRules.Weapon).Wear} ok={fell && shots > 0 && used == shots && arrowEvents >= shots}"));
            _authority.EnemyMode = mode0;

            // 5) Waffenschmiede: a smith forges for the stockpile (material for the placement checks in the stockpile).
            foreach (var (item, n) in new[] { ("item.wood", 300), ("item.stone", 300), ("item.planks", 100), (VillageRules.Food, 300) })
                _session.Actions.Send(new DebugGrantCommand(item, n));
            var smithDef = BuildingDatabase.Get(WeaponRules.Smith);
            Building smith = null;
            if (OpenGround(smithDef, tf.CenterX - 14, tf.CenterZ + 14, 4, 80, noUnits: true) is { } g)
            {
                string owner = Gnomeworks.Core.GameSettings.Current.PlayerId;
                smith = _session.Buildings.Add(new Building { Def = WeaponRules.Smith, X = (int)Math.Floor(g.X), Z = (int)Math.Floor(g.Z), Team = team, Owner = owner, Storage = new List<SlotData>() });
                placed.Add(smith.Id);
            }
            bool forgedOk = false, fire = false;
            if (smith != null)
            {
                var sf = smith.GetFootprint();
                string forged = null;
                void OnForged(Building b, string item)
                {
                    if (b.Id == smith.Id) forged ??= item;
                }
                _authority.WeaponForged += OnForged;
                _authority.ClearEnemies(); // 0.35: wolves left from earlier steps scared the smith away (he flees enemies)
                // 0.45: the smith forges what the stockpile has least of; weapons left by an earlier step ("military") would change his choice.
                foreach (var product in WeaponRules.Products) _authority.Village.Take(team, product.Item, _authority.Village.Count(team, product.Item));
                _authority.InsertInto(smith, "item.wood", 6);
                _authority.InsertInto(smith, "item.stone", 2);
                // Priorities before the new worker: SpawnWorker gives him a job at once (0.43: the smithy is "Handwerk").
                var prio = new Dictionary<string, int>(jobs0 ?? new Dictionary<string, int>()) { ["build"] = JobRules.MaxPriority, ["craft"] = JobRules.MaxPriority };
                _authority.SetJobPriorities(team, prio);
                long smithy = _authority.SpawnWorker(team, sf.CenterX, sf.Z0 - 1.2);
                _world.TeleportPlayer(sf.CenterX + 1, sf.Z1 + 3.5); // in front: the building above the hero on screen
                rig.ZoomTo(16f, 45f);
                rig.SnapToTarget();
                fire = await WaitFor(() => smith.Food?.Working == true, 40);
                await Wait(1.0);
                await Shot(dir, "weapons_smithy");
                await WaitFor(() => forged != null, 40);
                _authority.WeaponForged -= OnForged;
                int spears = GameAuthority.StoredCount(smith, GearRules.Spear) + _session.Village.Count(team, GearRules.Spear);
                forgedOk = forged == GearRules.Spear && spears >= 1;
                string worker = _session.Units.Get(smithy) is { } wu ? Inv($"{wu.Order} #{wu.Target} porter {wu.Porter != 0}") : "gone";
                GD.Print(Inv($"[auto] weapons: Waffenschmiede #{smith.Id}: fire {fire}, forged {forged ?? "-"}, status '{WeaponRules.StatusText(smith)}', spears {spears}, new worker {worker} ok={fire && forgedOk}"));
            }
            else GD.Print($"[auto] weapons: Waffenschmiede no ground ('{_hud.Build.CheckPlacement(smithDef, (int)tf.CenterX - 14, (int)tf.CenterZ + 14, 0, true, 0)}') ok=False");

            // 6) Training a Krieger pays a sword from the stockpile; cancelling gives it back.
            int bx = (int)Math.Floor(tf.CenterX) + 14, bz = (int)Math.Floor(tf.CenterZ) - 14;
            Building barracks = null;
            if (OpenGround(BuildingDatabase.Get(MilitaryRules.Barracks), bx, bz, 3, 80, noUnits: true) is { } bg)
            {
                (bx, bz) = ((int)Math.Floor(bg.X), (int)Math.Floor(bg.Z));
                _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Barracks, bx, bz));
                barracks = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && b.X == bx && b.Z == bz);
            }
            if (barracks != null)
            {
                placed.Add(barracks.Id);
                _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 200));
                _session.Actions.Send(new DebugGrantCommand("item.wood", 100));
                _session.Actions.Send(new DebugGrantCommand("item.stone", 60));
                _session.Actions.Send(new DebugGrantCommand(GearRules.Sword, 1));
                // Room for one more soldier: extra houses out of view (the full tour leaves many workers).
                string howner = Gnomeworks.Core.GameSettings.Current.PlayerId;
                int residents = _session.Units.All.Count(u => u.Team == team);
                for (int i = 0; VillageRules.Capacity(_session.Buildings.All, team) < residents + 3 && i < 60; i++)
                    placed.Add(_session.Buildings.Add(new Building { Def = "building.house", X = (int)tf.CenterX + 70 + (i % 10) * 5, Z = (int)tf.CenterZ + 50 + (i / 10) * 5, Team = team, Owner = howner }).Id);
                var bf = barracks.GetFootprint();
                _world.TeleportPlayer(bf.CenterX, bf.Z1 + 1.5); // the hero must stand at the Kaserne
                rig.SnapToTarget();
                await Wait(0.3);
                int swords0 = _session.Village.Count(team, GearRules.Sword);
                int q0 = barracks.Troops?.Queue.Count ?? 0;
                int n0 = notices.Count;
                _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Warrior, 1));
                bool queued = (barracks.Troops?.Queue.Count ?? 0) == q0 + 1;
                int swords1 = _session.Village.Count(team, GearRules.Sword);
                if (!queued) GD.Print($"[auto] weapons: training refused: {string.Join(" | ", notices.Skip(n0))}");
                UseBuildingNow(barracks);
                await Wait(0.5);
                var tw = TroopWindow.Find(_hud);
                await Shot(dir, "weapons_troops");
                tw?.Close();
                _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Warrior, -1));
                int swords2 = _session.Village.Count(team, GearRules.Sword);
                GD.Print(Inv($"[auto] weapons: Krieger queued {queued}, swords {swords0} -> {swords1} -> {swords2} after cancel ok={queued && swords1 == swords0 - 1 && swords2 == swords0}"));
            }
            else GD.Print($"[auto] weapons: Kaserne no ground ('{_hud.Build.CheckPlacement(BuildingDatabase.Get(MilitaryRules.Barracks), bx, bz, 0, true, 0)}') ok=False");

            // 7) First person in a cave: the hotbar shows the four slots, keys 1–4 select, the item is in the hand.
            await TourWeaponsHotbar(dir);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] weapons: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _authority.EnemyMode = mode0;
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            StationWindow.Find(_hud)?.Close();
            CharacterWindow.Find(_hud)?.Close();
            foreach (long id in placed) _authority.Buildings.Remove(id);
            GiveBack49(inv, bag);
        }
        GD.Print("[auto] weapons: done");
    }

    async Task TourWeaponsHotbar(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var inv = _session.Inventory;
        var bar = _hud.GetNodeOrNull<GearHotbar>("GearHotbar");
        var site = NearestMouth(out double homeX, out double homeZ);
        var hud = CaveHud.Ensure(_hud);
        if (bar == null || site == null || _caveFirstPerson == null)
        {
            GD.Print($"[auto] weapons: hotbar setup (bar {bar != null}, cave {site != null}) ok=False");
            return;
        }
        CloseWindows49();
        bool shownOutside = bar.Shown;
        int id = site.Id;
        bool scriptedBefore = _caveFirstPerson.Scripted;
        _caveFirstPerson.Scripted = true; // 0.34: G renamed NoCapture to Scripted
        try
        {
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 3);
            hud.Press();
            bool inside = await WaitFor(() => site.Contains(p.WorldX, p.WorldZ) && _caveView.HeroCave == id, 5);
            rig.SnapToTarget();
            await Wait(0.5);
            if (!_caveFirstPerson.Active) PressKey(Key.X); // before 0.34 agent G: first person by X
            bool fp = await WaitFor(() => _caveFirstPerson.Active, 3);
            bool shown = await WaitFor(() => bar.Shown, 2);
            PressKey(Key.Key2);
            bool axe = await WaitFor(() => bar.Selected == GearRules.Axe && bar.HandItem == inv.Gear(GearRules.Axe).Item && bar.HandItem != "", 2);
            PressKey(Key.Key3);
            bool pick = await WaitFor(() => bar.Selected == GearRules.Pickaxe && bar.HandItem == inv.Gear(GearRules.Pickaxe).Item, 2);
            PressKey(Key.Key1);
            bool weapon = await WaitFor(() => bar.Selected == GearRules.Weapon && bar.HandItem == inv.Gear(GearRules.Weapon).Item && bar.HandItem != "", 2);
            await Frames(4);
            await Shot(dir, "weapons_hotbar");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var r = bar.GetGlobalRect();
            bool fits = r.Position.X >= 0 && r.End.X <= screen.X && r.End.Y <= screen.Y;
            await Shot(dir, "weapons_hotbar_720p");
            window.Size = oldSize;
            await Wait(0.3);
            GD.Print(Inv($"[auto] weapons: cave first person {fp} (inside {inside}), hotbar shown {shown} (outside {shownOutside}), key 2 axe {axe}, key 3 pickaxe {pick}, key 1 weapon {weapon} in hand '{bar.HandItem}', 1280x720 fits {fits} ok={inside && fp && shown && !shownOutside && axe && pick && weapon && fits}"));
            if (_caveFirstPerson.Active) PressKey(Key.X);
            await Frames(3);
        }
        finally
        {
            if (_world.Generator.Caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await Wait(0.4);
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            await Frames(3);
            _caveFirstPerson.Scripted = scriptedBefore;
            GD.Print(Inv($"[auto] weapons: out of the cave, hotbar hidden ok={!bar.Shown}"));
        }
    }

    /// <summary>
    /// Multiplayer step "weapons" (roles a/walk): research, Waffenwerkbank placed with the hero's material, a sword, a bow
    /// and arrows crafted there and taken out; equip/unequip by command (the gear comes back with the inventory sync);
    /// bow shots at a wolf take arrows; a Krieger pays a sword from the stockpile, cancelling refunds it. All through the server.
    /// </summary>
    async Task MpWeapons()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        const int team = VillageRules.DefaultTeam;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            // Research and the bench.
            var benchDef = BuildingDatabase.Get(WeaponRules.Bench);
            _session.Actions.Send(new DebugTroopsCommand("age", "age.village")); // the bench needs the age Dorf (no-op when reached)
            _session.Actions.Send(new DebugTroopsCommand("unlock", WeaponRules.Tech));
            bool unlocked = await WaitFor(() => !InGame || TechRules.BuildingLock(benchDef, _session.Tech.Of(team)) == null, 10);
            foreach (var c in benchDef.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
            await WaitFor(() => !InGame || benchDef.Cost.All(c => inv.Count(c.Item) >= c.Amount), 10);
            if (!InGame) return;
            var bench = unlocked ? await PlaceWeaponBench(benchDef) : null;
            GD.Print($"[mp] weapons: research unlocked {unlocked}, bench #{bench?.Id} ok={unlocked && bench != null}");
            if (bench == null || !InGame) return;

            // Crafting at the bench (the server moves the ingredients and makes the weapons).
            var sword = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Sword);
            var bow = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Bow);
            var arrows = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Arrows);
            foreach (var r in new[] { sword, bow, arrows, arrows })
                foreach (var c in r.Inputs) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Count));
            await WaitFor(() => !InGame || inv.Count(GearRules.IronBar) >= 2, 10);
            var bc = StationRules.Center(bench, benchDef);
            p.SetMoveTarget(bc.X, bc.Z + 1.8);
            await WaitFor(() => !InGame || StationRules.Distance(_session.Buildings.Get(bench.Id) ?? bench, p.WorldX, p.WorldZ) < 2.8, 10);
            p.ClearTarget();
            _session.Actions.Send(new StationCraftCommand(bench.Id, sword.Id, 1));
            _session.Actions.Send(new StationCraftCommand(bench.Id, bow.Id, 1));
            _session.Actions.Send(new StationCraftCommand(bench.Id, arrows.Id, 2));
            StationState State() => _session.Buildings.Get(bench.Id)?.Crafting;
            bool made = await WaitFor(() => !InGame || StationCraftRules.OutputCount(State(), GearRules.Sword) >= 1 && StationCraftRules.OutputCount(State(), GearRules.Bow) >= 1
                && StationCraftRules.OutputCount(State(), GearRules.Arrows) >= 2 * arrows.Outputs[0].Count, sword.CraftSeconds + bow.CraftSeconds + 2 * arrows.CraftSeconds + 12);
            if (!InGame) return;
            int arrows0 = inv.Count(GearRules.Arrows);
            foreach (var item in new[] { GearRules.Sword, GearRules.Bow, GearRules.Arrows })
                if (State()?.Output?.Find(d => d.Item == item && d.Count > 0) is { } d)
                    _session.Actions.Send(new StationTakeCommand(bench.Id, d.Slot, -1, 0));
            bool taken = await WaitFor(() => !InGame || inv.CountWithGear(GearRules.Sword) >= 1 && inv.CountWithGear(GearRules.Bow) >= 1 && inv.Count(GearRules.Arrows) >= arrows0 + 10, 8);
            GD.Print(Inv($"[mp] weapons: bench #{bench.Id} made {made}, taken {taken}, arrows {arrows0} -> {inv.Count(GearRules.Arrows)}, gear {GearRules.LogText(inv)} ok={made && taken}"));
            if (!InGame) return;

            // Equip and unequip through the server; the gear comes back with the inventory sync.
            int Slot(string item) => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item, -1);
            if (inv.Gear(GearRules.Weapon).Item != GearRules.Sword && Slot(GearRules.Sword) >= 0) _session.Actions.Send(new EquipCommand(Slot(GearRules.Sword)));
            bool swordOn = await WaitFor(() => !InGame || inv.Gear(GearRules.Weapon).Item == GearRules.Sword, 5);
            _session.Actions.Send(new UnequipGearCommand(GearRules.Weapon));
            bool off = await WaitFor(() => !InGame || inv.Gear(GearRules.Weapon).IsEmpty && inv.Count(GearRules.Sword) >= 1, 5);
            int bowSlot = Slot(GearRules.Bow);
            if (bowSlot >= 0) _session.Actions.Send(new EquipCommand(bowSlot));
            bool bowOn = await WaitFor(() => !InGame || inv.Gear(GearRules.Weapon).Item == GearRules.Bow, 5);
            if (!InGame) return;
            GD.Print(Inv($"[mp] weapons: equip sword {swordOn}, unequip {off}, equip bow {bowOn}, gear {GearRules.LogText(inv)} ok={swordOn && off && bowOn}"));

            // Bow shots at a wolf: one arrow each.
            int a0 = inv.Count(GearRules.Arrows);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 8, p.WorldZ, 1));
            Unit wolf = null;
            await WaitFor(() => !InGame || (wolf = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == CombatRules.Wolf)) != null, 10);
            bool fell = false;
            if (wolf != null)
            {
                long wid = wolf.Id;
                double next = 0;
                fell = await WaitFor(() =>
                {
                    if (!InGame || _session.Units.Get(wid) == null) return true;
                    double now = SimMsec() / 1000.0;
                    if (now >= next)
                    {
                        _session.Actions.Send(new HitEnemyCommand(wid));
                        next = now + 0.5;
                    }
                    return false;
                }, 20);
            }
            if (!InGame) return;
            await Wait(0.5);
            int used = a0 - inv.Count(GearRules.Arrows);
            GD.Print(Inv($"[mp] weapons: bow against wolf #{wolf?.Id} fell {fell}, arrows {a0} -> {inv.Count(GearRules.Arrows)} ok={wolf != null && fell && used >= 1 && used <= 6}"));

            // Training pays a sword from the stockpile; cancel refunds it.
            int bx = (int)Math.Floor(p.WorldX) - 10, bz = (int)Math.Floor(p.WorldZ) + 6;
            var bdef = BuildingDatabase.Get(MilitaryRules.Barracks);
            // The server checks the hero's reach to the Kaserne (centre within StationRange + half its size).
            double reach = GameAuthority.StationRange + Math.Max(bdef.SizeX, bdef.SizeZ) * 0.5 - 0.5;
            // 0.43 fix: the debug building (placed without checks) goes beside the hero, on cells no building uses, within
            // that reach: no walk. In the r43a/r43c shard the spot 10 m off lay on the terrace below a cliff, behind a
            // storehouse and walls of earlier steps: the way round took longer than the wait ("Zu weit entfernt").
            int hx = (int)Math.Floor(p.WorldX), hz = (int)Math.Floor(p.WorldZ);
            var others = _session.Buildings.All.Select(o => o.GetFootprint()).ToList();
            (int X, int Z)? near = null;
            for (int r = 1; near == null && r <= 6; r++)
                for (int dz = -r; dz <= r && near == null; dz++)
                for (int dx = -r; dx <= r && near == null; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
                    int cx = hx + dx - bdef.SizeX / 2, cz = hz + dz - bdef.SizeZ / 2;
                    var nf = Footprint.Of(bdef, cx, cz, 0);
                    if (nf.DistanceTo(p.WorldX, p.WorldZ) < 1.0 || Dist(nf.CenterX, nf.CenterZ, p.WorldX, p.WorldZ) > reach - 1.0) continue;
                    if (others.Any(o => o.Overlaps(nf) || o.DistanceTo(nf.CenterX, nf.CenterZ) < Math.Max(bdef.SizeX, bdef.SizeZ) * 0.5 + 1.0)) continue;
                    near = (cx, cz);
                }
            if (near is { } nearCell) (bx, bz) = (nearCell.X, nearCell.Z);
            else if (FreeCell(bdef, bx, bz) is { } cell) (bx, bz) = (cell.X, cell.Z);
            // 0.36: after the cave step the hero stands among cliffs and may find no way to a spot 10 m off; the debug
            // building (placed without checks) goes right beside him, within his reach, so no walk is needed.
            else (bx, bz) = ((int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ) - bdef.SizeZ / 2);
            _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Barracks, bx, bz));
            _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 200));
            _session.Actions.Send(new DebugGrantCommand("item.wood", 100));
            _session.Actions.Send(new DebugGrantCommand("item.stone", 60));
            _session.Actions.Send(new DebugGrantCommand(GearRules.Sword, 2));
            // Room for the Krieger: earlier steps (workers sleep at home, troops, other groups) may fill every house.
            _session.Actions.Send(new DebugTroopsCommand("room", null, bx - 30, bz + 24, 2));
            Building barracks = null;
            await WaitFor(() => !InGame || (barracks = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && b.X == bx && b.Z == bz)) != null
                && _session.Village.Count(team, GearRules.Sword) >= 2, 10);
            if (!InGame) return;
            if (barracks == null)
            {
                GD.Print("[mp] weapons: train Kaserne missing ok=False");
                return;
            }
            var bf = barracks.GetFootprint();
            // Out of reach: walk there (0.36: along a path, a straight line may hit a cliff face). 0.43: to the nearest free
            // point around it, only until he is in reach, the next point when that one takes too long (r43a/r43c: the far
            // side lay behind a cliff and walls, the near side behind a storehouse of earlier steps).
            bool InReach() => StationRules.Distance(_session.Buildings.Get(barracks.Id) ?? barracks, p.WorldX, p.WorldZ) <= reach;
            double ring = Math.Max(bdef.SizeX, bdef.SizeZ) * 0.5 + 1.5;
            var around = Enumerable.Range(0, 8)
                .Select(k => (X: bf.CenterX + Math.Cos(k * Math.PI / 4) * ring, Z: bf.CenterZ + Math.Sin(k * Math.PI / 4) * ring))
                .Where(q => !_session.Buildings.All.Any(o => o.GetFootprint().DistanceTo(q.X, q.Z) < 0.8))
                .OrderBy(q => Dist(q.X, q.Z, p.WorldX, p.WorldZ)).Take(3).ToList();
            foreach (var (tx, tz) in around)
            {
                if (!InGame || InReach()) break;
                p.WalkTo(tx, tz);
                await WaitFor(() => !InGame || InReach(), 15);
            }
            p.ClearTarget();
            await Wait(0.8);
            int n0 = notices.Count;
            int swords0 = _session.Village.Count(team, GearRules.Sword);
            _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Warrior, 1));
            bool paid = await WaitFor(() => !InGame || _session.Village.Count(team, GearRules.Sword) == swords0 - 1 && (_session.Buildings.Get(barracks.Id)?.Troops?.Queue.Count ?? 0) >= 1, 8);
            _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Warrior, -1));
            bool refunded = await WaitFor(() => !InGame || _session.Village.Count(team, GearRules.Sword) == swords0, 8);
            if (!InGame) return;
            GD.Print(Inv($"[mp] weapons: Krieger at #{barracks.Id} paid a sword {paid}, cancel refunded {refunded}, swords {swords0} -> {_session.Village.Count(team, GearRules.Sword)} ok={paid && refunded}{(paid ? "" : $" notices: {string.Join(" | ", notices.Skip(n0))}; hero {StationRules.Distance(barracks, p.WorldX, p.WorldZ):0.0} m from its centre (reach {reach:0.0})")}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] weapons: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
        }
    }
}
