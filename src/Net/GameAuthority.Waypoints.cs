using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.32 map waypoints (rules in src/Game/Waypoints.cs).
//
// - Store: Waypoints (the session's store on a host / dedicated server; saved as entities/waypoints.json).
// - Built waypoints: every finished or planned marker building (building.waypoint) has one; it is made when the building
//   appears (owner = the building's Owner, "Nur ich") and removed when the building is gone. Scanned when the building
//   store reports Added/Removed (any path: placing, demolishing, destruction, clan merges).
// - WaypointCommand: add (on the map), edit, remove (map waypoints only). The limit (WaypointRules.MaxPerPlayer) also
//   refuses placing another marker building.
// - Sending: what a player may see is decided by WaypointRules.CanSee only (sharing rule + teams + alliances), never by
//   distance or interest areas. SyncWaypoints compares, per connected player, the revisions it has with what it may see
//   now and sends one WaypointsEvent to that player only (Full on the first send of a connection = join/rejoin).
//   It runs after every waypoint change, after team changes (TeamStore.Changed: join, leave, kick, alliances) and when
//   a player connects; "Nur ich" never reaches anybody but the owner.
// - Chat: "/wegpunkt liste" and "/wegpunkt hier [Name]" (public; permission game.command.waypoint).
public sealed partial class GameAuthority
{
    /// <summary>Waypoints of the world (the session's store on a host; saved as entities/waypoints.json).</summary>
    public WaypointStore Waypoints { get; set; } = new();

    /// <summary>A waypoint rule changed something or refused a command (text for the logs and tests).</summary>
    public event Action<string> WaypointsChanged;

    sealed class WaypointsSent
    {
        public object Player;
        public string Key;
        public readonly Dictionary<long, int> Revisions = new();
    }

    readonly Dictionary<int, WaypointsSent> _wpSent = new();
    BuildingStore _wpBuildings;
    TeamStore _wpTeams;
    WaypointStore _wpStore;
    bool _wpScan = true, _wpDirty = true;

    /// <summary>Waypoint events sent so far (tests, logs).</summary>
    public int WaypointEventsSent { get; private set; }

