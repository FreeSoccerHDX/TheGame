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

namespace Gnomeworks;

// 0.53 "caveraid53": soldiers clear a cave like a player does it. The hero stays outside (prompt "Trupp schicken"), a right
// click with soldiers on the mouth opens the window, the chance follows the number of soldiers, the squad vanishes into the
// cave, wins (loaded dice), carries the chest on the shoulders and puts it down at the town centre, where the hero opens it.
// The way home is shortened (the core tests walk it). Pictures in German and English.
public partial class Main
{
    /// <summary>First roll 0 (won), then 0.99 (nobody falls).</summary>
    sealed class WinDice : Random
    {
        bool _first = true;
        public override double NextDouble()
        {
            double v = _first ? 0 : 0.99;
            _first = false;
            return v;
        }
    }

    async Task TourCaveRaid53(string dir)
    {
        var p = _world?.Player;
        var tc = _session?.Buildings?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || _authority == null || _caveView == null || tc == null || _world.Generator?.Caves?.Open.Any() != true)
        {
            GD.Print("[auto] caveraid53: setup ok=False");
            return;
        }
        var rig = _world.Rig;
        var window = CaveRaidWindow.Ensure(_hud);
        var hud = CaveHud.Ensure(_hud);
        int team = _authority.TeamOf(NetConst.HostNetId);
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var mode0 = _authority.EnemyMode;
        string language = L.Code;
        var before = _session.Units.All.Select(u => u.Id).ToHashSet();
        var site = _world.Generator.Caves.Open.OrderBy(s => s.Level).ThenBy(s => Dist(s.EntranceX, s.EntranceZ, homeX, homeZ)).First();
        var raids = _authority.CaveStates.Raids;
        try
        {
            CaveRaidRules.HeroEntersForTest = null; // as in a real game
            _authority.EnemyMode = EnemyMode.Normal;
            _authority.ClearEnemies();
            _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
            var (ox, oz) = site.OutsidePos;
            var (fx, fz) = site.FrontDir;

            // 1) The hero in the mouth: no way in, but the prompt for a squad.
            _world.TeleportPlayer(site.EntranceX + fx * 1.2, site.EntranceZ + fz * 1.2);
            rig.RotateTo(Mathf.Atan2((float)fx, (float)fz));
            rig.ZoomTo(20f, 42f);
            rig.SnapToTarget();
            bool prompt = await WaitFor(() => hud.PromptShown == CaveRaidRules.TextSend, 8);
            await Wait(CaveGateRules.DwellSeconds + 1);
            GD.Print($"[auto] caveraid53: hero stays outside, prompt '{hud.PromptShown}' ok={prompt && !p.InCave && hud.GateShown.Length == 0}");

            // 2) A right click with soldiers on the mouth opens the window.
            _world.TeleportPlayer(ox + fx * 7, oz + fz * 7);
            var squad = new List<Unit>();
            for (int i = 0; i < 9; i++)
            {
                var (sx, sz) = UnitRules.FormationOffset(i, 9);
                squad.Add(_authority.SpawnSoldier(team, i < 6 ? MilitaryRules.Warrior : MilitaryRules.Archer, ox + fx * 4 + sx, oz + fz * 4 + sz));
            }
            rig.SnapToTarget();
            await Wait(1.5);
            await WaitFor(() => _authority.CaveStates.Finds.Has(team, site.Id), 5);
            _world.Units.Select(squad.Take(8).Select(u => u.Id));
            await Frames(3);
            var at = rig.Camera.UnprojectPosition(_caveView.MouthPoint(site.Id) ?? Vector3.Zero);
            foreach (bool pressed in new[] { true, false })
                GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = pressed, Position = at, GlobalPosition = at }, true);
            bool opened = await WaitFor(() => window.IsOpen && window.Odds != null, 6);
            double eight = window.Odds?.Chance ?? -1;
            GD.Print($"[auto] caveraid53: right click with 8 soldiers opens the window of cave {window.Cave}, chosen {window.Chosen.Count}, '{window.ChanceText}' ok={opened && window.Cave == site.Id && window.Chosen.Count == 8 && eight is > 0.3 and < 1}");
            await Shot(dir, "caveraid53_fenster");

            // 3) Fewer soldiers, less chance; none: the button is off.
            window.Change(MilitaryRules.Warrior, -4);
            await WaitFor(() => window.Odds is { Count: 4 }, 6);
            double four = window.Odds?.Chance ?? 9;
            window.Change(MilitaryRules.Archer, -5);
            window.Change(MilitaryRules.Warrior, -5);
            await WaitFor(() => window.Odds is { Count: 0 }, 6);
            bool off = window.SendButton.Disabled;
            window.Change(MilitaryRules.Warrior, 6);
            window.Change(MilitaryRules.Archer, 3);
            await WaitFor(() => window.Odds is { Count: 9 }, 6);
            double nine = window.Odds?.Chance ?? -1;
            GD.Print($"[auto] caveraid53: chance 4 soldiers {four:0.00} < 8 {eight:0.00} < 9 {nine:0.00}, none: button off {off} ok={four < eight && eight < nine && off}");
            LangService.Switch("en");
            await Wait(1.3);
            await Shot(dir, "caveraid53_window_en");
            LangService.Switch(language);
            await Frames(3);
            var screen = GetViewport().GetVisibleRect().Size;
            var rect = window.PanelRect;
            GD.Print($"[auto] caveraid53: window {rect} inside {screen} ok={rect.Position.X >= 0 && rect.Position.Y >= 0 && rect.End.X <= screen.X && rect.End.Y <= screen.Y}");

            // 4) They go in and are out of sight.
            _authority.CaveRaidDice = new WinDice();
            window.SendButton.EmitSignal(BaseButton.SignalName.Pressed);
            bool inside = await WaitFor(() => raids.Raids.Any(r => r.Phase == CaveRaidPhase.Inside && r.Crew.Count == 9), 60);
            await WaitFor(() => squad.All(u => _session.Units.Get(u.Id) == null) && _session.CaveRaids.Raids.Any(r => r.Phase == CaveRaidPhase.Inside), 5);
            bool gone = squad.All(u => _session.Units.Get(u.Id) == null);
            GD.Print($"[auto] caveraid53: nine go in {inside}, nobody to be seen {gone}, window closed {!window.IsOpen} ok={inside && gone && !window.IsOpen}");
            if (!inside) return;

            // 5) They win: the chest is on somebody's shoulders.
            raids.Raids[0].Left = 0.5;
            bool won = await WaitFor(() => raids.Chests.Count == 1 && _caveView.HaulsShown == 1, 10);
            var chest = raids.Chests.FirstOrDefault();
            await Wait(0.6);
            var carrier = _session.Units.Get(chest?.Carrier ?? 0);
            float above = carrier != null && _caveView.HaulPoint(chest.Id) is { } hp ? hp.Y - TileBuilder.SurfaceHeight(_world.Generator, carrier.X, carrier.Z) : 0;
            GD.Print($"[auto] caveraid53: won {won}, chest {above:0.0} m above the ground, cave cleared {_session.Caves.Get(site.Id)?.Cleared} ok={won && carrier != null && above > 0.8f && _session.Caves.Get(site.Id)?.Cleared == true}");
            if (chest == null) return;
            _world.TeleportPlayer(carrier?.X + fx * 3 ?? ox, carrier?.Z + fz * 3 ?? oz);
            rig.ZoomTo(9f, 38f);
            rig.SnapToTarget();
            await Wait(0.6);
            await Shot(dir, "caveraid53_kiste_getragen");

            // 6) At the town centre it is put down, the hero opens it.
            var (dx, dz) = _authority.DoorExit(tc);
            int k = 0;
            foreach (var u in squad.Select(s => _authority.Units.Get(s.Id)).Where(u => u != null))
            {
                var f = tc.GetFootprint();
                double ax = dx - f.CenterX, az = dz - f.CenterZ, len = Math.Max(0.1, Math.Sqrt(ax * ax + az * az));
                (u.X, u.Z) = (dx + ax / len * 12 + k % 3, dz + az / len * 12 + k / 3);
                k++;
            }
            _world.TeleportPlayer(dx + 5, dz + 5);
            rig.SnapToTarget();
            bool down = await WaitFor(() => chest.Carrier == 0, 40);
            double far = tc.GetFootprint().DistanceTo(chest.X, chest.Z);
            GD.Print($"[auto] caveraid53: the chest stands {far:0.0} m from the town centre ok={down && far is > 1.5 and < 10}");
            _world.TeleportPlayer(chest.X + 1.2, chest.Z + 1.2);
            var tf = tc.GetFootprint();
            rig.RotateTo(Mathf.Atan2((float)(chest.X - tf.CenterX), (float)(chest.Z - tf.CenterZ)));
            rig.ZoomTo(16f, 42f);
            rig.SnapToTarget();
            bool offer = await WaitFor(() => hud.PromptShown == CaveRaidRules.TextOpen, 8);
            await Shot(dir, "caveraid53_kiste_dorf");
            var inv = _authority.InventoryOf49(NetConst.HostNetId);
            var items = chest.Items.ToList();
            var had = items.Select(s => inv.Count(s.Item)).ToList();
            hud.Press();
            bool open = await WaitFor(() => raids.Chests.Count == 0 && _caveView.HaulsShown == 0, 6);
            int gained = items.Select((s, i) => inv.Count(s.Item) - had[i]).Sum();
            GD.Print($"[auto] caveraid53: prompt {offer}, opened {open}, {gained} things out of {string.Join(", ", items.Select(s => $"{s.Item}×{s.Count}"))} ok={offer && open && gained > 0}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] caveraid53: failed {e} ok=False");
        }
        finally
        {
            CaveRaidRules.HeroEntersForTest = true;
            _authority.CaveRaidDice = null;
            LangService.Switch(language);
            window.Close();
            raids.Load(null, null);
            foreach (var u in _authority.Units.All.Where(u => MilitaryRules.IsSoldier(u) && !before.Contains(u.Id)).ToList()) _authority.RemoveUnit(u.Id);
            _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
            _authority.EnemyMode = mode0;
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            await Frames(3);
        }
        GD.Print("[auto] caveraid53: done");
    }
}
