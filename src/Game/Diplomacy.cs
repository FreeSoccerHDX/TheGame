using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.19 player factions and diplomacy (roadmap stage 49, concept 14.6).
//
// Every player belongs to a team. Team 1 (VillageRules.DefaultTeam, "Siedlergemeinschaft") is the co-op team of
// every player who did not found or join another one; it is not stored. Player factions (teams 2, 3, …) are founded
// by a player, who can invite others; an invited player accepts and moves over; a member can leave (back to team 1).
// Membership is stored by the stable player id (GameSettings.PlayerId / PlayerInfo.PlayerId) in entities/teams.json.
// A world without that file (all saves before 0.19) has no player factions: everybody is team 1, nothing changes.
//
// Between two teams there is a stance: neutral (default), alliance or war. An alliance needs the other team's
// consent (proposal → accept); war is declared alone; peace after war needs consent; leaving an alliance is alone.
// Trade offers between players of different teams (not at war) are kept by the authority (not saved) and applied
// atomically when the other side accepts. Damage between teams needs war AND the server setting PvP (default off).
public enum DiplomacyStance
{
    Neutral = 0,
    Alliance = 1,
    War = 2,
}

/// <summary>A player faction (team &gt;= 2).</summary>
public sealed class PlayerTeam
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Player id of the leader ("Anführer"; the founder until leadership is handed over or the leader leaves).
    /// The JSON name stays "founder" so 0.19/0.20 teams.json files load unchanged.</summary>
    public string Founder { get; set; } = "";
    /// <summary>Player ids of the members (the leader included).</summary>
    public List<string> Members { get; set; } = new();
    /// <summary>Player ids invited and not yet joined.</summary>
    public List<string> Invites { get; set; } = new();
    /// <summary>0.30: player ids that asked to join ("Beitritt anfragen"); any member with the right accepts.</summary>
    public List<string> Requests { get; set; } = new();
    /// <summary>0.30 clan setting "Mitglieder dürfen alles" (default on: every member controls everything like the
    /// leader). Off: ordinary members still play (build, use buildings, order workers), but managing the clan
    /// (demolish, upgrades, research, job priorities, worker rules, stock withdrawals, trade, diplomacy, invitations)
    /// is the leader's.</summary>
    public bool MembersMayAll { get; set; } = true;
    /// <summary>0.30: display names of the members by player id (last seen; for offline members and the host).</summary>
    public Dictionary<string, string> Names { get; set; } = new();
    /// <summary>0.42: the clan's colour, an index of PlayerPalette (-1 = by id, see Net.TeamLook).</summary>
    public int Color { get; set; } = -1;
    /// <summary>0.43: player ids that left of their own accord; only they may return while the clan rests (ClanRules).</summary>
    public List<string> FormerMembers { get; set; } = new();
    /// <summary>0.43: world clock (WorldChanges.Now) when the last member left; null = somebody is in the clan.</summary>
    public double? AbandonedSince { get; set; }
    /// <summary>0.47: the clan is run by the AI ("KI-Dorf", AiVillage47.cs); null = a clan of players (also every 0.46 world).</summary>
    public AiVillage Ai { get; set; }
    /// <summary>0.49, only the home clan (HomeClan49.cs): new players become members (true) or guests (false).</summary>
    public bool NewAreMembers { get; set; }

    public PlayerTeam Clone() => new()
    {
        Id = Id, Name = Name, Founder = Founder, Members = Members.ToList(), Invites = Invites.ToList(),
        Requests = (Requests ?? new List<string>()).ToList(), MembersMayAll = MembersMayAll, Color = Color,
        Names = new Dictionary<string, string>(Names ?? new Dictionary<string, string>()),
        FormerMembers = (FormerMembers ?? new List<string>()).ToList(), AbandonedSince = AbandonedSince, Ai = Ai?.Clone(), NewAreMembers = NewAreMembers,
    };
}

