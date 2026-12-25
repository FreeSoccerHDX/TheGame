using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 (package B) required power, authority side (rules: src/Game/PowerNeed46.cs; balance: GameAuthority.Power.cs).
//
// For other packages:
//   data/buildings.json   "powerUse": 40, "requiresPower": true
//   HasRequiredPower(b)   ask before every step of work of your own tick; true for buildings without the field.
//                         Workplaces (RegisterWorkplace, RegisterInsideWork, mill, mines), machines, crafting stations and
//                         the working hero are stopped centrally, their ticks need no check.
//                         Clients: PowerNeedRules.Powered(b) (same answer from the synced building).
//   RegisterPowerWish     does the building want power right now? Without it: workplaces while somebody works there,
//                         machines and stations with work, everything else always. It must not depend on
//                         HasRequiredPower (a stopped building has to go on wanting).
public sealed partial class GameAuthority
{
    readonly Dictionary<string, Func<GameAuthority, Building, bool>> _powerWishes = new();
    readonly Dictionary<long, PowerClaim> _powerClaims = new();
    readonly List<PowerClaim> _netClaims = new();

    /// <summary>
    /// 0.46: may this building work as far as power goes? Always true for types without "requiresPower"; else true while its
    /// network covers its full powerUse (decided by the server's balance every 0.25 s, with hold times against flickering).
    /// </summary>
    public bool HasRequiredPower(Building b) => PowerNeedRules.Powered(b);

    /// <summary>0.46: when a building type with required power wants power (idle = draws nothing, burns no fuel); null = the default again.</summary>
    public void RegisterPowerWish(string buildingDefId, Func<GameAuthority, Building, bool> wants)
    {
        if (string.IsNullOrEmpty(buildingDefId)) return;
        if (wants == null) _powerWishes.Remove(buildingDefId);
        else _powerWishes[buildingDefId] = wants;
    }

    /// <summary>0.46: a building with required power wants to work now.</summary>
    bool WantsPower(Building b, BuildingDef def, bool on)
    {
        if (IsConsumerActive != null) return IsConsumerActive(b);
        if (_powerWishes.TryGetValue(def.Id, out var wish)) return wish(this, b);
        if (HeroWorksAt(b.Id)) return true;
        if (def.WorkerSlots > 0) return StaffWantsPower(b, on);
        if (b.Machine != null) return b.Machine.Working || b.Machine.Status == MachineRules.StatusNoPower;
        if (b.Crafting != null) return b.Crafting.Orders is { Count: > 0 };
        return true;
    }

    /// <summary>
    /// Supplied: somebody really works (a worker waiting for material draws nothing). Standing still: somebody is employed
    /// and not asleep for the night, also when he went home to wait for the power.
    /// </summary>
    bool StaffWantsPower(Building b, bool on)
    {
        if (!_employed.TryGetValue(b.Id, out var set)) return false;
        bool night = NightCheck(VillageRules.TeamOf(b));
        foreach (long id in set)
        {
            var u = Units.Get(id);
            if (u == null || u.Order != UnitOrder.Work || u.Target != b.Id || _nightResting.Contains(id)) continue;
            if (!on)
            {
                if (u.Home == 0 ? JobOf(u).AtWork : !night && !SleepNight) return true;
            }
            else if (u.Home == 0 && !u.Resting && JobOf(u).AtWork && u.Activity is UnitActivity.Work or UnitActivity.Inside) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- Kraftwerk

    /// <summary>Seconds a boiler keeps its steam after the last stoker left (meals, a change of shift, the way back in the morning).</summary>
    public const double PlantCoastSeconds = 120;
    readonly Dictionary<long, double> _plantStaffed = new();

    /// <summary>
    /// Somebody tends the fire of a Dampfmaschine or a Kraftwerk: a stoker at work. Both also run through the night on the fuel
    /// in the bunker (SmeltRules.BoilerFuelAhead) while the stokers sleep (Feierabend), and for <see cref="PlantCoastSeconds"/> after the last one left.
    /// </summary>
    bool BoilerStaffed(Building b)
    {
        bool here = WorkersAt(b.Id) > 0;
        if (!here) here = (NightCheck(VillageRules.TeamOf(b)) || SleepNight) && _employed.TryGetValue(b.Id, out var set) && set.Count > 0;
        if (here || !_plantStaffed.ContainsKey(b.Id) && b.Power > 0.5f) _plantStaffed[b.Id] = _powerClock; // a loaded world goes on
        return here || _plantStaffed.TryGetValue(b.Id, out double at) && _powerClock - at <= PlantCoastSeconds;
    }

    // ---------------------------------------------------------------- balance

    /// <summary>The claim of a building with required power for this balance (RecomputePowerCore).</summary>
    PowerClaim ClaimOf(Building b, BuildingDef def)
    {
        if (!_powerClaims.TryGetValue(b.Id, out var c)) _powerClaims[b.Id] = c = new PowerClaim { Id = b.Id, On = PowerNeedRules.Powered(b, def) }; // a loaded world goes on
        c.Need = def.PowerUse;
        c.Priority = b.Priority + (def.Defense != null ? 1000 : 0); // a Teslaturm wants power only in a fight: then before every factory
        c.Wants = !DefenseRules.Wrecked(b) && WantsPower(b, def, c.On);
        if (b.PowerDraw != c.Wants)
        {
            b.PowerDraw = c.Wants;
            MarkBuildingDirty(b);
        }
        return c;
    }

    /// <summary>Forgets buildings that left the power networks (removed, rebuilt).</summary>
    void PruneClaims()
    {
        foreach (long id in _plantStaffed.Keys.Where(id => _powerGraph.NetworkOf(id) < 0).ToList()) _plantStaffed.Remove(id);
        foreach (long id in _powerClaims.Keys.Where(id => _powerGraph.NetworkOf(id) < 0).ToList()) _powerClaims.Remove(id);
    }

    /// <summary>
    /// WorkStep: the building has no power, the worker waits at it with the reason over his head (first he brings away what he
    /// has in his hands) and goes home like any worker who waits long. True = this step is done.
    /// </summary>
    bool WaitsForPower(Unit u, Building b, BuildingDef def, JobState st)
    {
        if (PowerNeedRules.Powered(b, def)) return false;
        if (HandsFull(u, FoodJobOf(u, b))) return true;
        st.HasMove = false;
        StopWalking(Brain(u));
        u.Activity = UnitActivity.Idle;
        if (b.Food?.Working == true)
        {
            b.Food.Working = false;
            MarkBuildingDirty(b);
        }
        SetWaitReason(u, PowerNeedRules.Title(PowerNeedRules.Problem(b, def, int.MaxValue)));
        SleepAfterWork(u, st, def);
        return true;
    }
}
