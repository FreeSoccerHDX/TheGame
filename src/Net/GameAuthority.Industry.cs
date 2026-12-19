using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.16 (agent A): first industry. The steam engine ("Dampfmaschine", age Industrie, research Dampfkraft) is the
// village's generator: carriers bring logs from the stockpile into its storage ("inputs"), one stoker (workplace)
// feeds the fire. While the stoker is at work and there are logs it delivers PowerOutput kW to every network it
// touches; it burns an item for PowerRules.FuelSecondsOf, but only while its network draws power
// (GameAuthority.Power.cs, BurnFuel). Power poles connect it automatically (PowerRules.PoleRange, no wires).
// Powered industry (mill, sawmill: "powerUse" + "workerSlots") works up to 1 + PowerRules.IndustryBoost times
// faster (PowerSpeed); unpowered it keeps its base speed, so power never breaks the economy.
public sealed partial class GameAuthority
{
    void RegisterIndustryWorkplaces()
    {
        RegisterWorkplace(PowerRules.SteamEngine, (a, u, b, dt) => a.SteamWork(u, b, dt));
        RegisterWorkplace(PowerRules.PowerPlant, (a, u, b, dt) => a.SteamWork(u, b, dt)); // 0.46 (GameAuthority.Power46.cs)
    }

    /// <summary>The steam engine runs: logs in its storage and a stoker at work.</summary>
    bool SteamRunning(Building b) => b != null && b.Construction == null && !b.Off && b.BurnLeft > 0 && BoilerStaffed(b); // 0.32: a log burns (lit from the storage), not switched off

    /// <summary>0.40: something burns or an allowed fuel lies in the engine.</summary>
    bool SteamFuelReady(Building b) => b.BurnLeft > 0 || SmeltRules.NextToBurn(b, i => StoredCount(b, i)) != null;

    /// <summary>
    /// The stoker stands at the firebox and stokes while there is fuel. Else he waits for the carriers with the reason over
    /// his head (the same fuels, order and wood reserve as the Schmelze, SmeltRules).
    /// </summary>
    void SteamWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        if (HandsFull(u, j)) return;
        if (!GoToDoor(u, j, b, f)) return; // 0.39: the front of a turned engine too
        if (b.Off) // 0.32: switched off
        {
            u.Activity = UnitActivity.Idle;
            return;
        }
        if (!SteamFuelReady(b))
        {
            u.Activity = UnitActivity.Idle;
            SetWaitReason(u, SmeltRules.Problem(b, i => StoredCount(b, i), i => SmeltStock(b, i), false));
            return;
        }
        u.Activity = UnitActivity.Work;
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
    }
}
