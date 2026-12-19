using System;
using System.IO;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Core;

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
        SaveSystem.WaitForWrites("load"); // 0.20
        session.Entities = new EntityStore();
        session.Entities.Load(SaveSystem.EntitiesFolder(save));
        if (session.Entities.LastError != null) GD.PushWarning($"[save] {session.Entities.LastError}");
        if (!session.Entities.FromFile && gen != null)
        {
            var (x, z) = gen.FindSpawn();
            int placed = session.Entities.PlaceSpawnEntities(x, z);
            GD.Print($"[save] placed {placed} spawn entities near ({x:0.0}, {z:0.0})");
        }
        session.Buildings?.Ruins.Load(SaveSystem.EntitiesFolder(save)); // ruins of destroyed buildings
        if (session.Buildings?.Ruins.LastError is { } ruinError) GD.PushWarning($"[save] {ruinError}");
        session.Village = new VillageStore(); // 0.11: village stockpiles (entities/village.json)
        session.Village.Load(SaveSystem.EntitiesFolder(save));
        if (session.Village.LastError != null) GD.PushWarning($"[save] {session.Village.LastError}");
        session.Tech = new TechStore(); // 0.12: research state (entities/tech.json)
        session.Tech.Load(SaveSystem.EntitiesFolder(save));
        if (session.Tech.LastError != null) GD.PushWarning($"[save] {session.Tech.LastError}");
        session.Terrain = new TerrainEditStore(); // 0.14: ramps (entities/terrain.json)
        session.Terrain.Load(SaveSystem.EntitiesFolder(save));
        if (session.Terrain.LastError != null) GD.PushWarning($"[save] {session.Terrain.LastError}");
        session.Caves = new CaveStore(); // 0.16: caves (entities/caves.json)
        session.Caves.Load(SaveSystem.EntitiesFolder(save));
        if (session.Caves.LastError != null) GD.PushWarning($"[save] {session.Caves.LastError}");
        session.Factions = new FactionStore(); // 0.17: NPC factions (entities/factions.json)
        session.Factions.Load(SaveSystem.EntitiesFolder(save));
        if (session.Factions.LastError != null) GD.PushWarning($"[save] {session.Factions.LastError}");
        session.Teams = new TeamStore(); // 0.19: player factions (entities/teams.json)
        session.Teams.Load(SaveSystem.EntitiesFolder(save));
        if (session.Teams.LastError != null) GD.PushWarning($"[save] {session.Teams.LastError}");
        session.Waypoints = new WaypointStore(); // 0.32: map waypoints (entities/waypoints.json)
        session.Waypoints.Load(SaveSystem.EntitiesFolder(save));
        if (session.Waypoints.LastError != null) GD.PushWarning($"[save] {session.Waypoints.LastError}");
        session.ClearMarks = new ClearMarkStore(); // 0.39: marked trees and rocks (entities/clearmarks.json)
        session.ClearMarks.Load(SaveSystem.EntitiesFolder(save));
        if (session.ClearMarks.LastError != null) GD.PushWarning($"[save] {session.ClearMarks.LastError}");
        session.OreExplored = new OreExplored(); // 0.45: explored chunks of the ore map (entities/oremap.json)
        session.OreExplored.Load(SaveSystem.EntitiesFolder(save));
        if (session.OreExplored.LastError != null) GD.PushWarning($"[save] {session.OreExplored.LastError}");
        session.OreDug = new OreDug(); // 0.46: dug out deposits (entities/oredug.json)
        session.OreDug.Load(SaveSystem.EntitiesFolder(save));
        if (session.OreDug.LastError != null) GD.PushWarning($"[save] {session.OreDug.LastError}");
        session.Boats = new BoatStore(); // 0.40: boats (entities/boats.json)
        session.Boats.Load(SaveSystem.EntitiesFolder(save));
        if (session.Boats.LastError != null) GD.PushWarning($"[save] {session.Boats.LastError}");
        session.WorldEvents = new WorldEventStore(); // 0.17: events (entities/worldevents.json)
        session.WorldEvents.Load(SaveSystem.EntitiesFolder(save));
        if (session.WorldEvents.LastError != null) GD.PushWarning($"[save] {session.WorldEvents.LastError}");
        _active?.Detach();
        session.Stats = WorldStats.Load(StatsFolder(save)).Attach(GameEvents.Bus);
        _active = session.Stats;
        GD.Print($"[save] entities: {session.Entities.All.Count}; stats: {session.Stats.Summary()}");
    }

    /// <summary>
    /// 0.20: the entities/stats part of an asynchronous save (<see cref="SaveSystem.Save"/>): every store is serialised
    /// now (main thread; these files are small) and written by the background writer with the rest of the save.
    /// </summary>
    public static void Capture(SaveInfo save, WorldSession session, SaveBatch batch)
    {
        string entities = SaveSystem.EntitiesFolder(save);
        if (session.Entities != null) SaveSystem.Capture(batch, "entities.json", () => batch.Add(session.Entities.CaptureSave(entities)));
        if (session.Buildings != null) SaveSystem.Capture(batch, "ruins.json", () => { var f = session.Buildings.Ruins.CaptureSave(entities); if (f != null) batch.Add(f); });
        if (session.Stats != null) SaveSystem.Capture(batch, "stats.json", () => batch.Add(session.Stats.CaptureSave(StatsFolder(save))));
        if (session.Village != null) SaveSystem.Capture(batch, "village.json", () => batch.Add(session.Village.CaptureSave(entities)));
        if (session.Tech != null) SaveSystem.Capture(batch, "tech.json", () => batch.Add(session.Tech.CaptureSave(entities))); // 0.12
        if (session.Terrain != null) SaveSystem.Capture(batch, "terrain.json", () => batch.Add(session.Terrain.CaptureSave(entities))); // 0.14
        if (session.Caves != null) SaveSystem.Capture(batch, "caves.json", () => batch.Add(session.Caves.CaptureSave(entities))); // 0.16
        if (session.Factions != null) SaveSystem.Capture(batch, "factions.json", () => batch.Add(session.Factions.CaptureSave(entities))); // 0.17
        if (session.Heroes != null) SaveSystem.Capture(batch, "heroes.json", () => batch.Add(session.Heroes.CaptureSave(entities))); // 0.16
        if (session.WorldEvents != null) SaveSystem.Capture(batch, "worldevents.json", () => batch.Add(session.WorldEvents.CaptureSave(entities))); // 0.17
        if (session.Teams != null) SaveSystem.Capture(batch, "teams.json", () => { var f = session.Teams.CaptureSave(entities); if (f != null) batch.Add(f); }); // 0.19: player factions
        if (session.Waypoints != null) SaveSystem.Capture(batch, "waypoints.json", () => { var f = session.Waypoints.CaptureSave(entities); if (f != null) batch.Add(f); }); // 0.32: map waypoints
        if (session.ClearMarks != null) SaveSystem.Capture(batch, "clearmarks.json", () => { var f = session.ClearMarks.CaptureSave(entities); if (f != null) batch.Add(f); }); // 0.39: marked trees and rocks
        if (session.OreDug != null) SaveSystem.Capture(batch, "oredug.json", () => { var f = session.OreDug.CaptureSave(entities); if (f != null) batch.Add(f); }); // 0.46
        if (session.OreExplored != null) SaveSystem.Capture(batch, "oremap.json", () => { var f = session.OreExplored.CaptureSave(entities); if (f != null) batch.Add(f); }); // 0.45: ore map
        if (session.Boats != null) SaveSystem.Capture(batch, "boats.json", () => { var f = session.Boats.CaptureSave(entities); if (f != null) batch.Add(f); }); // 0.40: boats
    }

    /// <summary>Leaving a world: the statistics stop counting.</summary>
    public static void Detach()
    {
        _active?.Detach();
        _active = null;
    }
}
