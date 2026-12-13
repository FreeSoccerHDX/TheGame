using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.40 UI package: the name Gnomeworks and the technical names that stay, build menu order and tags, "Hergestellt in", "Rausholen", look-only from afar.</summary>
public static class Ui40Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ui40: the game is called Gnomeworks; user folder, assembly, exe, release files, repo and build_info keep ModularSandbox", Names);
        add("ui40: build menu order – the player's list for Verteidigung, every building listed, stairs beside the platform, mods after the listed ones", Order);
        add("ui40: tags – every building with workers, a work area or a service for the village is a Dorfgebäude", Tags);
        add("ui40: Hergestellt in – every recipe and workshop product names its place, arrows only at the Waffenwerkbank", MadeIn);
        add("ui40: a bow without arrows: hint on equip and in a fight (once a minute)", BowHints);
        add("ui40: Rausholen – the worker stays out although the work distribution changes, no squad, no old place, an order ends the wait", KickOutHolds);
        add("ui40: Rausholen – an archer leaves the tower as a guard, a stale list is corrected", KickOutSoldier);
        add("ui40: Gedankenlenkung does not move goods from afar (deposit, withdraw, chest), the work distribution works", FarStore);
    }

    // ---------------------------------------------------------------- names

    static string Root => Directory.GetParent(Program.DataFolder).FullName;

    static void Names()
    {
        string project = File.ReadAllText(Path.Combine(Root, "project.godot"));
        bool Has(string line) => project.Replace("\r", "").Split('\n').Contains(line);
        Assert.True(Has("config/name=\"Gnomeworks\""), "window title");
        Assert.True(Has("config/use_custom_user_dir=true") && Has("config/custom_user_dir_name=\"ModularSandbox\""), "saves and settings stay in %APPDATA%\\ModularSandbox");
        Assert.True(Has("project/assembly_name=\"ModularSandbox\""), "assembly (names the .NET folder of the exports)");
        Assert.True(File.Exists(Path.Combine(Root, "ModularSandbox.csproj")), "project file");
        string presets = File.ReadAllText(Path.Combine(Root, "export_presets.cfg"));
        Assert.True(presets.Contains("application/product_name=\"Gnomeworks\"") && presets.Contains("application/file_description=\"Gnomeworks\""), "exe properties");
        Assert.True(presets.Contains("ModularSandbox.exe") || !presets.Contains("export_path=\"") || !presets.Contains("Gnomeworks.exe"), "exe name");
        // Installed older versions look for exactly these files and this repo.
        Assert.Equal("ModularSandbox-1.2.3.zip", ReleaseAssets.SourceZip("1.2.3"), "source zip");
        Assert.Equal("ModularSandbox-1.2.3-windows.zip", ReleaseAssets.BuildZip("1.2.3", ReleaseAssets.Windows), "windows zip");
        Assert.Equal("ModularSandbox-1.2.3-linux.zip", ReleaseAssets.BuildZip("1.2.3", ReleaseAssets.Linux), "linux zip");
        Assert.Equal("ModularSandbox.exe", ReleaseAssets.Binary(ReleaseAssets.Windows), "windows exe");
        Assert.Equal("ModularSandbox.x86_64", ReleaseAssets.Binary(ReleaseAssets.Linux), "linux binary");
        Assert.True(ReleaseAssets.BuildInfoText("1.2.3", "linux").Contains("\nname=ModularSandbox\n"), "build_info.txt");
        string updater = File.ReadAllText(Path.Combine(Root, "src", "Core", "Updater.cs"));
        Assert.True(updater.Contains("FreeSoccerHDX/TheGame") && !updater.Contains("Modulare Sandbox"), "repo of the updates, new name in the texts");
        foreach (var f in new[] { "tools/build_release.ps1", "tools/make_release.ps1" })
        {
            string s = File.ReadAllText(Path.Combine(Root, f));
            Assert.True(s.Contains("ModularSandbox-") && !s.Contains("Gnomeworks-"), f + ": release file names");
        }
        Assert.True(File.Exists(Path.Combine(Root, "Spiel starten.cmd")), "launcher name (the updater checks it)");
        Assert.Equal("Gnomeworks Server", new ServerConfig().Name, "default server name");
        string dir = Program.NewTempFolder("server");
        string path = Path.Combine(dir, "server.json");
        File.WriteAllText(path, "{ \"name\": \"Modulare Sandbox Server\" }");
        Assert.Equal("Gnomeworks Server", ServerConfig.Load(path, out _).Name, "server.json with the old default");
        File.WriteAllText(path, "{ \"name\": \"Mein Server\" }");
        Assert.Equal("Mein Server", ServerConfig.Load(path, out _).Name, "an own name stays");
        // No player-visible file keeps the old name.
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
            if (Path.GetFileName(f) != "ServerAdmin.cs") Assert.False(File.ReadAllText(f).Contains("Modulare Sandbox", StringComparison.OrdinalIgnoreCase), Path.GetFileName(f) + " has the old name");
    }

    // ---------------------------------------------------------------- build menu

    static void LoadData()
    {
        Program.LoadRealData();
        string Read(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));
        RecipeDatabase.LoadFromJson(Read("recipes.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        TechDatabase.LoadAgesFromJson(Read("ages.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
    }

    static List<string> Tab(string category, IEnumerable<BuildingDef> all = null) =>
        BuildMenuOrder.Sort(all ?? BuildingDatabase.All).Where(d => d.Category == category).Select(d => d.Name).ToList();

    static void Order()
    {
        LoadData();
        var defense = Tab("Verteidigung");
        var wanted = new[] { "Flechtzaun", "Holzpalisade", "Wachturm", "Tor", "Steinmauer", "Steinturm", "Steintor", "Schießstand", "Kaserne", "Stall", "Kriegsakademie" };
        Assert.Equal(string.Join(", ", wanted), string.Join(", ", defense.Where(wanted.Contains)), "Verteidigung");
        var ways = Tab(WayRules.Category);
        Assert.Equal(ways.IndexOf("Holzplattform") + 1, ways.IndexOf("Holztreppe"), "the wooden stairs stand beside the platform");
        foreach (var (category, ids) in BuildMenuOrder.Lists)
        {
            Assert.Equal(ids.Length, ids.Distinct().Count(), category + ": no id twice");
            foreach (var id in ids)
                Assert.True(BuildingDatabase.Get(id) is { } d && d.Category == category, $"{id} is in the tab {category}");
        }
        Assert.Equal(BuildingDatabase.All.Count, BuildMenuOrder.Sort(BuildingDatabase.All).Distinct().Count(), "nothing lost");
        // Player tab: stations by age.
        var player = Tab("Lager");
        Assert.Equal("Spielerlager", player[0], "the store first");
        int last = 0;
        foreach (var d in BuildMenuOrder.Sort(BuildingDatabase.All).Where(d => d.Category == "Lager"))
        {
            int age = Math.Max(0, TechDatabase.AgeIndex(d.Age));
            Assert.True(age >= last, $"{d.Name}: ages ascend in the tab Spieler");
            last = age;
        }
        // A mod building without an entry follows the listed ones; a building moved to another tab is not sorted by its old place.
        var mod = new BuildingDef { Id = "my_mod.tower", Name = "Mod-Turm", Category = "Verteidigung" };
        var moved = new BuildingDef { Id = "building.wattle_fence", Name = "Verschoben", Category = "Deko" };
        Assert.Equal("Mod-Turm", Tab("Verteidigung", new[] { mod }.Concat(BuildingDatabase.All)).Last(), "mod building last");
        Assert.Equal(int.MaxValue, BuildMenuOrder.Place(moved), "another category: not listed");
    }

    static void Tags()
    {
        LoadData();
        BuildingRole R(string id) => BuildingRoleRules.RoleOf(BuildingDatabase.Get(id));
        Assert.Equal(BuildingRole.Village, R(ForestryRules.WoodcutterHut), "Holzfällerhütte");
        Assert.True(BuildingRoleRules.Tag(BuildingDatabase.Get(ForestryRules.WoodcutterHut)).Contains(BuildingRoleRules.VillageHint), "workers run it");
        foreach (var d in BuildingDatabase.All)
        {
            bool village = d.WorkerSlots > 0 || d.Population > 0 || d.DropOff || ForestryRules.AreaMovable(d.Id) || MilitaryRules.TrainsTroops(d) || TechRules.IsResearchBuilding(d.Id)
                           || PortalRules.IsPortal(d) || d.PowerRange > 0;
            if (village) Assert.Equal(BuildingRole.Village, BuildingRoleRules.RoleOf(d), d.Id);
            if (d.Category is "Dorf" or "Nahrung" or "Produktion") Assert.Equal(BuildingRole.Village, BuildingRoleRules.RoleOf(d), d.Id + ": tab " + d.Category);
            if (d.Category is "Deko" or "Wege") Assert.Equal(BuildingRole.Neutral, BuildingRoleRules.RoleOf(d), d.Id + ": no tag");
        }
        foreach (var id in new[] { "building.lamp", "building.water_wheel", "building.power_pole" }) Assert.Equal(BuildingRole.Village, R(id), id);
        Assert.Equal(BuildingRole.Player, R("building.burner_generator"), "the hero feeds the wood generator");
        Assert.Equal(BuildingRole.Player, R("building.saw"), "the saw stays a player building");
    }

    // ---------------------------------------------------------------- where is it made

    static void MadeIn()
    {
        LoadData();
        var none = new TechTeamData();
        foreach (var item in RecipeDatabase.All.SelectMany(r => r.Outputs).Select(o => o.Item).Distinct())
            Assert.True(CraftSources.Tooltip(item, none).StartsWith("Hergestellt "), item + " names a place");
        foreach (var p in WeaponRules.Products.Concat(ToolMakingRules.Products))
            Assert.True(CraftSources.Of(p.Item, none).Any(s => s.Workers), p.Item + ": a workshop");
        Assert.Equal("", CraftSources.Tooltip("item.wood", none), "wood is not made");
        Assert.True(CraftSources.Of("item.planks", none).Select(s => s.Name).ToHashSet().IsSupersetOf(new[] { CraftSources.ByHand, "Werkbank", "Säge", "Sägewerk" }), "planks: all four places");
        Assert.True(CraftSources.Of("item.iron_bar", none).Any(s => s.Building == SmeltRules.Smelter && s.Workers), "iron bars: the Schmelze");

        // Arrows: only at the Waffenwerkbank (player's decision); the lock names what is missing.
        var early = CraftSources.Of(GearRules.Arrows, none);
        Assert.True(early.Count == 1 && early[0].Name == "Waffenwerkbank" && early[0].Lock != null, "only the Waffenwerkbank: " + string.Join("|", early.Select(CraftSources.Text)));
        var village = new TechTeamData { Age = "age.village" };
        Assert.Equal("Forschung „Waffenhandwerk“ (Kriegsakademie)", CraftSources.Of(GearRules.Arrows, village)[0].Lock, "lock");
        village.Researched.Add(WeaponRules.Tech);
        Assert.Equal("Waffenwerkbank", CraftSources.Short(GearRules.Arrows, village), "open");
    }

    // ---------------------------------------------------------------- authority

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public List<string> Notices => Events.OfType<NoticeEvent>().Select(n => n.Text).ToList();
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S, Inventory Inv) Setup(double x = 10, double z = 10)
    {
        LoadData();
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (px, pz) => 2f, AllowDebugCommands = true, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.AddPlayer(Me, inv, x, z);
        return (a, sink, inv);
    }

    static void Run(GameAuthority a, double seconds, double step = 0.1)
    {
        for (double t = 0; t < seconds; t += step)
        {
            a.Changes.Now += step;
            a.Tick(step);
        }
    }

    static void BowHints()
    {
        var (a, s, inv) = Setup();
        a.Tech.Team(Team).Age = "age.village";
        inv.Add("item.wood_club", 1);
        inv.AutoEquip();
        inv.Add(GearRules.Bow, 1);
        int slot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == GearRules.Bow);
        a.Handle(Me, new EquipCommand(slot));
        Assert.Equal(GearRules.Bow, inv.Gear(GearRules.Weapon).Item, "equipped");
        Assert.True(s.Notices.Any(n => n.Contains("Keine Pfeile") && n.Contains("Waffenwerkbank")), "hint names the place: " + string.Join("|", s.Notices));
        // A fight with the bow in the slot but no arrows: the hint once, not with every blow.
        Run(a, 61);
        s.Events.Clear();
        var wolf = a.Units.Get(a.SpawnEnemy(CombatRules.Wolf, 10.8, 10, 10.8, 10));
        for (int i = 0; i < 4 && a.Units.Get(wolf.Id) != null; i++)
        {
            a.Handle(Me, new HitEnemyCommand(wolf.Id));
            Run(a, 2);
        }
        Assert.Equal(1, s.Notices.Count(n => n.Contains("Keine Pfeile")), "one hint in the fight: " + string.Join("|", s.Notices));
    }

    static void KickOutHolds()
    {
        var (a, s, _) = Setup();
        a.EnsureJobPriorities(Team, JobRules.DefaultPriorities);
        a.WorkerStart = 3;
        var mine = a.Buildings.Add(new Building { Def = MineRules.Mine, X = 30, Z = 0, Team = Team });
        var u = a.Units.Get(a.SpawnWorker(Team, 29, 1));
        u.Order = UnitOrder.Work;
        u.Target = mine.Id;
        u.Activity = UnitActivity.Inside;
        a.Tick(0.1);
        a.Handle(Me, new KickOutCommand(mine.Id, u.Id));
        Assert.True(u.Order == UnitOrder.Idle && u.Activity == UnitActivity.Idle, "out");
        Assert.True(a.KickCooldownLeft(u.Id, mine.Id) > OccupantRules.KickOutGrace, "he may not go back into this mine for longer than the wait");
        Assert.True(s.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == u.Id), "his change is sent at once");
        // The work distribution changes every 5 s: before 0.40 each change sent him back to work at once.
        for (int i = 0; i < 10; i++)
        {
            a.SetJobPriorities(Team, JobRules.DefaultPriorities);
            Run(a, 5);
            Assert.True(u.Order == UnitOrder.Idle && u.Activity != UnitActivity.Inside, $"still out after {(i + 1) * 5} s ({u.Order})");
        }
        // After the minute he takes work again by himself – not in the mine he was taken out of.
        Run(a, 20);
        Assert.False(u.Target == mine.Id && u.Order == UnitOrder.Work, "not the same mine");
        Run(a, 70);
        Assert.True(u.Order == UnitOrder.Work && u.Target == mine.Id, $"two minutes later the mine takes him again ({u.Order} {u.Target})");

        // An order of the player ends the wait: he works and the next idle time is the usual one.
        a.Handle(Me, new KickOutCommand(mine.Id, u.Id)); // maybe on the way: then refused, nothing to test
        a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, 40, 10));
        Assert.Equal(UnitOrder.Move, u.Order, "he follows the order");
    }

    static void KickOutSoldier()
    {
        var (a, s, _) = Setup();
        var tower = a.Buildings.Add(new Building { Def = "building.watchtower", X = 20, Z = 0, Team = Team });
        var u = a.SpawnSoldier(Team, MilitaryRules.Archer, 19, -1);
        a.Handle(Me, new TroopCommand(new List<long> { u.Id }, "garrison", Target: tower.Id));
        Run(a, 15);
        Assert.True(OccupantRules.IsInside(u, tower.Id), $"the archer stands in the tower ({u.Order} {u.Activity})");
        a.Handle(Me, new KickOutCommand(tower.Id, u.Id));
        Assert.True(u.Order == UnitOrder.Idle && u.Activity != UnitActivity.Inside, "down");
        Assert.True(s.Notices.Contains(OccupantRules.TextOutSoldier), "notice for a soldier");
        Run(a, 20);
        Assert.False(OccupantRules.IsInside(u, tower.Id), "he stays down");
        s.Events.Clear();
        a.Handle(Me, new KickOutCommand(tower.Id, u.Id)); // the window still listed him
        Assert.True(s.Notices.Contains(OccupantRules.TextNotInside) && s.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == u.Id && e.Unit.Activity != UnitActivity.Inside), "the sender gets his state");
    }

    static void FarStore()
    {
        var (a, s, inv) = Setup(80, 80);
        a.Tech.Team(Team).Researched.Add(ResearchPerks.MindControl);
        var tc = a.Buildings.All.First(b => b.Def == VillageRules.TownCenter);
        var chest = a.Buildings.Add(new Building { Def = "building.chest", X = 12, Z = 0, Team = Team, Storage = new List<SlotData> { new() { Slot = 0, Item = "item.stone", Count = 7 } } });
        a.Village.Add(Team, "item.wood", 50);
        inv.Add("item.stone", 5);
        int wood = a.Village.Count(Team, "item.wood"), stone = a.Village.Count(Team, "item.stone");
        a.Handle(Me, new VillageWithdrawCommand(tc.Id, "item.wood", 10));
        a.Handle(Me, new VillageDepositCommand(tc.Id));
        a.Handle(Me, new StorageTransferCommand(chest.Id, false, 0, -1, 0));
        a.Handle(Me, new TrainUnitCommand(tc.Id, 1));
        Assert.True(inv.Count("item.wood") == 0 && a.Village.Count(Team, "item.wood") == wood, "nothing taken from afar");
        Assert.True(inv.Count("item.stone") == 5 && a.Village.Count(Team, "item.stone") == stone, "nothing put in from afar");
        Assert.Equal(7, chest.Storage.Sum(x => x.Count), "the chest keeps its content");
        Assert.Equal(0, tc.Training?.Queued ?? 0, "no training from afar");
        Assert.Equal(4, s.Notices.Count(n => n == GameAuthority.TextTooFar), "each refused with the reason");
        a.Handle(Me, new JobPriorityCommand("stone", 3));
        Assert.Equal(3, JobRules.Priority(a.Village.JobsOf(Team), JobRules.Parse("stone").Value), "the work distribution works from afar");
    }
}
