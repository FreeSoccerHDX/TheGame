using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

/// <summary>
/// IGameActions of a network client: commands are handed to the network (<c>send</c>), events
/// from the server are applied to the local mirror of the shared state (WorldChanges, PileStore,
/// own Inventory) and then raised for visuals and HUD. The mirror never applies rules itself;
/// it only takes over what the authority reports. Godot-free.
/// </summary>
public sealed class ClientMirror : IGameActions
{
    readonly Action<GameCommand> _send;

    public WorldChanges Changes { get; }
    public PileStore Piles { get; }
    public Inventory Inventory { get; }
    /// <summary>Food and water of the local player as the server reports them (VitalsEvent).</summary>
    public PlayerVitals Vitals { get; init; } = new();
    /// <summary>Crafting queue of the local player as the server reports it (CraftQueueEvent).</summary>
    public CraftQueue Crafting { get; init; } = new();
    /// <summary>Placed buildings as the server reports them (snapshot, BuildingUpsertEvent, BuildingRemovedEvent).</summary>
    public BuildingStore Buildings { get; init; } = new();
    /// <summary>World time and weather as the server reports them (snapshot, TimeEvent); advanced locally in between.</summary>
    public WorldClock Clock { get; init; } = new();
    /// <summary>Worker units as the server reports them (snapshot, UnitUpsertEvent, UnitRemovedEvent, UnitMovesEvent; 0.11).</summary>
    public UnitStore Units { get; init; } = new();
    /// <summary>Village stockpiles and population as the server reports them (snapshot, VillageEvent; 0.11).</summary>
    public VillageStore Village { get; init; } = new();
    /// <summary>Research state of every team as the server reports it (snapshot, TechEvent; 0.12).</summary>
    public TechStore Tech { get; init; } = new();
    /// <summary>Terrain edits as the server reports them (snapshot, TerrainEditEvent; 0.14).</summary>
    public TerrainEditStore Terrain { get; init; } = new();
    /// <summary>Cave states as the server reports them (snapshot, CaveStateEvent; 0.16).</summary>
    public CaveStore Caves { get; init; } = new();
    /// <summary>NPC faction states as the server reports them (snapshot, FactionStateEvent; 0.17).</summary>
    public FactionStore Factions { get; init; } = new();
    /// <summary>0.19: player factions, stances and trade offers as the server reports them (snapshot, TeamsEvent).</summary>
    public TeamStore Teams { get; init; } = new();
    /// <summary>Rune slots of the local hero as the server reports them (snapshot, HeroRunesEvent; 0.16).</summary>
    public HeroRunes Runes { get; init; } = new();
    /// <summary>Hero attribute totals the server computed with the last HeroRunesEvent (0.16; tests compare them).</summary>
    public Dictionary<string, double> HeroTotals { get; private set; }
    /// <summary>Experience, skills, equipment and cooldowns of the local hero as the server reports them (snapshot, HeroProgressEvent; 0.16).</summary>
    public HeroProgress Progress { get; init; } = new();
    /// <summary>Event log and active event buffs as the server reports them (snapshot, WorldEventEvent; 0.17).</summary>
    public WorldEventStore WorldEvents { get; init; } = new();
    /// <summary>Hunger and thirst are on in the server's world (snapshot; 0.11).</summary>
    public bool NeedsEnabled { get; private set; } = true;

    public ClientMirror(WorldChanges changes, PileStore piles, Inventory inventory, int localNetId, Action<GameCommand> send)
    {
        Changes = changes;
        Piles = piles;
        Inventory = inventory;
        LocalNetId = localNetId;
        _send = send;
    }

    public int LocalNetId { get; }
    public bool IsAuthority => false;
    public event Action<GameEvent> EventReceived;

    public void Send(GameCommand command)
    {
        if (command != null) _send?.Invoke(command);
    }

