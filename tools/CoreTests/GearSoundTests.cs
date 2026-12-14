using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>The sounds of the own hero's gear: put on, taken off, broken (GearSounds, HeroGearEvent).</summary>
public static class GearSoundTests
{
    const int Me = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("gearsounds: equip, take off and break reach the own hero once; joining is silent; every sound has a file", Events);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public List<HeroGearEvent> Take(int netId)
        {
            Assert.True(Sent.All(s => s.E is not HeroGearEvent || s.To == netId), "only to the own hero");
            var list = Sent.Select(s => s.E).OfType<HeroGearEvent>().ToList();
            Sent.Clear();
            return list;
        }
    }

    static void Events()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        EquipmentDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "equipment.json")));
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(1), new PileStore(), null) { Sink = sink, Events = new EventBus(), Village = new VillageStore(), AllowDebugCommands = true };
        var inv = new Inventory(10);
        inv.Add("item.stone_axe", 1);
        a.AddPlayer(Me, inv, 0, 0);
        a.AddPlayer(Me + 1, new Inventory(10), 5, 0);
        a.Tick(0.05);
        Assert.Equal(0, sink.Take(Me).Count, "the start kit goes into its slots silently");
        int Slot(string item) => Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == item);
        inv.Add("item.sword", 1);
        a.Handle(Me, new EquipCommand(Slot("item.sword")));
        Assert.Equal(GearSounds.EquipMetal, GearSounds.Of(sink.Take(Me).Single().Change, "item.sword"), "a sword rings");
        a.Handle(Me, new UnequipGearCommand(GearRules.Weapon));
        Assert.Equal(GearSounds.Unequip, GearSounds.Of(sink.Take(Me).Single().Change, "item.sword"), "taken off");
        inv.Add("item.hide_cap", 1);
        a.Handle(Me, new EquipCommand(Slot("item.hide_cap")));
        var cap = sink.Take(Me).Single();
        Assert.Equal(GearSounds.EquipCloth, GearSounds.Of(cap.Change, cap.Item), "a cap rustles");
        a.Handle(Me, new UnequipCommand(EquipmentRules.SlotOf("item.hide_cap")));
        Assert.Equal(GearChange.Off, sink.Take(Me).Single().Change, "cap off");
        Assert.Equal(GearSounds.EquipWood, GearSounds.Of(GearChange.On, "item.stone_axe"), "a tool has a wooden handle");
        Assert.Equal(GearSounds.Break, GearSounds.Of(GearChange.Broken, "item.stone_axe"), "a broken one snaps");
        foreach (var id in GearSounds.All)
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "audio", "sfx", id + ".wav")), $"{id}.wav");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new HeroGearEvent(GearChange.Broken, "item.stone_axe"))), out var m, out string err)
                    && ((EventMsg)m).Event is HeroGearEvent { Change: GearChange.Broken, Item: "item.stone_axe" }, $"decodes: {err}");
    }
}
