using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// Automated checks of handcrafting (roadmap stage 18): single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after GatherTest with the gathered items in the
    /// inventory: opens the crafting window next to the inventory, crafts one recipe through the
    /// window (progress screenshot), checks the inventory, cancels a job, checks the refusal
    /// without ingredients and the layout at 1280×720. Prints "[auto] craft …" lines.
    /// </summary>
    async Task TourCrafting(string dir)
    {
        var win = _hud.Crafting;
        var inv = _session.Inventory;
        var queue = _session.Crafting;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            GD.Print($"[auto] craft: {RecipeDatabase.All.Count} recipes, handcraft ×{RecipeDatabase.HandcraftMultiplier:0.0}, inventory {InventoryText(inv.ToData())}");

            // A craftable recipe: a tool if possible (shows the rebuild of lost tools), else the first one.
            var recipe = PickCraftable(inv, "recipe.stone_axe", "recipe.stone_pickaxe", "recipe.planks", "recipe.sticks");
            if (recipe == null)
            {
                inv.Add("item.wood", 3); // the gathering step found no tree: give the tour something to work with
                recipe = PickCraftable(inv, "recipe.planks");
                GD.Print($"[auto] craft: nothing craftable after gathering, added 3 wood");
            }
            if (recipe == null)
            {
                GD.Print("[auto] craft window: no craftable recipe ok=False");
                return;
            }

            _hud.Inventory.Open(inv);
            win.Open();
            win.SelectRecipe(recipe.Id);
            await Wait(0.35);
            await Shot(dir, "21e_herstellen");
            GD.Print($"[auto] craft window: open {win.IsOpen}, inventory open {_hud.Inventory.IsOpen}, panels overlap {win.PanelRect.Intersects(_hud.Inventory.PanelRect)}, selected {recipe.Id}, max {win.MaxFree}, craft enabled {win.CraftEnabled} ok={win.IsOpen && _hud.Inventory.IsOpen && !win.PanelRect.Intersects(_hud.Inventory.PanelRect) && win.MaxFree > 0 && win.CraftEnabled}");

            // 1) Craft through the window.
            var before = ItemCounts(inv);
            int crafted0 = win.CraftedUnits;
            int units = Math.Min(2, RecipeRules.MaxUnits(recipe, inv));
            if (recipe.HandcraftSeconds > 4) units = 1;
            win.SetAmount(units);
            win.PressCraft();
            await Frames(2);
            bool queued = queue.Count == 1 && queue.Current.RecipeId == recipe.Id && queue.Current.Count == units;
            var held = ItemCounts(inv);
            bool reserved = recipe.Inputs.All(i => before.GetValueOrDefault(i.Item) - held.GetValueOrDefault(i.Item) == i.Count); // 0.36: the running unit's ingredients are taken when it starts
            GD.Print($"[auto] craft queued: {queued} ({units} × {recipe.DisplayName}, {recipe.HandcraftSeconds:0.0} s each), ingredients of the running unit taken {reserved} ok={queued && reserved}");
            await Wait(recipe.HandcraftSeconds * 0.55);
            double progress = win.RunningProgress;
            await Shot(dir, "21f_herstellen_fortschritt");
            GD.Print($"[auto] craft progress: bar {progress:0.00} visible {progress > 0.2 && progress < 1.0}, queue rows {win.QueueRowCount} ok={progress > 0.2 && progress < 1.0 && win.QueueRowCount >= 1}");
            ulong start = SimMsec();
            await WaitUntil(() => queue.Count == 0, recipe.HandcraftSeconds * units + 5);
            await Frames(2);
            var after = ItemCounts(inv);
            bool inputsTaken = recipe.Inputs.All(i => before.GetValueOrDefault(i.Item) - after.GetValueOrDefault(i.Item) == i.Count * units);
            bool outputsGiven = recipe.Outputs.All(o => after.GetValueOrDefault(o.Item) - before.GetValueOrDefault(o.Item) == o.Count * units);
            GD.Print($"[auto] craft done: {queue.Count == 0 && inputsTaken && outputsGiven} recipe={recipe.Id} units={units} inputs taken {inputsTaken}, outputs given {outputsGiven}, sound/units {win.CraftedUnits - crafted0}, waited {(SimMsec() - start) / 1000.0:0.0} s, gained {Gained(before, after)} ok={queue.Count == 0 && inputsTaken && outputsGiven && win.CraftedUnits - crafted0 == units}");
            await Shot(dir, "21g_hergestellt");

            // 2) Cancel: queue something, cancel the running job, nothing is taken.
            if (RecipeDatabase.Get("recipe.planks") is { } planks && RecipeRules.MaxUnits(planks, inv) == 0) inv.Add("item.wood", 3); // 0.49: the ingredients are given, no skipping
            var cancelRecipe = PickCraftable(inv, "recipe.planks", "recipe.sticks", recipe.Id);
            if (cancelRecipe != null)
            {
                before = ItemCounts(inv);
                win.SelectRecipe(cancelRecipe.Id);
                win.SetAmount(1);
                win.PressCraft();
                await Wait(Math.Min(0.6, cancelRecipe.HandcraftSeconds * 0.3));
                bool wasQueued = queue.Count == 1;
                win.PressCancel(0);
                await Frames(2);
                await Wait(cancelRecipe.HandcraftSeconds * 0.8);
                GD.Print($"[auto] craft cancel: {wasQueued && queue.Count == 0 && SameCounts(before, ItemCounts(inv))} (queued {wasQueued}, queue empty {queue.Count == 0}, inventory unchanged {SameCounts(before, ItemCounts(inv))}) ok={wasQueued && queue.Count == 0 && SameCounts(before, ItemCounts(inv))}");
            }
            else GD.Print($"[auto] craft cancel: nothing craftable, inventory {InventoryText(inv.ToData())} ok=False");

            // 3) Missing ingredients: the window refuses, and a command sent anyway is refused by the rules.
            var missing = RecipeDatabase.All.FirstOrDefault(r => r.Handcraft && !r.NeedsStation && RecipeRules.MaxUnits(r, inv) == 0);
            var parked = new List<(string Item, int Count)>();
            if (missing == null && RecipeDatabase.All.FirstOrDefault(r => r.Handcraft && !r.NeedsStation && r.Inputs.Count > 0) is { } full)
            {
                // 0.49: a full bag: the ingredients of one recipe are put aside for this check instead of skipping it.
                foreach (var i in full.Inputs)
                    if (inv.Count(i.Item) is > 0 and var n) parked.Add((i.Item, inv.Remove(i.Item, n)));
                if (RecipeRules.MaxUnits(full, inv) == 0) missing = full;
            }
            if (missing != null)
            {
                win.SelectRecipe(missing.Id);
                bool disabled = !win.CraftEnabled;
                string reason = win.ReasonText;
                notices.Clear();
                _session.Actions.Send(new CraftCommand(missing.Id, 1));
                await Frames(2);
                bool refused = queue.Count == 0 && notices.Any(t => t.StartsWith(GameAuthority.TextCraftMissing));
                await Wait(0.3);
                await Shot(dir, "21h_zutaten_fehlen");
                GD.Print($"[auto] craft missing: {disabled && refused} ({missing.Id}: button disabled {disabled}, reason '{reason}', rules refused {refused}, notice '{notices.FirstOrDefault()}') ok={disabled && refused}");
            }
            else GD.Print("[auto] craft missing: no recipe with missing ingredients ok=False");
            foreach (var (item, n) in parked) inv.Add(item, n);

            // 4) Both windows at 1280×720.
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var cr = win.PanelRect;
            var ir = _hud.Inventory.PanelRect;
            bool fits = cr.Position.X >= 0 && cr.Position.Y >= 0 && cr.End.Y <= screen.Y && cr.End.X <= ir.Position.X && !cr.Intersects(ir);
            await Shot(dir, "21i_herstellen_720p");
            GD.Print($"[auto] craft 720p: {fits} (screen {screen.X:0}×{screen.Y:0}, crafting {cr.Position.X:0},{cr.Position.Y:0} {cr.Size.X:0}×{cr.Size.Y:0}, inventory from x {ir.Position.X:0}) ok={fits}");
            window.Size = oldSize;
            await Wait(0.4);
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            win.Close();
            CloseWindows49();
            GD.Print($"[auto] craft window closed: {!win.IsOpen} ok={!win.IsOpen}");
        }
    }

    /// <summary>
    /// Multiplayer test step (tools/mp_test.ps1) of a client: of the dedicated server (role "a")
    /// and of a host (role "walk"). Gathers first if nothing is craftable, sends the CraftCommand
    /// as the window does and waits for the server's inventory sync with the result.
    /// </summary>
    async Task MpCrafting()
    {
        var inv = _session.Inventory;
        string[] prefer = { "recipe.planks", "recipe.sticks", "recipe.stone_axe", "recipe.stone_pickaxe" };
        var recipe = PickCraftable(inv, prefer);
        if (recipe == null)
        {
            await MpGather();
            if (!InGame) return;
            recipe = PickCraftable(inv, prefer);
        }
        if (recipe == null)
        {
            GD.Print($"[mp] craft done: recipe=none ok=False took=0 inv={InventoryText(inv.ToData())}");
            return;
        }

        var before = ItemCounts(inv);
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        ulong start = SimMsec();
        try
        {
            _hud.Crafting.Open();
            _hud.Crafting.SelectRecipe(recipe.Id);
            _hud.Crafting.SetAmount(1);
            _hud.Crafting.PressCraft();
            bool queued = await WaitFor(() => !InGame || _session.Crafting.Count > 0, 5);
            GD.Print($"[mp] craft queued: recipe={recipe.Id} queued={queued && _session.Crafting.Count > 0}");
            bool done = await WaitFor(() => !InGame || Produced(recipe, before, ItemCounts(inv)), recipe.HandcraftSeconds + 15);
            if (!InGame) return;
            await WaitFor(() => _session.Crafting.Count == 0, 2);
            var after = ItemCounts(inv);
            bool inputsTaken = recipe.Inputs.All(i => before.GetValueOrDefault(i.Item) - after.GetValueOrDefault(i.Item) == i.Count);
            bool ok = done && Produced(recipe, before, after) && inputsTaken && _session.Crafting.Count == 0;
            double took = (SimMsec() - start) / 1000.0;
            if (notices.Count > 0) GD.Print($"[mp] craft notices: {string.Join(" | ", notices)}");
            GD.Print(Inv($"[mp] craft done: recipe={recipe.Id} ok={ok} took={took:0.0} inv={InventoryText(_session.Inventory.ToData())}"));
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _hud.Crafting.Close();
        }
    }

    /// <summary>First recipe of the list (in this order, then any other) the inventory has the ingredients for.</summary>
    static RecipeDef PickCraftable(Inventory inv, params string[] prefer)
    {
        foreach (var id in prefer)
        {
            var r = RecipeDatabase.Get(id);
            if (r != null && r.Handcraft && RecipeRules.MaxUnits(r, inv) >= 1) return r;
        }
        return RecipeDatabase.All.FirstOrDefault(r => r.Handcraft && RecipeRules.MaxUnits(r, inv) >= 1);
    }

    /// <summary>The outputs of one unit arrived (inventory counts went up by at least the recipe's amounts).</summary>
    static bool Produced(RecipeDef recipe, Dictionary<string, int> before, Dictionary<string, int> now) =>
        recipe.Outputs.All(o => now.GetValueOrDefault(o.Item) - before.GetValueOrDefault(o.Item) >= o.Count);

    static bool SameCounts(Dictionary<string, int> a, Dictionary<string, int> b) =>
        a.Count == b.Count && a.All(kv => b.GetValueOrDefault(kv.Key) == kv.Value);
}
