using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Orders that cannot be done say so: a note at the clicked spot for the player who gave the order (OrderNoteEvent), and
// the same text as the reason of the worker (JobState.OrderWhy, shown through Unit.WaitReason while he is idle or walks
// next to the place). A worker who takes the order but has to wait soon after reports his first reason the same way.
public sealed partial class GameAuthority
{
    readonly List<(int NetId, double X, double Z, string Text, double At)> _orderNotes = new();

    /// <summary>A note went to a player: net id, spot, text (tests, logs).</summary>
    public event System.Action<int, double, double, string> OrderNoted;

    /// <summary>Shows the player a short text at a spot in the world; the same one is not repeated for a moment.</summary>
    void OrderNote(int netId, double x, double z, string text, bool warning = true)
    {
        if (netId == 0 || string.IsNullOrEmpty(text) || !double.IsFinite(x) || !double.IsFinite(z)) return;
        _orderNotes.RemoveAll(n => JobTime - n.At > OrderReasons.RepeatSeconds || n.At > JobTime);
        if (_orderNotes.Any(n => n.NetId == netId && n.Text == text && Dist(n.X, n.Z, x, z) < 3)) return;
        _orderNotes.Add((netId, x, z, text, JobTime));
        Sink?.Send(netId, new OrderNoteEvent(x, z, text, warning));
        OrderNoted?.Invoke(netId, x, z, text);
    }

    /// <summary>After Reset: who ordered the unit to what spot; his next wait reason is shown there too.</summary>
    void NoteOrdered(Unit u, int netId, double x, double z)
    {
        var st = JobOf(u);
        st.OrderBy = netId;
        st.OrderX = x;
        st.OrderZ = z;
        st.AnnounceUntil = JobTime + OrderReasons.AnnounceSeconds;
        if (u.WaitReason != null) SetWaitReason(u, null); // a reason of the old job
    }

    /// <summary>SetWaitReason: the first reason after an order also appears at the ordered spot.</summary>
    void AnnounceReason(Unit u, string reason)
    {
        if (!_jobStates.TryGetValue(u.Id, out var st) || st.OrderBy == 0 || st.AnnounceUntil < JobTime) return;
        if (u.Order == UnitOrder.Idle || reason is WaitReasons.Sleeping or WaitReasons.GoingToSleep or WaitReasons.OnTheWay) return;
        st.AnnounceUntil = double.NegativeInfinity;
        OrderNote(st.OrderBy, st.OrderX, st.OrderZ, reason);
    }

    /// <summary>The unit cannot do what it was ordered: idle (or walking beside the place) with the reason for a while.</summary>
    void KeepOrderReason(Unit u, string why)
    {
        var st = JobOf(u);
        st.OrderWhy = why;
        st.OrderWhyUntil = JobTime + OrderReasons.KeepSeconds;
    }

    /// <summary>A unit gives its order up. One the player gave is answered with the reason, at the spot and over his head.</summary>
    void GiveUp(Unit u, string why)
    {
        var st = JobOf(u);
        var (by, x, z, auto) = (st.OrderBy, st.OrderX, st.OrderZ, u.Auto);
        string before = OrderWhyOf(u); // refused before: that reason stays the important one
        SetIdle(u);
        if (auto || by == 0) return;
        KeepOrderReason(u, before ?? why);
        if (before == null) OrderNote(by, x, z, why);
    }

    string OrderWhyOf(Unit u) => _jobStates.TryGetValue(u.Id, out var st) && st.OrderWhy != null && JobTime < st.OrderWhyUntil ? st.OrderWhy : null;

    /// <summary>An order nobody could take: the note, and the reason for those who stand idle (the others go on with their work).</summary>
    void RefuseOrder(int netId, List<Unit> units, double x, double z, string why)
    {
        OrderNote(netId, x, z, why);
        foreach (var u in units)
            if (u.Order == UnitOrder.Idle) KeepOrderReason(u, why);
    }

    /// <summary>The worker lacks the tool for the work and the store has none to fetch or make.</summary>
    bool LacksTool(Unit u, string toolClass) =>
        !UnitRules.HasTool(u, toolClass) && StockTool(u.Team, toolClass) == null && MakeableTool(u, toolClass, out _) == null;

    /// <summary>What a worker just employed at a workplace will have to wait for (null = he can start).</summary>
    string WorkplaceTrouble(Building b, BuildingDef def, List<Unit> hired)
    {
        if (def.Id == ToolMakingRules.Toolmaker) return ToolmakerNeeded(b) ? null : WaitReasons.EnoughTools;
        if (def.Id != HarbourRules.Harbour && WorkplaceStoreFull(b, def)) return OrderReasons.StoreFullOf(ProductOf(b, def));
        if (DrillEmpty(b, def)) return DrillRules.TextEmpty; // 0.46
        if (WorkplaceBlocked(b, def)) return WaitReasons.OutputFull;
        if (def.Id == FoodRules.Field && SeasonRules.CropGrowth(Season) <= 0 && FoodRules.FieldStage(b.Food, Changes.Now) != FoodRules.RipeStage) return WaitReasons.Winter;
        if (def.Inputs is { Count: > 0 } inputs)
        {
            var wanted = inputs.Where(i => !string.IsNullOrEmpty(i?.Item) && InputWanted(b, i.Item)).Select(i => i.Item).Distinct().ToList();
            if (wanted.Count > 0 && wanted.All(i => StoredCount(b, i) <= 0 && (Village?.Count(VillageRules.TeamOf(b), StorageKey(i).Key) ?? 0) <= 0))
                return ForestryRules.IsSapling(wanted[0]) ? WaitReasons.Saplings : OrderReasons.InputMissing(wanted.Take(3));
        }
        string tool = def.Id == FoodRules.Field ? ToolMakingRules.Rake : def.Id == ForestryRules.WoodcutterHut ? "axe" : null;
        return tool != null && hired.All(u => LacksTool(u, tool)) ? OrderReasons.ToolMissing(tool) : null;
    }

    static string ProductOf(Building b, BuildingDef def) => def.Id == VillageRules.Well ? VillageRules.Water
        : def.Id == ForestryRules.WoodcutterHut ? "item.wood"
        : SmeltRules.Of(def.Id)?.Output;
}
