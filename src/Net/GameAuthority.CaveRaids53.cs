using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.53 soldiers clear caves (rules, texts and saved data: src/Game/CaveRaids53.cs).
//
// - CaveRaidCommand "odds" answers with the chance to win and how many come back (only the server knows research, hunger and
//   the monsters left), "start" sends the soldiers to the mouth. One squad per cave at a time.
// - Four times a second: who is at the mouth waits for the rest (at most WaitSeconds), then the squad vanishes into the cave
//   like people into a ship (CaveRaid.Crew; they keep their place in the village) and the fight is decided after
//   SecondsInside, with the health they had when they went in.
// - Victory: the cave is cleared as if its guardian had been slain; a soldier carries the chest to the town centre (to the
//   mouth if there is none). Defeat: the cave stays as it was. The survivors walk home wounded and heal like after any fight.
// - Any other order takes a soldier out of the squad (RaidFree). The chest goes to the next one, or stands where it is.
// - "open": a hero of the clan opens a chest that stands on the ground.
public sealed partial class GameAuthority
{
    double _raidScan;
    readonly Dictionary<int, (int Team, int Version)> _raidsSent = new();
    readonly Dictionary<long, int> _raidTries = new();
    readonly Dictionary<int, double> _raidWait = new();

    CaveRaidStore Raids => CaveStates.Raids;

    /// <summary>A squad went in ("in"), won ("won"), lost ("lost"), brought the chest ("home") or put it down on the way ("dropped"): op, cave, soldiers (logs, tests).</summary>
    public event Action<string, int, int> CaveRaidChanged;
    /// <summary>Tests: the dice of the next fights (null = by world and time).</summary>
    public Random CaveRaidDice { get; set; }

    bool HandleCaveRaid(int netId, Player p, CaveRaidCommand c)
    {
        var site = Caves?.Get(c.Cave);
        switch (c.Op)
        {
            case "odds" when site != null:
                SendOdds(netId, site, c.Units);
                break;
            case "start" when site != null:
                StartRaid(netId, site, c.Units);
                break;
            case "open":
                OpenRaidChest(netId, p, c.Chest);
                break;
        }
        return true;
    }

    // ---------------------------------------------------------------- the chance

    CaveFighter FighterOf(Unit u) => new(CombatRules.Health(u), CombatRules.MaxHealth(u),
        MilitaryRules.Blow(u, null, ModifierFactor(u.Team, MilitaryRules.KeyDamage), _troopHungry.GetValueOrDefault(u.Team)),
        MilitaryRules.Get(u.Kind)?.AttackSeconds ?? 1, MilitaryRules.ArmourOf(u, Modifier(u.Team, MilitaryRules.KeyArmour)));

    /// <summary>The own soldiers of a list that can go into a cave now.</summary>
    List<Unit> RaidUnits(int netId, List<long> ids)
    {
        int team = TeamOf(netId);
        return (ids ?? new()).Distinct().Select(Units.Get).Where(u => u != null && MayCommandTroops(team, u.Team) && CaveRaidRules.Free(u)).ToList();
    }

    /// <summary>Why no squad can go there, or null.</summary>
    string RaidProblem(int team, CaveSite site)
    {
        if (!site.HasEntrance || !CaveStates.Finds.Has(team, site.Id)) return CaveRaidRules.TextUnknown;
        if (CaveStates.Get(site.Id)?.Cleared == true) return CaveRaidRules.TextCleared;
        return Raids.Raids.Any(r => r.Cave == site.Id && r.Phase != CaveRaidPhase.Home) ? CaveRaidRules.TextBusy : null;
    }

    void SendOdds(int netId, CaveSite site, List<long> ids)
    {
        if (ids is { Count: > UnitRules.MaxOrderUnits }) return;
        var squad = RaidUnits(netId, ids).Select(FighterOf).ToList();
        var foes = CaveRaidRules.Foes(site, CaveStates.Get(site.Id), EnemyMode);
        double chance = CaveRaidRules.Chance(squad, foes);
        var (won, lost) = CaveRaidRules.Returning(squad, foes, chance);
        Sink?.Send(netId, new CaveRaidOddsEvent(site.Id, squad.Count, Math.Round(chance, 3), Math.Round(won, 1), Math.Round(lost, 1), foes.Count, RaidProblem(TeamOf(netId), site)));
    }

