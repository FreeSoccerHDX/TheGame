using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: the scripts of the mods are a class of their own (ModScripts); this is the only place where they and the rest of the rules meet.
public sealed partial class GameAuthority
{
    ModScripts _scripts;
    public ModScripts Scripts => _scripts ??= new ModScripts(new ScriptHost(this));

    /// <summary>Puts goods into the village stock and tells the players; returns how many fitted in.</summary>
    int AddAndSync(int team, string item, int count)
    {
        int added = StockAdd(team, item, count);
        if (added > 0) SyncVillage(team, item);
        return added;
    }

    sealed class ScriptHost : IScriptHost
    {
        readonly GameAuthority _a;
        Random _rng;
        public ScriptHost(GameAuthority a) => _a = a;

        public int Seed => _a.Changes.Seed;
        public bool DebugAllowed => _a.AllowDebugCommands;
        public WorldClock Clock => _a.Clock;
        public IEnumerable<Building> Buildings => _a.Buildings?.All ?? Enumerable.Empty<Building>();
        public bool EnemiesOn => _a.EnemyMode != EnemyMode.Off;
        public void Broadcast(GameEvent e) => _a.Sink?.Broadcast(e);
        public IDisposable Listen(ModScripts scripts) => new Ears(_a, scripts);

        public int Population(int team) => _a.WorkerCount(team);
        public int StockCount(int team, string item) => _a.VillageCount(team, item);
        public int AddToStock(int team, string item, int count) => _a.AddAndSync(team, item, count);

        public int TakeFromStock(int team, string item, int count)
        {
            int taken = _a.Village?.Take(team, item, count) ?? 0;
            if (taken > 0) _a.SyncVillage(team, item);
            return taken;
        }

        public void SetJobPriority(string category, int priority) => _a.SetJobPriority(NetConst.HostNetId, new JobPriorityCommand(category, priority)); // the player command's own path

        public EventEntry FireEvent(EventDef def)
        {
            bool ready = EventRules.Ready(def.Id, _a.EventNow, _a.EventState.Cooldowns)
                && !(def.Choices.Count > 0 && _a.EventState.Log.Any(e => e.Open && EventRules.Of(e, VillageRules.DefaultTeam))); // 0.33: team 1's question
            return ready ? _a.FireEvent(def.Id) : null;
        }

        public CommandRegistry Commands => _a.Chat.Commands;
        public void RemoveCommands(string mod) => _a.Chat.RemoveCommands(mod);
        public string SendChat(int netId, IEnumerable<ChatPart> parts, string name) =>
            netId >= 0 && !_a._players.ContainsKey(netId) ? null : _a.Chat.SendChat(netId, parts, ChatKind.Server, name);

        public int SpawnEnemies(string kind, int count, double distance)
        {
            var tc = _a.TeamCentre(VillageRules.DefaultTeam);
            if (tc == null) return 0;
            var f = tc.GetFootprint();
            double cx = f.CenterX, cz = f.CenterZ, d = Math.Clamp(distance, 15, 150);
            _rng ??= new Random(unchecked(Seed * 97 + 5));
            double a0 = _rng.NextDouble() * Math.Tau;
            double sx = cx + d, sz = cz;
            bool found = false; // 0.40: a place from which they can walk to the village (GameAuthority.LandReach.cs)
            for (int i = 0; i < 12; i++)
            {
                double a = a0 + i * Math.Tau / 12;
                double px = cx + Math.Cos(a) * d, pz = cz + Math.Sin(a) * d;
                if ((_a.GroundAt?.Invoke(px, pz) ?? 1f) <= WaterLevel + 0.3f || _a.InCaveSpace(px, pz) || !_a.OnFoot(px, pz, cx, cz)) continue;
                (sx, sz) = (px, pz);
                found = true;
                break;
            }
            if (!found && _a.Reach is { } reach)
            {
                if (reach.Spot(cx, cz, a0, d, _a.DryGround) is not { } near) return 0;
                (sx, sz) = near;
            }
            double hx = cx + (sx - cx) * 0.5, hz = cz + (sz - cz) * 0.5;
            int n = 0;
            for (int i = 0; i < count; i++)
            {
                var (ox, oz) = UnitRules.FormationOffset(i, count);
                if (_a.SpawnEnemy(kind, sx + ox * 1.6, sz + oz * 1.6, hx, hz) != 0) n++;
            }
            return n;
        }
    }

    /// <summary>The sources of the script hooks (the bus may be the game-wide one).</summary>
    sealed class Ears : IDisposable
    {
        readonly GameAuthority _a;
        readonly ModScripts _to;
        readonly IDisposable _crafted, _placed;

        public Ears(GameAuthority a, ModScripts to)
        {
            (_a, _to) = (a, to);
            _crafted = a.Events?.Subscribe<ItemsCrafted>(to.Crafted);
            _placed = a.Events?.Subscribe<BuildingPlaced>(OnPlaced);
            a.UnitKilled += to.UnitKilled;
            a.EnemySpawned += to.UnitSpawned;
            a.WorldEventFired += to.EventFired;
        }

        void OnPlaced(BuildingPlaced e)
        {
            if (_a.Buildings?.Get(e.BuildingId) is { Construction: null } b) _to.BuildingFinished(b); // placed finished (no site)
        }

        public void Dispose()
        {
            _crafted?.Dispose();
            _placed?.Dispose();
            _a.UnitKilled -= _to.UnitKilled;
            _a.EnemySpawned -= _to.UnitSpawned;
            _a.WorldEventFired -= _to.EventFired;
        }
    }
}
