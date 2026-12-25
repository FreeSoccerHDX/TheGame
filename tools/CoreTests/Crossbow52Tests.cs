using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.52: the hero shoots the crossbow: numbers against the bow, spanning, the authority's checks, armour, recipe and research.</summary>
public static class Crossbow52Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Ironclad = "bandit_ironclad";

    public static void Register(Action<string, Action> add)
    {
        add("crossbow 0.52: data – half the pace of the bow, the same damage per second, better against armour, never put on by itself over a sword", Numbers);
        add("crossbow 0.52: spanning – phases, breaking off keeps what is left, the string follows", Spanning);
        add("crossbow 0.52: authority – arrow per shot, pace, range, line of sight, armour, changing the weapon is no faster", Shots);
        add("crossbow 0.52: war between clans – no shot in peace, the bolt goes through a knight's armour", ClanTroops);
        add("crossbow 0.52: Waffenwerkbank only after the research; a stack of an old save loads and equips one; training still pays the store's", Craft);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void LoadData()
    {
        Program.LoadRealData();
        string Text(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));
        RecipeDatabase.LoadFromJson(Text("recipes.json"));
        BuildingDatabase.LoadFromJson(Text("buildings.json"));
        EnemyDatabase.LoadFromJson(Text("enemies.json"));
        TechDatabase.LoadAgesFromJson(Text("ages.json"));
        TechDatabase.LoadTechsFromJson(Text("techs.json"));
    }

    static (GameAuthority A, Sink S, Inventory Inv) World()
    {
        LoadData();
        var s = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, TechGating = _ => true,
        };
        a.AddPlayer(Me, inv, 9.5, -1, null, new CraftQueue());
        a.SetPlayerId(Me, "p1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        return (a, s, inv);
    }

    static void Numbers()
    {
        LoadData();
        var bow = ItemDatabase.Get(GearRules.Bow);
        var x = ItemDatabase.Get(GearRules.Crossbow);
        Assert.True(GearRules.IsRanged(x) && GearRules.Reloads(x) && !GearRules.Reloads(bow) && GearRules.SlotFor(x) == GearRules.Weapon, "a weapon of the hero that is spanned");
        Assert.True(x.AttackSeconds >= 2 * bow.AttackSeconds && x.Damage >= 2 * bow.Damage, "slower and harder");
        float Dps(ItemDef d, float armour) => MilitaryRules.DamageTaken(d.Damage, Math.Max(0, armour - d.ArmourPierce)) / d.AttackSeconds;
        float free = Dps(x, 0) / Dps(bow, 0), armoured = Dps(x, 5) / Dps(bow, 5);
        Assert.True(free is >= 0.98f and <= 1.15f, $"about the bow's damage per second ({free:0.00})");
        Assert.True(armoured is >= 1.3f and <= 2f, $"better against armour 5 ({armoured:0.00})");
        Assert.Equal(bow.Reach, x.Reach, "same range");
        Assert.Equal(MilitaryRules.Get("troop.crossbow").ArmourPierce, x.ArmourPierce, "pierces like the soldier's");
        // A crossbow carried for the Schießstand does not replace a weapon.
        var inv = new Inventory(8);
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Sword, 1));
        inv.Add(GearRules.Crossbow, 2);
        inv.AutoEquip();
        Assert.Equal(GearRules.Sword, inv.Gear(GearRules.Weapon).Item, "the sword stays");
        Assert.Equal(2, inv.Count(GearRules.Crossbow), "both crossbows stay in the bag");
    }

    static void Spanning()
    {
        foreach (float share in new[] { 0f, 0.1f, 0.35f, 0.5f, 0.77f, 1f })
            Assert.True(Math.Abs(CrossbowRules.Share(CrossbowRules.PhaseAt(share)) - share) < 1e-3f, $"share {share} comes back");
        Assert.Equal(CrossbowRules.AimPhase, CrossbowRules.PhaseAt(0), "a spanned one aims at once");
        Assert.True(CrossbowRules.PhaseAt(0) < CrossbowRules.ShotPhase, "and has not shot yet");
        // One cycle after the shot: share, string and bolt only go one way.
        float left = 1.01f, drawn = 0f;
        bool bolt = false;
        for (float p = CrossbowRules.ShotPhase; p < 1.54f; p += 0.01f)
        {
            float phase = p >= 1f ? p - 1f : p;
            Assert.True(CrossbowRules.Share(phase) <= left + 1e-4f && CrossbowRules.Drawn(phase) >= drawn - 1e-4f && (CrossbowRules.HasBolt(phase) || !bolt), $"steady at {p:0.00}");
            (left, drawn, bolt) = (CrossbowRules.Share(phase), CrossbowRules.Drawn(phase), CrossbowRules.HasBolt(phase));
        }
        Assert.True(left == 0f && drawn == 1f && bolt, "ready at the end");
        Assert.True(CrossbowRules.Lowered(0.45f) == 0f && CrossbowRules.Lowered(0.9f) == 1f && CrossbowRules.Lowered(0.5501f) == 0f, "aims at the shoulder, spans lowered");
    }

    static void Shots()
    {
        var (a, s, inv) = World();
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Crossbow, 1));
        inv.SetGear(GearRules.Axe, new ItemStack("item.stone_axe", 1));
        Assert.Equal(GearRules.Axe, CombatRules.HeroWeapon(inv).Slot, "without arrows he takes the axe");
        inv.Add(GearRules.Arrows, 10);
        var w = CombatRules.HeroWeapon(inv);
        Assert.True(w.Item == GearRules.Crossbow && w.Tool == GearRules.CrossbowClass && w.Pierce == 4, "the crossbow with arrows");
        var foe = a.Units.Get(a.SpawnEnemy(Ironclad, 17.5, -1, 17.5, -1));
        void Hold()
        {
            (foe.X, foe.Z) = (17.5, -1);
            a.VitalsOf(Me)?.Set(100, 100, 100);
        }
        void Shoot() => a.Handle(Me, new HitEnemyCommand(foe.Id));
        void Fly()
        {
            for (int i = 0; i < 20; i++)
            {
                Hold();
                a.Tick(0.05);
            }
        }
        Shoot();
        Shoot();
        Assert.Equal(9, inv.Count(GearRules.Arrows), "one arrow, the second shot came too fast");
        Assert.True(s.Events.OfType<TroopArrowEvent>().Single() is { Bolt: true, Unit: 0 }, "everybody sees a bolt");
        Fly();
        float armour = EnemyDatabase.Get(Ironclad).Armour;
        Assert.True(armour > 4 && Math.Abs(foe.Damage - (28 - (armour - 4))) < 1e-3, $"armour {armour} counts {armour - 4}: {foe.Damage}");
        Assert.Equal(1, inv.Gear(GearRules.Weapon).Wear, "it wears");
        // Changing to the bow and back does not span it.
        a.Changes.Now = 101.5;
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1));
        Hold();
        Shoot();
        Assert.Equal(8, inv.Count(GearRules.Arrows), "the bow may shoot");
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Crossbow, 1));
        a.Changes.Now = 102.1;
        Hold();
        Shoot();
        Assert.Equal(8, inv.Count(GearRules.Arrows), "2.1 s after its shot: not spanned");
        a.Changes.Now = 103.1;
        Hold();
        Shoot();
        Assert.Equal(7, inv.Count(GearRules.Arrows), "after its cycle it shoots");
        // Out of range, behind a wall of rock.
        a.Changes.Now = 110;
        (foe.X, foe.Z) = (30, -1);
        Shoot();
        Assert.Equal(7, inv.Count(GearRules.Arrows), "20 m: too far");
    }

    /// <summary>War between clans: a bolt goes through the armour of a knight as it does with bandits, an arrow does not.</summary>
    static void ClanTroops()
    {
        float Lost(string weapon)
        {
            var (a, _, inv) = World();
            const int other = Me + 1;
            a.AddPlayer(other, new Inventory(24), 120, 120);
            a.SetPlayerId(other, "p2");
            a.Handle(other, new DiplomacyCommand("found", Name: "Kampfbund"));
            int t2 = a.TeamOf(other);
            var knight = a.SpawnSoldier(t2, "troop.knight", 17.5, -1);
            inv.SetGear(GearRules.Weapon, new ItemStack(weapon, 1));
            inv.Add(GearRules.Arrows, 5);
            a.PvpEnabled = true;
            a.Handle(Me, new HitEnemyCommand(knight.Id));
            Assert.Equal(5, inv.Count(GearRules.Arrows), "no war: no shot");
            a.Handle(other, new DiplomacyCommand("war", Team));
            Assert.Equal(DiplomacyStance.War, a.StanceOf(Team, t2), "war");
            a.Handle(Me, new HitEnemyCommand(knight.Id));
            Assert.Equal(4, inv.Count(GearRules.Arrows), "war: one arrow");
            for (int i = 0; i < 40 && knight.Damage <= 0; i++)
            {
                (knight.X, knight.Z) = (17.5, -1);
                a.Tick(0.05);
            }
            return knight.Damage;
        }
        float bow = Lost(GearRules.Bow), bolt = Lost(GearRules.Crossbow);
        Assert.True(Math.Abs(bow - 9) < 1e-3 && Math.Abs(bolt - 28) < 1e-3, $"knight with armour 4: bow {bow}, crossbow {bolt}");
    }

    static void Craft()
    {
        var (a, _, inv) = World();
        a.Tech.Team(Team).Researched.Add(MilitaryRules.TechArcher);
        var bench = a.Buildings.Add(new Building { Def = WeaponRules.Bench, X = 11, Z = -2, Owner = "p1", Team = Team });
        var recipe = RecipeDatabase.All.Single(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Crossbow);
        foreach (var c in recipe.Inputs) inv.Add(c.Item, c.Count);
        a.Handle(Me, new StationCraftCommand(bench.Id, recipe.Id, 1));
        Assert.True((bench.Crafting?.Orders.Count ?? 0) == 0, "not before the research");
        a.Tech.Team(Team).Researched.Add(MilitaryRules.TechCrossbow);
        a.Handle(Me, new StationCraftCommand(bench.Id, recipe.Id, 1));
        for (double t = 0; t < recipe.CraftSeconds + 1; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
        }
        Assert.Equal(1, StationCraftRules.OutputCount(bench.Crafting, GearRules.Crossbow), "made");
        a.Handle(Me, new StationTakeCommand(bench.Id, bench.Crafting.Output.First(d => d.Item == GearRules.Crossbow).Slot, -1, 0));
        Assert.Equal(GearRules.Crossbow, inv.Gear(GearRules.Weapon).Item, "into the empty weapon slot");

        // 0.51 stacked five in one slot.
        var old = new Inventory(8);
        old.LoadData(new[] { new SlotData { Slot = 2, Item = GearRules.Crossbow, Count = 5 } });
        Assert.Equal(5, old.Count(GearRules.Crossbow), "the old stack stays");
        Assert.True(old.EquipFromSlot(2, out int slot, out _) && slot == GearRules.Weapon, "one of it goes into the hand");
        Assert.True(old.Gear(GearRules.Weapon).Count == 1 && old.Count(GearRules.Crossbow) == 4, $"four stay ({old.Count(GearRules.Crossbow)})");

        // Training pays a crossbow of the store, not the one in his hand.
        var range = a.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = 6, Z = 4, Team = Team });
        a.Buildings.Add(new Building { Def = "building.house", X = -20, Z = 0, Team = Team });
        foreach (string item in new[] { VillageRules.Food, "item.wood", "item.stone", "item.iron_bar", "item.gold", "item.planks" }) a.Village.Add(Team, item, 300);
        a.Village.Add(Team, GearRules.Crossbow, 1);
        a.Tech.Team(Team).Age = "age.iron";
        a.Handle(Me, new TrainTroopsCommand(range.Id, "troop.crossbow", 1));
        Assert.Equal(0, a.Village.Count(Team, GearRules.Crossbow), "the store's crossbow is paid");
        Assert.Equal(GearRules.Crossbow, inv.Gear(GearRules.Weapon).Item, "his own stays in his hand");
    }
}
