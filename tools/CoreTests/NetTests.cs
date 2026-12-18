using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Protocol round trips (every message, command, event, a snapshot) and the Godot-free network rules.</summary>
public static class NetTests
{
    static readonly ResourceId Tree = new(ResourceKind.Tree, 12, -7);
    static readonly ResourceId Rock = new(ResourceKind.Rock, -3, 4);

    public static void Register(Action<string, Action> add)
    {
        add("net: every message survives encode/decode", Messages);
        add("net: every command survives encode/decode", Commands);
        add("net: every event survives encode/decode", Events);
        add("net: snapshot with nodes and piles survives encode/decode", Snapshot);
        add("net: ResourceId is written as its text form only", ResourceIdText);
        add("net: large messages are compressed and still decode", Compression);
        add("net: garbage, unknown types and empty packets are refused", Garbage);
        add("net: handshake checks version, id, name, full, duplicates", Handshake);
        add("net: names are trimmed, cleaned and cut to 24 characters", Names);
        add("net: movement plausibility (speed, slack, NaN, long gaps)", Movement);
        add("net: colours are unique, host keeps 0", Colours);
        add("net: address parsing (host, host:port, IPv6)", Addresses);
    }

    static T RoundTrip<T>(T message) where T : NetMessage
    {
        byte[] bytes = NetCodec.Encode(message);
        Assert.True(NetCodec.TryDecode(bytes, out var decoded, out string error), $"{typeof(T).Name} decodes ({error})");
        Assert.True(decoded is T, $"{typeof(T).Name} keeps its type (got {decoded?.GetType().Name})");
        Assert.Equal(NetCodec.ToJson(message), NetCodec.ToJson(decoded), $"{typeof(T).Name} same JSON after the round trip");
        return (T)decoded;
    }

    static MoveState SampleMove(uint seq = 42) => new(1234.5678, -987.25, 3.5f, -1.25f, 7.6f, false, "axe", 0.35f, seq);

