using System;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.16 (agent A): first industry. The steam engine ("Dampfmaschine", age Industrie, research Dampfkraft) is the
// village's generator: carriers bring logs from the stockpile into its storage ("inputs"), one stoker (workplace)
// feeds the fire. While the stoker is at work and there are logs it delivers PowerOutput kW to every network it
// touches; it burns PowerRules.SteamSecondsPerLog per log, but only while its network draws power
// (GameAuthority.Power.cs, BurnFuel). Power poles connect it automatically (PowerRules.PoleRange, no wires).
// Powered industry (mill, sawmill: "powerUse" + "workerSlots") works up to 1 + PowerRules.IndustryBoost times
// faster (PowerSpeed); unpowered it keeps its base speed, so power never breaks the economy.
public sealed partial class GameAuthority
{
    void RegisterIndustryWorkplaces() => RegisterWorkplace(PowerRules.SteamEngine, (a, u, b, dt) => a.SteamWork(u, b, dt));

    /// <summary>The steam engine runs: logs in its storage and a stoker at work.</summary>
    bool SteamRunning(Building b) => b != null && b.Construction == null && !b.Off && b.BurnLeft > 0 && WorkersAt(b.Id) > 0; // 0.32: a log burns (lit from the storage), not switched off

    /// <summary>The stoker stands at the firebox and stokes while there are logs (else he waits for the carriers).</summary>
    void SteamWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        if (!GoToDoor(u, j, b, f)) return; // 0.39: the front of a turned engine too
        if (b.Off || (Count(b, PowerRules.SteamFuel) <= 0 && b.BurnLeft <= 0)) // 0.32: switched off, or no log burning or stored
        {
            u.Activity = UnitActivity.Idle; // waits for logs (carriers bring them from the stockpile)
            return;
        }
        u.Activity = UnitActivity.Work;
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
    }
}
