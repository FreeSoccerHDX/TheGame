using System;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.31 (agent U): crew limit of work buildings and watchtowers (Building.Crew, TowerRules.CrewSlots) for the
// watchtower window: "Hinauswerfen" lowers the limit by one and sends that archer back to the job board,
// "+" raises it again. The job board offers only CrewSlots places (GameAuthority.Jobs.cs); an alarm still
// fills every place. The building goes out to everybody with the limit (saved with it, null = every place).

public sealed partial class GameAuthority
{
    /// <summary>A crew limit was set (building, new limit; tests).</summary>
    public event Action<Building, int> CrewChanged;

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
        foreach (long id in leave)
        {
            var u = Units.Get(id);
            if (u == null || u.Order != UnitOrder.Work || u.Target != b.Id) continue;
            _alarmGuards.Remove(id);
            SetIdle(u);
            _unitsDirty.Add(u.Id);
        }
        BroadcastBuilding(b, netId);
        FlushUnits();
        CrewChanged?.Invoke(b, limit);
        return true;
    }
}
