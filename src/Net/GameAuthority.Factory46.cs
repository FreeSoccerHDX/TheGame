using System;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 Fabrik: the player's choice of the product (rules in src/Game/Industry46.cs; the work itself is GameAuthority.Smelting.cs).
public sealed partial class GameAuthority
{
    /// <summary>A player chose another product: building, item (tests, logs).</summary>
    public event Action<Building, string> FactorySwitched;

    /// <summary>BuildingSettingsCommand.Product (the caller checked the rights); true = changed.</summary>
    bool ApplyFactoryProduct(int netId, Building b, string item)
    {
        if (string.IsNullOrEmpty(item) || !FactoryRules.Is(b.Def) || FactoryRules.Series.All(p => p.Output != item)) return false;
        int age = TechRules.AgeIndex(Tech?.Of(VillageRules.TeamOf(b)));
        if (FactoryRules.Lock(item, age) is { } reason)
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent($"{ItemDatabase.NameOf(item)} {reason}", true));
            return false;
        }
        if (!FactoryRules.Choose(b, item, age)) return false;
        FactorySwitched?.Invoke(b, item);
        return true;
    }
}