    bool HandleWaypoints(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PlaceBuildingCommand c when WaypointRules.IsMarker(c.Def):
                Waypoints ??= new WaypointStore();
                if (Waypoints.CountOf(HeroKey(netId)) >= WaypointRules.MaxPerPlayer)
                {
                    WaypointRefuse(netId, WaypointRules.TextLimit, "place marker");
                    return true;
                }
                _wpScan = true;
                return false; // the building rules place it (GameAuthority.Building.cs)
            case WaypointCommand w:
                Waypoints ??= new WaypointStore();
                WaypointAct(netId, p, w);
                return true;
            default:
                return false;
        }
    }

    void WaypointRefuse(int netId, string text, string log)
    {
        Sink?.Send(netId, new NoticeEvent(text, true));
        WaypointsChanged?.Invoke($"#{netId} refused {log}: {text}");
    }

    /// <summary>May the player change the waypoint (owner; shared ones also who controls its team)?</summary>
    public bool CanEditWaypoint(int netId, Waypoint w) =>
        w != null && WaypointRules.CanEdit(w, HeroKey(netId), w.Share != WaypointShare.Me && CanControl(netId, w.Team));

    /// <summary>May the player see the waypoint (sharing rule only)?</summary>
    public bool CanSeeWaypoint(int netId, Waypoint w) =>
        WaypointRules.CanSee(w, HeroKey(netId), TeamOf(netId), (a, b) => StanceOf(a, b) == DiplomacyStance.Alliance);

    void WaypointAct(int netId, Player p, WaypointCommand c)
    {
        string key = HeroKey(netId);
        switch (c.Op)
        {
            case "sync": // the client's view was (re)created: everything again on the next tick
                _wpSent.Remove(netId);
                _wpDirty = true;
                return;
            case "add":
            {
                if (!double.IsFinite(c.X) || !double.IsFinite(c.Z) || Math.Abs(c.X) > 1e7 || Math.Abs(c.Z) > 1e7)
                {
                    WaypointRefuse(netId, WaypointRules.TextBadPlace, "add");
                    return;
                }
                if (Waypoints.CountOf(key) >= WaypointRules.MaxPerPlayer)
                {
                    WaypointRefuse(netId, WaypointRules.TextLimit, "add");
                    return;
                }
                string name = WaypointRules.CleanName(c.Name);
                var w = Waypoints.Add(new Waypoint
                {
                    X = Math.Round(c.X, 2), Z = Math.Round(c.Z, 2),
                    Name = name.Length > 0 ? name : WaypointRules.NextDefaultName(Waypoints.All, key),
                    Icon = WaypointRules.CleanIcon(c.Icon), Color = WaypointRules.CleanColor(c.Color),
                    Share = ShareOf(c.Share) ?? WaypointShare.Me,
                    Owner = key, OwnerName = NameOfNet(netId), Team = TeamOf(netId), Revision = 1,
                });
                Sink?.Send(netId, new NoticeEvent($"Wegpunkt „{w.Name}“ gesetzt", false));
                WaypointsDone($"#{netId} added waypoint #{w.Id} '{w.Name}' {w.Icon} share={WaypointRules.ShareKey(w.Share)} at ({w.X.ToString("0.0", CultureInfo.InvariantCulture)}, {w.Z.ToString("0.0", CultureInfo.InvariantCulture)})");
                return;
            }
            case "edit":
            {
                var w = Waypoints.Get(c.Id);
                if (w == null || !CanSeeWaypoint(netId, w)) { WaypointRefuse(netId, WaypointRules.TextGone, $"edit #{c.Id}"); return; }
                if (!CanEditWaypoint(netId, w)) { WaypointRefuse(netId, WaypointRules.TextNotYours, $"edit #{c.Id}"); return; }
                if (c.Name != null)
                {
                    string name = WaypointRules.CleanName(c.Name);
                    w.Name = name.Length > 0 ? name : WaypointRules.DefaultName;
                }
                if (c.Icon != null) w.Icon = WaypointRules.CleanIcon(c.Icon);
                if (c.Color >= 0) w.Color = WaypointRules.CleanColor(c.Color);
                // Only the owner widens or narrows who sees it (a clan member cannot make a shared one private).
                if (ShareOf(c.Share) is { } share && (w.Owner == key || share != WaypointShare.Me)) w.Share = share;
                if (w.Owner == key) w.OwnerName = NameOfNet(netId);
                w.Revision++;
                WaypointsDone($"#{netId} edited waypoint #{w.Id} '{w.Name}' {w.Icon} share={WaypointRules.ShareKey(w.Share)} color={w.Color}");
                return;
            }
            case "remove":
            {
                var w = Waypoints.Get(c.Id);
                if (w == null || !CanSeeWaypoint(netId, w)) { WaypointRefuse(netId, WaypointRules.TextGone, $"remove #{c.Id}"); return; }
                if (!CanEditWaypoint(netId, w)) { WaypointRefuse(netId, WaypointRules.TextNotYours, $"remove #{c.Id}"); return; }
                if (w.Building != 0 && Buildings?.Get(w.Building) != null) { WaypointRefuse(netId, WaypointRules.TextBuilt, $"remove #{c.Id}"); return; }
                Waypoints.Remove(w.Id);
                Sink?.Send(netId, new NoticeEvent($"Wegpunkt „{w.Name}“ gelöscht", false));
                WaypointsDone($"#{netId} removed waypoint #{w.Id} '{w.Name}'");
                return;
            }
        }
    }

    static WaypointShare? ShareOf(int share) => share >= 0 && share <= (int)WaypointShare.All ? (WaypointShare)share : null;

    void WaypointsDone(string log)
    {
        Waypoints.Raise();
        SyncWaypoints();
        if (log != null) WaypointsChanged?.Invoke(log);
    }

    // ---------------------------------------------------------------- tick and sending

    void OnWaypointBuildings(Building b)
    {
        if (b != null && WaypointRules.IsMarker(b.Def)) _wpScan = true;
    }

    void OnWaypointTeams() => _wpDirty = true;

    /// <summary>Follows the stores (built waypoints, team changes) and new connections; sends what changed.</summary>
    void TickWaypoints(double dt)
    {
        if (Waypoints == null) return;
        if (!ReferenceEquals(_wpBuildings, Buildings))
        {
            if (_wpBuildings != null) { _wpBuildings.Added -= OnWaypointBuildings; _wpBuildings.Removed -= OnWaypointBuildings; }
            _wpBuildings = Buildings;
            if (_wpBuildings != null) { _wpBuildings.Added += OnWaypointBuildings; _wpBuildings.Removed += OnWaypointBuildings; }
            _wpScan = true;
        }
        if (!ReferenceEquals(_wpTeams, Teams))
        {
            if (_wpTeams != null) _wpTeams.Changed -= OnWaypointTeams;
            _wpTeams = Teams;
            if (_wpTeams != null) _wpTeams.Changed += OnWaypointTeams;
            _wpDirty = true;
        }
        if (!ReferenceEquals(_wpStore, Waypoints))
        {
            _wpStore = Waypoints;
            _wpSent.Clear();
            _wpScan = _wpDirty = true;
        }
        if (_wpScan) ScanWaypointBuildings();
        // A new connection (or a player id that arrived) gets everything it may see.
        if (!_wpDirty)
        {
            if (_wpSent.Count != _players.Count) _wpDirty = true;
            else
                foreach (var (id, p) in _players)
                    if (!_wpSent.TryGetValue(id, out var s) || !ReferenceEquals(s.Player, p) || s.Key != HeroKey(id)) { _wpDirty = true; break; }
        }
        if (_wpDirty) SyncWaypoints();
    }

    /// <summary>Every marker building has its waypoint; waypoints of vanished buildings go.</summary>
    void ScanWaypointBuildings()
    {
        _wpScan = false;
        if (Buildings == null || Waypoints == null) return;
        var byBuilding = new Dictionary<long, Waypoint>();
        foreach (var w in Waypoints.All)
            if (w.Building != 0) byBuilding[w.Building] = w;
        bool changed = false;
        foreach (var b in Buildings.All)
        {
            if (!WaypointRules.IsMarker(b.Def) || byBuilding.Remove(b.Id)) continue;
            string owner = string.IsNullOrEmpty(b.Owner) ? "" : b.Owner;
            int ownerNet = _buildOwnerIds.FirstOrDefault(kv => kv.Value == owner).Key;
            var def = BuildingDatabase.Get(b.Def);
            var fp = b.GetFootprint(def);
            var w = Waypoints.Add(new Waypoint
            {
                X = fp.CenterX, Z = fp.CenterZ, Building = b.Id,
                Name = WaypointRules.NextDefaultName(Waypoints.All, owner), Icon = WaypointRules.DefaultIcon, Share = WaypointShare.Me,
                Owner = owner, OwnerName = ownerNet != 0 ? NameOfNet(ownerNet) : Teams?.MemberName(owner) ?? "", Team = VillageRules.TeamOf(b), Revision = 1,
            });
            changed = true;
            WaypointsChanged?.Invoke($"marker #{b.Id} of '{owner}' got waypoint #{w.Id} '{w.Name}'");
        }
        foreach (var w in byBuilding.Values)
        {
            Waypoints.Remove(w.Id);
            changed = true;
            WaypointsChanged?.Invoke($"marker #{w.Building} gone: waypoint #{w.Id} '{w.Name}' removed");
        }
        if (changed)
        {
            Waypoints.Raise();
            _wpDirty = true;
        }
    }

    /// <summary>The team of every waypoint (marker building's team, else the owner's team now).</summary>
    void RefreshWaypointTeams()
    {
        foreach (var w in Waypoints.All)
        {
            int team = w.Building != 0 && Buildings?.Get(w.Building) is { } b ? VillageRules.TeamOf(b)
                : Teams != null && Teams.Teams.Count > 0 ? Teams.TeamOfPlayer(w.Owner) : VillageRules.DefaultTeam;
            if (team == w.Team) continue;
            w.Team = team;
            w.Revision++;
        }
    }

    /// <summary>Sends every connected player what changed in the waypoints it may see (one event per player, only to it).</summary>
    void SyncWaypoints()
    {
        _wpDirty = false;
        if (Waypoints == null) return;
        RefreshWaypointTeams();
        foreach (int gone in _wpSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _wpSent.Remove(gone);
        var seen = new HashSet<long>();
        foreach (var (netId, p) in _players)
        {
            string key = HeroKey(netId);
            bool full = false;
            if (!_wpSent.TryGetValue(netId, out var sent) || !ReferenceEquals(sent.Player, p) || sent.Key != key)
            {
                sent = new WaypointsSent { Player = p, Key = key };
                _wpSent[netId] = sent;
                full = true;
            }
            int team = TeamOf(netId);
            seen.Clear();
            List<Waypoint> upserts = null;
            foreach (var w in Waypoints.All)
            {
                if (!WaypointRules.CanSee(w, key, team, (a, b) => StanceOf(a, b) == DiplomacyStance.Alliance)) continue;
                seen.Add(w.Id);
                if (sent.Revisions.TryGetValue(w.Id, out int rev) && rev == w.Revision) continue;
                sent.Revisions[w.Id] = w.Revision;
                (upserts ??= new List<Waypoint>()).Add(w.Clone());
            }
            List<long> removed = null;
            foreach (long id in sent.Revisions.Keys)
                if (!seen.Contains(id)) (removed ??= new List<long>()).Add(id);
            if (removed != null) foreach (long id in removed) sent.Revisions.Remove(id);
            if (!full && upserts == null && removed == null) continue;
            Sink?.Send(netId, new WaypointsEvent(full, upserts ?? new List<Waypoint>(), removed ?? new List<long>()));
            WaypointEventsSent++;
        }
    }

    // ---------------------------------------------------------------- chat command

    /// <summary>"/wegpunkt liste | hier [Name]" for every player (registered with the built-in commands).</summary>
    CommandSpec WaypointChatCommand() => new()
    {
        Name = "waypoint",
        Aliases = new[] { "wegpunkt", "wp" },
        Usage = "/wegpunkt <liste|hier|fenster> [Name]",
        Description = "Eigene und geteilte Wegpunkte auflisten oder hier einen setzen",
        Details = "/wegpunkt fenster (oder /wegpunkt allein) – öffnet die Wegpunkte-Liste (auch Taste {key:toggle_waypoint_list}).\n/wegpunkt liste – alle Wegpunkte, die du sehen darfst, mit Entfernung und Richtung.\n/wegpunkt hier [Name] – setzt an deinem Standort einen Wegpunkt (nur für dich; Teilen im Fenster auf der Karte).",
        Permission = "game.command.waypoint",
        Public = true,
        Args = new[] { new CommandArg("liste|hier", Options: new List<string> { "liste", "hier", "fenster" }), new CommandArg("Name", Optional: true, Rest: true) },
        Handler = RunWaypointChat,
    };

    (string Reply, bool Error) RunWaypointChat(CommandContext ctx)
    {
        int netId = ctx.NetId;
        if (!_players.TryGetValue(netId, out var p)) return ("Nur für Spieler in der Welt.", true);
        Waypoints ??= new WaypointStore();
        string sub = ctx.Args.Count > 0 ? ctx.Args[0].ToLowerInvariant() : "liste";
        if (sub is "hier" or "here" or "setzen")
        {
            string name = string.Join(' ', ctx.Args.Skip(1));
            int before = Waypoints.Count;
            WaypointAct(netId, p, new WaypointCommand("add", X: p.X, Z: p.Z, Name: name));
            return Waypoints.Count > before ? ("", false) : (WaypointRules.TextLimit, true);
        }
        if (sub is "fenster" or "window") // 0.33: the game opens the list itself (Main.ChatLocalCommand); a console gets a hint
            return ("Die Wegpunkte-Liste öffnet sich im Spiel: Taste {key:toggle_waypoint_list}, „/wegpunkt“ allein oder „Wegpunkte-Liste“ in der Karte ({key:toggle_map}).", false);
        if (sub is not ("liste" or "list" or "l"))
            return ("Benutzung: /wegpunkt liste, /wegpunkt fenster oder /wegpunkt hier [Name]", true);
        var list = Waypoints.All.Where(w => CanSeeWaypoint(netId, w))
            .Select(w => (W: w, D: Math.Sqrt((w.X - p.X) * (w.X - p.X) + (w.Z - p.Z) * (w.Z - p.Z))))
            .OrderBy(x => x.D).ToList();
        if (list.Count == 0) return ("Du kennst noch keine Wegpunkte. Baue einen „Wegpunkt“ (Baumenü „Wege“) oder Umschalt+Klick auf der Karte ({key:toggle_map}).", false);
        var lines = list.Take(12).Select(x => $"• {WaypointRules.Describe(x.W, x.D)} {WaypointRules.Direction(x.W.X - p.X, x.W.Z - p.Z)}");
        return ($"Wegpunkte ({list.Count}):\n" + string.Join("\n", lines) + (list.Count > 12 ? $"\n… und {list.Count - 12} weitere (Karte: {{key:toggle_map}})" : ""), false);
    }
}
