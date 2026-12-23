using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.44 (package B): troop kinds from data/troops.json, the attack order on a foreign hero.</summary>
public static class Troops44Tests
{
    const int Me = NetConst.HostNetId, Other = 7, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("troops44: troops.json holds the numbers of the old table in Military.cs", OldNumbers);
        add("troops44: a new kind needs only an entry in troops.json (building, tech, age, model)", NewKindByData);
        add("troops45: troops.json is a mod data file (merged, checked by ModValidator)", ModData);
        add("troops44: attack order on a hero: rules (own clan, no war, PvP off)", OrderRules);
        add("troops44: soldiers ordered against a foreign hero only at war; he takes the blows", OrderAtWar);
    }

    // id, name, plural, building, health, damage, attack s, reach, range, armour, speed, aggro, beast, mounted bonus, charge,
    // mounted, siege, building damage, train s, upkeep, tool, tech, model, cost (item:amount …) - the table of 0.43.
    static readonly object[][] Old =
    {
        new object[] { MilitaryRules.Warrior, "Krieger", "Krieger", MilitaryRules.Barracks, 80f, 8f, 1.2f, 0.7f, 0f, 2f, 1.0f, 12f, 1f, 1f, 1f, false, false, 0f, 20f, 1, "sword", null, "gnome",
            "village.food:40 item.wood:15 item.stone:10 item.sword:1" },
        new object[] { MilitaryRules.Spearman, "Speerträger", "Speerträger", MilitaryRules.Barracks, 70f, 7f, 1.3f, 2.0f, 0f, 1f, 1.0f, 12f, 1.6f, 2f, 1f, false, false, 0f, 22f, 1, "spear", MilitaryRules.TechSpearman, "gnome",
            "village.food:35 item.wood:25 item.stone:5 item.spear:1" },
        new object[] { MilitaryRules.Archer, "Bogenschütze", "Bogenschützen", MilitaryRules.ArcheryRange, 45f, 6f, 1.8f, 0.6f, 16f, 0f, 1.05f, 18f, 1f, 1f, 1f, false, false, 0f, 20f, 1, "bow", MilitaryRules.TechArcher, "gnome",
            "village.food:30 item.wood:30 item.bow:1" },
        new object[] { MilitaryRules.Cavalry, "Reiter", "Reiter", MilitaryRules.Stable, 110f, 9f, 1.4f, 0.9f, 0f, 1f, 1.75f, 16f, 1f, 1f, 2f, true, false, 0f, 30f, 2, "sword", MilitaryRules.TechCavalry, "rider",
            "village.food:80 item.wood:40 item.stone:20 item.sword:1" },
        new object[] { MilitaryRules.Ram, "Rammbock", "Rammböcke", MilitaryRules.Barracks, 300f, 0f, 3f, 0.4f, 0f, 2f, 0.55f, 14f, 1f, 1f, 1f, false, true, 50f, 35f, 1, "ram", MilitaryRules.TechRam, "ram",
            "village.food:20 item.wood:150 item.stone:20" },
    };

    static void OldNumbers()
    {
        Assert.True(TroopDatabase.Warnings.Count == 0, "no warnings: " + string.Join("; ", TroopDatabase.Warnings));
        Assert.Equal(string.Join(",", Old.Select(o => (string)o[0])), string.Join(",", MilitaryRules.Kinds.Take(Old.Length).Select(k => k.Id)), "kinds in the old window order");
        foreach (var o in Old)
        {
            var k = MilitaryRules.Get((string)o[0]);
            Assert.True(k != null, $"{o[0]} loaded");
            var got = new object[]
            {
                k.Id, k.Name, k.Plural, k.Building, k.Health, k.Damage, k.AttackSeconds, k.Reach, k.Range, k.Armour, k.Speed, k.Aggro, k.BeastBonus, k.MountedBonus,
                k.ChargeBonus, k.Mounted, k.Siege, k.BuildingDamage, k.TrainSeconds, k.Upkeep, k.Tool, k.Tech, k.Model,
                string.Join(" ", k.Cost.Select(c => $"{c.Item}:{c.Amount}")),
            };
            for (int i = 0; i < o.Length; i++)
                Assert.True(Equals(o[i], got[i]), $"{o[0]} field {i}: was {o[i] ?? "null"}, now {got[i] ?? "null"}");
            Assert.True(k.Age == null && k.Description.Length > 10, $"{k.Id}: no age, a description");
        }
        Assert.True(MilitaryRules.TrainsTroops(new BuildingDef { Id = MilitaryRules.Stable }) && MilitaryRules.TrainedAt(MilitaryRules.Barracks).Count() == 4, "buildings that train");
        Assert.True(MilitaryRules.IsTroopKind(MilitaryRules.Archer) && !MilitaryRules.IsTroopKind("troop.lancer"), "kinds by data");
    }

    static void NewKindByData()
    {
        try
        {
            TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
            string json = File.ReadAllText(Path.Combine(Program.DataFolder, "troops.json"));
            string age = TechDatabase.Ages.Count > 1 ? TechDatabase.Ages[1].Id : null;
            string knight = "{ \"id\": \"troop.lancer\", \"name\": \"Ritter\", \"plural\": \"Ritter\", \"building\": \"building.stable\", \"health\": 160, \"damage\": 12, " +
                "\"attackSeconds\": 1.3, \"armour\": 4, \"speed\": 1.5, \"mounted\": true, \"model\": \"rider\", " + (age != null ? $"\"age\": \"{age}\", " : "") +
                "\"cost\": [ { \"item\": \"village.food\", \"amount\": 90 } ] },\n    { \"id\": \"bad\" },\n  ],";
            int end = json.LastIndexOf("],", StringComparison.Ordinal);
            TroopDatabase.LoadFromJson(json[..end] + knight + json[(end + 2)..]);
            var k = MilitaryRules.Get("troop.lancer");
            Assert.True(k != null && k.Health == 160 && k.Mounted && k.Model == TroopDatabase.ModelRider && k.Reach > 0 && k.TrainSeconds > 0, "the knight from the file (defaults filled)");
            Assert.True(MilitaryRules.TrainedAt(MilitaryRules.Stable).Any(d => d.Id == "troop.lancer") && MilitaryRules.Kinds.Count == 10, "trained at the Stall, ten kinds");
            Assert.True(TroopDatabase.Warnings.Count == 1 && MilitaryRules.Get("bad") == null, "an entry without a troop id is skipped with a warning");
            var u = new Unit { Kind = "troop.lancer", Team = Team };
            Assert.True(MilitaryRules.IsSoldier(u) && MilitaryRules.IsMounted(u) && MilitaryRules.MaxHealth(u) == 160, "a soldier with the file's numbers");
            if (age != null)
            {
                string locked = MilitaryRules.TroopLock(k, new TechTeamData { Team = Team, Age = TechDatabase.Ages[0].Id });
                Assert.True(locked != null && locked.StartsWith("Benötigt: Zeitalter "), $"needs its age: {locked}");
                Assert.Equal(null, MilitaryRules.TroopLock(k, new TechTeamData { Team = Team, Age = age }), "open in that age");
            }
        }
        finally
        {
            Program.LoadRealData();
        }
    }

    static void ModData()
    {
        Assert.Equal("troops", ModRules.WrapperKey("troops.json"), "troops.json is a mod data file");
        var baseData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ModRules.DataFiles) baseData[f] = File.ReadAllText(Path.Combine(Program.DataFolder, f));
        string own = baseData["troops.json"];
        string troops = "{ \"troops\": [\n {\"id\": \"troop.lancer\", \"name\": \"Ritter\", \"building\": \"building.stable\", \"age\": \"age.nope\",\n" +
                        "  \"tech\": \"tech.nope\", \"cost\": [ {\"item\": \"item.nope\", \"amount\": 1}, {\"item\": \"village.food\", \"amount\": 5} ] },\n" +
                        " {\"id\": \"troop.warrior\", \"name\": \"Krieger\", \"building\": \"building.nope\"},\n {\"id\": \"troop.nameless\"}\n] }";
        ModSource Src(string id, string json)
        {
            var s = new ModSource { Folder = "C:/mods/" + id, Origin = "user", ManifestJson = $"{{\"id\": \"{id}\", \"version\": \"1.0.0\"}}" };
            s.DataFiles["troops.json"] = json;
            return s;
        }
        var r = ModResolver.Resolve(new[] { Src("knights", troops), Src("self", own) }, null, "0.45.0", baseData);
        var m = r.Get("knights").Messages;
        string all = string.Join("\n", m);
        Assert.False(m.Any(x => x.Text.Contains("keine bekannte Datendatei")), "troops.json is not ignored:\n" + all);
        Assert.True(m.Any(x => x.Text.Contains("„troop.lancer“ verweist auf Forschung „tech.nope“ – nicht gefunden")), "unknown tech:\n" + all);
        Assert.True(m.Any(x => x.Text.Contains("„troop.lancer“ verweist auf Zeitalter „age.nope“ – nicht gefunden")), "unknown age:\n" + all);
        Assert.True(m.Any(x => x.Text.Contains("„troop.lancer“ verweist auf Gegenstand „item.nope“ – nicht gefunden") && x.Line == 3), "unknown item with line:\n" + all);
        Assert.True(m.Any(x => x.Text.Contains("„troop.warrior“ verweist auf Gebäude „building.nope“ – nicht gefunden")), "unknown building:\n" + all);
        Assert.True(m.Any(x => x.Severity == ModSeverity.Info && x.Text.Contains("„troop.warrior“ ersetzt")), "override of a game troop noted:\n" + all);
        Assert.True(m.Any(x => x.Text.Contains("„troop.nameless“ ohne Pflichtfeld „name“")), "missing name:\n" + all);
        Assert.False(m.Any(x => x.Text.Contains("village.food") || x.Text.Contains("building.stable")), "known references pass:\n" + all);
        var self = r.Get("self").Messages;
        Assert.False(self.Any(x => x.Severity != ModSeverity.Info), "the game's own troops.json passes the check: " + string.Join("; ", self));

        // Merged like the other files: a mod adds a kind and keeps the others.
        try
        {
            var warnings = new List<string>();
            var mod = new LoadedMod { Manifest = ModRules.ParseManifest(Src("k", "").ManifestJson, "k", warnings), Source = Src("k", "{ \"troops\": [ {\"id\": \"troop.lancer\", \"name\": \"Ritter\", \"plural\": \"Ritter\", \"building\": \"building.stable\"} ] }"), Hash = "x" };
            TroopDatabase.LoadFromJson(ModRules.Merge("troops.json", own, new[] { mod }, warnings));
            Assert.True(MilitaryRules.Get("troop.lancer") != null && MilitaryRules.Get(MilitaryRules.Warrior) != null && MilitaryRules.Kinds.Count == 10, "mod kind added, game kinds stay");
        }
        finally
        {
            Program.LoadRealData();
        }
    }

    static void OrderRules()
    {
        Assert.Equal(HeroAttackRules.TextOwnHero, HeroAttackRules.Refusal(2, 2, DiplomacyStance.War, true), "own clan");
        Assert.Equal(HeroAttackRules.TextOwnHero, HeroAttackRules.Refusal(2, 0, DiplomacyStance.War, true), "no clan");
        Assert.Equal(HeroAttackRules.TextNoWar, HeroAttackRules.Refusal(2, 3, DiplomacyStance.Neutral, true), "neutral");
        Assert.Equal(HeroAttackRules.TextNoWar, HeroAttackRules.Refusal(2, 3, DiplomacyStance.Alliance, true), "allied");
        Assert.Equal(HeroAttackRules.TextPvpOff, HeroAttackRules.Refusal(2, 3, DiplomacyStance.War, false), "war, PvP off");
        Assert.Equal(null, HeroAttackRules.Refusal(2, 3, DiplomacyStance.War, true), "war, PvP on");
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public IEnumerable<string> NoticesTo(int netId) => Events.Where(x => x.To == netId || x.To == 0).Select(x => x.Event).OfType<NoticeEvent>().Select(n => n.Text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void OrderAtWar()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        a.AddPlayer(Other, new Inventory(24), 120, 120);
        a.SetPlayerId(Me, "p1");
        a.SetPlayerId(Other, "p2");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village.Add(Team, VillageRules.Food, 400);
        a.Handle(Other, new DiplomacyCommand("found", Name: "Kampfbund"));
        int t2 = a.TeamOf(Other);
        Assert.True(t2 != Team && t2 > 0, "the other player's own clan");

        var hero = a.VitalsOf(Other);
        float full = hero.Health;
        // 25 m away: farther than any soldier notices a hero on its own (aggro 12), so only the order brings them.
        var warrior = a.SpawnSoldier(Team, MilitaryRules.Warrior, 95, 120);
        var ram = a.SpawnSoldier(Team, MilitaryRules.Ram, 95, 123);
        var ids = new List<long> { warrior.Id, ram.Id };
        a.PvpEnabled = true;
        int n0 = s.NoticesTo(Me).Count();
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(ids, HeroAttackRules.Op, Value: Other)), "no war: refused");
        Assert.True(s.NoticesTo(Me).Skip(n0).Contains(HeroAttackRules.TextNoWar), "no war: the reason");
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(ids, HeroAttackRules.Op, Value: Me)), "own hero: refused");
        a.Handle(Other, new DiplomacyCommand("war", Team));
        a.PvpEnabled = false;
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(ids, HeroAttackRules.Op, Value: Other)), "war, PvP off: refused");
        Assert.Equal(0, a.CommandTroops(Other, new TroopCommand(ids, HeroAttackRules.Op, Value: Me)), "foreign soldiers: refused");
        a.PvpEnabled = true;
        Run(a, 3);
        Assert.Equal(full, hero.Health, "without an order nobody comes from 25 m");
        Assert.Equal(1, a.CommandTroops(Me, new TroopCommand(ids, HeroAttackRules.Op, Value: Other)), "war + PvP: the warrior takes it, the ram does not");
        Assert.True(a.HeroOrderOf(warrior.Id) == Other && a.HeroOrderOf(ram.Id) == 0 && warrior.Order == UnitOrder.Attack, "the order on the hero");
        int struck = a.HeroesStruck;
        Run(a, 25, () => hero.Health < full);
        Assert.True(hero.Health < full && a.HeroesStruck > struck, $"the warrior walks there and strikes ({hero.Health:0.0} of {full:0.0}, at {warrior.X:0.0}, {warrior.Z:0.0})");
        float lost = full - hero.Health;
        Assert.True(lost <= Combat43Rules.HeroBlow(MilitaryRules.Blow(warrior, null, 1.0, false)) + 1e-3, $"half the blow ({lost:0.00})");
        a.Handle(Other, new DiplomacyCommand("peace", Team));
        if (a.StanceOf(Team, t2) != DiplomacyStance.War)
        {
            Run(a, 2);
            Assert.True(a.HeroOrderOf(warrior.Id) == 0 && warrior.Order != UnitOrder.Attack, "peace ends the order");
        }
    }
}