    void StartRaid(int netId, CaveSite site, List<long> ids)
    {
        if (ids == null || ids.Count == 0 || TooManyUnits(netId, ids)) return;
        int team = TeamOf(netId);
        var units = RaidUnits(netId, ids);
        string why = RaidProblem(team, site) ?? (units.Count > 0 ? null
            : ids.Select(Units.Get).Any(u => u != null && MilitaryRules.IsSiege(u)) ? CaveRaidRules.TextSiege : CaveRaidRules.TextNoSoldiers);
        if (why != null)
        {
            Sink?.Send(netId, new NoticeEvent(why, true));
            return;
        }
        LeaderFree(units);
        RaidFree(units);
        ClearQueues(units);
        var raid = new CaveRaid { Id = Raids.NextId, Team = team, Cave = site.Id, Units = units.Select(u => u.Id).ToList() };
        Raids.Raids.Add(raid);
        var (x, z) = site.OutsidePos;
        March(units, x, z);
        RaidsChanged();
        FlushUnits();
        MilitaryChanged?.Invoke($"#{netId} team {team} cave raid #{raid.Id}: {units.Count} soldiers to cave #{site.Id}");
    }

    void March(List<Unit> units, double x, double z)
    {
        var places = Formation.Places(units, u => (u.X, u.Z), x, z);
        for (int i = 0; i < units.Count; i++)
        {
            Reset(units[i], UnitOrder.Move);
            (units[i].Patrol, units[i].PatrolIndex, units[i].Holding) = (null, 0, false);
            (units[i].GoalX, units[i].GoalZ) = places[i];
            TroopOf(units[i]).Target = 0;
            _raidTries.Remove(units[i].Id);
        }
    }

    // ---------------------------------------------------------------- the way

    void RaidsChanged() => Raids.Version++;

    /// <summary>A soldier belongs to a squad right now.</summary>
    public bool InRaid(Unit u) => u != null && Raids.Raids.Count > 0 && Raids.Of(u.Id) != null;

    /// <summary>Another order takes these soldiers out of their squads.</summary>
    void RaidFree(IEnumerable<Unit> units)
    {
        if (Raids.Raids.Count == 0) return;
        foreach (var u in units.ToList())
            if (Raids.Of(u.Id) is { } raid) LeaveRaid(raid, u.Id);
    }

    void LeaveRaid(CaveRaid raid, long unit)
    {
        raid.Units.Remove(unit);
        _raidTries.Remove(unit);
        if (Raids.Chest(raid.Chest) is { } chest && chest.Carrier == unit)
        {
            if (Units.Get(unit) is { } u) (chest.X, chest.Z) = (u.X, u.Z);
            var next = raid.Units.Select(Units.Get).Where(o => o != null).OrderBy(o => Dist(o.X, o.Z, chest.X, chest.Z)).FirstOrDefault();
            if (next != null) chest.Carrier = next.Id;
            else PutDown(raid, chest, chest.X, chest.Z, home: false);
        }
        if (raid.Units.Count == 0 && raid.Phase != CaveRaidPhase.Inside) EndRaid(raid);
        RaidsChanged();
    }

    void EndRaid(CaveRaid raid)
    {
        foreach (long id in raid.Units) _raidTries.Remove(id);
        _raidWait.Remove(raid.Id);
        Raids.Raids.Remove(raid);
        RaidsChanged();
    }

