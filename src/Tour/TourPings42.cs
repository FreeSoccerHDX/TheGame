using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.42 playtest round I: signals ("Pings"), going through a cave mouth or exit by standing in it, the mouse in first person.
// Tour steps "pings42" and "cavegate42", MP group "pings42" / "cavegate42" (roles "pga" host, "pgb" guest).
public partial class Main
{
    /// <summary>
    /// Tour step "pings42": the key (Q; G stays "Stellung halten"), a tap sets the standard signal at the mouse, the wheel
    /// picks a kind, marker in the world, arrow at the screen edge, map and minimap, chat line, gone after 8 s (ticks),
    /// spam limit, only the own clan. Prints "[auto] pings42: … ok=…".
    /// </summary>
    async Task TourPings42(string dir)
    {
        const int Bot = 83;
        var ov = PingOverlay.Find(_hud);
        var p = _world.Player;
        var rig = _world.Rig;
        var mm = Minimap.Find(_hud);
        var map = MapWindow.Find(_hud);
        if (ov == null || p == null || mm == null || map == null)
        {
            GD.Print("[auto] pings42: setup ok=False");
            return;
        }
        bool minimap0 = GameSettings.Current.ShowMinimap;
        bool botAdded = false;
        try
        {
            GameSettings.Current.ShowMinimap = true;
            await CloseEventCard();
            rig.ZoomTo(22f, 50f);
            rig.SnapToTarget();
            await Wait(0.5);
            // 1) Key: Q is free and bound; G is still the troops' key.
            string q = InputSetup.DescribeAction("ping"), g = InputSetup.DescribeAction("troop_hold");
            bool keys = InputMap.HasAction("ping") && q == "Q" && g == "G";
            GD.Print($"[auto] pings42: key '{q}' (G is '{g}' = Stellung halten, so Q) ok={keys}");

            // 2) A tap (the real key) sets the standard signal; chat, sound.
            int got0 = _pingsReceived;
            var centre = GetViewport().GetVisibleRect().Size * 0.5f;
            PressKey(Key.Q);
            bool tap = await WaitFor(() => _pingsReceived > got0, 3);
            var first = ov.Pings.LastOrDefault();
            string chat = _chat?.LastLineText ?? "";
            GD.Print($"[auto] pings42: tap Q -> '{(first != null ? PingRules.Label(first.Kind) : "-")}', chat '{chat}' ok={tap && first?.Kind == PingRules.Standard && chat.StartsWith(PingRules.Label(PingRules.Standard))}");

            // 3) The wheel: open, pointer to the upper right = "Achtung, Gefahr!", screenshot; let go = that signal at the spot.
            ov.SimulateWheel(centre + new Vector2(-60, 40), new Vector2(70, -45));
            await Frames(3);
            bool wheel = ov.WheelOpen && ov.WheelSelected == (int)PingKind.Danger;
            await Shot(dir, "pings42_wheel");
            ov.CloseWheel();
            int got1 = _pingsReceived;
            ov.Simulate(centre + new Vector2(120, 60), (int)PingKind.Danger);
            bool danger = await WaitFor(() => _pingsReceived > got1, 3) && ov.Pings.LastOrDefault()?.Kind == PingKind.Danger;
            var dp = ov.Pings.LastOrDefault();
            _world.PickGround(centre + new Vector2(120, 60), out double wx, out double wz);
            bool there = dp != null && Dist(dp.X, dp.Z, wx, wz) < 0.5;
            ov.Simulate(centre + new Vector2(-150, -40), (int)PingKind.Resources);
            await WaitFor(() => ov.Pings.Count >= 3, 3);
            await Frames(3);
            int markers = ov.DrawnMarkers;
            await Shot(dir, "pings42_markers");
            GD.Print($"[auto] pings42: wheel open and pointer picks Gefahr {wheel}, signal Gefahr {danger} at the spot {there}, shown {ov.Pings.Count}, markers in the world {markers} ok={wheel && danger && there && ov.Pings.Count >= 3 && markers >= 2}");

            // 4) Far behind the camera: an arrow at the edge; map and minimap show it.
            await Wait(4.2); // the spam window
            double yaw = rig.Yaw;
            double bx = p.WorldX + Math.Sin(yaw) * 140, bz = p.WorldZ + Math.Cos(yaw) * 140; // behind the camera (it looks along −Z turned by yaw)
            int got2 = _pingsReceived;
            _session.Actions.Send(new PingCommand((int)PingKind.Help, bx, bz));
            await WaitFor(() => _pingsReceived > got2, 3);
            await Frames(4);
            int arrows = ov.DrawnArrows;
            await Wait(0.4); // the minimap redraws 8 times a second
            int onMini = mm.DrawnPings;
            if (!map.IsOpen) PressKey(Key.M);
            await Frames(4);
            bool layer = MapLayers.Get(PingLayer) != null && MapWindow.IsLayerOn(PingLayer);
            await Shot(dir, "pings42_map");
            if (map.IsOpen) PressKey(Key.M);
            await Frames(3);
            GD.Print($"[auto] pings42: far signal: arrows at the edge {arrows}, minimap {onMini}, map layer {layer} ok={arrows >= 1 && onMini >= 1 && layer}");

            // 5) Gone after 8 s of game time (ticks of the signal's event).
            long t0 = ov.Pings.Count > 0 ? ov.Pings.Max(a => a.Tick) : -1;
            bool gone = await WaitFor(() => ov.Pings.Count == 0, PingRules.LifeSeconds + 4);
            long lived = TestTick - t0;
            bool lifeOk = gone && lived >= TicksOf(PingRules.LifeSeconds) - 1 && lived <= TicksOf(PingRules.LifeSeconds) + 15;
            GD.Print($"[auto] pings42: gone {gone} after {lived} ticks of the last (want {TicksOf(PingRules.LifeSeconds)}) ok={lifeOk}");

            // 6) Spam limit: the fourth within 4 s is refused with a notice.
            int refused0 = _authority.PingsRefused, sent0 = _authority.PingsSent;
            for (int i = 0; i < 4; i++) _session.Actions.Send(new PingCommand(0, p.WorldX + i * 5, p.WorldZ));
            await Frames(3);
            bool spam = _authority.PingsSent == sent0 + 3 && _authority.PingsRefused == refused0 + 1;
            GD.Print($"[auto] pings42: four at once: sent {_authority.PingsSent - sent0}, refused {_authority.PingsRefused - refused0} ('{PingRules.TextTooMany}') ok={spam}");

            // 7) Only the own clan: a player of another clan neither gets ours nor we his.
            _authority.AddPlayer(Bot, null, p.WorldX + 30, p.WorldZ);
            _authority.SetPlayerId(Bot, "tour-ping-bot");
            botAdded = true;
            _authority.Handle(Bot, new DiplomacyCommand("found", Name: "Fremdclan"));
            await Wait(4.2);
            int got3 = _pingsReceived;
            _session.Actions.Send(new PingCommand((int)PingKind.Attack, p.WorldX + 10, p.WorldZ));
            await WaitFor(() => _pingsReceived > got3, 3);
            bool notBot = !_authority.LastPingTo.Contains(Bot) && _authority.LastPingTo.Contains(NetConst.HostNetId);
            int got4 = _pingsReceived;
            _authority.Handle(Bot, new PingCommand((int)PingKind.Attack, p.WorldX + 20, p.WorldZ));
            await Frames(4);
            bool notUs = _pingsReceived == got4 && _authority.LastPingTo.SequenceEqual(new[] { Bot });
            GD.Print($"[auto] pings42: clan only: ours not to the other clan {notBot}, theirs not to us {notUs} ok={notBot && notUs && _authority.TeamOf(Bot) != _authority.TeamOf(NetConst.HostNetId)}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] pings42: failed {e.Message} ok=False");
        }
        finally
        {
            if (botAdded) _authority.RemovePlayer(Bot);
            GameSettings.Current.ShowMinimap = minimap0;
            ov.CloseWheel();
        }
    }

