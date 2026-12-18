using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static System.FormattableString;

namespace Gnomeworks;

// 0.43 multiplayer group "combat43" (host "c4a", guest "c4b"): combat notices only to the clan, towers against a clan at
// war, no raid on a clan while nobody of it is online (GameAuthority.Combat43.cs).
public partial class Main
{
    bool _combat43Done;

    /// <summary>
    /// MP group "combat43": the guest founds "Kampfbund" and declares war on the host's village (PvP on). The host's alarm
    /// reaches only the host; the host's manned tower shoots at a soldier of the guest's clan; a raid announced on the
    /// guest's clan warns the guest (with "Bedrohung") and does not come once the guest has left. Prints "[mp] combat43: … ok=…".
    /// </summary>
    async Task MpCombat43(string role, IPlayerDirectory dir)
    {
        bool host = role == "c4a";
        var notices = new List<string>();
        var warnings = new List<RaidWarningEvent>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
            else if (e is RaidWarningEvent w) warnings.Add(w);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (host) await MpCombat43Host(dir, other, notices);
            else await MpCombat43Guest(notices, warnings);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] combat43: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _combat43Done = true;
        }
    }

    async Task MpCombat43Host(IPlayerDirectory dir, int guest, List<string> notices)
    {
        var a = _authority;
        var p = _world.Player;
        int team = VillageRules.DefaultTeam;
        bool war = await WaitFor(() => !InGame || a.TeamOf(guest) != team && a.StanceOf(team, a.TeamOf(guest)) == DiplomacyStance.War, 60);
        int t2 = a.TeamOf(guest);
        a.PvpEnabled = true;

        // 1. The alarm of the village reaches its own clan (the guest checks that it does not reach him).
        int n0 = notices.Count;
        a.Alarm(team, true);
        bool alarm = await WaitFor(() => !InGame || notices.Skip(n0).Contains(CombatRules.TextAlarmOn), 10);
        a.Alarm(team, false);
        GD.Print($"[mp] combat43: host: war with team {t2} {war}, own alarm notice {alarm} ok={war && alarm}");
        if (!InGame) return;

        // 2. A manned tower shoots at a soldier of the clan at war.
        double px = p.WorldX, pz = p.WorldZ;
        int tx = (int)Math.Floor(px) + 4, tz = (int)Math.Floor(pz) - 6;
        _session.Actions.Send(new DebugTroopsCommand("tower", null, tx, tz));
        Building tower = null;
        await WaitFor(() => !InGame || (tower = a.Buildings.All.FirstOrDefault(b => DefenseRules.IsTower(BuildingDatabase.Get(b.Def)) && b.X == tx && b.Z == tz)) != null, 15);
        bool shot = false, manned = false;
        Unit foe = null;
        if (tower != null)
        {
            var archer = a.SpawnSoldier(team, MilitaryRules.Archer, tx - 3, tz - 2);
            if (archer != null) a.CommandTroops(dir.LocalNetId, new TroopCommand(new List<long> { archer.Id }, "garrison", Target: tower.Id));
            manned = await WaitFor(() => !InGame || a.GarrisonOf(tower.Id) >= 1, 30);
            var hits = new List<long>();
            void OnShot(Building b, Unit u)
            {
                if (b.Id == tower.Id) hits.Add(u.Id);
            }
            a.ArrowShot += OnShot;
            var f = tower.GetFootprint();
            foe = a.SpawnSoldier(t2, MilitaryRules.Spearman, f.CenterX + 9, f.CenterZ);
            if (foe != null) foe.Stance = (byte)TroopStance.StandFast;
            shot = foe != null && await WaitFor(() => !InGame || hits.Contains(foe.Id), 20);
            a.ArrowShot -= OnShot;
        }
        GD.Print(Invariant($"[mp] combat43: host: tower #{tower?.Id} manned {manned}, shoots at the soldier #{foe?.Id} of team {t2} {shot} ok={manned && shot}"));
        if (tower != null) _session.Actions.Send(new RemoveBuildingCommand(tower.Id));
        if (!InGame) return;

        // 3. A raid on the guest's clan: announced while he is online; once he left it does not come.
        int sent = 0;
        void OnSent(int t, RaidPlan _, string __)
        {
            if (t == t2) sent++;
        }
        a.WarbandSent += OnSent;
        try
        {
            var tc = a.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == t2);
            var c = tc?.GetFootprint();
            bool announced = c is { } cf && a.TestAnnounceCampRaid(t2, cf.CenterX + 150, cf.CenterZ, 60) && a.RaidOf(t2).Announced;
            bool aggressive = CombatRules.Aggressive(a.EnemyMode); // else it would be called off anyway
            double arrives = a.RaidOf(t2).ArrivesAt;
            bool left = await WaitFor(() => !InGame || dir.Players.Count < 2, 90);
            bool offline = !a.ClanOnline(t2);
            await WaitFor(() => !InGame || a.Changes.Now > arrives + 4, 90);
            var r = a.RaidOf(t2);
            bool held = sent == 0 && !r.Running && !r.Announced;
            GD.Print(Invariant($"[mp] combat43: host: raid on team {t2} announced {announced} (enemies attack {aggressive}), guest left {left}, clan offline {offline}, came {sent}, called off {!r.Announced} ok={announced && aggressive && left && offline && held}"));
        }
        finally
        {
            a.WarbandSent -= OnSent;
        }
    }

    async Task MpCombat43Guest(List<string> notices, List<RaidWarningEvent> warnings)
    {
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Kampfbund"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 20);
        _session.Actions.Send(new DiplomacyCommand("war", VillageRules.DefaultTeam));
        // The host's alarm (right after the war) must not reach the guest; the raid warning on the own clan must.
        bool warned = await WaitFor(() => !InGame || warnings.Any(w => w.Seconds > 0), 150);
        var w = warnings.FirstOrDefault(x => x.Seconds > 0);
        bool threat = notices.Any(n => n.StartsWith("Angriff in ") && n.Contains("Bedrohung: ")) && w?.Size.Contains("Bedrohung") == true;
        bool noAlarm = !notices.Contains(CombatRules.TextAlarmOn);
        GD.Print($"[mp] combat43: guest: own clan {own}, other clan's alarm heard {!noAlarm}, raid warning {warned} with threat {threat} ('{w?.Size}') ok={own && noAlarm && warned && threat}");
    }
}
