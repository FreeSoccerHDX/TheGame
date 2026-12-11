using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.33 military (roadmap stage 54): Stall and Reiter, Rammbock, research unlocks per troop kind (old saves keep
/// what they could train), organised enemy troops (warbands: size, camp raids, going home, rams at walls), saves.</summary>
public static class SiegeTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Food = VillageRules.Food;

    public static void Register(Action<string, Action> add)
    {
        add("military 0.33: Stall, Reiter and Rammbock data; every kind but the Krieger needs its research (0.37: in the Kriegsakademie)", Unlocks);
        add("military 0.33: research at the Kaserne unlocks the Speerträger; a locked kind is refused with a notice", UnlockByResearch);
        add("military 0.33: old saves keep what they could train (Kaserne, Schießstand), new worlds do not; tech.json round trip", OldSaves);
        add("military 0.33: combat values: Reiter charge ×2, spears ×2 against Reiter, rams: arrows ×0.35, blades ×1.5", CombatValues);
        add("military 0.33: a Reiter charges a bandit (the first blow after the run hits double)", RiderCharge);
        add("military 0.33: the Rammbock beats only buildings of a clan at war with PvP on, never units", PlayerRam);
        add("military 0.33: warband size grows with age and population, rams only against walls from the Dorf age", WarbandScaling);
        add("military 0.33: a bandit camp's raid sends a warband to a Dorf colony (not to a Siedlung); it raids, shoots, goes home", CampWarband);
        add("military 0.33: a warband's ram breaks the palisade; members survive saving (sync = capture) and loading", WarbandRamAndSave);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId || x.To == 0).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
        public IEnumerable<string> Notices => Events.Select(x => x.Event).OfType<NoticeEvent>().Select(n => n.Text);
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
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public Building Tc, Barracks;
        public readonly List<string> Log = new();
    }

    /// <summary>A new 0.33 world: town centre (4×4) at (0, 0), Kaserne at (8, 0), the hero at the Kaserne; age <paramref name="age"/>.</summary>
    static World Setup(string age = "age.village")
    {
        LoadData();
        var w = new World { S = new Sink() };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        w.A.AddPlayer(Me, new Inventory(24), 9.5, -1);
        w.A.SetPlayerId(Me, "p1");
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.Barracks = w.A.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 8, Z = 0, Team = Team });
        w.A.AllowDebugCommands = true;
        if (age != null) w.A.Tech.Team(Team).Age = age;
        w.A.Village.Add(Team, Food, 400);
        w.A.Village.Add(Team, Wood, 200);
        w.A.Village.Add(Team, Stone, 150);
        foreach (var weapon in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow }) w.A.Village.Add(Team, weapon, 10); // 0.34: training costs a weapon
        w.A.MilitaryChanged += w.Log.Add;
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.A.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---------------------------------------------------------------- tests

    static void Unlocks()
    {
        LoadData();
        var stable = BuildingDatabase.Get(MilitaryRules.Stable);
        Assert.True(stable != null && stable.Name == "Stall" && stable.Age == "age.craft" && stable.Health > 0 && stable.Cost.Count > 0, "Stall: Handwerk age, costs, health");
        Assert.True(MilitaryRules.TrainsTroops(stable) && !TechRules.IsResearchBuilding(MilitaryRules.Stable), "the Stall trains (0.37: Reiterei in the Kriegsakademie)");
        Assert.Equal("troop.cavalry", string.Join(",", MilitaryRules.TrainedAt(MilitaryRules.Stable).Select(k => k.Id)), "Stall: Reiter");
        var expect = new Dictionary<string, (string Tech, string Building)>
        {
            [MilitaryRules.Spearman] = (MilitaryRules.TechSpearman, MilitaryRules.Barracks),
            [MilitaryRules.Archer] = (MilitaryRules.TechArcher, MilitaryRules.ArcheryRange),
            [MilitaryRules.Cavalry] = (MilitaryRules.TechCavalry, MilitaryRules.Stable),
            [MilitaryRules.Ram] = (MilitaryRules.TechRam, MilitaryRules.Barracks),
        };
        Assert.True(MilitaryRules.Get(MilitaryRules.Warrior).Tech == null, "the Krieger needs no research");
        foreach (var (kind, (tech, building)) in expect)
        {
            var def = MilitaryRules.Get(kind);
            Assert.Equal(tech, def.Tech, $"{kind}: its tech");
            Assert.Equal(WarAcademyRules.WarAcademy, TechRules.BuildingOf(tech), $"{tech}: researched in the Kriegsakademie (0.37), {kind} trained at {building}");
            Assert.Equal(def.Building, building, $"{kind}: trained at {building}");
            Assert.True(TechDatabase.Get(tech).Unlocks.Contains(kind), $"{tech}: lists {kind} in unlocks");
            string locked = MilitaryRules.TroopLock(def, new TechTeamData());
            Assert.True(locked != null && locked.StartsWith("Benötigt: Forschung ") && locked.Contains(TechDatabase.Get(tech).Name), $"{kind}: '{locked}'");
            Assert.True(MilitaryRules.TroopLock(def, new TechTeamData { Researched = { tech } }) == null, $"{kind}: free after {tech}");
        }
        Assert.True(MilitaryRules.TroopLock(MilitaryRules.Get(MilitaryRules.Warrior), new TechTeamData()) == null, "Krieger always");
        Assert.True(TechDatabase.AgeIndex(TechDatabase.Get(MilitaryRules.TechCavalry).Age) > TechDatabase.AgeIndex(BuildingDatabase.Get(MilitaryRules.Barracks).Age), "Reiterei comes after the Kaserne age");
        var rider = MilitaryRules.Get(MilitaryRules.Cavalry);
        var ram = MilitaryRules.Get(MilitaryRules.Ram);
        Assert.True(rider.Mounted && rider.ChargeBonus > 1f && rider.Speed > MilitaryRules.Get(MilitaryRules.Warrior).Speed && rider.Upkeep > 1, "Reiter: mounted, charge, fast, eats more");
        Assert.True(ram.Siege && ram.BuildingDamage > 0 && ram.Damage == 0 && ram.Speed < 1f && ram.Health > rider.Health, "Rammbock: siege, building damage only, slow, sturdy");
        Assert.True(MilitaryRules.StatsText(rider).Contains("Anritt") && MilitaryRules.StatsText(ram).Contains("Gebäuden"), "stats texts");
    }

    static void UnlockByResearch()
    {
        var w = Setup();
        var a = w.A;
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, 1));
        Assert.True((w.Barracks.Troops?.Queue?.Count ?? 0) == 0, "Speerträger locked in a new world");
        Assert.True(w.S.LastNoticeTo(Me)?.StartsWith("Benötigt: Forschung") == true, $"notice '{w.S.LastNoticeTo(Me)}'");
        Assert.True(w.Log.Any(l => l.Contains("refused train troop.spearman") && l.Contains("(locked)")), "server log");
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 1));
        Assert.Equal(1, w.Barracks.Troops?.Queue?.Count ?? 0, "the Krieger trains at once");
        var academy = a.Buildings.Add(new Building { Def = WarAcademyRules.WarAcademy, X = w.Barracks.X + 8, Z = w.Barracks.Z, Team = Team }); // 0.37
        a.Handle(Me, new ResearchCommand(MilitaryRules.TechSpearman, academy.Id));
        Assert.True(a.Tech.Of(Team).Queue.Any(j => j.Id == MilitaryRules.TechSpearman), "research queued at the Kriegsakademie");
        Run(w, TechDatabase.Get(MilitaryRules.TechSpearman).Seconds + 30, () => a.Tech.Of(Team).Has(MilitaryRules.TechSpearman));
        Assert.True(a.Tech.Of(Team).Has(MilitaryRules.TechSpearman), "researched");
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, 1));
        Assert.True(w.Barracks.Troops.Queue.Contains(MilitaryRules.Spearman), "Speerträger trains after the research");
        // Researching in the wrong building is refused (0.31 rule): Reiterei only in the Stall.
        a.Tech.Team(Team).Age = "age.craft";
        a.Handle(Me, new ResearchCommand(MilitaryRules.TechCavalry, w.Barracks.Id));
        Assert.False(a.Tech.Of(Team).Queue.Any(j => j.Id == MilitaryRules.TechCavalry), "Reiterei not at the Kaserne");
    }

    static void OldSaves()
    {
        LoadData();
        Assert.Equal(MilitaryRules.TechSpearman, string.Join(",", WarbandRules.OldSaveGrants(true, false, null)), "Kaserne: Speerträger");
        Assert.Equal(MilitaryRules.TechArcher, string.Join(",", WarbandRules.OldSaveGrants(false, true, null)), "Schießstand: Bogenschützen");
        Assert.Equal($"{MilitaryRules.TechSpearman},{MilitaryRules.TechArcher}", string.Join(",", WarbandRules.OldSaveGrants(false, false, new[] { MilitaryRules.Archer, MilitaryRules.Spearman })), "soldiers of a kind");
        Assert.Equal(0, WarbandRules.OldSaveGrants(false, false, new[] { MilitaryRules.Warrior }).Count, "Krieger need nothing");
        // A 0.30–0.32 tech.json (no "troopRules"): the Kaserne owner keeps the Speerträger, the Schießstand owner the archers.
        string dir = Program.NewTempFolder("troop_rules_old");
        File.WriteAllText(Path.Combine(dir, TechStore.FileName), "{\"version\":1,\"teams\":[{\"team\":1,\"age\":\"age.village\",\"researched\":[\"tech.fletching\"],\"queue\":[]}]}");
        var store = new TechStore();
        store.Load(dir);
        Assert.True(store.OldTroopRules && store.Of(1).Has("tech.fletching"), "old file: old rules");
        var w = Setup(age: null);
        w.A.Tech = store;
        var range = w.A.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = 0, Z = 8, Team = Team });
        w.A.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 30, Z = 0, Team = 3 }); // a clan with a Kaserne and no research yet
        Run(w, 2.2);
        Assert.False(store.OldTroopRules, "migrated once");
        Assert.True(store.Of(1).Has(MilitaryRules.TechSpearman) && store.Of(1).Has(MilitaryRules.TechArcher) && store.Of(1).Has("tech.fletching"), "team 1 keeps Speerträger and Bogenschützen");
        Assert.True(!store.Of(1).Has(MilitaryRules.TechCavalry) && !store.Of(1).Has(MilitaryRules.TechRam), "Reiter and Rammbock stay locked");
        Assert.True(store.Of(3).Has(MilitaryRules.TechSpearman) && !store.Of(3).Has(MilitaryRules.TechArcher), "the clan keeps its Speerträger");
        Assert.True(w.Log.Any(l => l.StartsWith("team 1 troop unlocks from an older save")), "logged");
        Assert.True(w.S.Events.Any(e => e.Event is TechEvent te && te.Team.Team == 1 && te.Team.Has(MilitaryRules.TechSpearman)), "sent to the clients");
        w.A.UpdatePosition(Me, 2, 7, false); // at the Schießstand
        w.A.Handle(Me, new TrainTroopsCommand(range.Id, MilitaryRules.Archer, 1));
        Assert.Equal(1, range.Troops?.Queue?.Count ?? 0, "archers train as before");
        // Saved with the marker: sync and capture write the same bytes; loading keeps the new rules.
        string sa = Program.NewTempFolder("troop_rules_sync"), sb = Program.NewTempFolder("troop_rules_capture");
        store.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(store.CaptureSave(sb));
        Assert.True(SaveWriter.Run(batch).Ok, "capture written");
        Assert.True(File.ReadAllBytes(Path.Combine(sa, TechStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, TechStore.FileName))), "tech.json: same bytes");
        Assert.True(File.ReadAllText(Path.Combine(sa, TechStore.FileName)).Contains("\"troopRules\": 1"), "marker saved");
        var back = new TechStore();
        back.Load(sa);
        Assert.True(!back.OldTroopRules && back.Of(1).Has(MilitaryRules.TechSpearman), "loaded: new rules, grants kept");
        // A new world (new store) follows the rules at once: a Kaserne gives no free Speerträger.
        var n = Setup();
        Run(n, 2.2);
        Assert.False(n.A.Tech.Of(Team).Has(MilitaryRules.TechSpearman), "new world: no free unlock");
        // A world folder without tech.json is older (nothing researched yet).
        var none = new TechStore();
        none.Load(Program.NewTempFolder("troop_rules_none"));
        Assert.True(none.OldTroopRules && !new TechStore().OldTroopRules, "missing file = old world, new store = new rules");
    }

    static void CombatValues()
    {
        LoadData();
        var spear = new Unit { Kind = MilitaryRules.Spearman, Team = Team };
        var rider = new Unit { Kind = MilitaryRules.Cavalry, Team = 2 };
        var warrior = new Unit { Kind = MilitaryRules.Warrior, Team = 2 };
        float vsRider = MilitaryRules.Blow(spear, rider, 1, false), vsWarrior = MilitaryRules.Blow(spear, warrior, 1, false);
        Assert.True(Math.Abs(vsRider - 2 * vsWarrior) < 1e-4, $"spears ×2 against Reiter ({vsRider} vs {vsWarrior})");
        Assert.True(Math.Abs(MilitaryRules.Blow(warrior, rider, 1, false) - MilitaryRules.Blow(warrior, spear, 1, false)) < 1e-4, "swords: no bonus against Reiter");
        var cav = MilitaryRules.Get(MilitaryRules.Cavalry);
        Assert.Equal(20f, MilitaryRules.Charge(cav, 10f, MilitaryRules.ChargeDistance + 1), "charge after a run: ×2");
        Assert.Equal(10f, MilitaryRules.Charge(cav, 10f, MilitaryRules.ChargeDistance - 1), "no run: normal blow");
        Assert.Equal(10f, MilitaryRules.Charge(MilitaryRules.Get(MilitaryRules.Warrior), 10f, 50), "only Reiter charge");
        var ram = new Unit { Kind = MilitaryRules.Ram, Team = Team };
        var banditRam = new Unit { Kind = WarbandRules.BanditRam, Team = -1 };
        Assert.Equal(3.5f, MilitaryRules.SiegeTaken(ram, 10f, true), "arrows glance off a ram");
        Assert.Equal(15f, MilitaryRules.SiegeTaken(ram, 10f, false), "blades cut it");
        Assert.Equal(15f, MilitaryRules.SiegeTaken(banditRam, 10f, false), "the bandits' ram too");
        Assert.Equal(10f, MilitaryRules.SiegeTaken(warrior, 10f, true), "other units unchanged");
        Assert.True(MilitaryRules.IsSiege(banditRam) && MilitaryRules.IsMounted(rider) && !MilitaryRules.IsMounted(spear), "kind checks");
        Assert.True(CombatRules.IsHostile(banditRam) && CombatRules.IsBanditKind(WarbandRules.BanditArcher) && !CombatRules.IsBanditKind("wolf"), "bandit kinds are hostile");
        var ek = EnemyDatabase.Get(WarbandRules.BanditArcher);
        Assert.True(ek.Range > 5 && ek.Damage > 0, "the bandit archer shoots from afar");
        var er = EnemyDatabase.Get(WarbandRules.BanditRam);
        Assert.True(er.Siege && er.BuildingDamage > 0 && er.Damage == 0, "the bandit ram hits buildings only");
        Assert.True(MilitaryRules.KillXp(banditRam) > MilitaryRules.KillXp(new Unit { Kind = CombatRules.Bandit, Team = -1 }) - 1, "experience for warband kills");
    }

    static void RiderCharge()
    {
        var w = Setup();
        var a = w.A;
        a.Handle(Me, new DebugTroopsCommand("spawn", MilitaryRules.Cavalry, 20, 20, 1));
        var rider = a.Units.All.Single(u => u.Kind == MilitaryRules.Cavalry);
        a.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Bandit, 20, 34, 1));
        var bandit = a.Units.All.Single(u => u.Kind == CombatRules.Bandit);
        float hp0 = CombatRules.Fraction(bandit);
        a.Handle(Me, new UnitOrderCommand(new List<long> { rider.Id }, UnitOrder.Attack, bandit.X, bandit.Z, null, bandit.Id));
        Run(w, 20, () => a.TroopCharges > 0);
        Assert.True(a.TroopCharges > 0, "the first blow after the run is a charge");
        Run(w, 1.0); // 0.33: the damage lands at the blow's hit, one wind-up after the charge starts (GameAuthority.Blows.cs)
        var b = a.Units.Get(bandit.Id);
        Assert.True(b == null || CombatRules.Fraction(b) < hp0, "the bandit was hit");
        int charges = a.TroopCharges;
        Run(w, 3);
        Assert.True(a.TroopCharges == charges || a.Units.Get(bandit.Id) == null, "the next blows in melee are normal ones");
    }

    static void PlayerRam()
    {
        var w = Setup();
        var a = w.A;
        a.Handle(Me, new DebugTroopsCommand("spawn", MilitaryRules.Ram, 30, 0, 1));
        var ram = a.Units.All.Single(u => u.Kind == MilitaryRules.Ram);
        var foe = a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 30, Z = 6, Team = 5 });
        var ff = foe.GetFootprint();
        var order = new UnitOrderCommand(new List<long> { ram.Id }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, foe.Id);
        a.Handle(Me, order);
        Assert.True(ram.Order != UnitOrder.Build && w.S.LastNoticeTo(Me) == DiplomacyRules.TextPvpOff, $"PvP off: refused ('{w.S.LastNoticeTo(Me)}')");
        a.PvpEnabled = true;
        a.Handle(Me, order);
        Assert.True(ram.Order != UnitOrder.Build && w.S.LastNoticeTo(Me) == DiplomacyRules.TextNotAtWar, "no war: refused");
        a.Teams.Relation(Team, 5).Stance = DiplomacyStance.War;
        a.Handle(Me, order);
        Assert.True(ram.Order == UnitOrder.Build && ram.Target == foe.Id, "war and PvP: the ram attacks the palisade");
        Assert.True(w.Log.Any(l => l.Contains("siege 1 rams on #" + foe.Id)), "logged");
        Run(w, 30, () => a.RamBlows >= 2);
        Assert.True(a.RamBlows >= 2 && foe.Damage >= 2 * MilitaryRules.Get(MilitaryRules.Ram).BuildingDamage - 1, $"blows land ({a.RamBlows}, damage {foe.Damage})");
        Assert.True(w.Log.Any(l => l.StartsWith($"ram #{ram.Id} hit #{foe.Id}")), "blows logged");
        // Own buildings are never a target; units neither.
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram.Id }, UnitOrder.Build, 9, 1, null, w.Barracks.Id));
        Assert.False(ram.Order == UnitOrder.Build && ram.Target == w.Barracks.Id, "not the own Kaserne");
        a.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Bandit, ram.X + 2, ram.Z, 1));
        var bandit = a.Units.All.First(u => u.Kind == CombatRules.Bandit);
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram.Id }, UnitOrder.Attack, bandit.X, bandit.Z, null, bandit.Id));
        Run(w, 4);
        var bb = a.Units.Get(bandit.Id);
        Assert.True(bb != null && CombatRules.Fraction(bb) >= 0.999f, "the ram strikes no units");
        Assert.True(ram.Order != UnitOrder.Attack, "an attack order on a unit makes the ram idle");
    }

    static void WarbandScaling()
    {
        LoadData();
        var settlement = WarbandRules.Plan(0, 3, EnemyMode.Normal, walled: true);
        Assert.Equal(new WarbandPlan(2, 0, 0), settlement, "Siedlung: two warriors, no archers, no ram");
        var village = WarbandRules.Plan(1, 10, EnemyMode.Normal, walled: true);
        Assert.Equal(new WarbandPlan(3, 2, 1), village, "Dorf, 10 inhabitants, walls: 3 warriors, 2 archers, a ram");
        Assert.Equal(0, WarbandRules.Plan(1, 10, EnemyMode.Normal, walled: false).Rams, "no ram without walls");
        var big = WarbandRules.Plan(3, 40, EnemyMode.Normal, walled: true);
        Assert.Equal(new WarbandPlan(7, 4, 2), big, "4th age, 40 inhabitants: 7 warriors, 4 archers, 2 rams");
        var strong = WarbandRules.Plan(1, 10, EnemyMode.Strong, walled: true);
        Assert.Equal(village.Warriors + 1, strong.Warriors, "Stark: one warrior more");
        Assert.Equal(village.Archers + 1, strong.Archers, "Stark: one archer more");
        Assert.True(WarbandRules.Plan(6, 500, EnemyMode.Strong, walled: true).Total <= WarbandRules.MaxSize, "capped");
        Assert.Equal(6, WarbandRules.Plan(0, 0, EnemyMode.Normal, false, atLeast: 6).Warriors, "a faction's raid size is filled with warriors");
        int last = 0;
        for (int age = 0; age <= 4; age++)
        for (int pop = 0; pop <= 60; pop += 10)
        {
            int total = WarbandRules.Plan(age, pop, EnemyMode.Normal, true).Total;
            Assert.True(total >= 2, "at least two");
            if (pop == 0) last = 0;
            Assert.True(total >= last, $"grows with the population (age {age}, {pop})");
            last = total;
        }
        Assert.False(WarbandRules.CampSends(0, 5), "a small Siedlung gets the old camp raid");
        Assert.True(WarbandRules.CampSends(1, 0) && WarbandRules.CampSends(0, WarbandRules.MinPopulation), "Dorf age or 12 inhabitants: warbands");
        Assert.Equal("3 Banditenkrieger, 2 Banditenschützen und 1 Rammbock", WarbandRules.Text(village), "German text");
        Assert.Equal($"{WarbandRules.BanditWarrior},{WarbandRules.BanditArcher},{WarbandRules.BanditRam}", string.Join(",", new WarbandPlan(1, 1, 1).Kinds()), "kinds, rams last");
    }

    static void CampWarband()
    {
        // A Siedlung (first age, three workers): the camp raids alone, as before 0.33.
        var small = Setup(age: null);
        for (int i = 0; i < 3; i++) small.A.SpawnWorker(Team, -4, -4 - i);
        small.A.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Bandit, 90, 0, 2));
        small.A.Handle(Me, new DebugTroopsCommand("camp-raid", X: 90, Z: 0));
        Run(small, 2.5);
        Assert.Equal(0, small.A.Units.All.Count(WarbandRules.IsMember), "no warband against a small Siedlung");

        var w = Setup();
        var a = w.A;
        for (int i = 0; i < 6; i++) a.SpawnWorker(Team, -4, -4 - i);
        var sent = new List<(int Team, WarbandPlan Plan, string Source)>();
        a.WarbandSent += (t, p, s) => sent.Add((t, p, s));
        a.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Bandit, 90, 0, 2));
        a.Handle(Me, new DebugTroopsCommand("camp-raid", X: 90, Z: 0));
        Run(w, 2.5, () => sent.Count > 0);
        Assert.Equal(1, sent.Count, "the camp's raid sends one warband");
        Assert.True(sent[0].Team == Team && sent[0].Source == "camp", "against team 1, from the camp");
        var members = a.Units.All.Where(WarbandRules.IsMember).ToList();
        Assert.Equal(sent[0].Plan.Total, members.Count, "all members came");
        Assert.Equal(WarbandRules.Plan(1, a.WorkerCount(Team), EnemyMode.Normal, false), sent[0].Plan, "size by the rules (Dorf, population, no walls)");
        Assert.True(members.Any(u => u.Kind == WarbandRules.BanditArcher) && members.All(u => u.Kind != WarbandRules.BanditRam), "archers, no ram without walls");
        Assert.True(w.S.Notices.Any(n => n == WarbandRules.TextCampWarband(sent[0].Plan)), "German warning");
        var tf = w.Tc.GetFootprint();
        Assert.True(members.All(u => tf.DistanceTo(u.X, u.Z) <= WarbandRules.SpawnDistance + 6 && u.X > 20), "on the camp's side near the village");
        // A second scan during the same raid sends no second warband.
        Run(w, 2.5);
        Assert.Equal(1, sent.Count, "one per raid");
        // They raid at once: towards the village; archers shoot at the workers and the hero.
        double d0 = members.Average(u => tf.DistanceTo(u.X, u.Z));
        Run(w, 25, () => a.EnemyArrows > 0);
        double d1 = members.Where(u => a.Units.Get(u.Id) != null).Average(u => tf.DistanceTo(u.X, u.Z));
        Assert.True(d1 < d0, $"walk to the village ({d0:0} -> {d1:0} m)");
        Assert.True(a.EnemyArrows > 0, "the bandit archer shoots");
        Assert.True(w.S.Events.Any(e => e.Event is TroopArrowEvent ae && members.Any(m => m.Id == ae.Unit)), "arrow event to the players near");
        // After the raid time they walk home and vanish there.
        foreach (var u in a.Units.All.Where(WarbandRules.IsMember)) u.Source -= (long)WarbandRules.RaidSeconds;
        Run(w, 240, () => !a.Units.All.Any(WarbandRules.IsMember));
        Assert.False(a.Units.All.Any(WarbandRules.IsMember), "the warband went home");
        Assert.True(w.Log.Any(l => l.StartsWith("warband:") && l.Contains("went home")), "logged");
    }

    static void WarbandRamAndSave()
    {
        var w = Setup();
        var a = w.A;
        var walls = new List<Building>();
        for (int i = 0; i < 3; i++) walls.Add(a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 14, Z = -2 + i * 2, Team = Team }));
        a.Handle(Me, new DebugTroopsCommand("warband", X: 40, Z: 0, Building: 1));
        var ram = a.Units.All.Single(u => u.Kind == WarbandRules.BanditRam);
        Assert.True(WarbandRules.IsMember(ram) && Dist(ram.X, ram.Z, 40, 0) < 8, "a warband ram 40 m out");
        Run(w, 90, () => a.RamBlows > 0);
        Assert.True(a.RamBlows > 0, "the ram reaches the palisade and strikes");
        Run(w, 3.5);
        Assert.True(walls.Any(b => a.Buildings.Get(b.Id) == null || b.Damage >= EnemyDatabase.Get(WarbandRules.BanditRam).BuildingDamage - 1), "a palisade takes the ram's damage");
        Assert.True(w.S.Events.Any(e => e.Event is UnitStrikeEvent se && se.Unit == ram.Id), "the blow is wound up (UnitStrikeEvent)");
        // Saving: sync and capture write the same bytes; the warband mark survives loading.
        string sa = Program.NewTempFolder("warband_sync"), sb = Program.NewTempFolder("warband_capture");
        a.Units.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(a.Units.CaptureSave(sb));
        Assert.True(SaveWriter.Run(batch).Ok, "capture written");
        Assert.True(File.ReadAllBytes(Path.Combine(sa, UnitStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, UnitStore.FileName))), "units.json: same bytes");
        var back = new UnitStore();
        back.Load(sa);
        var r2 = back.Get(ram.Id);
        Assert.True(r2 != null && r2.Kind == WarbandRules.BanditRam && WarbandRules.IsMember(r2) && r2.Source == ram.Source, "the ram is a warband member after loading");
        Assert.False(File.ReadAllText(Path.Combine(sa, UnitStore.FileName)).Contains("\"want\": \"\""), "no empty want written");
    }
}