    /// <summary>The chest stands on the ground from now on.</summary>
    void PutDown(CaveRaid raid, CaveChest chest, double x, double z, bool home)
    {
        chest.Carrier = 0;
        (chest.X, chest.Z) = FreeSpot(x, z);
        raid.Chest = 0;
        string cave = Caves?.Get(chest.Cave)?.Name ?? "";
        ClanNotice(chest.Team, home ? CaveRaidRules.DeliveredText(cave) : CaveRaidRules.DroppedText(cave), warning: false, x: chest.X, z: chest.Z);
        CaveRaidChanged?.Invoke(home ? "home" : "dropped", chest.Cave, raid.Units.Count);
        RaidsChanged();
    }

    void TickCaveRaids(double dt)
    {
        _raidScan += dt;
        if (_raidScan < 0.25) return;
        double step = _raidScan;
        _raidScan = 0;
        if (Units == null) return;
        foreach (var raid in Raids.Raids.ToList())
        {
            var site = Caves.Get(raid.Cave);
            if (site == null)
            {
                EndRaid(raid);
                continue;
            }
            if (raid.Phase == CaveRaidPhase.Inside)
            {
                raid.Left -= step;
                if (raid.Left <= 0) DecideRaid(raid, site);
                continue;
            }
            // Fallen, or busy with something else (aboard a ship, through a portal, in a tower, on patrol).
            foreach (long id in raid.Units.ToList())
                if (Units.Get(id) is not { } u || u.Order is UnitOrder.Work or UnitOrder.Patrol or UnitOrder.Build || u.BoatTrip != 0 || u.PortalTrip != 0) LeaveRaid(raid, id);
            if (!Raids.Raids.Contains(raid)) continue;
            if (raid.Phase == CaveRaidPhase.Going) GoingStep(raid, site, step);
            else HomeStep(raid);
        }
        SendRaids();
    }

    /// <summary>A soldier who stands around short of his goal starts again; false = he gives up.</summary>
    bool KeepWalking(Unit u, double x, double z)
    {
        if (u.Order != UnitOrder.Idle || u.Activity == UnitActivity.Work || TroopOf(u).Target != 0) return true; // walking or fighting
        int tries = _raidTries.GetValueOrDefault(u.Id) + 1;
        if (tries > CaveRaidRules.Tries) return false;
        March(new List<Unit> { u }, x, z);
        _raidTries[u.Id] = tries;
        return true;
    }

    void GoingStep(CaveRaid raid, CaveSite site, double step)
    {
        var (x, z) = site.OutsidePos;
        int there = 0, late = 0;
        foreach (var u in raid.Units.Select(Units.Get).ToList())
        {
            if (Dist(u.X, u.Z, x, z) <= CaveRaidRules.ArriveRadius)
            {
                there++;
                continue;
            }
            if (KeepWalking(u, x, z)) late++;
            else
            {
                LeaveRaid(raid, u.Id);
                ClanNotice(raid.Team, $"{MilitaryRules.Get(u.Kind)?.Name} findet keinen Weg zur Höhle", x: u.X, z: u.Z);
            }
        }
        if (there == 0) return;
        double waited = _raidWait[raid.Id] = _raidWait.GetValueOrDefault(raid.Id) + step;
        if (late > 0 && waited < CaveRaidRules.WaitSeconds) return;
        foreach (long id in raid.Units.Where(id => Units.Get(id) is { } u && Dist(u.X, u.Z, x, z) > CaveRaidRules.ArriveRadius).ToList()) LeaveRaid(raid, id);
        GoIn(raid, site);
    }

