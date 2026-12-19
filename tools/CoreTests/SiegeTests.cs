using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.33 military (roadmap stage 54): Stall and Reiter, Rammbock, research unlocks per troop kind, organised
/// enemy troops (camp raids, going home, rams at walls; sizes: RaidTests), saves.</summary>
public static class SiegeTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Food = VillageRules.Food;

    public static void Register(Action<string, Action> add)
    {
        add("military 0.33: Stall, Reiter and Rammbock data; every kind but the Krieger needs its research (0.37: in the Kriegsakademie)", Unlocks);
        add("military 0.33: research at the Kaserne unlocks the Speerträger; a locked kind is refused with a notice", UnlockByResearch);
        add("military 0.33: combat values: Reiter charge ×2, spears ×2 against Reiter, rams: arrows ×0.35, blades ×1.5", CombatValues);
        add("military 0.33: a Reiter charges a bandit (the first blow after the run hits double)", RiderCharge);
        add("military 0.33: the Rammbock beats only buildings of a clan at war with PvP on, never units", PlayerRam);
        add("military 0.33: a bandit camp's raid sends one warband (its own bandits stay home); it raids, shoots, goes home", CampWarband);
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
        Assert.True(stable != null && stable.Name == "Stall" && stable.Age == "age.castle" && stable.Health > 0 && stable.Cost.Count > 0, "Stall: Ritterzeit, costs, health");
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
        a.Tech.Team(Team).Age = "age.castle";
        a.Handle(Me, new ResearchCommand(MilitaryRules.TechCavalry, w.Barracks.Id));
        Assert.False(a.Tech.Of(Team).Queue.Any(j => j.Id == MilitaryRules.TechCavalry), "Reiterei not at the Kaserne");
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

    static void CampWarband()
    {
        var w = Setup();
        var a = w.A;
        for (int i = 0; i < 70; i++) a.SpawnWorker(Team, -4 - i % 6, -4 - i / 6);
        for (int i = 0; i < 10; i++) a.Buildings.Add(new Building { Def = VillageRules.House, X = -20 + i * 5, Z = -30, Team = Team });
        a.RaidOf(Team).Count = 9; // not the first one
        var sent = new List<(int Team, RaidPlan Plan, string Source)>();
        a.WarbandSent += (t, p, s) => sent.Add((t, p, s));
        a.Handle(Me, new DebugConquestCommand("camp", X: 90, Z: 0, Value: 2));
        var guards = a.Units.All.Where(u => u.Kind == CombatRules.Bandit).Select(u => u.Id).ToList();
        a.Handle(Me, new DebugTroopsCommand("camp-raid", X: 90, Z: 0));
        Assert.Equal(1, sent.Count, "the camp's raid sends one warband");
        Assert.True(sent[0].Team == Team && sent[0].Source == "camp", "against team 1, from the camp");
        var members = a.Units.All.Where(WarbandRules.IsMember).ToList();
        Assert.Equal(sent[0].Plan.Total, members.Count, "all members came");
        Assert.Equal(ThreatRules.Plan(a.FactsOf(Team, fresh: true) with { Raids = 9 }, EnemyMode.Normal).Text(), sent[0].Plan.Text(), "size by the threat budget");
        Assert.True(members.Any(u => u.Kind == WarbandRules.BanditArcher) && members.All(u => u.Kind != WarbandRules.BanditRam), "archers, no ram without walls");
        Assert.True(w.S.Notices.Any(n => n.StartsWith("Überfall aus") && n.Contains(sent[0].Plan.Text())), "German notice");
        var tf = w.Tc.GetFootprint();
        // 0.42: out of sight: pushed out from SpawnDistance until clear of every building and the hero (GameAuthority.SpawnSafety.cs).
        Assert.True(members.All(u => u.X > 20 && Dist(u.X, u.Z, 9.5, -1) /* the hero (Setup) */ >= SpawnSafety.PlayerKeep - 6
            && a.Buildings.All.All(b => b.GetFootprint().DistanceTo(u.X, u.Z) >= SpawnSafety.BuildingKeep - 6)), "on the camp's side, out of sight of the village and the hero: "
            + string.Join(", ", members.Select(u => $"({u.X:0}, {u.Z:0})")));
        // They raid at once: towards the village; archers shoot at the workers and the hero. The camp's own bandits stay.
        double d0 = members.Average(u => tf.DistanceTo(u.X, u.Z));
        Run(w, 160, () => a.EnemyArrows > 0);
        double d1 = members.Where(u => a.Units.Get(u.Id) != null).Average(u => tf.DistanceTo(u.X, u.Z));
        Assert.True(d1 < d0, $"walk to the village ({d0:0} -> {d1:0} m)");
        Assert.True(a.EnemyArrows > 0, "the bandit archer shoots");
        Assert.True(w.S.Events.Any(e => e.Event is TroopArrowEvent ae && members.Any(m => m.Id == ae.Unit)), "arrow event to the players near");
        Assert.True(guards.All(id => a.Units.Get(id) is { } g && Dist(g.X, g.Z, 90, 0) < 20), "the camp's bandits stay at home");
        Assert.Equal(1, sent.Count, "one per raid");
        // After the raid time they walk home and vanish there.
        foreach (var u in a.Units.All.Where(WarbandRules.IsMember)) u.Source -= (long)WarbandRules.RaidSeconds;
        Run(w, 240, () => !a.Units.All.Any(WarbandRules.IsMember));
        Assert.False(a.Units.All.Any(WarbandRules.IsMember), "the warband went home");
        Assert.True(w.Log.Any(l => l.StartsWith("raid:") && l.Contains("went home")), "logged");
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
