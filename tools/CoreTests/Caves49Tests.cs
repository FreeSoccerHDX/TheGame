using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 (package J): finding caves, themes, rumours, experience in caves, uses for gold and crystals, the hero's late gear.</summary>
public static class Caves49Tests
{
    const int Me = NetConst.HostNetId, Guest = 7;

    public static void Register(Action<string, Action> add)
    {
        add("caves49: finds: per clan, hint, merge, save and load, what a game is told", Finds);
        add("caves49: the hero and workers find caves nearby, the others stay unknown, each clan gets its own list", Scan);
        add("caves49: worlds from before 0.49: caves in the explored area are known", OldWorld);
        add("caves49: a rumour finds a cave and fills its chest better", RumourLoot);
        add("caves49: themes: every name exists, look, monsters and guardian by theme, numbers as before", Themes);
        add("caves49: experience by kind and level, the guardian pays every hero in the cave, he is announced", Experience);
        add("caves49: gold and crystals have uses: recipes, techs, trade; recipes locked by the tech of their product", Uses);
        add("caves49: the hero's gear grows from tier to tier", Gear);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public IEnumerable<CaveFindsEvent> Finds(int to) => Events.Where(e => e.To == to).Select(e => e.E).OfType<CaveFindsEvent>();
        public IEnumerable<string> Notices(int to) => Events.Where(e => e.To == to).Select(e => e.E).OfType<NoticeEvent>().Select(n => n.Text);
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static CaveData Load()
    {
        ItemDatabase.LoadFromJson(Read("items.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        CaveDatabase.LoadFromJson(Read("caves.json"));
        SkillDatabase.LoadFromJson(Read("skills.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        RecipeDatabase.LoadFromJson(Read("recipes.json"));
        TechDatabase.LoadAgesFromJson(Read("ages.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
        TechDatabase.Validate();
        return CaveDatabase.Data;
    }

    static WorldGenerator _gen;
    static WorldGenerator Gen() => _gen ??= new WorldGenerator(1234, 10000, 10000);

    static (GameAuthority A, Sink Sink, WorldChanges Changes) Setup()
    {
        Load();
        var gen = Gen();
        var changes = new WorldChanges(1234) { Now = 1000 };
        var sink = new Sink();
        var a = new GameAuthority(changes, new PileStore(), new NoNodes())
        {
            Sink = sink, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = gen.Height, Caves = gen.Caves, AllowDebugCommands = true,
            Village = new VillageStore(),
        };
        return (a, sink, changes);
    }

    static void Run(GameAuthority a, WorldChanges changes, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            changes.Now += 0.05;
            a.Tick(0.05);
            if (until?.Invoke() == true) return;
        }
    }

    static void Finds()
    {
        var f = new CaveFinds();
        Assert.True(!f.Ready && f.Version(1) == 0 && f.Hint(1) == -1 && !f.Has(1, 3), "nothing known");
        f.SetHint(1, 3);
        int v = f.Version(1);
        Assert.True(f.Add(1, 3) && !f.Add(1, 3) && f.Has(1, 3) && !f.Has(2, 3), "found once, by this clan only");
        Assert.True(f.Hint(1) == -1 && f.Version(1) > v, "a found cave is no hint");
        f.Add(2, 5);
        f.SetHint(2, 4);
        f.Merge(2, 1);
        Assert.True(string.Join(",", f.Found(1)) == "3,5" && f.Found(2).Count == 0, "the joined clan leaves its knowledge");

        string dir = Path.Combine(Path.GetTempPath(), "gw49_caves_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new CaveStore();
            store.Finds.Ready = true;
            store.Finds.Add(1, 6);
            store.Finds.SetHint(1, 2);
            store.Of(6).Rumour = true;
            string file = Path.Combine(dir, CaveStore.FileName);
            store.Save(dir);
            var back = new CaveStore();
            back.Load(dir);
            Assert.True(back.Finds.Ready && back.Finds.Has(1, 6) && back.Finds.Hint(1) == 2 && back.Get(6).Rumour, "finds, hint and rumour come back");
            File.WriteAllText(file, "{ \"version\": 1, \"caves\": [ { \"id\": 4, \"visited\": true, \"cleared\": true } ] }");
            back.Load(dir);
            Assert.True(!back.Finds.Ready && back.Get(4).Cleared && !back.Get(4).Rumour, "a file from 0.48 loads and asks for the takeover");
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        var k = new CaveKnown();
        Assert.True(k.Take(true, new[] { 1, 2 }, 5).Count == 0 && k.Has(2) && k.Hint == 5, "joining: the list, no news");
        Assert.True(string.Join(",", k.Take(false, new[] { 1, 2, 5 }, 7)) == "5" && k.Hint == 7, "a new cave is news");
        var site = new CaveSite { Id = 3, Level = 2 };
        Assert.True(CaveFindRules.Label(site, null, k) == CaveFindRules.TextUnknown && CaveFindRules.Label(site, null, null) == CaveRules.Label(site, null), "an unknown cave has no name");
    }

    static void Scan()
    {
        var (a, sink, changes) = Setup();
        var open = a.Caves.Open.ToList();
        var site = open[0];
        double r = CaveDatabase.Data.Find.HeroRadius, crew = CaveDatabase.Data.Find.CrewRadius;
        a.AddPlayer(Me, new Inventory(16), site.EntranceX + r + 30, site.EntranceZ);
        a.SetPlayerId(Me, "p1");
        a.AddPlayer(Guest, new Inventory(16), open[^1].EntranceX + r + 400, open[^1].EntranceZ);
        a.SetPlayerId(Guest, "p2");
        a.Handle(Guest, new DiplomacyCommand("found", Name: "Erlenbund"));
        int team = a.TeamOf(Me), other = a.TeamOf(Guest);
        Assert.True(team > 0 && other > 0 && team != other, $"two clans ({team}, {other})");
        var finds = a.CaveStates.Finds;
        Run(a, changes, 1.2);
        Assert.True(finds.Ready && !finds.Has(team, site.Id), "too far away");
        Assert.Equal(site.Id, finds.Hint(team), "the nearest cave is hinted at");
        Assert.True(sink.Finds(Me).Single() is { Reset: true } first && first.Found.Count == 0 && first.Hint == site.Id, "the first list");
        int told = 0;
        a.CaveFound += (t, id) => told += t == team && id == site.Id ? 1 : 0;
        a.UpdatePosition(Me, site.EntranceX + r - 5, site.EntranceZ, false);
        Run(a, changes, 1.2);
        Assert.True(finds.Has(team, site.Id) && told == 1 && !finds.Has(other, site.Id), "the hero finds it, for his clan");
        Assert.True(sink.Finds(Me).Last() is { Reset: false } last && last.Found.Contains(site.Id) && last.Hint != site.Id && last.Hint >= 0, "he is told, the hint moves on");
        Assert.True(sink.Finds(Guest).All(e => !e.Found.Contains(site.Id)), "the other clan is not told");
        int lists = sink.Finds(Me).Count();
        Run(a, changes, 5);
        Assert.Equal(lists, sink.Finds(Me).Count(), "nothing new: nothing sent");
        // A worker finds one where no hero ever was.
        var far = open.First(s => !finds.Has(team, s.Id) && open.All(o => o == s || Math.Abs(o.EntranceX - s.EntranceX) + Math.Abs(o.EntranceZ - s.EntranceZ) > 2 * crew));
        long worker = a.SpawnWorker(team, far.EntranceX + crew * 0.6, far.EntranceZ + 3);
        Run(a, changes, 1.2);
        Assert.True(a.Units.Get(worker) != null && finds.Has(team, far.Id), "a worker finds a cave");
        // Inside counts too.
        a.Handle(Guest, new DebugCaveCommand(site.Id, "teleport"));
        a.Handle(Guest, new CaveCommand(site.Id, CaveAction.Enter));
        Run(a, changes, 1.2);
        Assert.True(finds.Has(other, site.Id), "who enters a cave knows it");
    }

    static void OldWorld()
    {
        Load();
        var open = Gen().Caves.Open.ToList();
        var states = new CaveStore();
        states.Of(open[1].Id).Visited = true;
        states.Maps.LoadData(new[] { new CaveMapData { Player = "a", Cave = open[3].Id, Cells = "AQ==" } });
        var finds = states.Finds;
        CaveFindRules.TakeOver(finds, open, states, null, new[] { 1, 2 });
        Assert.True(finds.Has(1, open[3].Id), "a cave somebody has a map of is known, also after its guardian came back");
        Assert.True(finds.Ready && finds.Has(1, open[1].Id) && finds.Has(2, open[1].Id) && !finds.Has(1, open[0].Id), "a visited cave is known to all when nobody's explored area says more");
        finds.Add(1, open[2].Id);
        CaveFindRules.TakeOver(finds, open, states, null, new[] { 1, 2, 3 });
        Assert.False(finds.Has(3, open[1].Id), "only once");
    }

    static void RumourLoot()
    {
        var (a, _, changes) = Setup();
        var d = CaveDatabase.Data;
        int Sum(int level, bool rumour, string item) => Enumerable.Range(0, 60).Sum(s => CaveRules.BossLoot(d, s, level, rumour).Where(x => x.Item == item).Sum(x => x.Count));
        foreach (int level in new[] { 1, d.Levels.Count })
        {
            Assert.True(Enumerable.Range(0, 60).All(s => CaveRules.BossLoot(d, s, level, true).Any(x => x.Item == CaveRules.Crystal)), $"level {level}: a crystal for certain");
            Assert.True(Sum(level, true, CaveRules.Crystal) > Sum(level, false, CaveRules.Crystal), $"level {level}: more crystals");
        }
        Assert.True(Sum(1, true, "item.gold_nugget") > Sum(1, false, "item.gold_nugget"), "more gold");
        var open = a.Caves.Open.ToList();
        var near = CaveFindRules.Rumour(open, _ => false, a.CaveStates, open[0].EntranceX, open[0].EntranceZ);
        Assert.Equal(open[0].Id, near.Id, "the nearest unknown cave");
        Assert.True(CaveFindRules.Rumour(open, id => id == open[0].Id, a.CaveStates, open[0].EntranceX, open[0].EntranceZ).Id != open[0].Id, "not one the clan knows");
        Assert.True(CaveRules.Label(near, new CaveState { Id = near.Id, Rumour = true }).Contains(CaveRules.TextTreasure), "the label tells of the treasure");
    }

    static void Themes()
    {
        var d = Load();
        Assert.True(d.Themes.Count >= 3 && d.Themes.Select(t => t.Id).Distinct().Count() == d.Themes.Count, "three or more themes");
        foreach (var t in d.Themes)
        {
            Assert.True(t.Caves.Count > 0 && t.Caves.All(d.Names.Contains), $"{t.Id}: its caves exist");
            Assert.True(t.Tint.Count == 3 && t.Lantern.Count == 3, $"{t.Id}: colours");
            Assert.True((t.Enemies.Count == 0 || t.Enemies.Any(e => e.MinDepth <= 0)) && t.Enemies.All(e => EnemyDatabase.Get(e.Kind) != null), $"{t.Id}: monsters");
            Assert.True(EnemyDatabase.Get(t.Boss) is { } boss && boss.Health >= 200 && boss.Awake.Length > 0, $"{t.Id}: guardian {t.Boss}");
            Assert.True((t.Guards?.Count ?? 1) == d.Boss.Guards.Count, $"{t.Id}: as many guards as elsewhere (saved kills count monsters)");
            foreach (var l in t.Bonus) Assert.True(ItemDatabase.Get(l.Item) != null, $"{t.Id}: bonus {l.Item}");
        }
        var plain = new CaveSite { Id = 0 };
        Assert.True(CaveThemes.Of(d, 0) == null || plain.Theme != null, "a cave without a theme stays plain");
        var gen = Gen();
        var themed = gen.Caves.Open.Where(s => s.Theme != null).ToList();
        Assert.True(themed.Count > 0 && themed.Count < gen.Caves.Open.Count(), $"{themed.Count} themed caves among others");
        foreach (var s in themed)
        {
            var kinds = (s.Theme.Enemies.Count > 0 ? s.Theme.Enemies : d.Enemies).Select(e => e.Kind).Concat(s.Theme.Guards ?? d.Boss.Guards).ToHashSet();
            Assert.True(s.Monsters.Single(m => m.Boss).Kind == CaveThemes.BossKind(d, s.Theme), $"{s.Name}: its guardian");
            Assert.True(s.Monsters.Where(m => !m.Boss).All(m => kinds.Contains(m.Kind)), $"{s.Name}: its monsters");
        }
        // The number and the places of the monsters do not depend on the theme: old worlds count them (CaveState.Killed).
        var with = gen.Caves.Open.ToDictionary(s => s.Id, s => string.Join(";", s.Monsters.Select(m => FormattableString.Invariant($"{m.Index} {m.X:0.00} {m.Z:0.00}"))));
        var themes = d.Themes;
        d.Themes = new List<CaveThemeDef>();
        var bare = new WorldGenerator(1234, 10000, 10000);
        foreach (var s in bare.Caves.Open)
            Assert.Equal(with[s.Id], string.Join(";", s.Monsters.Select(m => FormattableString.Invariant($"{m.Index} {m.X:0.00} {m.Z:0.00}"))), $"{s.Name}: places as without themes");
        d.Themes = themes;
    }

    static void Experience()
    {
        Load();
        Assert.True(SkillRules.CaveXp("bat", 1, false) < SkillRules.CaveXp("skeleton", 1, false), "a skeleton is worth more than a bat");
        Assert.True(SkillRules.CaveXp("skeleton", 4, false) > SkillRules.CaveXp("skeleton", 1, false), "deeper caves are worth more");
        foreach (var t in CaveDatabase.Data.Themes) Assert.True(SkillRules.CaveXp(t.Boss, 1, true) >= 100, $"{t.Boss}: a guardian is worth a lot");

        var (a, sink, changes) = Setup();
        var site = a.Caves.Open.First();
        foreach (int id in new[] { Me, Guest })
        {
            a.AddPlayer(id, new Inventory(16), site.OutsidePos.X, site.OutsidePos.Z);
            a.Handle(id, new CaveCommand(site.Id, CaveAction.Enter));
        }
        Run(a, changes, 0.2);
        var boss = a.CaveBoss(site.Id);
        Assert.True(boss != null, "the guardian is there");
        double Xp(int id) => a.ProgressOf(id).Xp;
        double me = Xp(Me), guest = Xp(Guest);
        a.Handle(Me, new DebugCaveCommand(site.Id, "boss-low"));
        for (int i = 0; i < 40 && a.Units.Get(boss.Id) != null; i++)
        {
            a.UpdatePosition(Me, boss.X + 0.9, boss.Z, false);
            a.Tick(0.05);
            a.Handle(Me, new HitEnemyCommand(boss.Id));
            changes.Now += 2;
        }
        Assert.True(a.Units.Get(boss.Id) == null, "the guardian fell");
        int full = SkillRules.CaveXp(boss.Kind, site.Level, true);
        Assert.True(Xp(Me) - me >= full && Xp(Guest) - guest >= full, $"both heroes in the cave learn from it ({Xp(Me) - me}, {Xp(Guest) - guest} of {full})");
    }

    static void Uses()
    {
        Load();
        foreach (string item in new[] { "item.gold_nugget", "item.cave_crystal" })
        {
            int recipes = RecipeDatabase.All.Count(r => r.Inputs.Any(i => i.Item == item)), techs = TechDatabase.All.Count(t => t.Cost.Any(c => c.Item == item));
            Assert.True(recipes >= 5 && techs >= 3, $"{item}: {recipes} recipes, {techs} techs");
        }
        // Villages of the computer pay only what they can have: nothing an age asks for costs gold or crystals.
        foreach (var t in TechDatabase.Ages.SelectMany(x => x.Requires).Distinct().Select(TechDatabase.Get))
            Assert.False(t.Cost.Any(c => c.Item is "item.gold_nugget" or "item.cave_crystal"), $"{t.Id} is on the way to an age");
        var team = new TechTeamData();
        foreach (var (recipe, tech) in new[]
                 {
                     ("recipe.iron_axe", "tech.iron_tools"), ("recipe.steel_pickaxe", "tech.steel_tools"), ("recipe.iron_helmet", "tech.chain_mail"), ("recipe.steel_sword", "tech.hero_smithing"),
                     ("recipe.crystal_blade", "tech.crystal_blade"), ("recipe.crystal_amulet", "tech.crystal_cutting"), ("recipe.cut_rune_fury", "tech.crystal_cutting"),
                 })
        {
            Assert.Equal($"Benötigt: Forschung {TechRules.NameOf(tech)}", TechRules.RecipeLock(recipe, team), recipe);
            Assert.True(TechRules.RecipeLock(recipe, new TechTeamData { Researched = new() { tech } }) == null, $"{recipe} after {tech}");
        }
        Assert.True(TechRules.RecipeLock("recipe.sword_bench", team) == null && TechRules.RecipeLock("recipe.flint_axe", team) == null, "the old recipes stay free");
    }

    static void Gear()
    {
        Load();
        EquipmentDatabase.LoadFromJson(Read("equipment.json"));
        foreach (string cls in new[] { "axe", "pickaxe", "rake" })
        {
            var tiers = new[] { "stone", "iron", "steel" }.Select(m => ItemDatabase.Get($"item.{m}_{cls}")).ToList();
            for (int i = 1; i < 3; i++) Assert.True(tiers[i].ToolPower > tiers[i - 1].ToolPower && tiers[i].Durability > tiers[i - 1].Durability, $"{tiers[i].Id} better than {tiers[i - 1].Id}");
            Assert.True(tiers.Skip(1).All(t => ToolMakingRules.IsWorkerTool(t.Id) && GearRules.SlotFor(t) >= 0), $"{cls}: from the Werkzeugmacher, for the hero too");
        }
        var weapons = new[] { GearRules.Sword, GearRules.SteelSword, GearRules.CrystalBlade }.Select(ItemDatabase.Get).ToList();
        for (int i = 1; i < 3; i++) Assert.True(weapons[i].Damage / weapons[i].AttackSeconds > weapons[i - 1].Damage / weapons[i - 1].AttackSeconds && GearRules.SlotFor(weapons[i]) == GearRules.Weapon, weapons[i].Id);
        Assert.False(GearRules.IsVillageWeapon(GearRules.SteelSword), "troops are not trained with the hero's sword");
        double Armour(string item) => EquipmentDatabase.Get(item).Modifiers.Where(m => m.Attribute == HeroStats.Armor).Sum(m => m.Value);
        foreach (var row in new[] { new[] { "item.hide_cap", "item.iron_helmet", "item.steel_helmet" }, new[] { "item.hide_vest", "item.cloth_vest", "item.iron_cuirass", "item.steel_cuirass" } })
            for (int i = 1; i < row.Length; i++) Assert.True(Armour(row[i]) > Armour(row[i - 1]), $"{row[i]} protects better");
    }
}
