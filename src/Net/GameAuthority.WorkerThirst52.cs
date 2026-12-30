using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.52.1 worker thirst (rules: src/Game/WorkerThirst52.cs). No walks: the water comes out of the village's stock. The time
// since the last drink is not saved: after loading a worker starts within his first minute.
public sealed partial class GameAuthority
{
    readonly Dictionary<int, double> _thirstTold = new();

    /// <summary>One step of a worker: drinks when it is time; a thirsty one gets a shorter <paramref name="dt"/>.</summary>
    void WorkerThirstStep(Unit u, UnitBrain b, ref double dt)
    {
        if (Village == null || Teams?.Get(u.Team)?.Ai != null) return; // the AI villages plan no wells for it
        if (b.SinceDrink < 0) b.SinceDrink = u.Id * 7 % (long)WorkerThirstRules.DrinkEvery; // not all at once
        b.SinceDrink += dt * WorkerHungerScale;
        if (b.SinceDrink < WorkerThirstRules.DrinkEvery) return;
        if (JobTime >= b.NextDrink)
        {
            b.NextDrink = JobTime + WorkerThirstRules.RetrySeconds;
            if (Village.Take(u.Team, VillageRules.Water, 1) > 0)
            {
                b.SinceDrink = 0;
                SyncVillage(u.Team, VillageRules.Water);
                return;
            }
        }
        if (b.SinceDrink < WorkerThirstRules.ThirstyAfter) return;
        dt *= WorkerThirstRules.ThirstySpeed;
        if (_thirstTold.TryGetValue(u.Team, out double told) && JobTime - told < WorkerThirstRules.TellEvery && JobTime >= told) return;
        _thirstTold[u.Team] = JobTime;
        TeamNotice(u.Team, WorkerThirstRules.TextThirsty);
    }
}