/// <summary>Stance between two teams (A &lt; B) and an open proposal ("alliance" or "peace") of team <see cref="ProposedBy"/>.</summary>
public sealed class TeamRelation
{
    public int A { get; set; }
    public int B { get; set; }
    public DiplomacyStance Stance { get; set; }
    public int ProposedBy { get; set; }
    public string Proposal { get; set; }

    public TeamRelation Clone() => new() { A = A, B = B, Stance = Stance, ProposedBy = ProposedBy, Proposal = Proposal };
}

/// <summary>An open trade offer: FromNet's team gives <see cref="Give"/> and wants <see cref="Want"/> from ToNet's team.</summary>
public sealed class TradeOffer
{
    public long Id { get; set; }
    public int FromNet { get; set; }
    public int ToNet { get; set; }
    public int FromTeam { get; set; }
    public int ToTeam { get; set; }
    public List<ItemStack> Give { get; set; } = new();
    public List<ItemStack> Want { get; set; } = new();

    public TradeOffer Clone() => new() { Id = Id, FromNet = FromNet, ToNet = ToNet, FromTeam = FromTeam, ToTeam = ToTeam, Give = Give.ToList(), Want = Want.ToList() };
}

/// <summary>Everything about teams the clients mirror (snapshot, TeamsEvent) and the save keeps (without the trades).</summary>
public sealed class TeamsData
{
    public List<PlayerTeam> Teams { get; set; } = new();
    public List<TeamRelation> Relations { get; set; } = new();
    /// <summary>Open trade offers (not saved).</summary>
    public List<TradeOffer> Trades { get; set; } = new();
    /// <summary>The server allows damage between teams at war.</summary>
    public bool Pvp { get; set; }
    /// <summary>0.30: team of every connected clan member by net id (not saved; guests do not see the host's player id).</summary>
    public Dictionary<int, int> NetTeams { get; set; } = new();
    /// <summary>0.49: the host's clan of the shared village (team 1) while the world is open to others; null = everybody in team 1 is equal (HomeClan49.cs).</summary>
    public PlayerTeam Home { get; set; }

    public TeamsData Clone() => new()
    {
        Teams = Teams.Select(t => t.Clone()).ToList(),
        Relations = Relations.Select(r => r.Clone()).ToList(),
        Trades = Trades.Select(t => t.Clone()).ToList(),
        Pvp = Pvp,
        NetTeams = new Dictionary<int, int>(NetTeams ?? new Dictionary<int, int>()),
        Home = Home?.Clone(),
    };
}

/// <summary>The teams of a world: authority store (entities/teams.json) and client mirror.</summary>
public sealed partial class TeamStore
{
    public const string FileName = "teams.json";
    const int FileVersion = 1;

    TeamsData _data = new();
    readonly Dictionary<string, int> _byPlayer = new(StringComparer.Ordinal);

    /// <summary>Something changed (mirror: after every TeamsEvent; authority: after every rule).</summary>
    public event Action Changed;
    public string LastError { get; private set; }
    public bool FromFile { get; private set; }

    public TeamsData Data => _data;
    public IReadOnlyList<PlayerTeam> Teams => _data.Teams;
    public bool Pvp { get => _data.Pvp; set => _data.Pvp = value; }

    /// <summary>Team of a player id (no faction: <see cref="VillageRules.DefaultTeam"/>).</summary>
    public int TeamOfPlayer(string playerId) =>
        !string.IsNullOrEmpty(playerId) && _byPlayer.TryGetValue(playerId, out int t) ? t : VillageRules.DefaultTeam;

    /// <summary>0.30: team of a connected player: by net id when the server told it, else by the player id.</summary>
    public int TeamOfNet(int netId, string playerId) =>
        _data.NetTeams != null && _data.NetTeams.TryGetValue(netId, out int t) ? t : TeamOfPlayer(playerId);