    /// <summary>
    /// Replaces the mirrored world state with the server's (on join): game time, node states and
    /// piles. Raises WorldChanges.Changed / PileStore events for what differs, no EventReceived.
    /// </summary>
    public void ApplySnapshot(WorldSnapshot snapshot)
    {
        if (snapshot == null) return;
        if (Changes != null)
        {
            Changes.Now = snapshot.Now;
            Changes.ReplaceAll((snapshot.Nodes ?? new List<NodeStateEntry>())
                .Where(n => n != null && n.State != null)
                .Select(n => new KeyValuePair<ResourceId, ResourceState>(n.Node, n.State)));
        }
        Piles?.ReplaceAll(snapshot.Piles ?? new List<ItemPile>());
        Buildings?.ReplaceAll((snapshot.Buildings ?? new List<Building>()).Where(b => b != null));
        Clock?.Apply(snapshot.Clock);
        Units?.ReplaceAll(snapshot.Units ?? new List<Unit>());
        Village?.ReplaceAll(snapshot.Village);
        Tech?.ReplaceAll(snapshot.Tech); // 0.12
        Terrain?.ReplaceAll(snapshot.Terrain); // 0.14
        Caves?.ReplaceAll(snapshot.Caves); // 0.16
        Factions?.ReplaceAll(snapshot.Factions); // 0.17
        Runes?.Set(snapshot.Heroes?.Find(h => h.NetId == LocalNetId)?.Runes); // 0.16
        Progress?.Set(snapshot.HeroProgress?.Find(h => h.NetId == LocalNetId)?.Progress); // 0.16 hero progression
        WorldEvents?.ReplaceAll(snapshot.WorldEvents); // 0.17 events
        Teams?.ReplaceAll(snapshot.Teams); // 0.19 player factions
        NeedsEnabled = snapshot.NeedsEnabled ?? true;
    }

    /// <summary>An event from the server: apply it to the mirror, then raise EventReceived.</summary>
    public void Deliver(GameEvent e)
    {
        if (e == null) return;
        switch (e)
        {
            case NodeChangedEvent n:
                Changes?.ApplyState(n.Node, n.State);
                break;
            case PileUpsertEvent p:
                if (p.Pile != null) Piles?.Upsert(p.Pile);
                break;
            case PileRemovedEvent r:
                Piles?.Remove(r.PileId);
                break;
            case InventorySyncEvent s:
                Inventory?.LoadData(s.Slots ?? new List<SlotData>());
                break;
            case VitalsEvent v:
                Vitals?.Set(v.Food, v.Water, v.Health);
                break;
            case BuildingUpsertEvent bu:
                if (bu.Building != null) Buildings?.Upsert(bu.Building);
                break;
            case BuildingRemovedEvent br:
                Buildings?.Remove(br.Id);
                break;
            case CraftQueueEvent q:
                Crafting?.Replace(q.Jobs ?? new List<CraftJob>());
                break;
            case TimeEvent t:
                Clock?.Apply(t.Clock);
                break;
            case UnitUpsertEvent uu:
                Units?.Upsert(uu.Unit);
                break;
            case UnitRemovedEvent ur:
                Units?.Remove(ur.Id);
                break;
            case UnitMovesEvent um:
                Units?.ApplyPoses(um.Poses);
                break;
            case UnitPosesEvent up: // 0.12: packed positions of the interest area
                Units?.ApplyPoses(UnitPoseCodec.Decode(up.Data));
                break;
            case VillageEvent v when Village != null:
                foreach (var (key, count) in v.Items ?? new Dictionary<string, int>()) Village.Set(v.Team, key, count, raise: false);
                Village.SetPopulation(v.Team, v.Workers, v.Capacity, raise: false);
                Village.Raise(v.Team);
                break;
            case TechEvent te: // 0.12
                Tech?.Set(te.Team);
                break;
            case TerrainEditEvent te when te.Edit != null: // 0.14
                if (te.Removed) Terrain?.Remove(te.Edit.Id);
                else Terrain?.Upsert(te.Edit);
                break;
            case CaveStateEvent ce when ce.State != null: // 0.16
                Caves?.Upsert(ce.State);
                break;
            case FactionStateEvent fe when fe.State != null: // 0.17
                Factions?.Upsert(fe.State);
                break;
            case HeroRunesEvent hr when hr.NetId == LocalNetId: // 0.16
                Runes?.Set(hr.Runes);
                HeroTotals = hr.Totals;
                break;
            case HeroProgressEvent hp when hp.NetId == LocalNetId: // 0.16 hero progression
                Progress?.Set(hp.Progress);
                HeroTotals = hp.Totals;
                break;
            case WorldEventEvent we: // 0.17 events
                WorldEvents?.Upsert(we.Entry, we.Buffs, we.Clock);
                break;
            case JobConfigEvent j when Village != null:
                Village.SetJobs(j.Team, j.Priorities);
                break;
            case WorkerRulesEvent wr when Village != null: // 0.17 worker intelligence
                Village.SetRules(wr.Team, wr.Rules);
                break;
            case TeamsEvent te: // 0.19 player factions
                Teams?.ReplaceAll(te.Data);
                break;
        }
        EventReceived?.Invoke(e);
    }
}
