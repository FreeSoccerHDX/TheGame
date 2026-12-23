using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.32 (agent B): fuel generators – 16 kW (0.49), upgrades, fuel lit at once (no take-out exploit), on/off switch, save.</summary>
public static class GeneratorTests
{
    const int Me = NetConst.HostNetId;
    const string Gen = PowerRules.BurnerGenerator, Pole = PowerRules.Pole, Lamp = PowerRules.Lamp;

    public static void Register(Action<string, Action> add)
    {
        add("generator: Holzgenerator 16 kW, upgrades 24 / 32 kW with ×1.5 / ×2 burn time, upgrade texts", Balance);
        add("generator: put-in fuel is lit at once; taking the rest out keeps the burning item and its power (no exploit)", NoTakeBackExploit);
        add("generator: the burning item runs down only while power is drawn, then the next item is lit", BurnsDown);
        add("generator: Deaktiviert keeps fuel and the burning item, delivers and burns nothing; Aktiviert again; other teams refused", OnOff);
        add("generator: BurnItem, BurnLeft and Off survive clone, net, save and the async capture", SaveRoundTrip);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static (GameAuthority A, Sink S, Inventory Inv) Setup()
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(31), new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 5f, FarSimEnabled = false,
        };
        a.AddPlayer(Me, inv, 0, -1.5);
        return (a, sink, inv);
    }

    static Building Place(GameAuthority a, string def, int x, int z, int team = VillageRules.DefaultTeam)
    {
        var b = new Building { Def = def, X = x, Z = z, Owner = "p1", Team = team };
        if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
        return a.Buildings.Add(b);
    }

    static void Run(GameAuthority a, double seconds, double step = 0.25)
    {
        for (double t = 0; t < seconds - 1e-9; t += step) a.Tick(step);
    }

    static (Building Gen, Building Lamp) Grid(GameAuthority a)
    {
        var g = Place(a, Gen, 0, 0);
        Place(a, Pole, 2, 0);
        var lamp = Place(a, Lamp, 3, 0);
        return (g, lamp);
    }

    static int Slot(Inventory inv, string item) => Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == item);

    static void Balance()
    {
        Setup();
        var def = BuildingDatabase.Get(Gen);
        Assert.Equal(16f, def.PowerOutput, "plain Holzgenerator gives 16 kW (10 before 0.49)");
        Assert.True(UpgradeRules.CanUpgrade(def) && GeneratorRules.UpgradesEfficiency(def), "the Holzgenerator can be upgraded");
        // 0.33: the steam engine's upgrades raise output and burn time too (one stoker at every level).
        var steam = BuildingDatabase.Get(PowerRules.SteamEngine);
        Assert.True(GeneratorRules.UpgradesEfficiency(steam) && UpgradeRules.CanUpgrade(steam), "0.33: steam engine upgrades its output");
        float[] steamKw = { 50, 70, 90 };
        double[] steamLog = { 30, 37.5, 45 };
        var se = new Building { Def = steam.Id };
        for (int tier = 0; tier < 3; tier++)
        {
            se.Tier = tier;
            Assert.Near(steamKw[tier], GeneratorRules.Output(se, steam), 1e-4, $"steam level {tier + 1} kW");
            Assert.Near(steamLog[tier], PowerRules.FuelSecondsOf(se, steam, "item.wood"), 1e-6, $"steam level {tier + 1} seconds per log");
            Assert.Equal(1, UpgradeRules.WorkerSlots(se, steam), $"steam level {tier + 1}: one stoker");
        }
        se.Tier = 0;
        string steamText = UpgradeRules.EffectText(se, steam);
        Assert.True(steamText.Contains("Leistung 50 → 70 kW") && !steamText.Contains("Arbeiter"), "steam upgrade text: " + steamText);
        Assert.True(GeneratorRules.IsFuelGenerator(BuildingDatabase.Get(PowerRules.SteamEngine)), "but it is a fuel generator (switch, bar)");
        var b = new Building { Def = Gen };
        float[] kw = { 16, 24, 32 };
        double[] wood = { 60, 90, 120 };
        for (int tier = 0; tier < 3; tier++)
        {
            b.Tier = tier;
            Assert.Near(kw[tier], GeneratorRules.Output(b, def), 1e-4, $"level {tier + 1} kW");
            Assert.Near(wood[tier], PowerRules.FuelSecondsOf(b, def, "item.wood"), 1e-6, $"level {tier + 1} wood seconds");
        }
        b.Tier = 0;
        Assert.True(UpgradeRules.EffectText(b, def).Contains("Leistung 16 → 24 kW") && !UpgradeRules.EffectText(b, def).Contains("Arbeiter"), "upgrade text: " + UpgradeRules.EffectText(b, def));
        // energy per log grows with the level: 960 → 2160 → 3840 kJ
        Assert.True(16 * 60 < 24 * 90 && 24 * 90 < 32 * 120, "more power per log");
        // a real upgrade raises the network supply
        var (a, _, _) = Setup();
        var (g, lamp) = Grid(a);
        a.InsertInto(g, "item.wood", 2);
        a.RecomputePower();
        Assert.Near(16, a.PowerNetwork(lamp).Supply, 1e-4, "network 16 kW");
        g.Tier = 2;
        a.RecomputePower();
        Assert.Near(32, a.PowerNetwork(lamp).Supply, 1e-4, "level 3: 32 kW");
        Assert.Near(32, PowerInfo.Of(lamp, a.Buildings.All)?.Supply ?? -1, 1e-4, "client info uses the level too");
    }

    static void NoTakeBackExploit()
    {
        var (a, _, inv) = Setup();
        var (g, lamp) = Grid(a);
        inv.Add("item.sticks", 3);
        a.Handle(Me, new StorageTransferCommand(g.Id, true, Slot(inv, "item.sticks"), -1, 0));
        Assert.Equal("item.sticks", g.BurnItem, "one stick burns right after putting it in");
        Assert.Near(15, g.BurnLeft, 1e-4, "a full stick (15 s)");
        Assert.Equal(2, GameAuthority.StoredCount(g, "item.sticks"), "it left the storage");
        int slot = g.Storage.First(s => s.Count > 0).Slot;
        a.Handle(Me, new StorageTransferCommand(g.Id, false, slot, -1, 0));
        Assert.Equal(2, inv.Count("item.sticks"), "only the stored two come back");
        Assert.Equal(0, GameAuthority.StoredCount(g, "item.sticks"), "storage empty");
        Run(a, 1);
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "the burning stick still powers the lamp");
        // putting the two back in does not light a second one while one burns
        a.Handle(Me, new StorageTransferCommand(g.Id, true, Slot(inv, "item.sticks"), -1, 0));
        Assert.Equal(2, GameAuthority.StoredCount(g, "item.sticks"), "back in the storage, waiting");
        Run(a, 15);
        Assert.Equal(1, GameAuthority.StoredCount(g, "item.sticks"), "the next stick was lit when the first was used up");
        // the 3 sticks give exactly 45 s, however often they are taken out and put back
        int burned = 0;
        a.FuelBurned += (b, item) => burned++;
        for (int i = 0; i < 6; i++)
        {
            if (g.Storage.Any(s => s.Count > 0))
            {
                a.Handle(Me, new StorageTransferCommand(g.Id, false, g.Storage.First(s => s.Count > 0).Slot, -1, 0));
                a.Handle(Me, new StorageTransferCommand(g.Id, true, Slot(inv, "item.sticks"), -1, 0));
            }
            Run(a, 5);
        }
        Run(a, 20);
        Assert.Equal(1, burned, "one more stick lit in the 50 s");
        Assert.True(g.BurnItem == null && g.BurnLeft == 0, "all burnt");
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "dark after 45 s");
    }

    static void BurnsDown()
    {
        var (a, _, _) = Setup();
        var (g, lamp) = Grid(a);
        a.InsertInto(g, "item.wood", 2);
        Assert.Equal("item.wood", g.BurnItem, "lit by InsertInto too");
        a.IsConsumerActive = b => false; // nobody draws power
        Run(a, 30);
        Assert.Near(60, g.BurnLeft, 1e-4, "no demand: it glows, nothing burns");
        Assert.Near(1, g.Power, 1e-6, "ready (shows as running)");
        a.IsConsumerActive = null;
        Run(a, 50);
        Assert.Near(10, g.BurnLeft, 0.3, "50 s of demand used 50 s");
        Run(a, 20);
        Assert.True(g.BurnItem == "item.wood" && Math.Abs(g.BurnLeft - 50) < 0.3 && GameAuthority.StoredCount(g, "item.wood") == 0, $"second log lit with the rest ({g.BurnLeft})");
        Assert.Near(50.0 / 60.0, PowerRules.BurnShare(g, BuildingDatabase.Get(Gen)), 0.01, "bar share");
        Run(a, 51);
        Assert.True(g.BurnItem == null && g.Power < 0.01f && a.PowerSatisfaction(lamp) < 0.01f, "out of fuel: cold");
        // level 3: a log burns 120 s
        g.Tier = 2;
        a.InsertInto(g, "item.wood", 1);
        Run(a, 100);
        Assert.True(g.BurnItem != null && a.PowerSatisfaction(lamp) > 0.99f, "level 3 log still burns after 100 s");
    }

    static void OnOff()
    {
        var (a, sink, _) = Setup();
        var (g, lamp) = Grid(a);
        a.InsertInto(g, "item.planks", 3);
        Run(a, 5);
        Assert.Near(5, g.BurnLeft, 0.3, "5 s of a plank (10 s since 0.49) burnt");
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "on");
        bool? switched = null;
        a.GeneratorSwitched += (b, on) => switched = on;
        a.Handle(Me, new SetGeneratorCommand(g.Id, false));
        Assert.True(g.Off && switched == false, "switched off by the command");
        Assert.True(sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == g.Id && e.Building.Off), "goes out to everybody");
        Run(a, 60);
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "off: no power");
        Assert.Near(0, g.Power, 1e-6, "off: shows idle");
        Assert.Near(5, g.BurnLeft, 0.3, "off: the burning plank waits");
        Assert.Equal(2, GameAuthority.StoredCount(g, "item.planks"), "off: fuel kept");
        a.InsertInto(g, "item.sticks", 1);
        Assert.Equal("item.planks", g.BurnItem, "off: nothing new is lit");
        a.Handle(Me, new SetGeneratorCommand(g.Id, true));
        Run(a, 1);
        Assert.True(!g.Off && a.PowerSatisfaction(lamp) > 0.99f, "on again: power");
        // a generator burnt out while off lights nothing until switched on
        a.Handle(Me, new SetGeneratorCommand(g.Id, false));
        g.BurnItem = null;
        g.BurnLeft = 0;
        Run(a, 1);
        Assert.True(g.BurnItem == null, "off: stays cold");
        a.Handle(Me, new SetGeneratorCommand(g.Id, true));
        Assert.Equal("item.planks", g.BurnItem, "switching on lights at once");
        // another team's generator: refused
        var foreign = Place(a, Gen, 10, 10, team: 7);
        sink.Events.Clear();
        a.Handle(Me, new SetGeneratorCommand(foreign.Id, false));
        Assert.False(foreign.Off, "other team's generator not switched");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == GeneratorRules.TextNotOwn), "notice: not yours");
        // a lamp is no generator
        Assert.False(a.SetGenerator(0, lamp.Id, false), "a lamp has no switch");
    }

    static void SaveRoundTrip()
    {
        var (a, _, _) = Setup();
        var (g, _) = Grid(a);
        a.InsertInto(g, "item.wood", 2);
        Run(a, 3);
        a.SetGenerator(0, g.Id, false);
        Assert.True(g.Off && g.BurnItem == "item.wood" && g.BurnLeft > 50, "state");
        var c = g.Clone();
        Assert.True(c.Off && c.BurnItem == g.BurnItem && c.BurnLeft == g.BurnLeft, "clone");
        var bytes = NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(g.Clone(), 1)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _), "decodes");
        var n = ((msg as EventMsg)?.Event as BuildingUpsertEvent)?.Building;
        Assert.True(n != null && n.Off && n.BurnItem == "item.wood" && Math.Abs(n.BurnLeft - g.BurnLeft) < 1e-4, "net keeps it");
        var cmd = NetCodec.Encode(new CommandMsg(new SetGeneratorCommand(g.Id, true)));
        Assert.True(NetCodec.TryDecode(cmd, out var cm, out _) && (cm as CommandMsg)?.Command is SetGeneratorCommand { On: true }, "command round trip");
        string dir = Path.Combine(Program.TempRoot, "gen_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        a.Buildings.Save(dir);
        var store = new BuildingStore();
        store.Load(dir);
        var back = store.Get(g.Id);
        Assert.True(back != null && back.Off && back.BurnItem == "item.wood" && Math.Abs(back.BurnLeft - g.BurnLeft) < 1e-4, "save keeps it");
        Assert.Equal(1, GameAuthority.StoredCount(back, "item.wood"), "stored fuel kept");
        var cap = a.Buildings.CaptureSave(dir);
        Assert.True(cap.Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        // an old save without the fields: cold, on – lights from the storage on the next balance
        var old = new Building { Def = Gen, Storage = new List<SlotData> { new() { Slot = 0, Item = "item.wood", Count = 1 } } };
        Assert.True(old.BurnItem == null && !old.Off, "defaults");
        Assert.False(System.Text.Json.JsonSerializer.Serialize(new Building { Def = Gen }).Contains("Burn"), "defaults are not written");
    }
}
