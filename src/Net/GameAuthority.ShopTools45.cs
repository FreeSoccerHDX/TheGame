using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 tools in workshops (rules in src/Game/Crafts45.cs). A worker employed in a workshop without a hammer looks every
// UnitRules.ToolCheckSeconds: one in the stockpile -> he leaves, fetches it (the tool trip of 0.13, GameAuthority.ToolMaking.cs)
// and comes back; none -> he orders one at the Werkzeugmacher (GameAuthority.Toolmaker.cs) and works on at the normal speed.
// He never makes a hammer himself. Inside, the tool speeds up his share of the batch and wears with the time worked.
// Shared state: the tool slots of the unit (Unit.ToolsData in UnitUpsertEvent); the hammer is the fourth slot.
public sealed partial class GameAuthority
{
    /// <summary>The team may make this tool or cart (tests: also what the Werkzeugmacher may make).</summary>
    bool ToolKnown(int team, string item) => ShopToolRules.Known(Tech?.Of(team), item);

    /// <summary>A hammer lies in the stockpile for this worker and he may go for it now; orders one when there is none.</summary>
    bool ShopToolWaits(Unit u, Building b)
    {
        if (Village == null || !ShopToolRules.UsesTool(b?.Def) || u.CarryCount > 0 || UnitRules.HasTool(u, ShopToolRules.Class)) return false;
        var br = Brain(u);
        if (JobTime < br.NextToolCheck) return false;
        if (StockTool(u.Team, ShopToolRules.Class) != null) return true;
        br.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
        OrderTool(u, br, ShopToolRules.Class);
        return false;
    }

    /// <summary>WorkStep: a workshop worker on the way for his hammer (or starting it now); true = the work waits.</summary>
    bool ShopToolTrip(Unit u, UnitBrain br, Building wp, double dt)
    {
        if (!u.Fetching || !ShopToolRules.UsesTool(wp?.Def)) return false;
        ToolTripStep(u, br, ShopToolRules.Class, dt);
        if (!u.Fetching)
        {
            JobOf(u).AtWork = false; // back to the door
            _foodJobs.Remove(u.Id);
        }
        return true;
    }

    bool StartShopToolTrip(Unit u, UnitBrain br, Building wp)
    {
        if (!ShopToolWaits(u, wp) || !PlanToolTrip(u, br, ShopToolRules.Class)) return false;
        JobOf(u).HasMove = false;
        StopWalking(br);
        return true;
    }

    /// <summary>Times the normal speed this worker works at in this workshop.</summary>
    double ShopToolSpeed(Unit u, Building b) =>
        u.Tool3 != null && ShopToolRules.UsesTool(b?.Def) ? ShopToolRules.Speed(UnitTool(u, Brain(u), ShopToolRules.Class)) : 1;

    /// <summary>The hammer wears with the seconds worked.</summary>
    void WearShopTool(Unit u, Building b, double dt)
    {
        if (u.Tool3 == null || !ShopToolRules.UsesTool(b?.Def)) return;
        var br = Brain(u);
        br.ShopWear += dt;
        int strikes = (int)(br.ShopWear / ShopToolRules.SecondsPerWear);
        if (strikes <= 0) return;
        br.ShopWear -= strikes * ShopToolRules.SecondsPerWear;
        WearUnitTool(u, br, ShopToolRules.Class, strikes);
    }

    /// <summary>The Werkzeugmacher makes iron and steel tools instead of worse ones of the class while the village has the metal (0.45 hammers, 0.49 all).</summary>
    bool BetterToolPossible(Building b, SmithProduct p)
    {
        int team = VillageRules.TeamOf(b);
        var def = ItemDatabase.Get(p.Item);
        double power = def?.ToolPower ?? 0;
        foreach (var o in ToolMakingRules.Products)
        {
            if (ItemDatabase.Get(o.Item) is not { } better || better.ToolClass != def?.ToolClass || better.ToolPower <= power || !ToolKnown(team, o.Item) || !BuildingToggleRules.Enabled(b, o.Item)) continue;
            bool all = true;
            foreach (var c in o.Inputs) all &= StoredCount(b, c.Item) + (Village?.Count(team, c.Item) ?? 0) >= c.Amount;
            if (all) return true;
        }
        return false;
    }

    /// <summary>
    /// Material comes to the Werkzeugmacher only for what he makes now: planks while a handcart is wanted, iron bars and
    /// steel while such a tool is; wood and stone always (every other tool).
    /// </summary>
    bool ToolmakerInputWanted(Building b, string item)
    {
        if (b?.Def != ToolMakingRules.Toolmaker) return true;
        bool used = false;
        int team = VillageRules.TeamOf(b);
        foreach (var p in ToolMakingRules.Products)
            foreach (var c in p.Inputs)
            {
                if (c.Item != item) continue;
                used = true;
                if (!CartRules.IsCart(p.Item) && TechDatabase.UnlockedBy(p.Item).Count == 0) return true;
                if (!BuildingToggleRules.Enabled(b, p.Item)) continue;
                if (CartRules.IsCart(p.Item) ? CartsOver(team, spare: true) < 0 : ShopOver(b, p) < 0) return true;
            }
        return !used;
    }
}
