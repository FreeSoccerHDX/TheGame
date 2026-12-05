using System;
using System.IO;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.World;

namespace ModularSandbox.Core;

/// <summary>
/// Roadmap stage 5 parts of a save: the entities (entities/entities.json; the spawn signpost is
/// placed when a world has no such file yet) and the world statistics (world_state/stats.json),
/// which count the authority's domain events from <see cref="GameEvents.Bus"/>. Authority side
/// only (single player, host, dedicated server).
/// </summary>
public static class WorldExtras
{
    static WorldStats _active;

    public static string StatsFolder(SaveInfo save) => Path.Combine(save.FolderPath, "world_state");

    /// <summary>Loads entities and statistics into the session and attaches the statistics to the bus (detaching those of an earlier world).</summary>
    public static void Load(SaveInfo save, WorldSession session, WorldGenerator gen)
    {
        session.Entities = new EntityStore();
        session.Entities.Load(SaveSystem.EntitiesFolder(save));
        if (session.Entities.LastError != null) GD.PushWarning($"[save] {session.Entities.LastError}");
        if (!session.Entities.FromFile && gen != null)
        {
            var (x, z) = gen.FindSpawn();
            int placed = session.Entities.PlaceSpawnEntities(x, z);
            GD.Print($"[save] placed {placed} spawn entities near ({x:0.0}, {z:0.0})");
        }
        session.Village = new VillageStore(); // 0.11: village stockpiles (entities/village.json)
        session.Village.Load(SaveSystem.EntitiesFolder(save));
        if (session.Village.LastError != null) GD.PushWarning($"[save] {session.Village.LastError}");
        session.Tech = new TechStore(); // 0.12: research state (entities/tech.json)
        session.Tech.Load(SaveSystem.EntitiesFolder(save));
        if (session.Tech.LastError != null) GD.PushWarning($"[save] {session.Tech.LastError}");
        session.Terrain = new TerrainEditStore(); // 0.14: ramps (entities/terrain.json; older worlds have none)
        session.Terrain.Load(SaveSystem.EntitiesFolder(save));
        if (session.Terrain.LastError != null) GD.PushWarning($"[save] {session.Terrain.LastError}");
        session.Caves = new CaveStore(); // 0.16: caves (entities/caves.json; older worlds have none)
        session.Caves.Load(SaveSystem.EntitiesFolder(save));
        if (session.Caves.LastError != null) GD.PushWarning($"[save] {session.Caves.LastError}");
        session.Factions = new FactionStore(); // 0.17: NPC factions (entities/factions.json; older worlds get them generated)
        session.Factions.Load(SaveSystem.EntitiesFolder(save));
        if (session.Factions.LastError != null) GD.PushWarning($"[save] {session.Factions.LastError}");
        session.Teams = new TeamStore(); // 0.19: player factions (entities/teams.json; older worlds: everybody team 1)
        session.Teams.Load(SaveSystem.EntitiesFolder(save));
        if (session.Teams.LastError != null) GD.PushWarning($"[save] {session.Teams.LastError}");
        session.WorldEvents = new WorldEventStore(); // 0.17: events (entities/worldevents.json; older worlds have none)
        session.WorldEvents.Load(SaveSystem.EntitiesFolder(save));
        if (session.WorldEvents.LastError != null) GD.PushWarning($"[save] {session.WorldEvents.LastError}");
        _active?.Detach();
        session.Stats = WorldStats.Load(StatsFolder(save)).Attach(GameEvents.Bus);
        _active = session.Stats;
        GD.Print($"[save] entities: {session.Entities.All.Count}; stats: {session.Stats.Summary()}");
    }

    /// <summary>Called by SaveSystem.Save with the session.</summary>
    public static void Save(SaveInfo save, WorldSession session)
    {
        try
        {
            session.Entities?.Save(SaveSystem.EntitiesFolder(save));
            session.Stats?.Save(StatsFolder(save));
            session.Village?.Save(SaveSystem.EntitiesFolder(save));
            if (session.Village?.LastError != null) GD.PushWarning($"[save] {session.Village.LastError}");
            session.Tech?.Save(SaveSystem.EntitiesFolder(save)); // 0.12: research state (entities/tech.json)
            if (session.Tech?.LastError != null) GD.PushWarning($"[save] {session.Tech.LastError}");
            session.Terrain?.Save(SaveSystem.EntitiesFolder(save)); // 0.14: ramps (entities/terrain.json)
            if (session.Terrain?.LastError != null) GD.PushWarning($"[save] {session.Terrain.LastError}");
            session.Caves?.Save(SaveSystem.EntitiesFolder(save)); // 0.16: caves (entities/caves.json)
            if (session.Caves?.LastError != null) GD.PushWarning($"[save] {session.Caves.LastError}");
            session.Factions?.Save(SaveSystem.EntitiesFolder(save)); // 0.17: NPC factions (entities/factions.json)
            if (session.Factions?.LastError != null) GD.PushWarning($"[save] {session.Factions.LastError}");
            session.Heroes?.Save(SaveSystem.EntitiesFolder(save)); // 0.16: rune slots per player (entities/heroes.json)
            if (session.Heroes?.LastError != null) GD.PushWarning($"[save] {session.Heroes.LastError}");
            session.WorldEvents?.Save(SaveSystem.EntitiesFolder(save)); // 0.17: events (entities/worldevents.json)
            session.Teams?.Save(SaveSystem.EntitiesFolder(save)); // 0.19: player factions (entities/teams.json, only once there are any)
            if (session.Teams?.LastError != null) GD.PushWarning($"[save] {session.Teams.LastError}");
            if (session.WorldEvents?.LastError != null) GD.PushWarning($"[save] {session.WorldEvents.LastError}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[save] entities/stats not saved: {e.Message}");
        }
    }

    /// <summary>Leaving a world: the statistics stop counting.</summary>
    public static void Detach()
    {
        _active?.Detach();
        _active = null;
    }
}