    /// <summary>
    /// Tour step "cavegate42": the hero walks into the nearest cave mouth and stands: the bar fills, after 1.5 s (ticks) he
    /// is inside; walking off cancels; standing in the exit takes him out (first person). The mouse in first person: an event
    /// question frees it, closing the card captures it again. Prints "[auto] cavegate42: … ok=…".
    /// </summary>
    async Task TourCaveGate42(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var site = NearestMouth(out double homeX, out double homeZ);
        var hud = CaveHud.Ensure(_hud);
        if (site == null || _caveFirstPerson == null || p == null)
        {
            GD.Print("[auto] cavegate42: setup ok=False");
            return;
        }
        int id = site.Id;
        var mode0 = _authority.EnemyMode;
        var ticks = new List<(string Op, long Tick)>();
        void OnGate(int net, string op, int cave)
        {
            if (net == NetConst.HostNetId) ticks.Add((op, TestTick));
        }
        _authority.CaveGateChanged += OnGate;
        try
        {
            _authority.EnemyMode = EnemyMode.Off;
            await CloseEventCard();
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            var (ox, oz) = site.OutsidePos;
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, ox, oz) < 1.5, 5);
            rig.RotateTo(site.EntranceFacing + Mathf.Pi * 0.8f);
            rig.ZoomTo(14f, 45f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var (fx, fz) = site.FrontDir;
            bool zoneOut = CaveGateRules.ZoneAt(_world.Generator.Caves, ox, oz) == null;

            // 1) Walk into the mouth and stop: the bar, then inside after 1.5 s.
            int starts0 = hud.GateStarts;
            p.WalkTo(site.EntranceX + fx * 0.6, site.EntranceZ + fz * 0.6);
            bool bar = await WaitFor(() => hud.GateShown == CaveGateRules.TextEnter && hud.GateFill > 0.3f, 8);
            string barText = hud.GateShown;
            await Shot(dir, "cavegate42_enter");
            bool inside = await WaitFor(() => site.Contains(p.WorldX, p.WorldZ), 5);
            long start = ticks.LastOrDefault(t => t.Op == "start").Tick, through = ticks.LastOrDefault(t => t.Op == "through").Tick;
            bool timing = TicksMatch(through - start, CaveGateRules.DwellSeconds - CaveGateRules.SettleSeconds, 2);
            bool fp = await WaitFor(() => _caveFirstPerson.Active && rig.FirstPerson, 3);
            GD.Print(Invariant($"[auto] cavegate42: walked into the mouth: bar '{barText}' {bar}, inside {inside} after {through - start} ticks of the bar (want {TicksOf(CaveGateRules.DwellSeconds - CaveGateRules.SettleSeconds)}), first person {fp}, the place he left counts not {zoneOut} ok={bar && inside && timing && fp && zoneOut && hud.GateStarts > starts0}"));
            if (!inside) return;
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // 2) The mouse in first person: an event question frees it, closing the card takes it again.
            bool captureBefore = _caveFirstPerson.WantsCapture;
            if (!captureBefore) GD.Print($"[auto] cavegate42: no capture: blocker '{CaveUiBlocker()}', alt {Input.IsKeyPressed(Key.Alt)}, view input {_world.InputEnabled}");
            var panel = EventPanel.Find(_hud);
            if (panel != null) panel.CapturedTest = () => _caveFirstPerson.WantsCapture;
            var entry = _authority.FireEvent("event.wolf_tracks", 0, VillageRules.LocalTeam);
            bool freed = await WaitFor(() => panel?.NeedsMouse == true && !_caveFirstPerson.WantsCapture, 3);
            await Shot(dir, "cavegate42_event_mouse");
            for (int i = 0; i < 3 && panel != null && panel.CloseRect.Size.X > 0; i++)
            {
                Click(panel.CloseRect.GetCenter());
                await Frames(3);
            }
            bool again = await WaitFor(() => _caveFirstPerson.WantsCapture, 3);
            if (panel != null) panel.CapturedTest = null;
            GD.Print($"[auto] cavegate42: mouse in first person: captured {captureBefore}, event question '{entry?.Id}' frees it {freed}, closed: captured again {again} ok={captureBefore && entry != null && freed && again}");

            // 3) The exit: in, off again (cancel), in and stand (out).
            var (ex, ez) = site.ExitPos;
            bool near = await WalkCave(site, ex, ez, 3.2, 40);
            int cancels0 = ticks.Count(t => t.Op == "cancel");
            p.WalkTo(ex, ez);
            bool charging = await WaitFor(() => hud.GateShown == CaveGateRules.TextLeave, 8);
            await Wait(0.3);
            await Shot(dir, "cavegate42_leave");
            var (ix, iz) = site.InsidePos(0);
            p.WalkTo(ix, iz);
            bool cancelled = await WaitFor(() => hud.GateShown == "" && ticks.Count(t => t.Op == "cancel") > cancels0, 4);
            bool stillIn = site.Contains(p.WorldX, p.WorldZ);
            await WaitFor(() => !p.HasTarget, 5);
            p.WalkTo(ex, ez);
            bool left = await WaitFor(() => !site.Contains(p.WorldX, p.WorldZ), 10);
            bool normal = await WaitFor(() => !_caveFirstPerson.Active && !rig.FirstPerson, 3);
            await Wait(0.8);
            GD.Print($"[auto] cavegate42: exit: near {near}, bar '{CaveGateRules.TextLeave}' {charging}, walking off cancels {cancelled} (still inside {stillIn}), standing again: out {left}, normal camera {normal} ok={near && charging && cancelled && stillIn && left && normal}");

            // 4) Outside he stands where he left: no going back in by itself.
            await Wait(CaveGateRules.DwellSeconds + 1);
            bool stays = !_world.Generator.Caves.InCave(p.WorldX, p.WorldZ);
            GD.Print($"[auto] cavegate42: outside again he stays outside {stays} ok={stays}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cavegate42: failed {e.Message} ok=False");
        }
        finally
        {
            _authority.CaveGateChanged -= OnGate;
            _authority.EnemyMode = mode0;
            if (_world.Generator.Caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await Wait(0.5);
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
        }
    }
}
