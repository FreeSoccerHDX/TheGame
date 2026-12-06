using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.30 roadmap stage 28 (Simulationsstufen S1/S2, GameAuthority.FarSim.cs): tour step "farsim" and multiplayer step "farsim".
public partial class Main
{
    /// <summary>A dry spot <paramref name="minD"/>..<paramref name="maxD"/> m from (x, z) (generator heights; the authority does not check placement).</summary>
    (double X, double Z)? FarDrySpot(double x, double z, double minD, double maxD, int angleOffset = 0)
    {
        var gen = _world.Generator;
        for (double d = minD; d <= maxD; d += 100)
            for (int i = 0; i < 16; i++)
            {
                double ang = (i + angleOffset) * Math.Tau / 16, fx = x + Math.Cos(ang) * d, fz = z + Math.Sin(ang) * d;
                if (gen.InBounds(fx, fz) && gen.Height(fx, fz) > 1.5f && gen.Height(fx + 3, fz) > 1.5f && gen.Height(fx + 3, fz + 3) > 1.5f
                    && gen.Height(fx - 6, fz - 6) > 1.5f && !gen.InCave(fx, fz) && !gen.InSettlement(fx, fz)) return (fx, fz);
            }
        return null;
    }

    /// <summary>
    /// Tour step "farsim" (single player): a furnace with 20 stone and 3 charcoal ~600 m away runs coarsely (S2) while the
    /// hero stays home; it keeps producing. The hero jumps there: the furnace is reconstructed (S1) with as many bricks as
    /// the elapsed time allows, the machine window shows it (screenshot "farsim"). The furnace is removed, the hero
    /// jumps back. Prints "[auto] farsim: … ok=…".
    /// </summary>
    async Task TourFarSim(string dir)
    {
        var p = _world.Player;
        var store = _session.Buildings;
        Building furnace = null;
        double hx = p.WorldX, hz = p.WorldZ;
        try
        {
            if (_authority == null || BuildingDatabase.Get("building.furnace") == null)
            {
                GD.Print("[auto] farsim: no local authority ok=False");
                return;
            }
            if (FarDrySpot(hx, hz, 600, 1200, 3) is not { } f)
            {
                GD.Print("[auto] farsim: no dry spot 600-1200 m away ok=False");
                return;
            }
            furnace = store.Add(new Building { Def = "building.furnace", X = (int)Math.Floor(f.X), Z = (int)Math.Floor(f.Z), Owner = "tour" });
            _authority.InsertInto(furnace, "item.stone", 20);
            _authority.InsertInto(furnace, "item.charcoal", 3);
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(furnace.Clone(), 0));
            ulong t0 = Time.GetTicksMsec();
            long coarse0 = _authority.FarStats.CoarseSteps, rec0 = _authority.FarStats.Reconstructed;
            await Wait(1.2);
            bool far = _authority.IsFarSimulated(furnace.Id);
            await WaitFor(() => furnace.Machine?.Produced >= 2, 14);
            int awayUnits = furnace.Machine?.Produced ?? 0;
            long coarse = _authority.FarStats.CoarseSteps - coarse0;
            double away = (Time.GetTicksMsec() - t0) / 1000.0;
            GD.Print(Inv($"[auto] farsim: furnace {Dist(hx, hz, f.X, f.Z):0} m away runs coarsely far={far} units={awayUnits} after {away:0.0} s, coarse steps {coarse} ok={far && awayUnits >= 2 && coarse >= 3}"));

            // The hero comes: reconstruction (the pending second worked off), then the full simulation.
            _world.TeleportPlayer(f.X + 3.5, f.Z + 4.5);
            _world.Rig.ZoomTo(14f, 48f);
            _world.Rig.SnapToTarget();
            await WaitFor(() => !_authority.IsFarSimulated(furnace.Id), 5);
            double t = (Time.GetTicksMsec() - t0) / 1000.0;
            var m = furnace.Machine;
            int expected = Math.Min(10, (int)Math.Floor(t / 4.0)); // 4 s a brick, 20 stone = 10 bricks, 3 charcoal = 60 s
            bool exact = m != null && Math.Abs(m.Produced - expected) <= 1 && m.Produced * 2 + m.Input.Sum(s => s.Count) == 20;
            GD.Print(Inv($"[auto] farsim: hero arrived after {t:0.0} s: near={!_authority.IsFarSimulated(furnace.Id)} reconstructed={_authority.FarStats.Reconstructed - rec0} units={m?.Produced} expected~{expected} stone left={m?.Input.Sum(s => s.Count)} status={m?.Status} ok={exact && _authority.FarStats.Reconstructed > rec0}"));
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
            int before = m?.Produced ?? 0;
            p.RaiseBuildingUsed(furnace);
            await Frames(3);
            var window = _hud.GetNodeOrNull<MachineWindow>("Machine");
            await WaitFor(() => furnace.Machine?.Produced > before || furnace.Machine?.Produced >= 10, 6);
            await Shot(dir, "farsim");
            bool open = window != null && window.IsOpen && window.BuildingId == furnace.Id;
            GD.Print(Inv($"[auto] farsim: near it works on every tick units {before}->{furnace.Machine?.Produced} window={open} ok={open && (furnace.Machine?.Produced > before || before >= 10)}"));
            window?.Close();
            _hud.Inventory.Close();
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] farsim failed: {e}");
            GD.Print($"[auto] farsim: exception ok=False {e.Message}");
        }
        finally
        {
            if (furnace != null)
            {
                store.Remove(furnace.Id);
                _authority?.Sink?.Broadcast(new BuildingRemovedEvent(furnace.Id, 0));
            }
            _world.TeleportPlayer(hx, hz);
            _world.Rig.ZoomTo(16f, 50f);
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
        }
    }

    /// <summary>
    /// Multiplayer step "farsim" (role a, a guest of the dedicated server; DebugInterestCommand "farsim-…"): the server places
    /// a furnace (20 stone, 3 charcoal) ~2.5 km away, outside her interest area and far from every player, so it runs
    /// coarsely (S2) and its progress is not sent. After ~14 s the server reports it working far away. The hero jumps
    /// there: the region arrives with the furnace brought up to date (units as the elapsed time allows), the server runs
    /// it fully again (S1) and further bricks arrive live. Removes the furnace and jumps home. Prints "[mp] farsim: …".
    /// </summary>
    async Task MpFarSim()
    {
        var a = _session.Actions;
        var p = _world.Player;
        double hx = p.WorldX, hz = p.WorldZ;
        long id = 0;
        string last = null;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n && n.Text.StartsWith(GameAuthority.FarSimNotice)) last = n.Text;
        }
        static (long Id, bool Far, int Units) Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return (0, false, -1);
            var parts = text[GameAuthority.FarSimNotice.Length..].Split(' ');
            long.TryParse(parts[0], out long bid);
            bool far = parts.Any(s => s == "far=True");
            int units = parts.Where(s => s.StartsWith("produced=")).Select(s => int.TryParse(s[9..], out int u) ? u : -1).FirstOrDefault(-1);
            return (bid, far, units);
        }
        a.EventReceived += OnEvent;
        try
        {
            if (FarDrySpot(hx, hz, 2400, 3600, 5) is not { } f)
            {
                GD.Print("[mp] farsim: placed ok=False (no dry far spot)");
                return;
            }
            a.Send(new DebugInterestCommand("farsim-machine", f.X, f.Z, Count: 20));
            bool told = await WaitFor(() => !InGame || last != null, 8);
            if (!InGame) return;
            var placed = Parse(last);
            id = placed.Id;
            ulong t0 = Time.GetTicksMsec();
            bool known = await WaitFor(() => !InGame || _session.Buildings.Get(id) != null, 5);
            GD.Print(Inv($"[mp] farsim: placed id={id} at ({f.X:0}, {f.Z:0}) {Dist(hx, hz, f.X, f.Z):0} m away far={placed.Far} known={known} ok={told && id > 0 && placed.Far && known}"));
            if (id <= 0) return;

            // 1. Away: the server keeps it working (coarsely); its progress is not sent to her.
            await Wait(14);
            if (!InGame) return;
            last = null;
            a.Send(new DebugInterestCommand("farsim-info", 0, 0, Count: (int)id));
            await WaitFor(() => !InGame || last != null, 5);
            if (!InGame) return;
            var away = Parse(last);
            int mirrorAway = _session.Buildings.Get(id)?.Machine?.Produced ?? -1;
            GD.Print(Inv($"[mp] farsim: away server far={away.Far} units={away.Units} mirror units={mirrorAway} ok={away.Far && away.Units >= 2 && mirrorAway == 0}"));

            // 2. She comes: the region arrives with the furnace up to date, the server runs it fully again.
            a.Send(new DebugInterestCommand("teleport", f.X + 3, f.Z + 4));
            bool arrived = await WaitFor(() => !InGame || (_session.Buildings.Get(id)?.Machine?.Produced ?? 0) > 0, 10);
            if (!InGame) return;
            double t = (Time.GetTicksMsec() - t0) / 1000.0;
            var mb = _session.Buildings.Get(id)?.Machine;
            int expected = Math.Min(10, (int)Math.Floor(t / 4.0));
            int stone = mb?.Input?.Sum(s => s.Count) ?? -1;
            bool consistent = mb != null && Math.Abs(mb.Produced - expected) <= 1 && mb.Produced * 2 + stone == 20;
            await Wait(1.0);
            last = null;
            a.Send(new DebugInterestCommand("farsim-info", 0, 0, Count: (int)id));
            await WaitFor(() => !InGame || last != null, 5);
            if (!InGame) return;
            var there = Parse(last);
            GD.Print(Inv($"[mp] farsim: there after {t:0.0} s mirror units={mb?.Produced} stone={stone} expected~{expected} server far={there.Far} units={there.Units} ok={arrived && consistent && !there.Far && Math.Abs(there.Units - (mb?.Produced ?? -9)) <= 1}"));

            // 3. Near: further bricks arrive live.
            int before = _session.Buildings.Get(id)?.Machine?.Produced ?? 0;
            bool live = await WaitFor(() => !InGame || (_session.Buildings.Get(id)?.Machine?.Produced ?? 0) > before || before >= 10, 9);
            if (!InGame) return;
            GD.Print(Inv($"[mp] farsim: live units {before}->{_session.Buildings.Get(id)?.Machine?.Produced} ok={live}"));
        }
        finally
        {
            a.EventReceived -= OnEvent;
            if (InGame)
            {
                if (id > 0) a.Send(new DebugInterestCommand("farsim-remove", 0, 0, Count: (int)id));
                a.Send(new DebugInterestCommand("teleport", hx, hz));
                await WaitFor(() => !InGame || Math.Abs(p.WorldX - hx) + Math.Abs(p.WorldZ - hz) < 3, 8);
                await Wait(1.0);
                GD.Print(Inv($"[mp] farsim: done hero=({p.WorldX:0}, {p.WorldZ:0}) removed={_session.Buildings.Get(id) == null}"));
            }
        }
    }
}
