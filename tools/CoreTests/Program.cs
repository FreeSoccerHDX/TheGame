using System;
using System.Collections.Generic;
using System.IO;
using Gnomeworks.Game;

// Usage (from the project root): dotnet run --project tools/CoreTests [path/to/data]
// Without an argument the data folder is found by walking up from the binary (../../data).

namespace Gnomeworks.CoreTests;

/// <summary>Minimal test runner: prints PASS/FAIL per test and a summary; exit code 1 on any failure.</summary>
public static class Program
{
    static readonly List<(string Name, Action Body)> Tests = new();

    public static string DataFolder { get; private set; }
    public static string TempRoot { get; private set; }

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (int.TryParse(Environment.GetEnvironmentVariable("CORETESTS_SHARDS"), out int shards) && shards > 1) return RunShards(args, shards);
        DataFolder = args.Length > 0 ? Path.GetFullPath(args[0]) : FindDataFolder();
        if (DataFolder == null)
        {
            Console.WriteLine("FAIL setup: data/items.json not found (pass the data folder as first argument)");
            return 2;
        }
        TempRoot = Path.Combine(Path.GetTempPath(), "gw_coretests_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(TempRoot);
        

        DataTests.Register(Add);
        InventoryTests.Register(Add);
        ResourceTests.Register(Add);
        WorldChangesTests.Register(Add);
        PileTests.Register(Add);
        Perf40Tests.Register(Add); // 0.40: merging piles, remembered placement checks
        Perf47Tests.Register(Add); // 0.47: dense city – same results, CPU and allocations per tick
        NetTests.Register(Add);
        SkinTests.Register(Add); // looks of the hero
        AuthorityTests.Register(Add);
        RemoteMotionTests.Register(Add);
        CraftingTests.Register(Add);
        VitalsTests.Register(Add);
        MealBuffTests.Register(Add); // 0.40: healing of meals, abilities that say why not
        BuildingTests.Register(Add);
        StationTests.Register(Add);
        EventBusTests.Register(Add);
        ModTests.Register(Add);
        ModManagerTests.Register(Add); // 0.18: mod manager, dependencies, data check
        AssetPackTests.Register(Add); // 0.18: asset packs (stage 45)
        WorldTimeTests.Register(Add);
        Onboard44Tests.Register(Add); // 0.44 (agent C): task list, first-time tips, key bar
        Onboard49Tests.Register(Add); // 0.49: chapters of the task list without dead ends, difficulty, wiki ages
        Warn44Tests.Register(Add); // 0.44 (agent D): warning column, number key rule
        Hud49Tests.Register(Add); // 0.49: HUD layout, stock colours, warnings that leave by themselves
        SeasonTests.Register(Add); // 0.19: seasons and weather level 2
        LevelTests.Register(Add);
        MachineTests.Register(Add);
        PowerTests.Register(Add);
        Power46Tests.Register(Add); // 0.46: required power
        Wonder46Tests.Register(Add); // 0.46: Weltenuhr
        FoundationTests.Register(Add);
        NavigationTests.Register(Add);
        LandRouteTests.Register(Add);
        HeroMove40Tests.Register(Add); // 0.40
        UnitTests.Register(Add); // 0.11: worker units
        UnitSimTests.Register(Add); // 0.12: many units
        InterestTests.Register(Add); // 0.20: network interest management
        CameraFocusTests.Register(Add); // 0.37: camera points (near test, anti-spying limit, interest)
        WideCamera47Tests.Register(Add); // 0.47 "Vogelschau": the free camera over the clan's land
        VillageTests.Register(Add); // 0.11
        TechTests.Register(Add); // 0.12: research and ages
        ResearchTests.Register(Add); // 0.15: research buildings, costs from the hero, storage fix, effect hooks
        ResearchTree44Tests.Register(Add); // 0.44 (agent F): research window as a tree per age tab
        JobTests.Register(Add); // 0.12: job board
        FoodTests.Register(Add); // 0.12: food chain and forestry
        ConstructionTests.Register(Add); // 0.13: construction flow
        ToolTests.Register(Add); // 0.13: tool durability, worker tool slots
        ToolMakingTests.Register(Add); // 0.15: workers make their own tools, rake slot
        MineTests.Register(Add); // 0.13: mine
        IronTests.Register(Add); // 0.34: iron veins, smelting, iron in research and upgrades
        TownCentreTests.Register(Add); // 0.13: water stock, well, drinking, withdraw
        CombatTests.Register(Add); // 0.14: enemies and combat
        DefenseTests.Register(Add); // 0.14: walls, gates, towers, building hit points
        GearSoundTests.Register(Add);
        ForestryTests.Register(Add); // 0.13: planting, work areas, stumps
        FieldCareTests.Register(Add); // 0.13: field care
        OrderTests.Register(Add); // 0.13: far placement, ordered workers, hero work
        WorkOrderTests.Register(Add); // orders by hand: places, reasons, building order, forester
        TerrainTests.Register(Add); // 0.13: terrain shape for building
        TerrainLevelTests.Register(Add); // 0.35: terrain levels, cliffs, conversion, mine snap
        CursorTests.Register(Add); // 0.13: cursor hotspots match the generator
        WorldNamesTests.Register(Add); // 0.13: world list in the main menu (rename, delete guard)
        HerdTests.Register(Add); // 0.14: animal husbandry
        RampTests.Register(Add); // 0.14: ramps (terrain edits)
        WorkerFoodTests.Register(Add); // 0.15: food as items, worker hunger
        ControlTests.Register(Add); // 0.15: controls, compass, placement look, age display
        ClickCommandTests.Register(Add); // the mouse scheme
        UpgradeTests.Register(Add); // 0.15: building upgrades, sawmill, entrances
        BuildingUiTests.Register(Add); // 0.15: building windows, player and village buildings, mill recipe
        ProfilerTests.Register(Add); // 0.15: in-game profiler statistics
        JobLogicTests.Register(Add); // 0.15: demand-driven gathering, store-blocked workers, stockpile caps
        IndustryTests.Register(Add); // 0.16: power poles, network cache, steam engine, powered industry
        CaveTests.Register(Add); // 0.16: caves, room generator, bosses, loot
        RuneTests.Register(Add); // 0.16: attribute schema, modifier pipeline, runes
        HeroSkillTests.Register(Add); // 0.16: experience, skill trees, equipment, abilities
        FactionTests.Register(Add); // 0.17: NPC factions and settlements, S3 tick, trade, raids
        WorldEventTests.Register(Add); // 0.17: events and chains
        EventTexts42Tests.Register(Add); // 0.42: no {placeholder} in event texts
        WikiTests.Register(Add); // 0.42: help wiki
        Texts49Tests.Register(Add); // 0.49: player texts
        KeyText43Tests.Register(Add); // 0.43: {key:action} placeholders, no fixed keys in texts
        IntelligenceTests.Register(Add); // 0.17: worker intelligence levels 3-4, rules, squads, rule alarm
        ScriptTests.Register(Add); // 0.18: script mods (sandbox, hooks, API)
        LoadBenchTests.Register(Add); // 0.19: load test, building index, separation, job board backlog (stage 47)
        AdminTests.Register(Add); // 0.19: backups, damaged saves, server config, admin commands
        WebAdminTests.Register(Add); // 0.42: web administration (login, sessions, CSRF, rate limit, HTTP)
        Crash39Tests.Register(Add); // 0.39: crash log
        Linux42Tests.Register(Add); // 0.42: German formats, UI scale damping, display driver, engine errors
        DiplomacyTests.Register(Add); // 0.19: player factions, ownership, stances, trade, PvP setting
        ClanTests.Register(Add); // 0.30: clans - members control everything like the leader, invitations, requests, ranks
        Rights49Tests.Register(Add); // 0.49: the host's clan, guests, land around foreign town centres
        MpRules49Rights.Register(Add); // 0.49: test rebuild – rights of every command between clans, over the message codec
        MpRules49Sync.Register(Add); // 0.49: test rebuild – one acts, mates, strangers and late joiners know the same
        Net49Tests.Register(Add); // 0.49: known servers, access, versions, chat channels
        Clan43Tests.Register(Add); // 0.43: start stock only for the first clan, founding wait, resting abandoned clans
        AiVillage47Tests.Register(Add); // 0.47: AI villages from abandoned clans (package D)
        AiRelations47Tests.Register(Add); // 0.47: AI villages trade, ally, attack, defend (package E)
        Join42Tests.Register(Add); // 0.42: server data folder, clan colours
        Guard43Tests.Register(Add); // 0.43: server hardening (packet and spam limits, password lockout, update checksums, atomic restore)
        Ident43Tests.Register(Add); // 0.43: player identity by a secret key per server
        AudioTests.Register(Add); // 0.19: situation audio (music state, ambience layers, loop bundling)
        Audio49Tests.Register(Add); // 0.49: mix, loops by sound, volume curve, music pieces
        SaveWriterTests.Register(Add); // 0.20: asynchronous saving (capture on the main thread, background writer)
        Save49Tests.Register(Add); // 0.49: failed and partial saves, rolling copies, damaged worlds, profiler names
        WorkerLevelTests.Register(Add); // 0.30: worker intelligence levels 0-2 (stage 31)
        TransportTests.Register(Add); // carriers
        Workers43Tests.Register(Add); // 0.43 (agent E): carry places by real load, no-way blocks, "Handwerk", store choice
        WorkerResearchTests.Register(Add); // 0.36: worker intelligence as village research
        Playtest36HTests.Register(Add); // 0.36: research costs, scout raid, harvest, event sounds, store history
        FarSimTests.Register(Add); // 0.30: stage 28, far machines, stations, power networks and millers (S1/S2)
        MilitaryTests.Register(Add); // 0.30: troops, Kaserne and Schießstand, commands, ranks
        MilitaryControlTests.Register(Add); // 0.34: stances, hold, patrol points, archers in towers
        FollowUpTests.Register(Add); // after an attack order
        RuinTests.Register(Add); // destroyed buildings
        RaidTests.Register(Add); // threat budget and raids
        Combat43Tests.Register(Add); // 0.43 combat fixes
        Balance49Tests.Register(Add); // 0.49 economy and balance
        Combat49Tests.Register(Add); // 0.49 raids, targets, dodge roll, fair defeat
        Caves49Tests.Register(Add); // 0.49 finding caves, themes, uses for gold and crystals, late gear
        Troops44Tests.Register(Add); // 0.44 (agent B): troops from data/troops.json, attack order on foreign heroes
        Ages44Tests.Register(Add); // 0.44 (agent A): values per age from ages.json, threat line of the town centre
        Population45Tests.Register(Add); // 0.45 (agent P): population limit per age and world option
        HeroLeader45Tests.Register(Add); // 0.45 (agent B): the hero as leader
        Ages45Tests.Register(Add); // 0.45 (agent A): seven ages without dead ends, save format
        Cave45Tests.Register(Add); // 0.45 (agent C): cave levels by distance, more caves in bigger worlds
        OreMap45Tests.Register(Add); // 0.45 (agent Q): ore map, gold only where the clan explored
        Drones46Tests.Register(Add); // 0.46 (package E): drones, worker level 5
        Drill46Tests.Register(Add); // 0.46 (package C): Bohrturm, deposits
        TownTests.Register(Add); // faction towns
        SiegeTests.Register(Add); // 0.33: Stall, Reiter, Rammbock, unlocks, warbands
        LateMilitary46Tests.Register(Add); // 0.46: Kanonenturm, Teslaturm, Kampfdrohne, late raids, steam at night
        Castle45Tests.Register(Add); // 0.45: Armbrustschützen, Ritter, Katapult, Burg
        ConquestTests.Register(Add); // 0.34: camp and settlement sieges, surrender, tribute
        ChatCommandTests.Register(Add); // 0.31: permissions, command registry, completion, /help pages, rich chat
        ScriptChat50Tests.Register(Add); // 0.50: fixed course of scripts and chat before and after they got classes of their own
        WallTests.Register(Add); // 0.31: wall joints, the hero's line building, stone defence, upgrade costs by age, ramp site
        WeatherRampTests.Register(Add); // 0.31: gradual weather (staged ramps, event storms, clients follow)
        BuildingWindowTests.Register(Add); // 0.31: building windows, watchtower crew, soldiers apart, stock categories, tooltip wrap
        WaypointTests.Register(Add); // 0.32: map waypoints (sharing, clans, rights, marker post, late join, chat, save)
        ClearMarkTests.Register(Add); // 0.39: trees and rocks marked with the demolish tool
        Ping42Tests.Register(Add); // 0.42: signals to the clan, going through a cave mouth or exit by standing in it
        MinimapTests.Register(Add); // 0.33: corner minimap and the waypoint list
        GeneratorTests.Register(Add); // 0.32: generators 10 kW, upgrades, fuel lit at once, on/off switch
        WeatherTextTests.Register(Add); // 0.33: the clock shows the weather as it looks during a change
        ClanEventTests.Register(Add); // 0.33: world events per team (clan)
        UnitStrikeTests.Register(Add); // 0.33: workers' and soldiers' blows land after their wind-up
        ResearchPerkTests.Register(Add); // 0.34: Wetterkunde (forecast), Gedankenlenkung (no reach limit)
        Buildings34Tests.Register(Add); // 0.34: buildings and workers (hero only on the field, inside work, sleeping, timed tear-down)
        WeaponTests.Register(Add); // 0.34: hero gear slots, bow and arrows, Waffenwerkbank, Waffenschmiede, troops pay weapons
        UiTableTests.Register(Add); // 0.36: cost/effect tables, real research totals, food per piece, display texts
        ReleaseAssetTests.Register(Add); // 0.35: player builds (asset names, build_info.txt)
        Buildings36Tests.Register(Add); // 0.36: gates at 45°, wrecked buildings below 20 %, Flechtzaun
        World42Tests.Register(Add); // 0.42: bushes give wood, rarer rain, nature ignores levelling, cave mouths in view
        PortalTests.Register(Add); // 0.37: portals (travel, Heimportal, fee, range, placement, units, bandits)
        PortalTests38.Register(Add); // 0.38: portal trips saved, edge cases, raiders and wolves attack portals
        PortalTests40.Register(Add); // 0.40: portals 6×3 (migration), walk-in, warm-up, arrival in front of the gate
        PortalTests42.Register(Add); // 0.42: portal names, levels (range), placement distances
        Portals50Tests.Register(Add); // 0.50: fixed course over everything the portals do
        Perf51Tests.Register(Add); // 0.51: garbage of a wall line, ground tiles and paths
        Windows36Tests.Register(Add); // 0.36: items into a worker, "Rausholen" from buildings
        Combat36Tests.Register(Add); // 0.36: arrows hurt on arrival, walls block archers, safe respawn, spear reach, rams out of walls
        Economy40Tests.Register(Add); // 0.40: goods of a tear-down, fuels of the steam engine, mine focus, collective upgrades
        Payments39Tests.Register(Add); // 0.39: payments from stockpile + backpack, builders with full hands
        Economy36Tests.Register(Add); // 0.36: building priority, switched-off products, store handling time and levels, reserved upgrade materials
        WorkerAi36Tests.Register(Add); // 0.36: worker AI (felling bags, fleeing, slopes, forest areas, wait reasons)
        WarAcademyTests.Register(Add); // 0.37: Kriegsakademie (all military research), troop buildings only train, old jobs
        BuildingSizes39Tests.Register(Add); // 0.39: Kriegsakademie 6×6, Holzfällerhütte 4×4, doubled wood prices, refunds of what was paid
        BuildingSizes37Tests.Register(Add); // building sizes and model scales
        Walls40Tests.Register(Add); // 0.40: one stone wall, z-fighting scan
        WaysTests.Register(Add); // 0.37: "Wege und Ebenen" (wall walks, stone stairs and ramps, paths, levelling)
        Night51Tests.Register(Add); // 0.51: fast-forward to the morning, evening rest per village
        Crossbow52Tests.Register(Add); // 0.52: the hero shoots the crossbow
        Speed44Tests.Register(Add); // 0.44: game speed, paths in the path search, Feierabend, carriers not from the own building
        FixedTickTests.Register(Add); // 0.37: fixed-step simulation, ticks on events, timings in ticks
        Area38Tests.Register(Add); // 0.38: work area radius (levels, centre clamp, saved), saplings only on even ground
        Smith38Tests.Register(Add); // 0.38: clickable Holzfällerhütte (door), the smith works inside the Waffenschmiede
        Crafts45Tests.Register(Add); // 0.45: Ziegelei, Weberei, tools in workshops
        Gold51Tests.Register(Add); // 0.51: what gold is for
        Industry46Tests.Register(Add); // 0.46: Mechanikwerkstatt, Hochofen, Fabrik
        Smelt39Tests.Register(Add); // 0.39: Schmelze and Köhlerei (fuel order, wood reserve)
        FacingTests.Register(Add); // workers look at what they work on
        DoorRulesTests.Register(Add); // towers turn their door, no door is shut in
        Entrances39Tests.Register(Add); // 0.39: units use the entrance side of every building; the toolmaker works inside
        BiomeTests.Register(Add); // biomes: where they lie, trails, rocks, ice, growth, wells
        MapTypeTests.Register(Add); // 0.40: map types (Mittelmeer, Inselwelt), enemies start where they can walk
        MineBody38Tests.Register(Add); // 0.38: mine body (rock fill behind a mine is solid; paths go around)
        Ui40Tests.Register(Add); // 0.40: name Gnomeworks, build menu order and tags, "Hergestellt in", "Rausholen", look-only from afar
        BuildMenu44Tests.Register(Add); // 0.44 (agent E): build menu groups and the age rule of its cards
        WaterTests.Register(Add); // 0.40: water depth, shore rule, routes, boats
        ShipTests.Register(Add); // 0.40: piers, harbour, ships
        CaveRaids53Tests.Register(Add); // 0.53: soldiers clear caves
        ShipTrade52Tests.Register(Add); // 0.52: trading ships
        Fishing40Tests.Register(Add); // 0.40: the fisher with boats
        Boats50Tests.Register(Add); // 0.50: fixed courses of boats and fishers
        Ui42CTests.Register(Add); // 0.42 (agent C): sawmill wood reserve, little experience for fences, short build menu texts
        Handcarts45Tests.Register(Add); // 0.45: handcarts of the carriers
        Housing45Tests.Register(Add); // 0.45: house levels, needs, house bonus
        Site49Tests.Register(Add); // 0.49: sites at once, clearing, refunds, undo, lines
        Housing46Tests.Register(Add); // 0.46: Mietshaus, Wohnblock, electricity as a need, reach of the way to bed
        InventoryPair54Tests.Register(Add); // 0.54
        Windows49Tests.Register(Add); // 0.49: windows and map
        Delivery49Tests.Register(Add); // 0.49: updates and world format, leftovers, bug report, licences, release scripts, first mod
        Lang49Tests.Register(Add); // 0.49: English version (Lang49.cs, tools/LangTool, data/lang/en)
        Controls49Tests.Register(Add); // 0.49: keys, UI size, window, background, map colours
        Workers49Tests.Register(Add); // 0.49: famine recovery, night hours, idle reasons, Stopp, order queue, formations, names
        TourRules49Tests.Register(Add); // 0.49: numbers and fights that only slow tour steps proved

        // Quiet by default: "ALLES OK" or only the failed tests. Everything the tests print goes to the log file
        // (GW_CORETESTS_LOG, default %TEMP%/gw_coretests.log).
        int passed = 0, failed = 0;
        var console = Console.Out;
        string logPath = Environment.GetEnvironmentVariable("GW_CORETESTS_LOG") is { Length: > 0 } lp ? lp : Path.Combine(Path.GetTempPath(), "gw_coretests.log");
        var log = new StringWriter();
        Console.SetOut(log);
        string only = Environment.GetEnvironmentVariable("CORETESTS_ONLY"); // 0.30: run only tests whose name contains this
        // 0.46: "i/n" = every n-th test from i (RunShards starts the processes).
        string[] shard = (Environment.GetEnvironmentVariable("CORETESTS_SHARD") ?? "").Split('/');
        int part = 0, parts = 1;
        if (shard.Length == 2 && int.TryParse(shard[0], out int si) && int.TryParse(shard[1], out int sn) && sn > 0) (part, parts) = (si, sn);
        int index = 0;
        foreach (var (name, body) in Tests)
        {
            if (index++ % parts != part) continue;
            if (!string.IsNullOrEmpty(only) && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Gnomeworks.Game.CaveRaidRules.HeroEntersForTest = true; // 0.53: the tests of the inside of caves
            try
            {
                LoadRealData();
                body();
                passed++;
                Console.WriteLine($"PASS {name}{(watch.Elapsed.TotalSeconds >= 5 ? FormattableString.Invariant($" ({watch.Elapsed.TotalSeconds:0} s)") : "")}");
            }
            catch (Exception e)
            {
                failed++;
                string msg = e is AssertException ? e.Message : e.ToString();
                Console.WriteLine($"FAIL {name}: {msg}");
                console.WriteLine($"FAIL {name}: {(msg.Length > 400 ? msg[..400] + " …" : msg)}");
            }
        }

        try { Directory.Delete(TempRoot, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        Console.WriteLine($"{passed + failed} tests: {passed} passed, {failed} failed");
        Console.SetOut(console);
        try { File.WriteAllText(logPath, log.ToString()); } catch (IOException) { logPath = "-"; }
        Console.WriteLine(failed == 0 && passed > 0 ? $"ALLES OK ({passed} Core-Tests)" : $"{failed} von {passed + failed} Core-Tests gescheitert (Log: {logPath})");
        return failed == 0 && passed > 0 ? 0 : 1;
    }

    /// <summary>
    /// 0.46: CORETESTS_SHARDS=n runs the tests in n processes side by side (the databases are static, so threads would not do)
    /// and prints one summary. Each part must pass at least one test.
    /// </summary>
    static int RunShards(string[] args, int shards)
    {
        var running = new List<(System.Diagnostics.Process Process, System.Threading.Tasks.Task<string> Output)>();
        for (int i = 0; i < shards; i++)
        {
            var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath) { RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8, UseShellExecute = false };
            foreach (string a in args) start.ArgumentList.Add(a);
            start.Environment.Remove("CORETESTS_SHARDS");
            start.Environment["CORETESTS_SHARD"] = $"{i}/{shards}";
            start.Environment["GW_CORETESTS_LOG"] = Path.Combine(Path.GetTempPath(), $"gw_coretests_part{i}_{Environment.ProcessId}.log");
            var p = System.Diagnostics.Process.Start(start);
            running.Add((p, p.StandardOutput.ReadToEndAsync()));
        }
        int passed = 0;
        bool ok = true;
        foreach (var (p, output) in running)
        {
            string text = output.Result;
            p.WaitForExit();
            var m = System.Text.RegularExpressions.Regex.Match(text, @"ALLES OK \((\d+) Core-Tests\)");
            if (p.ExitCode == 0 && m.Success) passed += int.Parse(m.Groups[1].Value);
            else
            {
                ok = false;
                Console.Write(text.Length > 0 ? text : $"FAIL part without output (exit code {p.ExitCode})\n");
            }
        }
        Console.WriteLine(ok ? $"ALLES OK ({passed} Core-Tests)" : "Core-Tests gescheitert");
        return ok ? 0 : 1;
    }

    static void Add(string name, Action body) => Tests.Add((name, body));

    /// <summary>Loads the real data files into the static databases (every test starts from them).</summary>
    public static void LoadRealData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(DataFolder, "items.json")));
        ResourceDatabase.LoadFromJson(File.ReadAllText(Path.Combine(DataFolder, "resources.json")));
        Balancing.Current = Balancing.FromJson(File.ReadAllText(Path.Combine(DataFolder, "balancing.json")));
        TroopDatabase.LoadFromJson(File.ReadAllText(Path.Combine(DataFolder, "troops.json"))); // 0.44: troop kinds
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(DataFolder, "ages.json"))); // 0.44: upgrade costs, threat and store times by age
    }

    /// <summary>A fresh empty folder below the temp root.</summary>
    public static string NewTempFolder(string name)
    {
        string path = Path.Combine(TempRoot, name + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>../../data relative to this project, found by walking up from the binary and the working directory.</summary>
    static string FindDataFolder()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "data");
                if (File.Exists(Path.Combine(candidate, "items.json"))) return candidate;
                dir = dir.Parent;
            }
        }
        return null;
    }
}

public sealed class AssertException : Exception
{
    public AssertException(string message) : base(message) { }
}

public static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new AssertException(message);
    }

    public static void False(bool condition, string message) => True(!condition, message);

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new AssertException($"{message}: expected <{expected}>, got <{actual}>");
    }

    public static void Near(double expected, double actual, double tolerance, string message)
    {
        if (!(Math.Abs(expected - actual) <= tolerance))
            throw new AssertException($"{message}: expected {expected} ± {tolerance}, got {actual}");
    }

    public static void Throws<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception e)
        {
            throw new AssertException($"{message}: expected {typeof(TException).Name}, got {e.GetType().Name}");
        }
        throw new AssertException($"{message}: expected {typeof(TException).Name}, nothing thrown");
    }
}
