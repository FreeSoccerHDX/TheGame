using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.42 (playtest): event popups and the chronicle never show a {placeholder} – every event and answer fired
/// with a village, without one and with enemies off; spawn events that cannot happen are not rolled.</summary>
public static class EventTexts42Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("event texts 0.42: Fill never leaves a {placeholder} (fallback words, unknown ones removed)", Fill);
        add("event texts 0.42: every event and answer, with and without village and enemies, shows no {placeholder}", AllEvents);
        add("event texts 0.42: a lone scout is not rolled without town centre, with enemies off or while raids are not allowed", NotRolled);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class NullSink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    /// <summary>The databases are static: a test reads them only after this, whatever ran before it (or nothing did).</summary>
    static void LoadData()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
    }

    static GameAuthority Setup(bool village, EnemyMode mode, bool spawning = false)
    {
        LoadData();
        var a = new GameAuthority(new WorldChanges(42) { Now = 1000 }, new PileStore(), new NoNodes())
        {
            Sink = new NullSink(), Events = new EventBus(), EnemySpawning = spawning, RandomEvents = false, AllowDebugCommands = true,
            Clock = new WorldClock(42, 30) { Frozen = false }, EnemyMode = mode,
        };
        a.Village = new VillageStore();
        a.AddPlayer(Me, new Inventory(8), 0, 0);
        if (village)
        {
            a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
            a.SeedStartStock(Team);
        }
        foreach (var item in new[] { "item.wood", "item.stone", "item.iron_ore", "item.gold_nugget", VillageRules.Food, VillageRules.Water })
            a.Village.Add(Team, item, 5000);
        return a;
    }

    static void Check(EventEntry e, string where)
    {
        Assert.True(e != null, $"{where}: fired");
        var texts = new List<string> { e.Title, e.Text, e.Result };
        texts.AddRange(e.Choices ?? new List<string>());
        texts.AddRange(e.Effects ?? new List<string>());
        foreach (var t in texts)
            Assert.False(EventRules.HasPlaceholder(t), $"{where} ({e.Event}): placeholder shown in \"{t}\"");
    }

    static void Fill()
    {
        Assert.Equal("Ein Späher schleicht in der Nähe um das Dorf.", EventRules.Fill("Ein Späher schleicht {where} um das Dorf.", new Dictionary<string, string>()), "where fallback");
        Assert.Equal("Ein Späher schleicht im Norden um das Dorf.", EventRules.Fill("Ein Späher schleicht {where} um das Dorf.", new Dictionary<string, string> { ["where"] = "im Norden" }), "where filled");
        Assert.Equal("Etwas fehlt.", EventRules.Fill("Etwas {foo} fehlt.", null), "unknown removed, no double space");
        Assert.False(EventRules.HasPlaceholder(EventRules.Fill("{count} Wölfe {where}, {cave} {amount} {item}", null)), "all known fallbacks");
        Assert.True(EventRules.HasPlaceholder("x {where} y") && !EventRules.HasPlaceholder("x { y }"), "HasPlaceholder");
    }

    static void AllEvents()
    {
        var cases = new (string Name, bool Village, EnemyMode Mode, bool Spawning)[]
        {
            ("village", true, EnemyMode.Normal, false),
            ("village, raids on", true, EnemyMode.Normal, true),
            ("no town centre", false, EnemyMode.Normal, false),
            ("enemies off", true, EnemyMode.Off, false),
        };
        LoadData();
        var ids = EventDatabase.All.Select(d => d.Id).ToList();
        Assert.True(ids.Count > 0, "events loaded");
        foreach (var c in cases)
        {
            foreach (var id in ids)
            {
                var def = EventDatabase.Get(id);
                var a = Setup(c.Village, c.Mode, c.Spawning);
                var e = a.FireEvent(def.Id);
                Check(e, c.Name);
                for (int opt = 0; opt < def.Choices.Count; opt++)
                {
                    var b = Setup(c.Village, c.Mode, c.Spawning);
                    var q = b.FireEvent(def.Id);
                    Assert.True(b.DecideEvent(Me, q.Id, opt), $"{c.Name}: {def.Id} answer {opt} taken");
                    Check(q, $"{c.Name}, answer {opt}");
                }
            }
        }
    }

    static void NotRolled()
    {
        LoadData();
        var scout = EventDatabase.Get("event.bandit_lone_scout");
        Assert.True(scout != null, "lone scout exists");
        Assert.True(Setup(true, EnemyMode.Normal).EventCanHappen(scout, Team), "with village: may come");
        Assert.False(Setup(false, EnemyMode.Normal).EventCanHappen(scout, Team), "no town centre: not rolled");
        Assert.False(Setup(true, EnemyMode.Off).EventCanHappen(scout, Team), "enemies off: not rolled");
        var storm = EventDatabase.Get("event.storm");
        Assert.True(Setup(false, EnemyMode.Off).EventCanHappen(storm, Team), "a storm comes anyway");
    }
}