    /// <summary>0.30: display name of a member by player id (null = unknown).</summary>
    public string MemberName(string playerId) =>
        string.IsNullOrEmpty(playerId) ? null : _data.Teams.Append(_data.Home).Select(t => t?.Names != null && t.Names.TryGetValue(playerId, out var n) ? n : null).FirstOrDefault(n => n != null);

    /// <summary>A team by id, or null. 0.47: a plain loop (called per drawn unit and frame for its colour; the LINQ form allocated).</summary>
    public PlayerTeam Get(int team)
    {
        var teams = _data.Teams;
        for (int i = 0; i < teams.Count; i++)
            if (teams[i].Id == team) return teams[i];
        return null;
    }

    /// <summary>"Siedlergemeinschaft" for team 1, else the faction's name (or "Fraktion N").</summary>
    public string NameOf(int team) => team == VillageRules.DefaultTeam ? DiplomacyRules.DefaultTeamName : Get(team)?.Name is { Length: > 0 } n ? n : $"Clan {team}";

    public DiplomacyStance Stance(int a, int b) => a == b ? DiplomacyStance.Alliance : RelationOf(a, b)?.Stance ?? DiplomacyStance.Neutral;

    public TeamRelation RelationOf(int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        return _data.Relations.FirstOrDefault(r => r.A == a && r.B == b);
    }

    /// <summary>The relation of two teams, created as neutral when missing (authority).</summary>
    public TeamRelation Relation(int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        var r = RelationOf(a, b);
        if (r != null) return r;
        r = new TeamRelation { A = a, B = b };
        _data.Relations.Add(r);
        return r;
    }

    /// <summary>All teams that exist: team 1 and every player faction.</summary>
    public IEnumerable<int> AllTeams() => _data.Teams.Select(t => t.Id).Prepend(VillageRules.DefaultTeam).Distinct();

    public int NextId() => Math.Max(VillageRules.DefaultTeam, _data.Teams.Count == 0 ? 0 : _data.Teams.Max(t => t.Id)) + 1;

    /// <summary>Rebuilds the player index after the authority changed members.</summary>
    public void Reindex()
    {
        _byPlayer.Clear();
        foreach (var t in _data.Teams)
            foreach (var m in t.Members)
                if (!string.IsNullOrEmpty(m)) _byPlayer[m] = t.Id;
    }

    public void Raise() => Changed?.Invoke();

    /// <summary>Mirror: replaces everything (snapshot, TeamsEvent).</summary>
    public void ReplaceAll(TeamsData data)
    {
        _data = data?.Clone() ?? new TeamsData();
        Reindex();
        Changed?.Invoke();
    }

