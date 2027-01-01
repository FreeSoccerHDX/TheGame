using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

// Stand-ins the core tests share. A test class that needs something special keeps a nested class of the same name.

/// <summary>A world without any tree, rock or bush.</summary>
sealed class NoNodes : INodeLookup
{
    public bool TryGet(ResourceId id, out NodeFacts facts)
    {
        facts = default;
        return false;
    }
}

/// <summary>The nodes the test puts into <see cref="Map"/>.</summary>
sealed class FakeNodes : INodeLookup
{
    public readonly Dictionary<ResourceId, NodeFacts> Map = new();
    public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
    public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
        Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
           .Select(kv => (kv.Key, kv.Value)).ToList();
}

/// <summary>Keeps every event the authority sends, whoever gets it.</summary>
sealed class Sink : IEventSink
{
    public readonly List<GameEvent> Events = new();
    public void Send(int netId, GameEvent e) => Events.Add(e);
    public void Broadcast(GameEvent e) => Events.Add(e);
    public IEnumerable<string> Notices => Events.OfType<NoticeEvent>().Select(n => n.Text);
}

/// <summary>Keeps every event with its receiver (0 = everybody).</summary>
sealed class RoutedSink : IEventSink
{
    public readonly List<(int To, GameEvent Event)> Events = new();
    public void Send(int netId, GameEvent e) => Events.Add((netId, e));
    public void Broadcast(GameEvent e) => Events.Add((0, e));
}
