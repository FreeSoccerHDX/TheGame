using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.32 map waypoints: tour step "waypoints" (single player) and the multiplayer group "waypoints" (roles "wpa" and "wpb"
// on their own dedicated server, tools/mp_test.ps1).
public partial class Main
{
    bool _wpDone;

    /// <summary>
    /// Tour step "waypoints": builds a marker post from the build menu ("Wege"), uses it (window, screenshot), names it
    /// "Lager Nord" with the camp symbol and "Alle"; sets a private one from the map (Umschalt + Klick) and opens it with a
    /// click on the map (screenshot of the map); compass dots and the names in the world (screenshot); a scripted second
    /// player sees only the shared one; the layer switch hides everything; "/wegpunkt liste"; clean-up.
    /// </summary>
    async Task TourWaypoints(string dir)
    {
        var p = _world?.Player;
        var menu = _hud?.Build;
        var map = MapWindow.Find(_hud);
        var window = WaypointWindow.Find(_hud);
        var def = BuildingDatabase.Get(WaypointRules.Marker);
        if (p == null || menu == null || map == null || window == null || def == null || _authority == null)
        {
            GD.Print("[auto] waypoints: setup ok=False");
            return;
        }
        const int Bot = 79;
        var chats = new List<string>();
        void OnEvent(GameEvent e) { if (e is ChatEvent c) chats.Add(c.Text); }
        _session.Actions.EventReceived += OnEvent;
        Building post = null;
        long mapId = 0;
        try
        {
            // 1) Build the marker post from the build menu (category "Wege").
            foreach (var c in def.Cost) _session.Inventory.Add(c.Item, c.Amount);
            var spot = OpenGround(def, p.WorldX + 8, p.WorldZ + 6, half: 3, maxR: 120, noUnits: true);
            if (spot is { } s)
            {
                int cx = (int)Math.Floor(s.X), cz = (int)Math.Floor(s.Z);
                _world.TeleportPlayer(cx + 0.5, cz + 3.5);
                await Frames(3);
                menu.Open();
                menu.Select(def.Id);
                await Frames(3);
                bool card = menu.VisibleCards.Contains(def.Id) && menu.Category == "Wege";
                menu.PlaceAt(cx, cz);
                await Frames(3);
                menu.Close();
                post = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == cx && b.Z == cz);
                if (post?.Construction != null) _authority.AddBuildWork(post.Id, 1000);
                await Frames(4);
                var w0 = _wpView.OfBuilding(post?.Id ?? 0);
                GD.Print($"[auto] waypoints: post built from the menu (card in 'Wege' {card}) #{post?.Id} -> waypoint '{w0?.Name}' {w0?.Icon} share={WaypointRules.ShareKey(w0?.Share ?? WaypointShare.Me)} ok={card && post != null && w0 != null && w0.Share == WaypointShare.Me && w0.Owner == GameSettings.Current.PlayerId}");
            }
            else GD.Print("[auto] waypoints: post built ok=False (no free ground)");
            if (post == null) return;

            // 2) Use it: the window; set name, symbol, colour and "Alle".
            UseBuildingNow(post);
            await Frames(3);
            bool opened = window.IsOpen && window.Editable && window.ShownText.Contains("Teilen mit: Nur ich");
            window.SetAndSave("Lager Nord", "camp", WaypointShare.All, 2);
            await Frames(3);
            var lager = _wpView.OfBuilding(post.Id);
            UseBuildingNow(post);
            await Frames(3);
            var f = post.GetFootprint();
            _world.Rig.RotateTo(Mathf.Pi + 0.3f);
            _world.Rig.ZoomTo(9f, 35f);
            _world.Rig.SnapToTarget();
            await Wait(0.4);
            await Shot(dir, "waypoints_window");
            string shown = window.ShownText;
            window.Close();
            GD.Print($"[auto] waypoints: window '{shown}' saved name/symbol/share ok={opened && lager?.Name == "Lager Nord" && lager.Icon == "camp" && lager.Share == WaypointShare.All && lager.Color == 2 && shown.Contains("Teilen mit: Alle")}");

            // 3) A private one from the map: Umschalt + Klick, then a click on it opens it again.
            if (!map.IsOpen) map.Open();
            map.SetLayer(WaypointLayer, true);
            map.View.ZoomTo(0.6f);
            map.View.CenterOn(f.CenterX + 20, f.CenterZ);
            await Frames(3);
            var at = map.View.Context.ToScreen(f.CenterX + 30, f.CenterZ - 12);
            bool handled = map.View.Clicked?.Invoke(at, true) == true;
            await Frames(2);
            bool newOpen = window.IsOpen && window.WaypointId == 0;
            window.SetAndSave("Erzader", "ore", WaypointShare.Me, 4);
            await Frames(3);
            var erz = _wpView.All.FirstOrDefault(w => w.Name == "Erzader");
            mapId = erz?.Id ?? 0;
            bool near = erz != null && Math.Abs(erz.X - (f.CenterX + 30)) < 1.5 && Math.Abs(erz.Z - (f.CenterZ - 12)) < 1.5;
            await Frames(2);
            var screen = map.View.GetGlobalRect().Position + map.View.Context.ToScreen(erz?.X ?? 0, erz?.Z ?? 0);
            Click(screen);
            await Frames(3);
            bool clickOpens = window.IsOpen && window.WaypointId == mapId && window.ShownText.Contains("[Löschen]");
            window.Close();
            await Frames(2);
            await Shot(dir, "waypoints_map");
            GD.Print($"[auto] waypoints: map Umschalt+Klick handled={handled} window={newOpen} '{erz?.Name}' at the click={near}, click on it opens it={clickOpens} ok={handled && newOpen && near && erz.Share == WaypointShare.Me && clickOpens}");
            map.Close();

            // 4) Compass dots and names in the world.
            _world.TeleportPlayer(f.CenterX + 2, f.CenterZ + 9);
            _world.Rig.RotateTo(0.25f);
            _world.Rig.ZoomTo(14f, 32f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            int dots = CompassWaypoints().Count;
            var labels = _world.GetNodeOrNull<World.WaypointLabels>("WaypointLabels");
            await Shot(dir, "waypoints_world");
            GD.Print($"[auto] waypoints: compass dots {dots}, names in the world {labels?.ShownCount ?? 0} ok={dots >= 2 && labels?.ShownCount >= 2}");

            // 5) A second (scripted) player: only what is shared with it.
            _authority.AddPlayer(Bot, null, p.WorldX + 900, p.WorldZ - 700);
            _authority.SetPlayerId(Bot, "tour-waypoint-bot");
            await Frames(2);
            var auth = _authority.Waypoints;
            bool botLager = auth.All.Any(w => w.Name == "Lager Nord" && _authority.CanSeeWaypoint(Bot, w));
            bool botErz = auth.All.Any(w => w.Name == "Erzader" && _authority.CanSeeWaypoint(Bot, w));
            _authority.Handle(Bot, new WaypointCommand("edit", lager?.Id ?? 0, Name: "Fremd"));
            bool botEdit = _authority.Waypoints.Get(lager?.Id ?? 0)?.Name == "Fremd"; // team 1 controls a shared one
            if (botEdit) _authority.Handle(NetConst.HostNetId, new WaypointCommand("edit", lager.Id, Name: "Lager Nord"));
            _authority.Handle(Bot, new WaypointCommand("edit", mapId, Name: "Fremd"));
            bool privSafe = _authority.Waypoints.Get(mapId)?.Name == "Erzader";
            GD.Print($"[auto] waypoints: other player sees 'Lager Nord'={botLager} 'Erzader'={botErz}, edits the shared one={botEdit}, the private one stays={privSafe} ok={botLager && !botErz && botEdit && privSafe}");

            // 6) The layer switch hides map, compass and world names.
            map.SetLayer(WaypointLayer, false);
            await Wait(0.4);
            int dotsOff = CompassWaypoints().Count, namesOff = labels?.ShownCount ?? -1;
            map.SetLayer(WaypointLayer, true);
            await Wait(0.4);
            GD.Print($"[auto] waypoints: switch off hides compass dots {dotsOff} and names {namesOff}, on again {labels?.ShownCount} ok={dotsOff == 0 && namesOff == 0 && labels?.ShownCount >= 2}");

            // 7) Chat: "/wegpunkt liste".
            _session.Actions.Send(new ChatCommand("/wegpunkt liste"));
            await Frames(3);
            string list = chats.LastOrDefault() ?? "";
            GD.Print($"[auto] waypoints: /wegpunkt liste '{list.Replace('\n', ' ')}' ok={list.Contains("Wegpunkte (2)") && list.Contains("Lager Nord") && list.Contains("Erzader")}");

            // 8) Clean-up: delete the map one, demolish the post: both gone.
            _session.Actions.Send(new WaypointCommand("remove", mapId));
            _world.TeleportPlayer(f.CenterX + 0.5, f.CenterZ + 2.5);
            _authority.UpdatePosition(NetConst.HostNetId, f.CenterX + 0.5, f.CenterZ + 2.5, false);
            _session.Actions.Send(new RemoveBuildingCommand(post.Id));
            await Frames(4);
            bool gone = _wpView.Get(mapId) == null && _wpView.OfBuilding(post.Id) == null && _session.Buildings.Get(post.Id) == null;
            GD.Print($"[auto] waypoints: removed and post demolished, view has {_wpView.Count} ok={gone}");
            post = null;
            mapId = 0;
        }
        catch (Exception e)
        {
            GD.Print($"[auto] waypoints: failed ok=False ({e.GetType().Name}: {e.Message})");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            window.Close();
            map.Close();
            _authority.RemovePlayer(Bot);
            if (post != null) _session.Actions.Send(new RemoveBuildingCommand(post.Id));
            if (mapId != 0) _session.Actions.Send(new WaypointCommand("remove", mapId));
        }
    }

    /// <summary>
    /// MP group "waypoints" (dedicated server): Wanda (wpa) founds the clan "Wegbund", builds a marker post and makes it
    /// "Lager Nord" (Alle), sets "Geheimversteck" (Nur ich), "Clanlager" (Clan) and "Fernturm" (Alle, 1.7 km away) on the
    /// map. Kurt (wpb) joins later and sees only "Lager Nord" and "Fernturm" at once (no walking). Wanda invites Kurt: he sees "Clanlager" at once, renames it
    /// (a clan member may), Wanda sees the new name. Kurt leaves: "Clanlager" vanishes for him. His attempt to change
    /// "Lager Nord" afterwards is refused. "Geheimversteck" never reaches Kurt.
    /// </summary>
    async Task MpWaypoints(string role, IPlayerDirectory dir)
    {
        bool a = role == "wpa";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
            if (e is WaypointsEvent w)
                foreach (var u in w.Upserts) GD.Print($"[mp] wp: got #{u.Id} '{u.Name}' share={WaypointRules.ShareKey(u.Share)}{(w.Full ? " (full)" : "")}");
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            var teams = _session.Teams;
            var p = _world.Player;
            string me = GameSettings.Current.PlayerId;
            Waypoint Named(string name) => _wpView.All.FirstOrDefault(w => w.Name == name);
            if (a)
            {
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Wegbund"));
                await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                if (!InGame) return;
                int team = VillageRules.LocalTeam;
                var def = BuildingDatabase.Get(WaypointRules.Marker);
                foreach (var c in def.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
                await WaitFor(() => !InGame || def.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount), 10);
                var post = await MpPlace(def);
                bool got = await WaitFor(() => !InGame || _wpView.OfBuilding(post?.Id ?? 0) != null, 10);
                var w0 = _wpView.OfBuilding(post?.Id ?? 0);
                if (w0 != null) _session.Actions.Send(new WaypointCommand("edit", w0.Id, Name: "Lager Nord", Icon: "camp", Share: (int)WaypointShare.All));
                _session.Actions.Send(new WaypointCommand("add", X: p.WorldX + 40, Z: p.WorldZ - 25, Name: "Geheimversteck", Icon: "treasure", Share: (int)WaypointShare.Me));
                _session.Actions.Send(new WaypointCommand("add", X: p.WorldX - 60, Z: p.WorldZ + 35, Name: "Clanlager", Icon: "house", Share: (int)WaypointShare.Clan));
                _session.Actions.Send(new WaypointCommand("add", X: p.WorldX + 1500, Z: p.WorldZ - 900, Name: "Fernturm", Icon: "gate", Share: (int)WaypointShare.All)); // far outside every interest area
                bool all3 = await WaitFor(() => !InGame || (Named("Lager Nord")?.Share == WaypointShare.All && Named("Geheimversteck") != null && Named("Clanlager") != null && Named("Fernturm") != null), 10);
                GD.Print($"[mp] wp: placed post #{post?.Id} team {team} waypoints {string.Join(", ", _wpView.All.Select(w => $"'{w.Name}'/{WaypointRules.ShareKey(w.Share)}"))} ok={post != null && got && all3 && team >= 2}");

                // Kurt joins later; invite him into the clan.
                if (!await MpMeet49("waypoints", dir)) return; // 0.49: listed is not enough, he may still load
                var other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId);
                if (!InGame || other == null) return;
                await Wait(4); // Kurt checks what he got at the join first
                _session.Actions.Send(new DiplomacyCommand("invite", Player: other.NetId));
                bool joined = await WaitFor(() => !InGame || teams.TeamOfPlayer(other.PlayerId ?? "") == team, 40);
                bool renamed = await WaitFor(() => !InGame || Named("Clanlager 2") != null, 40);
                GD.Print($"[mp] wp: member joined={joined} and renamed the clan waypoint, seen here={renamed} ok={joined && renamed}");
                bool left = await WaitFor(() => !InGame || (teams.TeamOfPlayer(other.PlayerId ?? "") != team && joined), 60);
                await Wait(6); // Kurt's refused edit
                bool keeps = Named("Lager Nord") != null && Named("Geheimversteck") != null;
                GD.Print($"[mp] wp: member left={left}, own waypoints unchanged={keeps} ok={left && keeps}");
            }
            else
            {
                if (!await MpMeet49("waypoints", dir)) return;
                if (!InGame) return;
                // At the join, far away, without walking: exactly the public one.
                bool seen = await WaitFor(() => !InGame || (Named("Lager Nord") != null && Named("Fernturm") != null), 10);
                await Wait(1);
                var far = Named("Fernturm");
                double dist = far == null ? 0 : Math.Sqrt((far.X - p.WorldX) * (far.X - p.WorldX) + (far.Z - p.WorldZ) * (far.Z - p.WorldZ));
                GD.Print(Inv($"[mp] wp: late join sees {string.Join(", ", _wpView.All.Select(w => $"'{w.Name}'"))} ('Fernturm' {dist:0} m away, no walking) ok={seen && _wpView.Count == 2 && dist > 1000}"));

                // Join Wanda's clan: the clan's waypoint arrives.
                bool invited = await WaitFor(() => !InGame || teams.Teams.Any(t => t.Invites.Contains(me)), 40);
                var clan = teams.Teams.FirstOrDefault(t => t.Invites.Contains(me));
                if (!InGame || clan == null) { GD.Print($"[mp] wp: invited={invited} ok=False"); return; }
                _session.Actions.Send(new DiplomacyCommand("join", clan.Id));
                bool inClan = await WaitFor(() => !InGame || VillageRules.LocalTeam == clan.Id, 15);
                bool clanWp = await WaitFor(() => !InGame || Named("Clanlager") != null, 10);
                GD.Print($"[mp] wp: joined the clan={inClan} sees {string.Join(", ", _wpView.All.Select(w => $"'{w.Name}'"))} ok={inClan && clanWp && Named("Geheimversteck") == null && _wpView.Count == 3}");

                // A clan member may rename the clan's waypoint.
                var cl = Named("Clanlager");
                if (cl != null) _session.Actions.Send(new WaypointCommand("edit", cl.Id, Name: "Clanlager 2"));
                bool renamed = await WaitFor(() => !InGame || Named("Clanlager 2") != null, 10);
                GD.Print($"[mp] wp: member renamed the clan waypoint ok={renamed}");
                await Wait(2);

                // Leave: the clan's waypoint vanishes, the public one stays; then changing it is refused.
                _session.Actions.Send(new DiplomacyCommand("leave"));
                bool out1 = await WaitFor(() => !InGame || VillageRules.LocalTeam == VillageRules.DefaultTeam, 15);
                bool vanished = await WaitFor(() => !InGame || Named("Clanlager 2") == null, 10);
                notices.Clear();
                var pub = Named("Lager Nord");
                if (pub != null) _session.Actions.Send(new WaypointCommand("edit", pub.Id, Name: "Gekapert"));
                bool refused = await WaitFor(() => !InGame || notices.Contains(WaypointRules.TextNotYours), 10);
                await Wait(1);
                GD.Print($"[mp] wp: after leaving the clan waypoint vanished={vanished} public kept={Named("Lager Nord") != null} change refused={refused} ok={out1 && vanished && Named("Lager Nord") != null && refused && Named("Gekapert") == null}");
            }
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _wpDone = true;
        }
    }
}
