using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// Event bus (roadmap stage 5, concept "Eventbus"): loose coupling between the rules and anything
// that wants to react to them (statistics now; quests, achievements, mods and AI later).
// Pure C#, no Godot types (compiled into tools/CoreTests).

/// <summary>
/// Typed publish/subscribe. Handlers are called synchronously in subscription order on the
/// publishing thread. A throwing handler is logged and the others still run; subscribing or
/// unsubscribing during a dispatch is allowed (takes effect for the next publish; an
/// unsubscribed handler is not called any more, even later in the running dispatch).
/// Only handlers of the exact event type are called.
/// </summary>
public sealed class EventBus
{
    sealed class Subscription : IDisposable
    {
        public EventBus Bus;
        public Type Type;
        public Delegate Handler;
        public bool Active = true;

        public void Dispose()
        {
            if (!Active) return;
            Active = false;
            Bus.Remove(this);
        }
    }

    readonly object _lock = new();
    readonly Dictionary<Type, List<Subscription>> _byType = new();

    /// <summary>Where handler exceptions are reported (default: standard error).</summary>
    public Action<string> Log { get; set; } = text => Console.Error.WriteLine(text);

    /// <summary>Number of events published so far (all types).</summary>
    public long Published { get; private set; }

    /// <summary>Registers a handler for events of type <typeparamref name="T"/>; dispose the result to unsubscribe.</summary>
    public IDisposable Subscribe<T>(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var sub = new Subscription { Bus = this, Type = typeof(T), Handler = handler };
        lock (_lock)
        {
            if (!_byType.TryGetValue(typeof(T), out var list)) _byType[typeof(T)] = list = new List<Subscription>();
            // Copy on write: a running dispatch keeps iterating its own list.
            _byType[typeof(T)] = new List<Subscription>(list) { sub };
        }
        return sub;
    }

    /// <summary>Calls every handler of <typeparamref name="T"/>.</summary>
    public void Publish<T>(T e)
    {
        List<Subscription> list;
        lock (_lock)
        {
            Published++;
            if (!_byType.TryGetValue(typeof(T), out list) || list.Count == 0) return;
        }
        foreach (var sub in list)
        {
            if (!sub.Active) continue;
            try
            {
                ((Action<T>)sub.Handler)(e);
            }
            catch (Exception ex)
            {
                Log?.Invoke($"[events] handler for {typeof(T).Name} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>Handlers currently registered for <typeparamref name="T"/>.</summary>
    public int Count<T>()
    {
        lock (_lock) return _byType.TryGetValue(typeof(T), out var list) ? list.Count : 0;
    }

    void Remove(Subscription sub)
    {
        lock (_lock)
        {
            if (!_byType.TryGetValue(sub.Type, out var list)) return;
            var copy = new List<Subscription>(list);
            copy.Remove(sub);
            _byType[sub.Type] = copy;
        }
    }
}

/// <summary>The game-wide bus. The authority (single player, host, dedicated server) publishes the domain events below.</summary>
public static class GameEvents
{
    public static EventBus Bus { get; } = new();
}

// ---------------------------------------------------------------- domain events (authority side)

/// <summary>A resource node was used up (tree felled, rock crumbled) by player <paramref name="NetId"/>.</summary>
public sealed record NodeDepleted(int NetId, ResourceId Node, string ResourceDefId, bool Tree);

/// <summary>Items went into a player's inventory. <paramref name="Source"/>: "gather", "craft", "pickup", "refund".</summary>
public sealed record ItemsGained(int NetId, string Item, int Count, string Source);

/// <summary>A player finished one unit of a recipe.</summary>
public sealed record ItemsCrafted(int NetId, string RecipeId, string MainOutput, int OutputCount);

/// <summary>A building was placed.</summary>
public sealed record BuildingPlaced(int NetId, long BuildingId, string Def);

/// <summary>A building was torn down.</summary>
public sealed record BuildingRemoved(int NetId, long BuildingId, string Def);

/// <summary>Food or water of a player fell into a worse level. <paramref name="Kind"/>: "food" or "water"; Empty = at 0.</summary>
public sealed record VitalsLow(int NetId, string Kind, bool Empty);