    public TeamsData ToData() => _data.Clone();

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<PlayerTeam> Teams { get; set; } = new();
        public List<TeamRelation> Relations { get; set; } = new();
        /// <summary>0.43: when every player founded its last clan (player id → world clock); see TeamStore.Founded.</summary>
        public Dictionary<string, double> Founded { get; set; } = new();
        /// <summary>0.49: members and guests of the shared village (HomeClan49.cs); missing in older files.</summary>
        public PlayerTeam Home { get; set; }
    }

    /// <summary>Loads entities/teams.json (missing file = no player factions: everybody is team 1).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        bool pvp = _data.Pvp;
        _data = new TeamsData { Pvp = pvp };
        _byPlayer.Clear();
        _founded.Clear();
        _savedHome = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            _data.Teams = (file.Teams ?? new List<PlayerTeam>()).Where(t => t != null && t.Id > VillageRules.DefaultTeam).Select(t => t.Clone()).ToList();
            _data.Relations = (file.Relations ?? new List<TeamRelation>()).Where(r => r != null && r.A != r.B).Select(r => r.Clone()).ToList();
            foreach (var (who, at) in file.Founded ?? new Dictionary<string, double>())
                if (!string.IsNullOrEmpty(who) && double.IsFinite(at)) _founded[who] = at;
            _savedHome = CleanHome(file.Home);
            Reindex();
            FromFile = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _data = new TeamsData { Pvp = pvp };
            _byPlayer.Clear();
            _founded.Clear();
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>0.20 async save: entities/teams.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.
    /// Null when there is nothing to keep (co-op worlds without a teams file stay as they were).</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        string path = Path.Combine(entitiesFolder, FileName);
        if (_data.Teams.Count == 0 && _data.Relations.Count == 0 && _founded.Count == 0 && HomeToSave == null && !File.Exists(path)) return null;
        var file = new FileDto
        {
            Version = FileVersion, Teams = _data.Teams.Select(t => t.Clone()).ToList(), Relations = _data.Relations.Select(r => r.Clone()).ToList(),
            Founded = new Dictionary<string, double>(_founded, StringComparer.Ordinal), // 0.43
            Home = HomeToSave?.Clone(), // 0.49
        };
        int count = file.Teams.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(path, GameJson.Utf8(json), tmp =>
        {
            var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
            if (back == null || back.Version != FileVersion || (back.Teams?.Count ?? 0) != count)
                throw new InvalidDataException("validation of the written teams file failed");
        });
    }

    /// <summary>Writes entities/teams.json now (only when there is something to keep); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        try
        {
            var f = CaptureSave(entitiesFolder);
            if (f == null) return;
            Directory.CreateDirectory(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}

/// <summary>Rules and German texts of player factions and diplomacy (authority, UI, tests).</summary>
public static class DiplomacyRules
{
    public const string DefaultTeamName = "Siedlergemeinschaft";
    public const int MaxNameLength = 24;
    public const int MaxTradeLines = 6;
    public const int MaxTradeCount = 10000;
    public const int MaxOpenTrades = 4;

    public const string TextNotYours = "Das gehört einem anderen Clan";
    public const string TextPvpOff = "PvP ist auf diesem Server ausgeschaltet";
    public const string TextNotAtWar = "Du bist nicht im Krieg mit diesem Clan";
    public const string TextWarFirst = "Erst Frieden schließen, dann ein Bündnis";
    public const string TextAtWar = "Mit Kriegsgegnern wird nicht gehandelt";
    public const string TextNoName = "Bitte einen Namen für den Clan eingeben";
    public const string TextNameTaken = "Diesen Namen trägt schon ein Clan";
    public const string TextAlreadyMember = "Du bist schon in einem Clan – verlasse ihn zuerst";
    public const string TextNotMember = "Du bist in keinem Clan";
    public const string TextNoInvite = "Keine Einladung dieses Clans";
    public const string TextNoProposal = "Kein Vorschlag dieses Clans offen";
    public const string TextSameTeam = "Das ist dein eigener Clan";
    public const string TextTradeGone = "Dieses Angebot gilt nicht mehr";
    public const string TextTradeEmpty = "Das Angebot ist leer";
    public const string TextTradeMissing = "Im Lager fehlt";
    public const string TextTradeNoRoom = "Kein Platz im Lager für";
    public const string TextTradeDone = "Handel abgeschlossen";
    public const string TextTooMany = "Zu viele offene Angebote";

    /// <summary>"neutral", "verbündet", "Krieg".</summary>
    public static string StanceText(DiplomacyStance s) => s switch
    {
        DiplomacyStance.Alliance => "verbündet",
        DiplomacyStance.War => "Krieg",
        _ => "neutral",
    };

    /// <summary>Log key: "neutral", "alliance", "war".</summary>
    public static string StanceKey(DiplomacyStance s) => s switch
    {
        DiplomacyStance.Alliance => "alliance",
        DiplomacyStance.War => "war",
        _ => "neutral",
    };

    /// <summary>Trimmed name without control characters, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var chars = name.Where(c => !GameJson.IsInvisible(c)).ToArray();
        string s = string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    /// <summary>Teams of buildings and units: may <paramref name="actor"/> use or tear down what <paramref name="owner"/> owns?
    /// (0.30: same as <see cref="TeamRules.CanControl(int, int)"/>.)</summary>
    public static bool MayUse(int actor, int owner) => TeamRules.CanControl(actor, owner);

    /// <summary>Null when <paramref name="attacker"/> may damage what <paramref name="target"/> owns, else the German reason.</summary>
    public static string DamageProblem(bool pvp, DiplomacyStance stance, int attacker, int target)
    {
        if (attacker == target) return TextSameTeam;
        if (!pvp) return TextPvpOff;
        if (stance != DiplomacyStance.War) return TextNotAtWar;
        return null;
    }

    /// <summary>Merged, positive item lines (null for an invalid list).</summary>
    public static List<ItemStack> CleanLines(IEnumerable<ItemStack> lines)
    {
        var merged = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var l in lines ?? Enumerable.Empty<ItemStack>())
        {
            if (string.IsNullOrEmpty(l.Item) || l.Count <= 0 || l.Count > MaxTradeCount) return null;
            merged[l.Item] = merged.TryGetValue(l.Item, out int n) ? n + l.Count : l.Count;
        }
        if (merged.Count > MaxTradeLines) return null;
        return merged.Select(kv => new ItemStack(kv.Key, kv.Value)).OrderBy(s => s.Item, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Null when the trade can be done now, else the German reason. <paramref name="count"/>(team, item) is the stock,
    /// <paramref name="free"/>(team, item) how many more of the item fit (int.MaxValue = no limit).
    /// </summary>
    public static string TradeProblem(TradeOffer o, DiplomacyStance stance, Func<int, string, int> count, Func<int, string, int> free)
    {
        if (o == null) return TextTradeGone;
        if (o.FromTeam == o.ToTeam) return TextSameTeam;
        if (stance == DiplomacyStance.War) return TextAtWar;
        if ((o.Give?.Count ?? 0) + (o.Want?.Count ?? 0) == 0) return TextTradeEmpty;
        foreach (var g in o.Give)
            if (count(o.FromTeam, g.Item) < g.Count) return $"{TextTradeMissing}: {ItemName(g.Item)}";
        foreach (var w in o.Want)
            if (count(o.ToTeam, w.Item) < w.Count) return $"{TextTradeMissing}: {ItemName(w.Item)}";
        foreach (var g in o.Give)
            if (free(o.ToTeam, g.Item) < g.Count - o.Want.Where(w => w.Item == g.Item).Sum(w => w.Count)) return $"{TextTradeNoRoom} {ItemName(g.Item)}";
        foreach (var w in o.Want)
            if (free(o.FromTeam, w.Item) < w.Count - o.Give.Where(g => g.Item == w.Item).Sum(g => g.Count)) return $"{TextTradeNoRoom} {ItemName(w.Item)}";
        return null;
    }

    /// <summary>"10 Holz, 5 Bretter" (or "nichts").</summary>
    public static string LinesText(IEnumerable<ItemStack> lines)
    {
        var list = (lines ?? Enumerable.Empty<ItemStack>()).Select(l => ItemDatabase.Amount(l.Item, l.Count)).ToList();
        return list.Count == 0 ? "nichts" : string.Join(", ", list);
    }

    public static string ItemName(string item) => ItemDatabase.Get(item)?.Name is { Length: > 0 } n ? n : item;
}

/// <summary>What a clan member wants to do: play with the clan's things, or manage the clan (0.30 ranks).</summary>
public enum ClanRight
{
    /// <summary>Use buildings and their windows, build, order and train workers, deposit, chests, stations, hero work.</summary>
    Use = 0,
    /// <summary>Demolish, upgrade, research, train soldiers, job priorities, worker rules, stock withdrawals, trade, diplomacy, members.</summary>
    Manage = 1,
}

/// <summary>
/// 0.30 clan co-control (stage 49): who may command or use a thing is decided ONLY by team membership. Every member
/// of a clan controls everything of the clan exactly like the leader (buildings, village window, job priorities,
/// worker rules, research, stock, building/demolishing/upgrades, trade, diplomacy, later troops). The building
/// field <c>Owner</c> is information only. The one exception is the optional clan setting "Mitglieder dürfen alles"
/// (<see cref="PlayerTeam.MembersMayAll"/>, default on): switched off, <see cref="ClanRight.Manage"/> is the leader's.
/// Team 1 (Siedlergemeinschaft) has no ranks: everybody in it is equal – unless the world is open to others (0.49): then
/// it is the host's clan (<see cref="TeamStore.Home"/>) and who is no member of it is a guest who helps but does not manage. Server admin rights (backups, kick, ban)
/// are separate and not part of this.
/// </summary>
public static class TeamRules
{
    public const string TextLeaderOnly = "Nur der Anführer darf das (Clan-Einstellung „Mitglieder dürfen alles“ ist aus)";
    public const string TextOnlyLeader = "Nur der Anführer darf das";
    public const string TextNoRequest = "Keine Beitrittsanfrage dieses Spielers";
    public const string TextNotInClan = "Dieser Spieler ist nicht in deinem Clan";
    public const string TextKickLeader = "Den Anführer kann man nicht hinauswerfen";
    public const string TextNoCentre = "Dein Clan hat kein Dorfzentrum";
    public const string LeaderTitle = "Anführer";
    public const string MemberTitle = "Mitglied";

    /// <summary>Teams of a player and a thing (building, unit, troop): same team = full control.</summary>
    public static bool CanControl(int actorTeam, int ownerTeam) => actorTeam == ownerTeam;

    /// <summary>
    /// May the player <paramref name="playerId"/> (in team <paramref name="actorTeam"/>) do <paramref name="right"/>
    /// on something of team <paramref name="ownerTeam"/>? Same team, and for <see cref="ClanRight.Manage"/> in a clan
    /// with "Mitglieder dürfen alles" off: only the leader.
    /// </summary>
    public static bool CanControl(TeamStore teams, string playerId, int actorTeam, int ownerTeam, ClanRight right = ClanRight.Use)
    {
        if (!CanControl(actorTeam, ownerTeam)) return false;
        if (right == ClanRight.Use) return true;
        if (actorTeam == VillageRules.DefaultTeam && teams?.Home is { } home) return HomeClanRules.Manages(home, playerId); // 0.49
        var team = teams?.Get(actorTeam);
        return team == null || team.MembersMayAll || IsLeader(team, playerId) || AiVillageRules.IsActorOf(playerId, actorTeam); // 0.47: the AI leads its village
    }

    /// <summary>Same as above with the player's team looked up in <paramref name="teams"/>.</summary>
    public static bool CanControl(TeamStore teams, string playerId, int ownerTeam, ClanRight right = ClanRight.Use) =>
        CanControl(teams, playerId, teams?.TeamOfPlayer(playerId) ?? VillageRules.DefaultTeam, ownerTeam, right);

    public static bool IsLeader(PlayerTeam team, string playerId) =>
        team != null && !string.IsNullOrEmpty(playerId) && team.Founder == playerId;

    /// <summary>"Anführer" or "Mitglied".</summary>
    public static string RankOf(PlayerTeam team, string playerId) => IsLeader(team, playerId) ? LeaderTitle : MemberTitle;

    /// <summary>Removes a player id from a clan; the leadership passes to the next member (in joining order).</summary>
    public static bool RemoveMember(PlayerTeam team, string playerId)
    {
        if (team == null || !team.Members.Remove(playerId)) return false;
        if (team.Founder == playerId) team.Founder = team.Members.FirstOrDefault() ?? "";
        return true;
    }

    /// <summary>Hands the leadership to another member; false when <paramref name="to"/> is no member.</summary>
    public static bool HandOver(PlayerTeam team, string to)
    {
        if (team == null || string.IsNullOrEmpty(to) || !team.Members.Contains(to)) return false;
        team.Founder = to;
        return true;
    }
}
