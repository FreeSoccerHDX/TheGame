using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.34 conquest: tour step "conquest" and the multiplayer step MpConquest (roles "cqa" / "cqb", group conquest in
// tools/mp_test.ps1). Rules in src/Game/Conquest.cs, authority in GameAuthority.Conquest.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "conquest": a bandit camp on free ground near the village (debug, two bandits); a Rammbock and three
    /// Krieger selected, a right click on the camp sends them; the camp's health bar shows while it is besieged, it falls
    /// (time shortened by debug), the bandits are gone, the ruin and the loot stay. Then the nearest settlement: the ram's
    /// right click on a house is refused while there is no war ("nicht im Krieg"), "Krieg erklären" in the settlement
    /// window (also at 1280×720), the ram beats the house (bar, damaged look), the rest is broken by debug and the
    /// settlement surrenders ("unterworfen", tribute). Restores relation, damage, camps, troops. Prints "[auto] conquest: … ok=…".
    /// </summary>
    async Task TourConquest(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var sites = _world?.Generator?.Factions;
        var hud = _hud != null ? FactionHud.Ensure(_hud) : null;
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || units == null || _authority == null || tc == null || sites == null || hud == null || _conquestView == null || _factionView == null || _session?.Factions == null)
        {
            GD.Print("[auto] conquest: setup ok=False (no player, units, authority, settlements, views or town centre)");
            return;
        }
        var rig = _world.Rig;
        var tech = _session.Tech;
        bool had = tech.Team(team).Researched.Contains(MilitaryRules.TechRam);
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        int siteId = -1;
        double rel0 = 0;
        var tf = tc.GetFootprint();
        try
        {
            TroopWindow.Find(_hud)?.Close();
            hud.Close();
            // Nothing may cover the camp: windows of earlier steps and an open event card.
            _hud.Storage.Close();
            CloseWindows49();
            await CloseEventCard();
            units.Select(Array.Empty<long>());
            _authority.ClearTroops(team);
            _authority.Handle(me, new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
            var cam = GetViewport().GetCamera3D();
            Vector2 Screen(double x, double z, float up = 0f)
            {
                float gh = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
                return cam.UnprojectPosition(new Vector3((float)(x - _world.OriginX), gh + up, (float)(z - _world.OriginZ)));
            }

            // 1) A bandit camp near the village: ram and Krieger destroy it.
            if (CampGround(tf.CenterX, tf.CenterZ) is not { } g)
            {
                GD.Print("[auto] conquest: free ground ok=False");
                return;
            }
            _authority.ClearEnemies(g.X, g.Z, 60);
            _authority.Handle(me, new DebugConquestCommand("camp", g.X, g.Z, Value: 2));
            var camp = _session.Factions.Camps.OrderByDescending(c => c.Id).FirstOrDefault();
            if (camp == null)
            {
                GD.Print("[auto] conquest: camp ok=False");
                return;
            }
            var bandits = _session.Units.All.Where(u => u.Kind == CombatRules.Bandit && Dist(u.AnchorX, u.AnchorZ, camp.X, camp.Z) < 5).Select(u => u.Id).ToList();
            double sx = camp.X - 14, sz = camp.Z + 6;
            _authority.Handle(me, new DebugTroopsCommand("spawn", MilitaryRules.Ram, sx, sz, 1));
            _authority.Handle(me, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, sx + 1, sz + 3, 3));
            var ids = _session.Units.All.Where(u => u.Team == team && (u.Kind == MilitaryRules.Ram || u.Kind == MilitaryRules.Warrior)).Select(u => u.Id).ToList();
            _world.TeleportPlayer(camp.X - 10, camp.Z + 14);
            rig.RotateTo(0f);
            rig.ZoomTo(26f, 50f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            bool built = await WaitFor(() => _conquestView.StageOf(camp.Id) == 0, 5);
            await Shot(dir, "conquest_camp");
            units.Select(ids);
            await Frames(2);
            long campTarget = ConquestRules.CampTarget(camp.Id);
            // Click a spot of the camp no figure covers: a bandit under the cursor (they idle around the camp's centre)
            // takes the right click as an attack order before the camp does (UnitControl.Order).
            Vector2 campClick = Screen(camp.X, camp.Z, 1.2f);
            double off = ConquestRules.CampHalf * 0.6;
            foreach (var (ox, oz) in new[] { (0, 0), (-1, 1), (1, 1), (-1, -1), (1, -1), (0, 1), (0, -1), (-1, 0), (1, 0) })
            {
                var sp = Screen(camp.X + ox * off, camp.Z + oz * off, 1.2f);
                if (units.PickUnit(sp) == null && ConquestView.PickTarget(_world, _session, sp, out _, out _) == campTarget)
                {
                    campClick = sp;
                    break;
                }
            }
            Click(campClick, MouseButton.Right);
            await Frames(4);
            bool order = units.LastOrder?.Order == UnitOrder.Build && units.LastOrder?.Target == campTarget
                         && _session.Units.Get(ids.Last()) is { } r0 && r0.Order == UnitOrder.Build && r0.Target == campTarget;
            GD.Print(Inv($"[auto] conquest: camp #{camp.Id} at ({camp.X:0}, {camp.Z:0}) with {bandits.Count} bandits, view built {built}, right click order {order} ({units.LastOrder?.Order} {units.LastOrder?.Target}) on {ids.Count} soldiers{(units.LastOrder?.Order == UnitOrder.Attack && _session.Units.Get(units.LastOrder.Target) is { } pu ? $", picked {pu.Kind} team {pu.Team} {Dist(pu.X, pu.Z, camp.X, camp.Z):0.0} m from the camp, warband {WarbandRules.IsMember(pu)}" : "")} ok={built && order && bandits.Count == 2 && ids.Count == 4}"));
            int blows0 = _authority.CampBlows;
            bool hit = await WaitFor(() => _authority.CampBlows > blows0 + 1, 60);
            string bar = _conquestView.BarText(camp.Id);
            units.Select(Array.Empty<long>());
            await Frames(3);
            await Shot(dir, "conquest_camp_siege");
            // Time shortened: the camp is nearly down, the attackers give the last blows.
            _authority.Handle(me, new DebugConquestCommand("camp-damage", Id: camp.Id, Value: Math.Max(0, ConquestRules.CampLeft(camp) - 40)));
            bool destroyed = await WaitFor(() => camp.Destroyed, 40);
            bool ruin = await WaitFor(() => _conquestView.StageOf(camp.Id) == 3, 5);
            bool fled = bandits.All(id => _session.Units.Get(id) == null);
            bool loot = _session.Piles.All.Any(pl => Dist(pl.X, pl.Z, camp.X, camp.Z) < 3 && pl.Items.Any(i => i?.Item == "item.gold_nugget"));
            bool noticed = notices.Contains(ConquestRules.TextCampDestroyed);
            await Wait(0.6);
            await Shot(dir, "conquest_camp_ruin");
            GD.Print(Inv($"[auto] conquest: camp blows {_authority.CampBlows - blows0}, bar '{bar}', destroyed {destroyed}, ruin look {ruin}, bandits gone {fled}, loot {loot}, notice {noticed} ok={hit && bar != null && bar.StartsWith("Banditenlager") && destroyed && ruin && fled && loot && noticed}"));
            _authority.ClearTroops(team);

            // 2) The nearest settlement: refused without war, war declared in the window, the ram besieges, surrender.
            var list = sites.Sites.Where(s => _session.Factions.Get(s.Id) is { Abandoned: false }).ToList();
            var site = list.OrderBy(s => Dist(s.X, s.Z, tf.CenterX, tf.CenterZ)).FirstOrDefault();
            if (site == null)
            {
                GD.Print("[auto] conquest: settlement ok=False");
                return;
            }
            siteId = site.Id;
            var st = _session.Factions.Get(site.Id);
            rel0 = FactionRules.Relation(st, team);
            _authority.Handle(me, new DebugConquestCommand("reset", Id: site.Id));
            _authority.Handle(me, new DebugFactionCommand(site.Id, "relation", 0));
            _authority.Handle(me, new DebugFactionCommand(site.Id, "teleport"));
            var hall = site.Hall;
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, hall.X, hall.Footprint.Z1 + 4) < 3, 5);
            rig.RotateTo(0f);
            rig.ZoomTo(30f, 48f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 25);
            await WaitFor(() => _factionView.BuildingsShown(site.Id) >= 4, 5);
            hud.Close();
            st = _session.Factions.Get(site.Id);
            int house = ConquestRules.StandingIndexes(site, st).Where(i => site.Buildings[i].Kind == "house")
                .OrderBy(i => Dist(site.Buildings[i].X, site.Buildings[i].Z, hall.X, hall.Footprint.Z1 + 4)).DefaultIfEmpty(site.Buildings.IndexOf(hall)).First();
            var hf = site.Buildings[house].Footprint;
            double rx = hf.CenterX + (hf.CenterX - site.X) * 0.4, rz = hf.CenterZ + (hf.CenterZ - site.Z) * 0.4; // outside the house, away from the hall
            _authority.Handle(me, new DebugTroopsCommand("spawn", MilitaryRules.Ram, rx, rz, 1));
            var ram = _session.Units.All.Where(u => u.Team == team && u.Kind == MilitaryRules.Ram).OrderByDescending(u => u.Id).FirstOrDefault();
            if (ram == null)
            {
                GD.Print("[auto] conquest: settlement ram ok=False");
                return;
            }
            _world.TeleportPlayer(hf.CenterX + 6, hf.CenterZ + 10);
            rig.SnapToTarget();
            await Wait(0.6);
            units.Select(new[] { ram.Id });
            await Frames(2);
            int n0 = notices.Count;
            Click(Screen(hf.CenterX, hf.CenterZ, 1.5f), MouseButton.Right);
            await Frames(4);
            long houseTarget = ConquestRules.HouseTarget(site.Id, house);
            bool clicked = units.LastOrder?.Target == houseTarget;
            bool refused = await WaitFor(() => notices.Skip(n0).Any(n => n == ConquestRules.TextNotAtWar(site.Name)), 3) && ram.Order != UnitOrder.Build;
            // "Krieg erklären" in the settlement window (window at 1280×720 too).
            hud.Open(site.Id);
            await Frames(3);
            bool warButton = hud.IsOpen && hud.WarEnabled;
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var pr = hud.PanelRect;
            bool fits = pr.Position.X >= 0 && pr.Position.Y >= 0 && pr.End.X <= screen.X && pr.End.Y <= screen.Y;
            await Shot(dir, "conquest_window_720p");
            window.Size = oldSize;
            await Wait(0.4);
            var warNode = hud.FindChild("DeclareWar", true, false) as Button;
            if (warNode != null) Click(warNode.GetGlobalRect().GetCenter());
            else hud.DeclareWar();
            await Confirm49(); // 0.49: the button asks first
            bool war = await WaitFor(() => FactionRules.Stance(_session.Factions.Get(site.Id), team) == FactionStance.Hostile, 3);
            await Frames(3);
            await Shot(dir, "conquest_window_war");
            GD.Print(Inv($"[auto] conquest: settlement #{site.Id} '{site.Name}' right click on house {house} {clicked}, refused without war {refused}, war button {warButton}, war {war}, tooltip '{hud.WarTooltip.Split('\n')[0]}', 720p fits {fits} ({pr.Size.X:0}×{pr.Size.Y:0}) ok={clicked && refused && warButton && war && fits && !hud.WarEnabled}"));
            hud.Close();
            await Frames(2);
            Click(Screen(hf.CenterX, hf.CenterZ, 1.5f), MouseButton.Right);
            await Frames(4);
            bool besieging = await WaitFor(() => ram.Order == UnitOrder.Build && ram.Target == houseTarget, 3);
            int hb0 = _authority.HouseBlows;
            bool rammed = await WaitFor(() => _authority.HouseBlows > hb0, 60);
            string houseBar = await WaitFor(() => _factionView.BuildingBar(site.Id, house) != null, 3) ? _factionView.BuildingBar(site.Id, house) : null;
            units.Select(Array.Empty<long>());
            // Time shortened: everything but this house broken, it at 30 health; the ram's next blow wins.
            _authority.Handle(me, new DebugConquestCommand("weaken", hf.CenterX, hf.CenterZ, site.Id, 30));
            await Frames(3);
            bool broken = await WaitFor(() => _factionView.BuildingStage(site.Id, site.Buildings.IndexOf(hall)) == 3, 3);
            await Shot(dir, "conquest_settlement_siege");
            bool surrendered = await WaitFor(() => ConquestRules.IsSubjugated(_session.Factions.Get(site.Id), team), 30);
            st = _session.Factions.Get(site.Id);
            string sign = _factionView.LabelOf(site.Id).Replace("\n", " / ");
            bool told = notices.Any(n => n.StartsWith($"{site.Name} ergibt sich!"));
            hud.Open(site.Id);
            await Frames(4);
            string siegeLine = hud.SiegeText;
            await Shot(dir, "conquest_surrender");
            hud.Close();
            GD.Print(Inv($"[auto] conquest: ram order {besieging}, house blows {_authority.HouseBlows - hb0}, bar '{houseBar}', hall broken look {broken}, surrendered {surrendered}, stance {FactionRules.StanceText(FactionRules.Stance(st, team))}, sign '{sign}', notice {told}, window '{siegeLine}' ok={besieging && rammed && houseBar != null && broken && surrendered && sign.Contains("unterworfen") && told && siegeLine.StartsWith("Dir unterworfen")}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] conquest: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            hud?.Close();
            units?.Select(Array.Empty<long>());
            _authority.ClearTroops(team);
            _authority.Handle(me, new DebugConquestCommand("clear-camps"));
            if (siteId >= 0)
            {
                _authority.Handle(me, new DebugConquestCommand("reset", Id: siteId));
                _authority.Handle(me, new DebugFactionCommand(siteId, "relation", rel0));
            }
            if (!had) tech.Team(team).Researched.Remove(MilitaryRules.TechRam);
            tech.Raise(team);
            _world.TeleportPlayer(tf.CenterX, tf.Z1 + 4.0);
            _world.Rig.SnapToTarget();
        }
        GD.Print("[auto] conquest: done");
    }

    /// <summary>Free dry ground 40–120 m from (x, z) for a camp: no building within 12 m, no unit within 14 m, gentle slope.</summary>
    (double X, double Z)? CampGround(double x, double z)
    {
        for (double r = 40; r <= 120; r += 8)
        {
            int n = Math.Max(8, (int)(2 * Math.PI * r / 10));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n + 0.4, cx = x + r * Math.Cos(a), cz = z + r * Math.Sin(a);
                float h = TileBuilder.SurfaceHeight(_world.Generator, cx, cz);
                if (h < 1.5f) continue;
                bool steep = false;
                for (int k = 0; k < 8 && !steep; k++)
                    steep = Math.Abs(TileBuilder.SurfaceHeight(_world.Generator, cx + Math.Cos(k * 0.785) * 8, cz + Math.Sin(k * 0.785) * 8) - h) > 2.5f;
                if (steep) continue;
                if (_session.Buildings.All.Any(b => b.GetFootprint().DistanceTo(cx, cz) < 12)) continue;
                if (_session.Units.All.Any(u => Dist(u.X, u.Z, cx, cz) < 14)) continue;
                if (_world.Generator.Factions?.SiteAt(cx, cz, 20) != null) continue;
                return (cx, cz);
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- multiplayer (group conquest)

    bool _conquestDone;

    /// <summary>
    /// MP roles "cqa" (Reni) and "cqb" (Bodo) on their own server with PvP on, both team 1. Reni calls a bandit camp
    /// (debug) and sends a Rammbock and three Krieger at it (right-click order); the camp loses health and falls, Bodo
    /// sees the hits and the ruin. Then at the nearest settlement Reni's ram order is refused without war, she declares
    /// war, the ram besieges a house, the rest is broken by debug and the settlement surrenders; both see "unterworfen",
    /// Reni's stockpile gets the tribute. Prints "[mp] conquest: … ok=…".
    /// </summary>
    async Task MpConquest(string role, IPlayerDirectory dir)
    {
        bool a = role == "cqa";
        var notices = new List<string>();
        int campHits = 0, houseHits = 0;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
            if (e is SiegeHitEvent h) _ = h.Index < 0 ? campHits++ : houseHits++;
        }
        _session.Actions.EventReceived += OnEvent;
        const int team = VillageRules.DefaultTeam;
        try
        {
            if (!await MpMeet49("conquest", dir)) return; // 0.49: both must be in, Bodo counts the blows on the camp
            var p = _world.Player;
            var sites = _world.Generator?.Factions;
            var site = sites?.Sites.Where(s => _session.Factions.Get(s.Id) is { Abandoned: false }).OrderBy(s => Dist(s.X, s.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
            if (a)
            {
                // camp
                double cx = p.WorldX + 26, cz = p.WorldZ + 4;
                _session.Actions.Send(new DebugConquestCommand("camp", cx, cz, Value: 2));
                bool seen = await WaitFor(() => !InGame || _session.Factions.Camps.Any(c => !c.Destroyed), 10);
                var camp = _session.Factions.Camps.Where(c => !c.Destroyed).OrderByDescending(c => c.Id).FirstOrDefault();
                _session.Actions.Send(new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
                _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Ram, p.WorldX + 8, p.WorldZ + 4, 1));
                _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Warrior, p.WorldX + 8, p.WorldZ + 7, 3));
                List<long> Mine() => _session.Units.All.Where(u => u.Team == team && (u.Kind == MilitaryRules.Ram || u.Kind == MilitaryRules.Warrior)).Select(u => u.Id).ToList();
                await WaitFor(() => !InGame || Mine().Count >= 4, 10);
                if (camp == null || Mine().Count < 4)
                {
                    GD.Print(Inv($"[mp] conquest: camp seen={seen} soldiers={Mine().Count} ok=False"));
                    return;
                }
                long target = ConquestRules.CampTarget(camp.Id);
                _session.Actions.Send(new UnitOrderCommand(Mine(), UnitOrder.Build, camp.X, camp.Z, null, target));
                bool ordered = await WaitFor(() => !InGame || Mine().All(id => _session.Units.Get(id) is { } u && u.Order == UnitOrder.Build && u.Target == target), 10);
                bool hurt = await WaitFor(() => !InGame || _session.Factions.Camp(camp.Id) is { } c && c.Damage > 0, 60);
                await Wait(3); // Bodo sees some blows
                _session.Actions.Send(new DebugConquestCommand("camp-damage", Id: camp.Id, Value: Math.Max(0, ConquestRules.CampLeft(_session.Factions.Camp(camp.Id)) - 40)));
                bool destroyed = await WaitFor(() => !InGame || _session.Factions.Camp(camp.Id) is { Destroyed: true }, 40);
                bool loot = await WaitFor(() => !InGame || _session.Piles.All.Any(pl => Dist(pl.X, pl.Z, camp.X, camp.Z) < 3), 5);
                // The notice is a message of its own to the clan (NoticeTeam): on a busy machine it may come a frame after the camp and the pile.
                bool noticed = await WaitFor(() => !InGame || notices.Contains(ConquestRules.TextCampDestroyed), 5) && notices.Contains(ConquestRules.TextCampDestroyed);
                GD.Print(Inv($"[mp] conquest: camp seen={seen} ordered={ordered} hurt={hurt} hits={campHits} destroyed={destroyed} loot={loot} notice={noticed} ok={seen && ordered && hurt && campHits > 0 && destroyed && loot && noticed}"));
                _session.Actions.Send(new DebugTroopsCommand("clear"));
                await WaitFor(() => !InGame || Mine().Count == 0, 10);

                // settlement
                if (site == null)
                {
                    GD.Print("[mp] conquest: settlement missing ok=False");
                    return;
                }
                double rel0 = FactionRules.Relation(_session.Factions.Get(site.Id), team);
                _session.Actions.Send(new DebugFactionCommand(site.Id, "relation", 0));
                _session.Actions.Send(new DebugFactionCommand(site.Id, "teleport"));
                var hall = site.Hall;
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, hall.X, hall.Footprint.Z1 + 4) < 4, 10);
                var st = _session.Factions.Get(site.Id);
                int house = ConquestRules.StandingIndexes(site, st).Where(i => site.Buildings[i].Kind == "house").DefaultIfEmpty(site.Buildings.IndexOf(hall)).First();
                var hf = site.Buildings[house].Footprint;
                _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Ram, hf.CenterX + (hf.CenterX - site.X) * 0.4, hf.CenterZ + (hf.CenterZ - site.Z) * 0.4, 1));
                await WaitFor(() => !InGame || Mine().Count >= 1, 10);
                var ram = Mine().FirstOrDefault();
                long ht = ConquestRules.HouseTarget(site.Id, house);
                int n0 = notices.Count;
                _session.Actions.Send(new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hf.CenterX, hf.CenterZ, null, ht));
                bool refused = await WaitFor(() => !InGame || notices.Skip(n0).Any(n => n == ConquestRules.TextNotAtWar(site.Name)), 10);
                _session.Actions.Send(new FactionCommand(site.Id, FactionAction.War));
                bool war = await WaitFor(() => !InGame || FactionRules.Stance(_session.Factions.Get(site.Id), team) == FactionStance.Hostile, 10);
                _session.Actions.Send(new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hf.CenterX, hf.CenterZ, null, ht));
                bool ordered2 = await WaitFor(() => !InGame || _session.Units.Get(ram) is { } r && r.Order == UnitOrder.Build && r.Target == ht, 10);
                bool rammed = await WaitFor(() => !InGame || houseHits > 0, 60);
                int gold0 = _session.Village.Count(team, "item.gold_nugget");
                _session.Actions.Send(new DebugConquestCommand("weaken", hf.CenterX, hf.CenterZ, site.Id, 30));
                bool surrendered = await WaitFor(() => !InGame || ConquestRules.IsSubjugated(_session.Factions.Get(site.Id), team), 40);
                bool tribute = await WaitFor(() => !InGame || _session.Village.Count(team, "item.gold_nugget") > gold0, 10);
                GD.Print(Inv($"[mp] conquest: settlement #{site.Id} refused without war={refused} war={war} ordered={ordered2} house hits={houseHits} surrendered={surrendered} tribute={tribute} (gold {gold0} -> {_session.Village.Count(team, "item.gold_nugget")}) ok={refused && war && ordered2 && rammed && surrendered && tribute}"));
                await Wait(5); // Bodo checks
                _session.Actions.Send(new DebugTroopsCommand("clear"));
                _session.Actions.Send(new DebugConquestCommand("reset", Id: site.Id));
                _session.Actions.Send(new DebugFactionCommand(site.Id, "relation", rel0));
                _session.Actions.Send(new DebugConquestCommand("clear-camps"));
                _session.Actions.Send(new DebugFactionCommand(-1, "teleport"));
                await Wait(1);
            }
            else
            {
                bool camp = await WaitFor(() => !InGame || _session.Factions.Camps.Any(c => !c.Destroyed), 60);
                bool hits = await WaitFor(() => !InGame || campHits > 0, 60);
                bool ruin = await WaitFor(() => !InGame || _session.Factions.Camps.Any(c => c.Destroyed), 60);
                bool bar = _conquestView != null;
                GD.Print(Inv($"[mp] conquest: other sees camp={camp} hits={campHits} ruin={ruin} ok={camp && hits && ruin && bar}"));
                bool subj = site != null && await WaitFor(() => !InGame || ConquestRules.IsSubjugated(_session.Factions.Get(site.Id), team), 150);
                var st = site == null ? null : _session.Factions.Get(site.Id);
                string stance = FactionRules.StanceText(FactionRules.Stance(st, team));
                GD.Print(Inv($"[mp] conquest: other sees settlement #{site?.Id} house hits={houseHits} stance={stance} ok={subj && stance == "unterworfen"}"));
                await Wait(2);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] conquest: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _conquestDone = true;
        }
    }
}
