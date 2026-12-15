using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.42 multiplayer groups "pings42" (host "pga", guest "pgb") and "cavegate42" (host "cga", guest "cgb").
public partial class Main
{
    bool _pings42Done;

    /// <summary>
    /// MP group "pings42": the guest joins the host's clan. Each sends a signal, the other one gets it (with name and kind);
    /// the guest's fourth signal within 4 s is refused with a notice. "cavegate42": the guest walks into a cave mouth and
    /// stands: he is inside (first person); at the exit he stands again: out. The host sees both trips of the guest.
    /// Prints "[mp] pings42: …" / "[mp] cavegate42: … ok=…".
    /// </summary>
    async Task MpPings42(string role, IPlayerDirectory dir)
    {
        bool host = role is "pga" or "cga";
        bool cave = role is "cga" or "cgb";
        var got = new List<PingEvent>();
        var notices = new List<string>();
        var gates = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is PingEvent pe) got.Add(pe);
            else if (e is NoticeEvent n) notices.Add(n.Text);
            else if (e is CaveGateEvent g) gates.Add(g.Op);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            var p = _world.Player;
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (cave)
            {
                if (host)
                {
                    // The host only watches: the guest's two trips through the gate (log of the authority).
                    int trips0 = _authority.CaveGateTrips;
                    bool two = await WaitFor(() => !InGame || _authority.CaveGateTrips >= trips0 + 2 || dir.Players.Count < 2, 200);
                    GD.Print($"[mp] cavegate42: host: guest #{other} went in and out by standing {_authority.CaveGateTrips - trips0} ok={two && _authority.CaveGateTrips >= trips0 + 2}");
                    return;
                }
                await MpCaveGate42Guest(gates);
                return;
            }
            if (host)
            {
                // Guest first (Gefahr), then the host answers (Hilfe).
                bool fromGuest = await WaitFor(() => !InGame || got.Any(g => g.NetId == other && g.Kind == (int)PingKind.Danger), 60);
                var g1 = got.FirstOrDefault(g => g.NetId == other);
                GD.Print(Invariant($"[mp] pings42: host got the guest's signal '{(g1 != null ? PingRules.Label((PingKind)g1.Kind) : "-")}' from {g1?.Name} on the overlay {PingOverlay.Find(_hud)?.Pings.Any(a => a.NetId == other) == true} ok={fromGuest && g1 != null && PingOverlay.Find(_hud)?.Pings.Any(a => a.NetId == other) == true}"));
                await Wait(1);
                _session.Actions.Send(new PingCommand((int)PingKind.Help, p.WorldX + 6, p.WorldZ - 3));
                bool refused = await WaitFor(() => !InGame || _authority.PingsRefused > 0, 60);
                GD.Print($"[mp] pings42: host: the guest's burst: refused {_authority.PingsRefused}, sent {_authority.PingsSent} ok={refused && _authority.PingsRefused == 1}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                _session.Actions.Send(new PingCommand((int)PingKind.Danger, p.WorldX + 8, p.WorldZ + 4));
                bool own = await WaitFor(() => !InGame || got.Any(g => g.NetId == dir.LocalNetId), 10);
                bool fromHost = await WaitFor(() => !InGame || got.Any(g => g.NetId == other && g.Kind == (int)PingKind.Help), 30);
                string chat = _chat?.LastLineText ?? "";
                GD.Print($"[mp] pings42: guest: own signal back {own}, the host's '{PingRules.Label(PingKind.Help)}' {fromHost}, chat '{chat}' ok={own && fromHost && chat.StartsWith(PingRules.Label(PingKind.Help))}");
                await Wait(PingRules.BurstSeconds + 0.5);
                int got0 = got.Count, notes0 = notices.Count;
                for (int i = 0; i < 4; i++) _session.Actions.Send(new PingCommand((int)PingKind.Here, p.WorldX + i * 4, p.WorldZ));
                bool note = await WaitFor(() => !InGame || notices.Skip(notes0).Contains(PingRules.TextTooMany), 10);
                await Wait(1);
                GD.Print($"[mp] pings42: guest: four at once: got back {got.Count - got0}, notice '{(note ? PingRules.TextTooMany : "-")}' ok={note && got.Count - got0 == 3}");
                // Gone after 8 s on the guest as well.
                var ov = PingOverlay.Find(_hud);
                bool gone = await WaitFor(() => !InGame || ov == null || ov.Pings.Count == 0, PingRules.LifeSeconds + 6);
                GD.Print($"[mp] pings42: guest: signals gone after {PingRules.LifeSeconds:0} s {gone} ok={gone && ov != null}");
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] {(cave ? "cavegate42" : "pings42")}: {role} failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _pings42Done = true;
        }
    }

    async Task MpCaveGate42Guest(List<string> gates)
    {
        var p = _world.Player;
        var caves = _world.Generator?.Caves;
        var site = caves?.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, p.WorldX, p.WorldZ)).FirstOrDefault();
        if (site == null)
        {
            GD.Print("[mp] cavegate42: guest: no cave ok=False");
            return;
        }
        int id = site.Id;
        _session.Actions.Send(new DebugCaveCommand(id, "reset"));
        await Wait(0.3);
        _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
        var (ox, oz) = site.OutsidePos;
        bool atMouth = await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, ox, oz) < 2, 8);
        await Wait(1.0);
        if (!InGame || !atMouth)
        {
            GD.Print($"[mp] cavegate42: guest: at the mouth {atMouth} ok=False");
            return;
        }
        var (fx, fz) = site.FrontDir;
        var hud = CaveHud.Ensure(_hud);
        p.WalkTo(site.EntranceX + fx * 0.6, site.EntranceZ + fz * 0.6);
        bool bar = await WaitFor(() => !InGame || hud?.GateShown == CaveGateRules.TextEnter, 10);
        bool inside = await WaitFor(() => !InGame || site.Contains(p.WorldX, p.WorldZ), 8);
        bool fp = await WaitFor(() => !InGame || _caveFirstPerson?.Active == true, 3);
        GD.Print($"[mp] cavegate42: guest walked into the mouth: bar {bar}, inside {inside}, first person {fp}, gate events '{string.Join(",", gates)}' ok={bar && inside && fp && gates.Contains("start")}");
        if (!inside || !InGame) return;
        await Wait(1.0);
        var (ex, ez) = site.ExitPos;
        bool near = await WalkCave(site, ex, ez, 3.2, 40);
        p.WalkTo(ex, ez);
        bool leaveBar = await WaitFor(() => !InGame || hud?.GateShown == CaveGateRules.TextLeave, 10);
        bool left = await WaitFor(() => !InGame || !site.Contains(p.WorldX, p.WorldZ), 10);
        bool normal = await WaitFor(() => !InGame || _caveFirstPerson?.Active != true, 3);
        await Wait(CaveGateRules.DwellSeconds + 1);
        bool stays = !caves.InCave(p.WorldX, p.WorldZ);
        GD.Print($"[mp] cavegate42: guest stood in the exit: near {near}, bar {leaveBar}, out {left}, normal view {normal}, stays outside {stays} ok={leaveBar && left && normal && stays}");
        await Wait(1);
    }
}
