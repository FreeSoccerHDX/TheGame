using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.50: everything the scripts of the mods need from the game (GameAuthority.ScriptHost50.cs gives it to them).</summary>
internal interface IScriptHost
{
    /// <summary>World seed (random numbers of the scripts).</summary>
    int Seed { get; }
    /// <summary>Test commands (DebugScriptCommand) are allowed.</summary>
    bool DebugAllowed { get; }
    /// <summary>Null = a world without a clock.</summary>
    WorldClock Clock { get; }
    IEnumerable<Building> Buildings { get; }
    bool EnemiesOn { get; }
    void Broadcast(GameEvent e);
    /// <summary>Tells the scripts about crafted items, finished buildings, killed and new enemies and world events until it is disposed.</summary>
    IDisposable Listen(ModScripts scripts);

    int Population(int team);
    int StockCount(int team, string item);
    // Each returns how many really changed hands; the players see the new stock.
    int AddToStock(int team, string item, int count);
    int TakeFromStock(int team, string item, int count);

    /// <summary>Enemies on land <paramref name="distance"/> m from the town centre (15..150), roaming towards it; returns how many.</summary>
    int SpawnEnemies(string kind, int count, double distance);
    void SetJobPriority(string category, int priority);
    /// <summary>Null = refused (cooldown or an open question).</summary>
    EventEntry FireEvent(EventDef def);

    CommandRegistry Commands { get; }
    /// <summary>Removes the chat commands of a mod.</summary>
    void RemoveCommands(string mod);
    /// <summary>To one connection or everybody (-1); returns the plain text, null = there is no such player.</summary>
    string SendChat(int netId, IEnumerable<ChatPart> parts, string name);
}