    static void Messages()
    {
        var hello = RoundTrip(new HelloMsg(NetConst.ProtocolVersion, "0.5.0", "0123456789abcdef0123456789abcdef", PlayerIdentities.NewKey(), "Anna"));
        Assert.Equal("Anna", hello.Name, "hello name");
        Assert.Equal(NetConst.ProtocolVersion, hello.ProtocolVersion, "hello protocol");

        var players = new List<PlayerInfo> { new(1, "host", "Host", 0), new(77, "abc", "Anna", 1) };
        var snapshot = new WorldSnapshot { Now = 12.5 };
        snapshot.Nodes.Add(new NodeStateEntry(Tree, new ResourceState(1.5, 6, NodeStatus.Active, 10.25)));
        var inv = new List<SlotData> { new() { Slot = 0, Item = "item.stone_axe", Count = 1 }, new() { Slot = 3, Item = "item.wood", Count = 12 } };
        var welcome = RoundTrip(new WelcomeMsg(77, "0.5.0", new WorldInfo("Testwelt", 4242, "4242", 10000, 8000, 1, 2.5f, true), snapshot,
            new NetPlayerState(10.5, -20.25, 1.5f, inv), players, 3600.75));
        Assert.Equal(77, welcome.NetId, "welcome net id");
        Assert.Equal("Testwelt", welcome.World.Name, "world name");
        Assert.Equal(8000, welcome.World.Height, "world height");
        Assert.Equal(2.5f, welcome.World.RegenMultiplier, "regen multiplier");
        Assert.True(welcome.World.Unlimited, "unlimited flag");
        Assert.True(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"welcome\",\"netId\":2,\"world\":{\"name\":\"W\",\"seed\":1,\"width\":100,\"height\":100}}"), out var oldWelcome, out string werr), $"welcome without the newer world fields ({werr})");
        Assert.Equal(1f, ((WelcomeMsg)oldWelcome).World.RegenMultiplier, "missing regen multiplier = 1");
        Assert.Equal(12, welcome.Player.Inventory[1].Count, "inventory count");
        Assert.Equal(3, welcome.Player.Inventory[1].Slot, "inventory slot");
        Assert.Equal(2, welcome.Players.Count, "player list");
        Assert.Equal(1, welcome.Players[1].ColorIndex, "colour index");
        Assert.Equal(Tree, welcome.Snapshot.Nodes[0].Node, "snapshot node id");
        Assert.Equal(3600.75, welcome.ServerTime, "server time");

        var reject = RoundTrip(new RejectMsg(RejectReason.NameTaken, "Der Name „Anna“ ist bereits vergeben."));
        Assert.Equal(RejectReason.NameTaken, reject.Reason, "reject reason");
        Assert.Equal("Der Name „Anna“ ist bereits vergeben.", reject.Text, "reject text with umlauts and quotes");

        Assert.Equal(new PlayerInfo(5, "id5", "Ben", 2), RoundTrip(new PlayerJoinedMsg(new PlayerInfo(5, "id5", "Ben", 2))).Player, "joined");
        var left = RoundTrip(new PlayerLeftMsg(5, LeaveReasons.Lost));
        Assert.Equal(5, left.NetId, "left id");
        Assert.Equal(LeaveReasons.Lost, left.Reason, "left reason");

        Assert.Equal(SampleMove(), RoundTrip(new MoveMsg(SampleMove())).State, "move state");
        var noTool = new MoveState(1, 2, 0, 0, 0, true, null, -1f, 1);
        Assert.Equal(noTool, RoundTrip(new MoveMsg(noTool)).State, "move state without tool, swimming");

        var moves = RoundTrip(new MovesMsg(99.5, new List<NetMove> { new(1, SampleMove(1)), new(77, SampleMove(2)) }));
        Assert.Equal(2, moves.Moves.Count, "moves count");
        Assert.Equal(77, moves.Moves[1].NetId, "moves net id");
        Assert.Equal(SampleMove(2), moves.Moves[1].State, "moves state");
        Assert.Equal(99.5, moves.ServerTime, "moves server time");
        Assert.Equal(0, RoundTrip(new MovesMsg(1, new List<NetMove>())).Moves.Count, "empty moves");

        var corr = RoundTrip(new CorrectionMsg(-5.125, 7.5));
        Assert.Equal(-5.125, corr.X, "correction x");
        Assert.True(RoundTrip(new CommandMsg(new SortInventoryCommand())).Command is SortInventoryCommand, "command wrapper");
        Assert.True(RoundTrip(new EventMsg(new PileRemovedEvent(3))).Event is PileRemovedEvent { PileId: 3 }, "event wrapper");
        Assert.Equal(123456789012L, RoundTrip(new PingMsg(123456789012L)).Stamp, "ping stamp");
        var pong = RoundTrip(new PongMsg(55, new List<NetPing> { new(1, 0), new(77, 31) }));
        Assert.Equal(31, pong.Pings[1].Ms, "pong ping");
        Assert.Equal("Der Host hat die Welt geschlossen.", RoundTrip(new ByeMsg("Der Host hat die Welt geschlossen.")).Reason, "bye reason");
    }

    static void Commands()
    {
        GameCommand[] all =
        {
            new StrikeNodeCommand(Tree),
            new TakePileCommand(17),
            new DropSlotCommand(4, 100.25, -50.5),
            new MoveSlotCommand(1, 9),
            new SplitSlotCommand(3),
            new SortInventoryCommand(),
        };
        foreach (var c in all)
        {
            var back = RoundTrip(new CommandMsg(c)).Command;
            Assert.Equal(c.GetType(), back.GetType(), "command type");
            Assert.Equal(c, back, $"{c.GetType().Name} equal after the round trip");
        }
        string json = NetCodec.ToJson(new CommandMsg(new StrikeNodeCommand(Tree)));
        Assert.True(json.Contains("\"$c\":\"strike\""), $"command discriminator in {json}");
    }

    static void Events()
    {
        var pile = new ItemPile { Id = 9, X = 1.5, Z = -2.5, Items = { new SlotData { Slot = 0, Item = "item.wood", Count = 3 } } };
        GameEvent[] all =
        {
            new NodeChangedEvent(Tree, new ResourceState(2, 6, NodeStatus.Active, 50), 77, NodeFx.Strike, 10.5, 11.5),
            new NodeChangedEvent(Rock, new ResourceState(0, 8, NodeStatus.Depleted, 60), 1, NodeFx.Depleted, 0, 0),
            new NodeChangedEvent(Tree, null, 0, NodeFx.None, 0, 0),
            new PileUpsertEvent(pile, 77),
            new PileRemovedEvent(9),
            new InventorySyncEvent(new List<SlotData> { new() { Slot = 2, Item = "item.stone", Count = 5 } }),
            new ItemsGainedEvent("item.wood", 3, Tree),
            new ItemsGainedEvent("item.stone", 2, null),
            new NoticeEvent("Inventar voll – liegt am Boden", true),
            new WorkStoppedEvent(Rock, "Zu weit weg"),
        };
        foreach (var e in all)
        {
            var back = RoundTrip(new EventMsg(e)).Event;
            Assert.Equal(e.GetType(), back.GetType(), "event type");
        }
        var node = (NodeChangedEvent)RoundTrip(new EventMsg(all[0])).Event;
        Assert.Equal(Tree, node.Node, "node id");
        Assert.Equal(new ResourceState(2, 6, NodeStatus.Active, 50), node.State, "node state");
        Assert.Equal(NodeFx.Strike, node.Fx, "fx");
        Assert.Equal(77, node.ByNetId, "by");
        Assert.Equal(11.5, node.FromZ, "from z");
        Assert.True(((NodeChangedEvent)RoundTrip(new EventMsg(all[2])).Event).State == null, "null state stays null");
        var up = (PileUpsertEvent)RoundTrip(new EventMsg(all[3])).Event;
        Assert.Equal(9L, up.Pile.Id, "pile id");
        Assert.Equal("item.wood", up.Pile.Items[0].Item, "pile item");
        Assert.Equal(77, up.DroppedByNetId, "dropped by");
        var gain = (ItemsGainedEvent)RoundTrip(new EventMsg(all[6])).Event;
        Assert.Equal((ResourceId?)Tree, gain.From, "gain from node");
        Assert.True(((ItemsGainedEvent)RoundTrip(new EventMsg(all[7])).Event).From == null, "gain from pile = null");
        Assert.Equal(all[8], RoundTrip(new EventMsg(all[8])).Event, "notice");
        Assert.Equal(all[9], RoundTrip(new EventMsg(all[9])).Event, "work stopped");
        var inv = (InventorySyncEvent)RoundTrip(new EventMsg(all[5])).Event;
        Assert.Equal(5, inv.Slots[0].Count, "inventory sync");
    }

    static void Snapshot()
    {
        var snap = new WorldSnapshot { Now = 7200.5 };
        for (int i = 0; i < 50; i++)
            snap.Nodes.Add(new NodeStateEntry(new ResourceId(i % 2 == 0 ? ResourceKind.Tree : ResourceKind.Rock, i * 3, -i), new ResourceState(i % 5, 6, i % 5 == 0 ? NodeStatus.Depleted : NodeStatus.Active, i * 10.5)));
        for (int i = 0; i < 10; i++)
            snap.Piles.Add(new ItemPile { Id = i + 1, X = i * 2.5, Z = -i, Items = { new SlotData { Slot = 0, Item = "item.wood", Count = i + 1 }, new SlotData { Slot = 1, Item = "item.flint", Count = 2 } } });
        var welcome = new WelcomeMsg(2, "0.5.0", new WorldInfo("W", 1, "1", 1000, 1000, 1), snap, new NetPlayerState(0, 0, 0, null), new List<PlayerInfo>(), snap.Now);
        var back = RoundTrip(welcome).Snapshot;
        Assert.Equal(50, back.Nodes.Count, "nodes");
        Assert.Equal(10, back.Piles.Count, "piles");
        Assert.Equal(7200.5, back.Now, "now");
        Assert.Equal(snap.Nodes[17].Node, back.Nodes[17].Node, "node id 17");
        Assert.Equal(snap.Nodes[17].State, back.Nodes[17].State, "node state 17");
        Assert.Equal(NodeStatus.Depleted, back.Nodes[10].State.Status, "depleted status");
        Assert.Equal(10, back.Piles[9].Items[0].Count, "pile content");
        Assert.True(back.Piles[3].Items[1].Item == "item.flint", "second item of a pile");
        Assert.True(RoundTrip(welcome).Player.Inventory == null, "null inventory stays null");
    }

    static void ResourceIdText()
    {
        string json = NetCodec.ToJson(new CommandMsg(new StrikeNodeCommand(Tree)));
        Assert.True(json.Contains("\"node\":\"T:12,-7\""), $"id as text in {json}");
        foreach (var computed in new[] { "regionX", "cellX", "grid", "kind" })
            Assert.False(json.Contains(computed, StringComparison.OrdinalIgnoreCase), $"no '{computed}' in {json}");
        Assert.False(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"cmd\",\"command\":{\"$c\":\"strike\",\"node\":\"X:1,2\"}}"), out _, out _), "invalid id refused");
        Assert.False(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"cmd\",\"command\":{\"$c\":\"strike\",\"node\":5}}"), out _, out _), "number id refused");
        // Hand-written JSON with spaces in the id and the discriminator not first still reads.
        Assert.True(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"command\":{\"node\":\"R: 3 , 4\",\"$c\":\"strike\"},\"$m\":\"cmd\"}"), out var m, out string err), $"out-of-order metadata ({err})");
        Assert.Equal(new ResourceId(ResourceKind.Rock, 3, 4), ((StrikeNodeCommand)((CommandMsg)m).Command).Node, "parsed id");
    }

    static void Compression()
    {
        var snap = new WorldSnapshot();
        for (int i = 0; i < 2000; i++) snap.Nodes.Add(new NodeStateEntry(new ResourceId(ResourceKind.Tree, i, i), new ResourceState(1, 6, NodeStatus.Active, i)));
        var msg = new WelcomeMsg(3, "0.5.0", new WorldInfo("W", 1, "1", 1000, 1000, 1), snap, new NetPlayerState(0, 0, 0, null), new List<PlayerInfo>(), 0);
        byte[] bytes = NetCodec.Encode(msg);
        int jsonLength = Encoding.UTF8.GetByteCount(NetCodec.ToJson(msg));
        Assert.True(bytes[0] == 0x01, "compressed marker");
        Assert.True(bytes.Length * 3 < jsonLength, $"compressed {bytes.Length} bytes vs JSON {jsonLength}");
        Assert.Equal(2000, RoundTrip(msg).Snapshot.Nodes.Count, "all nodes back");
        byte[] small = NetCodec.Encode(new PingMsg(1));
        Assert.True(small[0] == (byte)'{', "small messages stay plain JSON");
    }

    static void Garbage()
    {
        Assert.False(NetCodec.TryDecode(Array.Empty<byte>(), out _, out _), "empty");
        Assert.False(NetCodec.TryDecode(Encoding.UTF8.GetBytes("not json"), out _, out _), "text");
        Assert.False(NetCodec.TryDecode(Encoding.UTF8.GetBytes("null"), out _, out _), "null");
        Assert.False(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"teleport\",\"x\":1}"), out _, out string e1), "unknown message type");
        Assert.True(e1 != null, "error text");
        Assert.False(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"cmd\",\"command\":{\"$c\":\"explode\"}}"), out _, out _), "unknown command");
        Assert.False(NetCodec.TryDecode(new byte[] { 0x01, 0xFF, 0x00, 0x13 }, out _, out _), "broken deflate data");
        Assert.True(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"pong\",\"stamp\":5,\"pings\":[],\"extra\":true}"), out var pong, out _), "unknown fields are ignored");
        Assert.True(pong is PongMsg { Stamp: 5 }, "pong read");
        Assert.True(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"move\",\"state\":{\"x\":\"NaN\",\"z\":1,\"seq\":3}}"), out var nan, out _), "NaN literal accepted by the codec");
        Assert.True(double.IsNaN(((MoveMsg)nan).State.X), "NaN read (refused by MovePlausible)");
        Assert.True(NetCodec.IsMovement(new MoveMsg(default)) && NetCodec.IsMovement(new MovesMsg(0, null)), "movement messages");
        Assert.False(NetCodec.IsMovement(new CommandMsg(new SortInventoryCommand())), "commands are not movement");
    }

    static void Handshake()
    {
        const string id = "0123456789abcdef0123456789abcdef";
        var host = new PlayerInfo(1, "hostid", "Host", 0);
        var anna = new PlayerInfo(5, "annaid", "Anna", 1);
        var some = new List<PlayerInfo> { host, anna };
        HelloMsg Hello(string name, string pid = id, int proto = NetConst.ProtocolVersion, string key = null) => new(proto, "0.5.0", pid, key ?? PlayerIdentities.NewKey(), name);

        Assert.True(NetRules.CheckHello(Hello("Ben"), some, 8, "0.5.0") == null, "accepted");
        Assert.Equal(RejectReason.Version, NetRules.CheckHello(Hello("Ben", proto: NetConst.ProtocolVersion + 1), some, 8, "0.5.0")?.Reason, "other protocol");
        Assert.True(NetRules.CheckHello(Hello("Ben", proto: 0), some, 8, "0.5.0").Text.Contains("0.5.0"), "version text names the server version");
        Assert.Equal(RejectReason.NoName, NetRules.CheckHello(Hello("   "), some, 8, "0.5.0")?.Reason, "empty name");
        Assert.Equal(RejectReason.NoName, NetRules.CheckHello(Hello(null), some, 8, "0.5.0")?.Reason, "null name");
        var taken = NetRules.CheckHello(Hello(" anna "), some, 8, "0.5.0");
        Assert.Equal(RejectReason.NameTaken, taken?.Reason, "duplicate name, other case and spaces");
        Assert.True(taken.Text.Contains("„anna“"), $"name in the text: {taken.Text}");
        Assert.Equal(RejectReason.NameTaken, NetRules.CheckHello(Hello("HOST"), some, 8, "0.5.0")?.Reason, "host's name is taken too");
        Assert.Equal(RejectReason.AlreadyConnected, NetRules.CheckHello(Hello("Ben", "ANNAID"), some, 8, "0.5.0")?.Reason, "same player id twice");
        Assert.Equal(RejectReason.Full, NetRules.CheckHello(Hello("Ben"), some, 2, "0.5.0")?.Reason, "full");
        Assert.True(NetRules.CheckHello(Hello("Ben"), some, 2, "0.5.0").Text.Contains("voll"), "full text");
        Assert.Equal(RejectReason.BadPlayerId, NetRules.CheckHello(Hello("Ben", "../../evil"), some, 8, "0.5.0")?.Reason, "path in player id");
        Assert.Equal(RejectReason.BadPlayerId, NetRules.CheckHello(Hello("Ben", ""), some, 8, "0.5.0")?.Reason, "empty player id");
        Assert.Equal(RejectReason.BadPlayerId, NetRules.CheckHello(Hello("Ben", "local"), some, 8, "0.5.0")?.Reason, "'local' is the host's file");
        Assert.Equal(RejectReason.Protocol, NetRules.CheckHello(null, some, 8, "0.5.0")?.Reason, "no hello");
        Assert.True(NetRules.IsValidPlayerId(Guid.NewGuid().ToString("N")), "guid N");
        Assert.True(NetRules.IsValidPlayerId(Guid.NewGuid().ToString("D")), "guid D");
        Assert.False(NetRules.IsValidPlayerId(new string('a', 65)), "too long");
        Assert.False(NetRules.IsValidPlayerId("a b"), "space");
    }

    static void Names()
    {
        Assert.Equal("Anna", NetRules.CleanName("  Anna \t"), "trimmed");
        Assert.Equal("Anna Lena", NetRules.CleanName("Anna \n  Lena"), "inner whitespace collapsed");
        Assert.Equal("AnnaLena", NetRules.CleanName("Anna\u0000Lena\u0007"), "control characters dropped");
        Assert.Equal("", NetRules.CleanName(null), "null");
        Assert.Equal(24, NetRules.CleanName(new string('x', 40)).Length, "cut to 24");
        Assert.Equal("Jürgen Öztürk", NetRules.CleanName("Jürgen Öztürk"), "umlauts kept");
        string emoji = new string('a', 23) + "😀";
        Assert.Equal(23, NetRules.CleanName(emoji).Length, "surrogate pair not split");
    }

    static void Movement()
    {
        const double run = 7.6;
        Assert.True(NetRules.MovePlausible(0, 0, 0.38, 0, 0.05, run), "running for one update");
        Assert.True(NetRules.MovePlausible(0, 0, 12, 0, 1.0, run), "1.6 × run speed for a second (12.16 m) + slack");
        Assert.True(NetRules.MovePlausible(0, 0, 2.0, 0, 0, run), "slack covers packets arriving together");
        Assert.False(NetRules.MovePlausible(0, 0, 15, 0, 0.5, run), "15 m in 0.5 s");
        Assert.False(NetRules.MovePlausible(0, 0, 100, 0, 1.0, run), "teleport");
        Assert.False(NetRules.MovePlausible(0, 0, 60, 0, 30, run), "a long silence does not allow a long jump");
        Assert.False(NetRules.MovePlausible(0, 0, double.NaN, 0, 1, run), "NaN");
        Assert.False(NetRules.MovePlausible(0, 0, double.PositiveInfinity, 0, 1, run), "infinity");
        Assert.True(NetRules.MovePlausible(5, 5, 5, 5, -1, run), "standing still with a clock hiccup");

        var a = SampleMove(1);
        Assert.False(NetRules.MoveDiffers(a, a with { Seq = 99 }), "only the sequence differs");
        Assert.False(NetRules.MoveDiffers(a, a with { X = a.X + 0.005 }), "5 mm is no change");
        Assert.True(NetRules.MoveDiffers(a, a with { X = a.X + 0.05 }), "5 cm is a change");
        Assert.True(NetRules.MoveDiffers(a, a with { Tool = null }), "tool");
        Assert.True(NetRules.MoveDiffers(a, a with { Swimming = true }), "swimming");
        Assert.True(NetRules.MoveDiffers(a, a with { WorkPhase = 0.5f }), "swing phase");
    }

    static void Colours()
    {
        Assert.Equal(1, NetRules.FreeColor(new[] { 0 }), "first guest next to the host");
        Assert.Equal(1, NetRules.FreeColor(Array.Empty<int>()), "dedicated server: first player gets 1");
        Assert.Equal(3, NetRules.FreeColor(new[] { 0, 1, 2, 4 }), "lowest free");
        Assert.Equal(0, NetRules.FreeColor(new[] { 1, 2, 3, 4, 5, 6, 7 }), "0 last on a dedicated server");
        var used = new List<int> { 0 };
        for (int i = 0; i < NetConst.ColorCount - 1; i++) used.Add(NetRules.FreeColor(used));
        Assert.Equal(NetConst.ColorCount, used.Distinct().Count(), "8 players, 8 colours");
        int extra = NetRules.FreeColor(used);
        Assert.True(extra >= 1 && extra < NetConst.ColorCount, "more players than colours: some colour repeats");
    }

    static void Addresses()
    {
        void Ok(string text, string host, int port)
        {
            Assert.True(NetRules.TryParseAddress(text, NetConst.DefaultPort, out string h, out int p), $"'{text}' parses");
            Assert.Equal(host, h, $"host of '{text}'");
            Assert.Equal(port, p, $"port of '{text}'");
        }
        Ok("127.0.0.1", "127.0.0.1", NetConst.DefaultPort);
        Ok(" 192.168.1.20:47777 ", "192.168.1.20", 47777);
        Ok("example.org", "example.org", NetConst.DefaultPort);
        Ok("example.org:8000", "example.org", 8000);
        Ok("[::1]:9000", "::1", 9000);
        Ok("[fe80::1]", "fe80::1", NetConst.DefaultPort);
        Ok("::1", "::1", NetConst.DefaultPort);
        foreach (var bad in new[] { "", "   ", ":7777", "host:", "host:0", "host:70000", "host:abc", "[::1", "[::1]x", null })
            Assert.False(NetRules.TryParseAddress(bad, NetConst.DefaultPort, out _, out _), $"'{bad}' refused");
    }
}