    void GoIn(CaveRaid raid, CaveSite site)
    {
        var state = CaveStates.Of(site.Id);
        if (state.Cleared) // somebody was faster
        {
            ClanNotice(raid.Team, $"{site.Name}: {CaveRaidRules.TextCleared}", x: site.EntranceX, z: site.EntranceZ);
            EndRaid(raid);
            return;
        }
        if (!state.Visited)
        {
            state.Visited = true;
            PublishCave(state);
        }
        var squad = raid.Units.Select(Units.Get).Where(u => u != null).ToList();
        double chance = CaveRaidRules.Chance(squad.Select(FighterOf).ToList(), CaveRaidRules.Foes(site, state, EnemyMode));
        foreach (var u in squad)
        {
            Reset(u, UnitOrder.Idle);
            u.Activity = UnitActivity.Idle;
            u.WaitReason = null;
            raid.Crew.Add(u.Clone());
            _troops.Remove(u.Id);
            _combat.Remove(u.Id);
            _fleeInfo.Remove(u.Id);
            _hurt.Remove(u.Id);
            _unitsDirty.Remove(u.Id);
            RemoveUnit(u.Id);
        }
        raid.Units.Clear();
        raid.Phase = CaveRaidPhase.Inside;
        raid.Left = CaveRaidRules.SecondsInside(site.Level);
        RaidsChanged();
        ClanNotice(raid.Team, CaveRaidRules.EnterText(site.Name, squad.Count, chance), warning: false, x: site.EntranceX, z: site.EntranceZ);
        CaveRaidChanged?.Invoke("in", site.Id, squad.Count);
    }

    // ---------------------------------------------------------------- the fight

    void DecideRaid(CaveRaid raid, CaveSite site)
    {
        var state = CaveStates.Of(site.Id);
        var crew = raid.Crew.ToList();
        var foes = CaveRaidRules.Foes(site, state, EnemyMode);
        var dice = CaveRaidDice ?? new Random(unchecked(Changes.Seed * 131 + site.Id * 7 + (int)Math.Floor(Changes.Now * 4)));
        var result = CaveRaidRules.Roll(dice, crew.Select(FighterOf).ToList(), foes);
        raid.Crew.Clear();
        _teamWorkersVersion = -1; // the fallen give their place in the village free, also when nobody comes back
        var back = new List<Unit>();
        var (ox, oz) = site.OutsidePos;
        int alive = result.Fell.Count(f => !f);
        for (int i = 0; i < crew.Count; i++)
        {
            if (result.Fell[i]) continue;
            var u = crew[i];
            var (fx, fz) = UnitRules.FormationOffset(back.Count, alive);
            var (x, z) = FreeSpot(ox + fx, oz + fz);
            (u.X, u.Z, u.GoalX, u.GoalZ, u.Team) = (x, z, x, z, raid.Team);
            u.Damage = (float)(CombatRules.MaxHealth(u) * (1 - result.HealthLeft[i]));
            var here = Units.Upsert(u.Clone());
            Sink?.Broadcast(new UnitUpsertEvent(here.Clone()));
            TroopIdle(here);
            GainTroopXp(here, result.Won ? 1 + site.Level : 1);
            if (here.Damage > 0) _hurt.Add(here.Id);
            back.Add(here);
        }
        raid.Units = back.Select(u => u.Id).ToList();
        raid.Phase = CaveRaidPhase.Home;
        CaveChest chest = null;
        if (result.Won)
        {
            if (!state.Cleared) ClearCave(site, state);
            state.Killed = site.Monsters.Select(m => m.Index).ToList();
            chest = new CaveChest { Id = Raids.NextId, Team = raid.Team, Cave = site.Id, X = ox, Z = oz, Items = state.Chest.ToList() };
            chest.Carrier = back.OrderByDescending(CombatRules.Health).First().Id;
            state.Chest.Clear();
            state.Looted = true;
            PublishCave(state);
            Raids.Chests.Add(chest);
            raid.Chest = chest.Id;
        }
        ClanNotice(raid.Team, CaveRaidRules.ResultText(site.Name, result.Won, back.Count, crew.Count - back.Count), warning: !result.Won, x: ox, z: oz);
        CaveRaidChanged?.Invoke(result.Won ? "won" : "lost", site.Id, back.Count);
        SyncPopulation(raid.Team, force: false);
        if (NearestTownCentre(raid.Team, ox, oz) is { } home && back.Count > 0)
        {
            (raid.GoalX, raid.GoalZ) = ChestSpot(home);
            March(back, raid.GoalX, raid.GoalZ);
        }
        else
        {
            if (chest != null) PutDown(raid, chest, ox, oz, home: false);
            EndRaid(raid);
        }
        RaidsChanged();
        FlushUnits();
    }

