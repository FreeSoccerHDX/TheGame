using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 RemoveBuildingsCommand: a whole wall or path at once (demolish tool: Ctrl+click, Ctrl+frame) or "Rückgängig" for the
// sites placed last, Cancel for the tear-downs started last. Same rules per building as RemoveBuildingCommand (clan right, reach, sites at once with their full
// price, finished ones over time), but one notice and one update of the store. Undo only takes sites back nobody has
// worked on yet; everybody may take back what he placed himself.
public sealed partial class GameAuthority
{
    /// <summary>While a batch runs: what goes to the backpack (told once at the end), and that marks changed.</summary>
    List<ItemStack> _batchGains;
    bool _batchMarks;

    /// <summary>A batch was handled: net id, undo, sites gone, tear-downs started (tests, logs).</summary>
    public event System.Action<int, bool, int, int> ManyRemoved;

    void RemoveBuildings(int netId, Player p, RemoveBuildingsCommand c)
    {
        int removed = 0, started = 0, finished = 0, stopped = 0, begun = 0, far = 0, denied = 0, team = TeamOf(netId);
        string me = OwnerIdOf(netId);
        _heldStock = new HashSet<string>();
        _heldTeam = team;
        _batchGains = new List<ItemStack>();
        _batchMarks = false;
        Building told = null; // 0.49: the one building the chat line names
        try
        {
            foreach (long id in (c.Ids ?? new List<long>()).Distinct().Take(DemolishManyRules.Max))
            {
                var b = Buildings.Get(id);
                if (b == null)
                {
                    Sink?.Send(netId, new BuildingRemovedEvent(id, 0)); // the sender's mirror is out of date
                    continue;
                }
                bool mine = b.Owner == me && (c.Undo || b.Construction is <= 0f); // an own site nobody worked on may always go
                if (!CanControl(netId, VillageRules.TeamOf(b), mine ? ClanRight.Use : ClanRight.Manage))
                {
                    denied++;
                    continue;
                }
                var def = BuildingDatabase.Get(b.Def);
                var f = b.GetFootprint(def);
                if (c.Cancel)
                {
                    if (b.Construction != null || b.Demolish == null) continue;
                    CancelDemolish(0, b); // no notice per piece
                    stopped++;
                    continue;
                }
                if (c.Undo)
                {
                    if (b.Construction is not <= 0f) begun++;
                    else
                    {
                        FinishRemoval(netId, p, b, def, f);
                        removed++;
                    }
                    continue;
                }
                if (!SiteInReach(netId, p, f))
                {
                    far++;
                    continue;
                }
                if (b.Construction == null && (c.Timed ?? TimedDemolish))
                {
                    if (b.Demolish != null) continue;
                    StartDemolish(0, b); // no notice per piece
                    told ??= b;
                    started++;
                    continue;
                }
                if (b.Construction == null)
                {
                    finished++;
                    told ??= b;
                }
                FinishRemoval(netId, p, b, def, f);
                removed++;
            }
        }
        finally
        {
            var gains = _batchGains;
            _batchGains = null;
            ReleaseStock();
            if (gains.Count > 0)
            {
                SyncInventory(netId, p);
                foreach (var g in gains.GroupBy(g => g.Item)) Sink?.Send(netId, new ItemsGainedEvent(g.Key, g.Sum(x => x.Count), null));
            }
            if (_batchMarks) MarksUpdated(team, $"#{netId} removed sites, their marks are gone");
        }
        if (!c.Undo) TellTearDown(netId, team, c.Cancel ? null : started + finished == 1 ? told : null, c.Cancel ? stopped : started + finished, c.Cancel);
        string text = denied > 0 && removed + started + stopped == 0 ? HomeClanRules.IsGuest(Teams, HeroKey(netId), team) ? HomeClanRules.TextGuest : DemolishManyRules.TextNotYours
            : c.Cancel ? DemolishManyRules.CancelText(stopped)
            : c.Undo ? DemolishManyRules.UndoText(removed, begun) : DemolishManyRules.RemoveText(removed, started, far);
        if (text != null) Sink?.Send(netId, new NoticeEvent(text, removed + started + stopped == 0));
        ManyRemoved?.Invoke(netId, c.Undo, removed, started);
    }
}
