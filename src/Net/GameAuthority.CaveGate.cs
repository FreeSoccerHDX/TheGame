using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.42 into and out of a cave on foot (rules and numbers: CaveGateRules in src/Game/Pings.cs).
//
// Every tick (from TickCaves) each hero in a mouth zone (outside) or the exit zone (inside) who stands still charges
// CaveGateRules.DwellSeconds of simulated time; then he goes through exactly like with CaveCommand (CaveAct: same reach and
// water checks, CaveTravelEvent). Only that hero gets CaveGateEvent "start" (his client shows the bar) and "cancel"
// (he moved or left). Moving more than CaveGateRules.MoveTolerance restarts the count. A zone reacts only after the hero
// was outside of every zone once: after a trip, a join, a load or a jump into it (no going back and forth by itself).
public sealed partial class GameAuthority
{
    sealed class CaveGateState
    {
        public bool Armed, Charging;
        public int Cave = -1;
        public CaveAction Action;
        public double LastX, LastZ, AnchorX, AnchorZ, Held;
    }

    readonly Dictionary<int, CaveGateState> _caveGates = new();
    readonly List<int> _caveGateGone = new();

    /// <summary>0.42: a hero's gate bar started ("start"), was cancelled ("cancel") or took him through ("through"): net id, op, cave (tests, logs).</summary>
    public event Action<int, string, int> CaveGateChanged;
    /// <summary>0.42: trips through a mouth or exit by standing in it (tests).</summary>
    public int CaveGateTrips { get; private set; }

    /// <summary>0.42 tests: the hero's gate bar is charging.</summary>
    public bool CaveGateCharging(int netId) => _caveGates.TryGetValue(netId, out var g) && g.Charging;

    void TickCaveGates(double dt)
    {
        _caveGateGone.Clear();
        foreach (int id in _caveGates.Keys)
            if (!_players.ContainsKey(id)) _caveGateGone.Add(id);
        foreach (int id in _caveGateGone) _caveGates.Remove(id);
        foreach (var (id, p) in _players)
        {
            if (!_caveGates.TryGetValue(id, out var g))
            {
                _caveGates[id] = g = new CaveGateState { LastX = p.X, LastZ = p.Z }; // a hero who joins inside a zone must leave it first
                continue;
            }
            bool jumped = Dist(p.X, p.Z, g.LastX, g.LastZ) > CaveGateRules.JumpDistance;
            g.LastX = p.X;
            g.LastZ = p.Z;
            var zone = CaveGateRules.ZoneAt(Caves, p.X, p.Z);
            if (zone == null || zone.Value.Action == CaveAction.Enter && !CaveRaidRules.HeroEnters) // 0.53: heroes stay outside
            {
                StopCaveGate(id, g);
                g.Cave = -1;
                g.Armed = true;
                continue;
            }
            var (cave, action) = zone.Value;
            if (jumped) g.Armed = false;
            if (cave != g.Cave || action != g.Action)
            {
                StopCaveGate(id, g);
                g.Cave = cave;
                g.Action = action;
            }
            if (!g.Armed || HeroIsDown(id) || p.Vitals.Health <= 0 || p.Swimming || HeroAboard(id))
            {
                StopCaveGate(id, g);
                continue;
            }
            if (Dist(p.X, p.Z, g.AnchorX, g.AnchorZ) > CaveGateRules.MoveTolerance || g.Held < 0)
            {
                StopCaveGate(id, g); // he walks: the count starts again where he stops
                g.AnchorX = p.X;
                g.AnchorZ = p.Z;
                g.Held = 0;
                continue;
            }
            g.Held += dt;
            if (!g.Charging && g.Held >= CaveGateRules.SettleSeconds - 1e-9)
            {
                g.Charging = true;
                Sink?.Send(id, new CaveGateEvent("start", cave, action, CaveGateRules.DwellSeconds, Math.Round(g.Held, 3)));
                CaveGateChanged?.Invoke(id, "start", cave);
            }
            if (g.Held < CaveGateRules.DwellSeconds - 1e-6) continue;
            g.Charging = false;
            g.Armed = false;
            g.Held = -1;
            bool inside0 = Caves.SiteAt(p.X, p.Z) != null;
            CaveAct(id, p, new CaveCommand(cave, action));
            bool through = (Caves.SiteAt(p.X, p.Z) != null) != inside0;
            if (through)
            {
                CaveGateTrips++;
                g.LastX = p.X;
                g.LastZ = p.Z;
            }
            else Sink?.Send(id, new CaveGateEvent("cancel", cave, action, CaveGateRules.DwellSeconds));
            CaveGateChanged?.Invoke(id, through ? "through" : "cancel", cave);
        }
    }

    void StopCaveGate(int netId, CaveGateState g)
    {
        g.Held = 0;
        if (!g.Charging) return;
        g.Charging = false;
        Sink?.Send(netId, new CaveGateEvent("cancel", g.Cave, g.Action, CaveGateRules.DwellSeconds));
        CaveGateChanged?.Invoke(netId, "cancel", g.Cave);
    }
}