    // ---------------------------------------------------------------- the way home

    /// <summary>Where the chest goes: a few steps in front of the door, so that it neither blocks it nor hides under the roof.</summary>
    (double X, double Z) ChestSpot(Building home)
    {
        var (x, z) = DoorExit(home);
        var f = home.GetFootprint();
        double dx = x - f.CenterX, dz = z - f.CenterZ;
        // straight away from the wall the door is in
        (dx, dz) = Math.Abs(dx) / f.W > Math.Abs(dz) / f.D ? (Math.Sign(dx), 0) : (0, Math.Sign(dz));
        float ground = GroundAt?.Invoke(x, z) ?? 0;
        for (double step = 2.5; step >= 1; step -= 0.5)
        {
            double gx = x + dx * step, gz = z + dz * step;
            if (Buildings.All.Any(b => b.GetFootprint().DistanceTo(gx, gz) < 0.8)) continue;
            if (Math.Abs((GroundAt?.Invoke(gx, gz) ?? 0) - ground) < 0.8f) return (gx, gz);
        }
        return (x, z);
    }

    void HomeStep(CaveRaid raid)
    {
        var chest = Raids.Chest(raid.Chest);
        foreach (var u in raid.Units.Select(Units.Get).ToList())
        {
            bool carries = chest?.Carrier == u.Id;
            if (carries) (chest.X, chest.Z) = (u.X, u.Z);
            if (Dist(u.X, u.Z, raid.GoalX, raid.GoalZ) <= (carries ? CaveRaidRules.PutDownRadius : CaveRaidRules.ArriveRadius))
            {
                if (carries) PutDown(raid, chest, raid.GoalX, raid.GoalZ, home: true);
                raid.Units.Remove(u.Id); // his way ends by itself
                _raidTries.Remove(u.Id);
                RaidsChanged();
            }
            else if (!KeepWalking(u, raid.GoalX, raid.GoalZ)) LeaveRaid(raid, u.Id);
        }
        if (raid.Units.Count == 0 && Raids.Raids.Contains(raid)) EndRaid(raid);
    }

    void OpenRaidChest(int netId, Player p, int id)
    {
        var chest = Raids.Chest(id);
        if (chest == null || HeroIsDown(netId) || p.Vitals.Health <= 0) return;
        string why = !CanControl(netId, chest.Team) ? CaveRaidRules.TextNotYourChest
            : chest.Carrier != 0 ? CaveRaidRules.TextCarried
            : Distance(p, chest.X, chest.Z) > CaveDatabase.Data.UseReach + ReachSlack + PlayerRadius ? TextTooFar : null;
        if (why != null)
        {
            Sink?.Send(netId, new NoticeEvent(why, true));
            return;
        }
        Raids.Chests.Remove(chest);
        RaidsChanged();
        TakeChest(netId, p, chest.Items, chest.X, chest.Z);
        SendRaids();
    }

    // ---------------------------------------------------------------- what the games know

    /// <summary>Every player: the squads of his own clan and all chests, when he joins, changes clan or something changed.</summary>
    void SendRaids()
    {
        foreach (int gone in _raidsSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _raidsSent.Remove(gone);
        if (Sink == null) return;
        foreach (int netId in _players.Keys)
        {
            int team = TeamOf(netId);
            if (_raidsSent.TryGetValue(netId, out var sent) && sent == (team, Raids.Version)) continue;
            _raidsSent[netId] = (team, Raids.Version);
            Sink.Send(netId, new CaveRaidsEvent(
                Raids.Raids.Where(r => r.Team == team).Select(r => new CaveRaidInfo(r.Id, r.Cave, r.Phase, r.Phase == CaveRaidPhase.Inside ? r.Crew.Count : r.Units.Count, Math.Round(r.Left, 1))).ToList(),
                Raids.Chests.Select(c => new CaveChestInfo(c.Id, c.Team, c.Cave, Math.Round(c.X, 2), Math.Round(c.Z, 2), c.Carrier)).ToList()));
        }
    }
}
