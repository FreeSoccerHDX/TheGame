using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Rules of handcrafting (roadmap stage 18): recipes from data/recipes.json, one queue per player.
// Station recipes are not made in this queue any more (0.10): a recipe with a Station is ordered at
// the station building itself (StationCraftCommand, GameAuthority.StationCrafting.cs); a
// CraftCommand for one is refused with a hint to use the station.
public sealed partial class GameAuthority
{
    /// <summary>Distance (metres, player to footprint centre) within which a station or storage can be used: StationRules.Range + ReachSlack.</summary>
    public const double StationRange = StationRules.Range + ReachSlack;

    public const string TextCraftQueueFull = "Warteschlange voll";
    public const string TextCraftMissing = "Zutaten fehlen";

    /// <summary>"Zutaten fehlen für „Steinaxt“: 2 Stein".</summary>
    public static string CraftMissingText(RecipeDef recipe, string missing) =>
        string.IsNullOrEmpty(missing)
            ? $"{TextCraftMissing} für „{recipe.DisplayName}“"
            : $"{TextCraftMissing} für „{recipe.DisplayName}“: {missing}";

    /// <summary>"„Steinaxt“ abgebrochen – Zutaten fehlen".</summary>
    public static string CraftCancelledText(RecipeDef recipe) => $"„{recipe?.DisplayName}“ abgebrochen – {TextCraftMissing}";

    /// <summary>A player entered (p.Crafting is set). A queue handed in starts empty: queues are not saved.</summary>
    void PlayerAddedCrafting(int netId, Player p) => p.Crafting.Clear();

    /// <summary>A player left (called before the entry is removed): the queue is dropped (nothing was taken yet).</summary>
    void PlayerRemovedCrafting(int netId, Player p)
    {
        p.Crafting.Clear();
        ReturnHeld(netId, p, sync: false); // 0.36: the running unit's ingredients go back (the inventory is saved after this)
    }

