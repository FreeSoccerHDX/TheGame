using System;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.31 (agent U): crew limit of work buildings and watchtowers (Building.Crew, TowerRules.CrewSlots) for the
// watchtower window: "Hinauswerfen" lowers the limit by one and sends that archer back to the job board,
// "+" raises it again. The job board offers only CrewSlots places (GameAuthority.Jobs.cs); an alarm still
// fills every place. The building goes out to everybody with the limit (saved with it, null = every place).
// 0.33 (agent U, playtest feedback): "Hinauswerfen" no longer lowers the limit. The window sends the unchanged
// limit with the archer to release: he climbs down, the nearest idle worker of the team takes his place at once
// (else the job board fills it later), and the kicked one may not climb this tower again for
// TowerRules.KickCooldownSeconds (job board, TryAssign). The cooldown is short and kept in memory only.

public sealed partial class GameAuthority
{
    /// <summary>A crew limit was set (building, new limit; tests).</summary>
    public event Action<Building, int> CrewChanged;
    /// <summary>0.33: an archer was swapped out by "Hinauswerfen" (building, kicked unit, replacement or 0; tests).</summary>
    public event Action<Building, long, long> CrewSwapped;

    /// <summary>0.33: unit → (building it was kicked from, JobTime until it may work there again).</summary>
    readonly System.Collections.Generic.Dictionary<long, (long Building, double Until)> _kickCooldown = new();

    /// <summary>0.33: the unit was kicked from this building a moment ago and may not take a place there yet.</summary>
    bool KickedFrom(long unitId, long buildingId)
    {
        if (_kickCooldown.Count == 0 || !_kickCooldown.TryGetValue(unitId, out var k)) return false;
        if (k.Until <= JobTime)
        {
            _kickCooldown.Remove(unitId);
            return false;
        }
        return k.Building == buildingId;
    }

    /// <summary>0.33: seconds until the unit may work at the building again after "Hinauswerfen" (0 = free; tests, UI).</summary>
    public double KickCooldownLeft(long unitId, long buildingId) =>
        KickedFrom(unitId, buildingId) ? Math.Max(0, _kickCooldown[unitId].Until - JobTime) : 0;

    bool HandleTowers(int netId, Player p, GameCommand command)
    {
        if (command is not SetCrewCommand c) return false;
        SetCrew(netId, c.BuildingId, c.Crew, c.Release);
        return true;
    }

    /// <summary>Sets the crew limit of a building of the sender's team; releases <paramref name="release"/> and everybody beyond the limit. True = applied.</summary>
    public bool SetCrew(int netId, long buildingId, int crew, long release = 0)
    {
        var b = Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || def == null || def.WorkerSlots <= 0 || b.Construction != null) return false;
        if (netId != 0 && !CanControl(netId, VillageRules.TeamOf(b)))
        {
            Sink?.Send(netId, new NoticeEvent(TowerRules.TextNotOwnTower, true));
            return false;
        }
        b.Crew = TowerRules.Normalize(crew, b, def);
        int limit = TowerRules.CrewSlots(b, def);
        var employed = _employed.TryGetValue(b.Id, out var set) ? set.ToList() : new System.Collections.Generic.List<long>();
        // The named worker first, then those that are not up yet, until the limit holds.
        var leave = employed.Where(id => id == release).ToList();
        foreach (long id in employed.Where(id => id != release).OrderBy(id => Units.Get(id)?.Activity == UnitActivity.Inside ? 1 : 0))
            if (employed.Count - leave.Count > limit) leave.Add(id);
        bool kicked = false;
        foreach (long id in leave)
        {
            var u = Units.Get(id);
            if (u == null || u.Order != UnitOrder.Work || u.Target != b.Id) continue;
            _alarmGuards.Remove(id);
            if (MilitaryRules.IsSoldier(u)) TroopIdle(u); // 0.34: an archer climbs down and guards beside the tower
            else SetIdle(u);
            _unitsDirty.Add(u.Id);
            if (id == release)
            {
                _kickCooldown[id] = (b.Id, JobTime + TowerRules.KickCooldownSeconds); // 0.33
                kicked = true;
            }
        }
        // 0.33: a swap – while the limit leaves the place open, the nearest idle worker takes it at once.
        if (kicked && employed.Count - leave.Count < limit)
        {
            var sub = DefenseRules.IsTower(def) ? IdleArchersNear(b, def, TowerRules.SubstituteRange, release).FirstOrDefault() : Substitute(b, def, release, Units.Get(release)?.Auto ?? true); // 0.34: towers take archers
            if (sub != null && DefenseRules.IsTower(def)) GarrisonUnits(b, def, new System.Collections.Generic.List<Unit> { sub }, netId, walkRest: false);
            CrewSwapped?.Invoke(b, release, sub?.Id ?? 0);
        }
        else if (!kicked && DefenseRules.IsTower(def)) FillTowerWithArchers(b, def); // 0.34: "+" calls idle archers near the tower
        BroadcastBuilding(b, netId);
        FlushUnits();
        CrewChanged?.Invoke(b, limit);
        return true;
    }

    /// <summary>0.33: the nearest idle worker of the building's team (not on a kick cooldown there) takes a free place now (the player's swap, also with the category's priority off); null = nobody idle near.</summary>
    Unit Substitute(Building b, BuildingDef def, long kicked, bool auto)
    {
        int team = VillageRules.TeamOf(b);
        var f = b.GetFootprint(def);
        Unit best = null;
        double bestD = TowerRules.SubstituteRange;
        foreach (var u in Units.All)
        {
            if (u.Id == kicked || u.Team != team || u.Kind != UnitRules.Worker || u.Order != UnitOrder.Idle || MilitaryRules.IsSoldier(u) || CombatRules.IsHostile(u)) continue;
            if (KickedFrom(u.Id, b.Id) || JobHeld(u)) continue; // 0.40: not one the player just took out of a building
            double d = f.DistanceTo(u.X, u.Z);
            if (d < bestD)
            {
                bestD = d;
                best = u;
            }
        }
        if (best == null) return null;
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        Reset(best, UnitOrder.Work);
        best.Target = b.Id;
        Employ(best, b.Id);
        best.Auto = auto; // like the kicked one: a job board place stays one, an ordered place stays ordered
        _unitsDirty.Add(best.Id);
        return best;
    }
}