    /// <summary>CraftCommand / CancelCraftCommand; true if the command was one of them.</summary>
    bool HandleCrafting(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case CraftCommand c:
                QueueCraft(netId, p, c);
                return true;
            case CancelCraftCommand c:
                CancelCraft(netId, p, c.Index);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Advances every player's crafting queue (see <see cref="Tick"/>): at most one finished unit per player and tick.</summary>
    void TickCrafting(double dt)
    {
        if (_players.Count == 0) return;
        foreach (var (netId, p) in new List<KeyValuePair<int, Player>>(_players))
        {
            if (_players.ContainsKey(netId)) AdvanceCrafting(netId, p);
        }
    }

    void QueueCraft(int netId, Player p, CraftCommand c)
    {
        var recipe = RecipeDatabase.Get(c.RecipeId);
        if (recipe == null || c.Count <= 0) return;
        if (RecipeLocked(TeamOf(netId), recipe.Id) is { } locked) // 0.12: tech "unlocks"
        {
            Sink?.Send(netId, new NoticeEvent(locked, true));
            return;
        }
        if (recipe.NeedsStation)
        {
            bool craftStation = BuildingDatabase.All.Any(d => d.Station == recipe.Station && StationCraftRules.IsCraftStation(d));
            Sink?.Send(netId, new NoticeEvent(craftStation ? UseStationText(recipe) : StationRules.NeedText(recipe.Station), true));
            return;
        }
        if (!recipe.Handcraft) return;
        int count = Math.Min(c.Count, RecipeRules.MaxUnitsPerJob);
        var queue = p.Crafting;

        // Ingredients for at least one unit, after what the jobs already queued will use.
        var free = RecipeRules.FreeAfterQueue(p.Inventory, queue.Jobs, firstHeld: p.Inventory.CraftHeld.Count > 0); // 0.36: the running unit's ingredients are already out
        if (RecipeRules.MaxUnits(recipe, free) < 1)
        {
            Sink?.Send(netId, new NoticeEvent(CraftMissingText(recipe, RecipeRules.MissingText(recipe, free)), true));
            return;
        }

        // Same recipe as the last job: add to it (keeps the queue short when clicking repeatedly).
        var last = queue.Count > 0 ? queue.Jobs[queue.Count - 1] : null;
        if (last != null && last.RecipeId == recipe.Id && last.Count < RecipeRules.MaxUnitsPerJob)
        {
            queue.Set(queue.Count - 1, last with { Count = Math.Min(RecipeRules.MaxUnitsPerJob, last.Count + count) });
        }
        else if (queue.Count >= RecipeRules.MaxJobs)
        {
            Sink?.Send(netId, new NoticeEvent($"{TextCraftQueueFull} (höchstens {RecipeRules.MaxJobs} Aufträge)", true));
            return;
        }
        else
        {
            double started = queue.Count == 0 ? Changes.Now : 0;
            queue.Add(new CraftJob(recipe.Id, count, started, recipe.CraftSeconds));
            if (queue.Count == 1) HoldFirst(netId, p); // 0.36: the ingredients leave the inventory when the unit starts
        }
        SendQueue(netId, p);
    }

    void CancelCraft(int netId, Player p, int index)
    {
        var queue = p.Crafting;
        if (index == -1)
        {
            if (queue.Count == 0) return;
            queue.Clear();
            ReturnHeld(netId, p); // 0.36: cancelled = ingredients back
        }
        else
        {
            if (!queue.RemoveAt(index)) return;
            if (index == 0)
            {
                ReturnHeld(netId, p); // 0.36
                StartFirst(p);
                HoldFirst(netId, p);
            }
        }
        SendQueue(netId, p);
    }

    /// <summary>Finishes the running unit if it is due: takes the ingredients, gives the results, starts the next unit.</summary>
    void AdvanceCrafting(int netId, Player p)
    {
        var queue = p.Crafting;
        var job = queue.Current;
        if (job == null) return;
        double now = Changes.Now;
        var recipe = RecipeDatabase.Get(job.RecipeId);
        if (recipe == null)
        {
            // Recipe vanished (data reloaded): drop the job.
            queue.RemoveAt(0);
            ReturnHeld(netId, p); // 0.36
            StartFirst(p);
            HoldFirst(netId, p);
            SendQueue(netId, p);
            return;
        }
        if (now < job.StartedAt - 1.0)
        {
            // The clock went backwards (e.g. a world was reloaded): restart the unit.
            queue.Set(0, job with { StartedAt = now });
            SendQueue(netId, p);
            return;
        }
        if (now - job.StartedAt < job.Duration) return;

        if (p.Inventory.CraftHeld.Count > 0) p.Inventory.CraftHeld.Clear(); // 0.36: taken when the unit started
        else if (!RecipeRules.TakeIngredients(recipe, p.Inventory))
        {
            queue.RemoveAt(0);
            StartFirst(p);
            HoldFirst(netId, p);
            Sink?.Send(netId, new NoticeEvent(CraftCancelledText(recipe), true));
            SendQueue(netId, p);
            return;
        }

        var gained = new List<ItemStack>();
        var overflow = new List<ItemStack>();
        foreach (var o in recipe.Outputs)
        {
            int rest = p.Inventory.Add(o.Item, o.Count);
            if (o.Count - rest > 0) gained.Add(new ItemStack(o.Item, o.Count - rest));
            if (rest > 0) overflow.Add(new ItemStack(o.Item, rest));
        }
        SyncInventory(netId, p);
        foreach (var g in gained) Sink?.Send(netId, new ItemsGainedEvent(g.Item, g.Count, null));
        Events?.Publish(new ItemsCrafted(netId, recipe.Id, recipe.MainOutput, OutputCount(recipe)));
        if (overflow.Count > 0)
        {
            var pile = Piles.Drop(p.X, p.Z, overflow);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            Sink?.Send(netId, new NoticeEvent(TextInventoryFullDropped, true));
        }

        if (job.Count > 1) queue.Set(0, job with { Count = job.Count - 1, StartedAt = now });
        else
        {
            queue.RemoveAt(0);
            StartFirst(p);
        }
        HoldFirst(netId, p); // 0.36: the next unit takes its ingredients now
        SendQueue(netId, p);
    }

    /// <summary>
    /// 0.36: the first job's unit takes its ingredients out of the inventory (Inventory.CraftHeld) when it starts; jobs
    /// whose ingredients are gone meanwhile are dropped with a notice. Nothing happens while a unit already holds some.
    /// </summary>
    void HoldFirst(int netId, Player p)
    {
        var queue = p.Crafting;
        bool synced = false;
        while (queue.Current is { } first && p.Inventory.CraftHeld.Count == 0)
        {
            var recipe = RecipeDatabase.Get(first.RecipeId);
            if (recipe != null && RecipeRules.TakeIngredients(recipe, p.Inventory))
            {
                foreach (var i in recipe.Inputs) p.Inventory.CraftHeld.Add(new ItemStack(i.Item, i.Count));
                synced = true;
                break;
            }
            queue.RemoveAt(0);
            StartFirst(p);
            if (recipe != null) Sink?.Send(netId, new NoticeEvent(CraftCancelledText(recipe), true));
        }
        if (synced) SyncInventory(netId, p);
    }

    /// <summary>0.36: the held ingredients of the running unit go back into the inventory (the rest to the ground).</summary>
    void ReturnHeld(int netId, Player p, bool sync = true)
    {
        var held = p.Inventory.CraftHeld;
        if (held.Count == 0) return;
        var overflow = new List<ItemStack>();
        foreach (var s in held)
        {
            int rest = p.Inventory.Add(s.Item, s.Count);
            if (rest > 0) overflow.Add(new ItemStack(s.Item, rest));
        }
        held.Clear();
        if (overflow.Count > 0 && Piles.Drop(p.X, p.Z, overflow) is { } pile) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        if (sync) SyncInventory(netId, p);
    }

    /// <summary>The (new) first job starts its unit now.</summary>
    void StartFirst(Player p)
    {
        var first = p.Crafting.Current;
        if (first != null) p.Crafting.Set(0, first with { StartedAt = Changes.Now });
    }

    void SendQueue(int netId, Player p) => Sink?.Send(netId, new CraftQueueEvent(p.Crafting.ToList()));
}
