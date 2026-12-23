using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.15 (agent A): a part of the building window (StorageWindow) that other features add (B: upgrades, C: a food
/// slot …). Register a factory once (<see cref="BuildingWindowSections.Register"/>); every StorageWindow creates
/// one instance and calls <see cref="ShowFor"/> on each refresh (about four times a second while open, and when
/// the building changes). Hide yourself (Visible = false) for buildings you do not handle.
/// </summary>
public interface IBuildingWindowSection
{
    void ShowFor(Building building, BuildingDef def, WorldSession session);
}

/// <summary>0.15: the registry of extra building window parts (<see cref="IBuildingWindowSection"/>).</summary>
public static class BuildingWindowSections
{
    static readonly List<Func<Control>> _factories = new();

    /// <summary>Factories in registration order (each must return a Control that implements IBuildingWindowSection).</summary>
    public static IReadOnlyList<Func<Control>> Factories => _factories;

    /// <summary>Adds a part to every building window created afterwards (register at start-up, e.g. in a static constructor or Main._Ready).</summary>
    public static void Register(Func<Control> factory)
    {
        if (factory != null && !_factories.Contains(factory)) _factories.Add(factory);
    }
}

/// <summary>
/// 0.15 (agent A): the village part of the building window (StorageWindow) of a work building (mill, mine,
/// field, fisher, hunter, gatherer, forester, well, pasture, coop): "Dorfgebäude · Arbeiter betreiben es",
/// the status, the workers (employed / slots, inside), for a recipe building (the mill) the input and output
/// slots with the progress of the current batch, the description and "Mitarbeiten" – the hero's work there
/// (0.13 HeroWorkCommand; a click on the building opens this window instead of starting it). Hidden for
/// other buildings. Main hooks <see cref="WorkToggled"/>.
/// 0.31 (agent U): the storage shows once, as input → product entries with "count / most" (BuildingStock); the
/// StorageWindow hides its slot grid for these buildings. A click takes a stack, a right click half of one.
/// The sawmill and the steam engine get this part too (no "Mitarbeiten" there), the sawmill with its batch bar.
/// </summary>
public partial class WorkplaceSection : PanelContainer
{
    const float RecipeSlot = 58;

    readonly StorageWindow _window;
    readonly Label _role, _status, _workers, _detail, _recipeText, _flowHint;
    readonly HBoxContainer _recipe, _inputs, _outputs;
    readonly Control _mid;
    readonly ProgressBar _bar;
    readonly Button _work;
    readonly List<FlowCell> _cells = new();
    WorldSession _session;
    BuildingDef _def;
    long _buildingId;
    double _update;
    // Batch bar: the progress last received, when it arrived and the value shown (extrapolated while grinding).
    double _baseProgress = -1, _shown;
    ulong _baseAt;

    /// <summary>"Mitarbeiten" (true) / "Mitarbeit beenden" (false) was pressed for the building (Main starts or stops the hero's work).</summary>
    public event Action<long, bool> WorkToggled;

    /// <summary>The local hero's work building (0 = none); set by Main.</summary>
    public Func<long> HeroWorkId { get; set; }

    public WorkplaceSection(StorageWindow window)
    {
        _window = window;
        Name = "Workplace";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(6);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _role = CraftingStyle.Text("", 13, UiTheme.AccentHover, bold: true);
        col.AddChild(_role);
        _status = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_status);
        _workers = CraftingStyle.Text("", 14, UiTheme.Text);
        _workers.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _workers.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_workers);

        // 0.31: [inputs] → bar → [products], each with "count / most" below (the only storage display).
        _recipe = CraftingStyle.Quiet(UiTheme.HBox(8));
        _recipe.Name = "Recipe";
        col.AddChild(_recipe);
        _inputs = CraftingStyle.Quiet(UiTheme.HBox(6));
        _inputs.Name = "Inputs";
        _recipe.AddChild(_inputs);
        var mid = CraftingStyle.Quiet(UiTheme.VBox(4));
        mid.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        mid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mid.CustomMinimumSize = new Vector2(70, 0);
        _mid = mid;
        _recipe.AddChild(mid);
        var arrow = CraftingStyle.Text("→", 20, UiTheme.TextDim, bold: true);
        arrow.HorizontalAlignment = HorizontalAlignment.Center;
        mid.AddChild(arrow);
        _bar = UiTheme.WorkBar(70, 10);
        _bar.Name = "Progress";
        mid.AddChild(_bar);
        _outputs = CraftingStyle.Quiet(UiTheme.HBox(6));
        _outputs.Name = "Outputs";
        _recipe.AddChild(_outputs);
        _recipeText = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _recipeText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _recipeText.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_recipeText);
        _flowHint = CraftingStyle.Text("Klick: Stapel nehmen · Rechtsklick: Hälfte", 12, UiTheme.TextDim);
        _flowHint.Name = "FlowHint";
        col.AddChild(_flowHint);

        _detail = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_detail);
        _work = CraftingStyle.SmallButton("Mitarbeiten", 0, 34, 15);
        _work.Name = "Work";
        _work.Pressed += WorkPressed;
        col.AddChild(_work);
    }

    // ---------------------------------------------------------------- tests

    public string RoleText => _role.Text;
    /// <summary>0.34: the "Klick: Stapel nehmen" line is shown (only the player's own storage shows it now).</summary>
    public bool FlowHintShown => Visible && _flowHint.Visible;
    public string StatusText => _status.Text;
    /// <summary>0.49: the status line says that the output is full (the transport part below shows only the advice and the button).</summary>
    public bool SaysOutputFull => Visible && _status.Text.StartsWith("Ausgang voll");
    public string WorkersText => _workers.Text;
    /// <summary>0.34: the "Mitarbeiten" button is shown (only at the field).</summary>
    public bool WorkButtonShown => _work.Visible;
    /// <summary>The input → product display is shown (0.31: every production building with a storage).</summary>
    public bool RecipeShown => Visible && _recipe.Visible;
    /// <summary>The batch bar (0..1, -1 hidden).</summary>
    public double BarValue => RecipeShown && _mid.Visible && _bar.Visible ? _bar.Value : -1;
    /// <summary>0.31: "count / most" lines of the shown entries ("item=63 / 90", tests).</summary>
    public IEnumerable<string> FlowLines() { foreach (var c in _cells) if (c.Visible) yield return $"{c.Item}={c.Amount.Text}"; }
    /// <summary>0.31: the screen rectangle of an entry's slot (tests click it).</summary>
    public Rect2 FlowSlotRect(string item) => _cells.Find(c => c.Visible && c.Item == item)?.Slot.GetGlobalRect() ?? new Rect2();
    public Rect2 WorkRect => _work.GetGlobalRect();

    FlowCell FirstCell(bool input) => _cells.Find(c => c.Visible && c.Input == input);

    /// <summary>Presses "Mitarbeiten" / "Mitarbeit beenden" as a click does (tests).</summary>
    public bool PressWork()
    {
        if (!Visible || !_work.Visible || _work.Disabled) return false;
        WorkPressed();
        return true;
    }

    /// <summary>0.31: the window shows this part for the building (and then no slot grid when it shows the storage as flow).</summary>
    public static bool HandlesBuilding(BuildingDef def) => BuildingRoleRules.IsWorkBuilding(def) || BuildingStock.ShowsAsFlow(def)
        || def?.Id == ForestryRules.WoodcutterHut; // places for workers, but no storage

    // ---------------------------------------------------------------- content

    /// <summary>Shows the village part of a work building (hidden for other buildings).</summary>
    public void Show(Building b, WorldSession session)
    {
        _session = session;
        var def = BuildingDatabase.Get(b?.Def);
        Visible = b != null && b.Construction == null && HandlesBuilding(def);
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        if (_buildingId != b.Id)
        {
            _baseProgress = -1;
            _shown = 0; // 0.34: the guard below must not hold another building's value
        }
        _buildingId = b.Id;
        _def = def;
        bool heroCan = BuildingRoleRules.IsWorkBuilding(def);
        double now = session?.Changes?.Now ?? 0;
        _role.Text = HeroWorkRules.HeroMayWork(def) ? $"{BuildingRoleRules.VillageHint} · du kannst mitarbeiten" : BuildingRoleRules.VillageHint; // 0.34: the hero works only on the field
        var (employed, inside) = Workers(b.Id);
        var carriers = Carriers(b.Id);
        _status.Text = DefenseRules.Wrecked(b) ? DefenseRules.TextWrecked : StatusOf(b, def, now, carriers); // 0.36: below 20 % it does not work
        int slots = UpgradeRules.WorkerSlots(b, def);
        string workers = slots > 0 ? $"Arbeiter: {employed} / {slots}" : "Keine Arbeiterplätze";
        if (inside > 0) workers += def.Id == FoodRules.Fisher ? $" · {inside} auf dem Wasser" : $" · {inside} drinnen"; // 0.40: the fisher in his boat
        bool heroHere = heroCan && HeroWorkId?.Invoke() == b.Id;
        if (heroHere) workers += " · du arbeitest mit";
        int bringing = 0;
        foreach (var n in carriers.Values) bringing += n;
        if (bringing > 0) workers += $" · {bringing} Träger unterwegs";
        if (ShopToolText(b) is { Length: > 0 } tools) workers += "\n" + tools; // 0.45
        _workers.Text = workers;

        // 0.31: the storage as input → product entries (no slot grid any more).
        bool flow = BuildingStock.ShowsAsFlow(def);
        var recipe = WorkRecipe.Of(b, def);
        _recipe.Visible = flow;
        _flowHint.Visible = false; // 0.34: the click hint is only in the player's own storage; the entries' tooltips say it
        if (flow) ShowFlow(b, def, recipe);
        _mid.Visible = flow && (recipe != null || _inputs.Visible); // a field shows only its produce, no arrow
        bool smith = WeaponRules.IsWorkshop(def.Id); // 0.39: and the Werkzeugmacher; 0.36: the Waffenschmiede shows its progress like the workbench
        _bar.Visible = recipe != null || smith;
        if (smith && flow)
        {
            _mid.Visible = true;
            var product = WeaponRules.Current(b);
            UpdateBar(b, product?.Seconds ?? 1, employed, product != null);
            if (product != null && b.Food?.Working == true) _status.Text = $"{WeaponRules.StatusText(b)} – {(int)(_shown * 100)} %";
        }
        _recipeText.Visible = flow && recipe != null;
        if (recipe != null && flow)
        {
            _recipeText.Text = Plural.Text(recipe.Batches(i => FoodStoredCount(b, i)), "Rezept: {1} · Material für {0} Durchgang", "Rezept: {1} · Material für {0} Durchgänge", recipe.Text);
            UpdateBar(b, recipe, def.Id == FoodRules.Mill ? inside + (heroHere ? 1 : 0) : employed);
        }
        _detail.Text = DetailOf(def);
        _detail.Visible = _detail.Text != "";
        _role.TooltipText = _status.TooltipText = def.Description ?? ""; // the long text stays a tooltip (the window must fit 720 p)
        _work.Visible = heroCan && !VillageRules.IsWell(def) && HeroWorkRules.HeroMayWork(def); // 0.31: at the well the hero drinks (right click), only workers draw water; 0.34: only the field
        _work.Text = heroHere ? "Mitarbeit beenden" : $"Mitarbeiten ({HeroWorkRules.ActivityText(def.Id)})";
        _work.TooltipText = heroHere ? "Du hörst auf, hier mitzuarbeiten." : "Dein Held arbeitet hier wie ein Arbeiter mit,\nsolange er in der Nähe bleibt.";
        _work.Disabled = _window?.OutOfReach == true && !heroHere; // 0.40: opened from afar
        if (_work.Disabled) _work.TooltipText = "Dein Held ist zu weit weg.";
    }

    /// <summary>0.31: one cell per stock entry; inputs left of the arrow, products right.</summary>
    void ShowFlow(Building b, BuildingDef def, WorkRecipe recipe)
    {
        var entries = BuildingStock.Of(b, def);
        while (_cells.Count < entries.Count)
        {
            var cell = new FlowCell(this, $"Flow{_cells.Count}", RecipeSlot);
            _cells.Add(cell);
        }
        for (int i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            if (i >= entries.Count)
            {
                cell.Visible = false;
                continue;
            }
            var e = entries[i];
            var parent = e.Input ? _inputs : _outputs;
            if (cell.GetParent() != parent)
            {
                cell.GetParent()?.RemoveChild(cell);
                parent.AddChild(cell);
            }
            parent.MoveChild(cell, -1);
            cell.Visible = true;
            cell.Show(e, BuildingStock.Tooltip(e, true));
        }
        _inputs.Visible = entries.Exists(e => e.Input);
    }

    void UpdateBar(Building b, WorkRecipe recipe, int rate) => UpdateBar(b, recipe.Seconds, rate, true);

    /// <summary>The batch bar from the building's progress seconds of a job of <paramref name="seconds"/> (0.36: also the smith).</summary>
    void UpdateBar(Building b, double seconds, int rate, bool active)
    {
        var s = b.Food;
        if (!active || seconds <= 0)
        {
            _shown = 0;
            _bar.Value = 0;
            _bar.TooltipText = "Wartet";
            return;
        }
        double Share(double p) => Math.Clamp(p / seconds, 0, 1);
        double progress = s?.Progress ?? 0;
        ulong t = Time.GetTicksMsec();
        if (Math.Abs(progress - _baseProgress) > 1e-6)
        {
            _baseProgress = progress;
            _baseAt = t;
            // 0.34: no reset of the shown value here: a sync that is a little behind the local estimate made the bar
            // jump back at every update (jitter); the guard below keeps it, a new batch still starts over.
        }
        double share = Share(progress);
        if (s?.Working == true && rate > 0) share = Math.Min(1, Share(progress + (t - _baseAt) / 1000.0 * rate)); // between the syncs
        if (share < _shown && share > 0.02 && _shown - share < 0.5) share = _shown; // never backwards within one batch
        _shown = share;
        _bar.Value = share;
        _bar.TooltipText = s?.Working == true ? $"Aktuelle Ladung: {(int)(share * 100)} %" : "Wartet";
    }

    static int FoodStoredCount(Building b, string item) => Net.GameAuthority.StoredCount(b, item);

    (int Employed, int Inside) Workers(long buildingId)
    {
        int employed = 0, inside = 0;
        if (_session?.Units == null) return (0, 0);
        foreach (var u in _session.Units.All)
        {
            if (u.Order != UnitOrder.Work || u.Target != buildingId) continue;
            employed++;
            if (u.Activity == UnitActivity.Inside && u.Home == 0) inside++; // 0.34: sleepers are at home
        }
        return (employed, inside);
    }

    /// <summary>0.31: carriers on the way with an input for the building (item → workers).</summary>
    Dictionary<string, int> Carriers(long buildingId)
    {
        var result = new Dictionary<string, int>();
        if (_session?.Units == null) return result;
        foreach (var u in _session.Units.All)
            if (u.Order == UnitOrder.Carry && u.Target == buildingId && u.Source == 0 && !string.IsNullOrEmpty(u.Want))
                result[u.Want] = result.GetValueOrDefault(u.Want) + 1;
        return result;
    }

    /// <summary>0.45: who of a workshop works with a hammer ("" = no such workshop, or the tools are not researched).</summary>
    string ShopToolText(Building b)
    {
        if (!ShopToolRules.UsesTool(b.Def) || _session?.Tech?.Of(VillageRules.TeamOf(b))?.Has(ShopToolRules.Tech) != true) return "";
        int employed = 0, with = 0;
        ItemDef best = null;
        foreach (var u in _session.Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Order != UnitOrder.Work || u.Target != b.Id) continue;
            employed++;
            if (ItemDatabase.Get(u.ToolIn(ShopToolRules.Slot)) is not { } tool) continue;
            with++;
            if (best == null || tool.ToolPower > best.ToolPower) best = tool;
        }
        return ShopToolRules.WindowText(with, employed, best);
    }

    string StatusOf(Building b, BuildingDef def, double now, Dictionary<string, int> carriers)
    {
        if (DrillRules.IsDrill(def)) return DrillStatus(b, def); // 0.46 (WorkplaceDrill46.cs)
        if (PowerNeedRules.Stopped(b, def)) return PowerNeedRules.Title(PowerNeedRules.Problem(b, def, int.MaxValue)); // 0.46: the cause stands in the power section
        if (MineRules.IsMine(def))
            return !def.Mine.Veins || _session?.Changes == null
                ? "Mine – Arbeiter hauen drinnen Stein, Träger holen ihn ab"
                : "Mine – Arbeiter hauen drinnen Stein, Träger holen ihn ab\n" + VeinRules.MineText(MineRules.Vein(def.Mine, _session.Changes.Seed, b, def)) // 0.34: iron or coal
                    + (DepositRules.LeftText(b.OreLeft) is { } left ? "\n" + left : ""); // 0.46
        if (def.Id == VillageRules.Well) return "Schöpft Wasser für das Dorf (direkt ins Wasserlager).\nDurst? Rechtsklick auf den Brunnen: dein Held trinkt hier."; // 0.31
        if (World.FisherView.Current?.StatusText(b) is { } fishing) return fishing; // 0.40: boats and fishing ground
        if (def.Id == ToolMakingRules.Toolmaker) return ToolmakerStatus(b); // 0.39
        if (def.Id == WeaponRules.Smith) return SmithStatus(b); // 0.34
        if (SmeltRules.Is(def.Id)) return SmeltStatus(b, carriers); // 0.39
        if (Net.PowerRules.IsBoiler(def.Id)) return SteamStatus(b, carriers); // 0.40
        if (b.Food?.Working != true && TransportRules.FullOutput(b, def) is { } full)
            return carriers.TryGetValue(full, out int away) && away > 0 ? $"Ausgang voll – {away} Träger unterwegs" : TransportRules.TextOutputFull;
        if (def.Id == ForestryRules.WoodcutterHut) return WaitingAt(b) ?? "Fällt Bäume im Arbeitsbereich, das Holz kommt ins Dorflager";
        if (def.Id == FoodRules.Forester && WaitingAt(b) is { } why) return $"{why}\n{FoodRules.StatusText(b, now)}";
        var recipe = WorkRecipe.Of(def.Id);
        if (recipe != null && b.Food?.Working == true)
            return def.Id == FoodRules.Mill ? "Mahlt Getreide und backt Brot" : SawmillRules.StatusText(b);
        // 0.31: what the building waits for, and that carriers fetch it from the stockpile ("holt Holz aus dem Lager").
        bool needsInput = recipe != null; // others (pasture, forester) work without
        foreach (var input in needsInput ? BuildingStock.Inputs(def) : new List<string>())
        {
            int need = recipe != null && recipe.Input == input ? recipe.InputCount : 1;
            if (FoodStoredCount(b, input) >= need) continue;
            string name = ItemDatabase.NameOf(input);
            if (carriers.TryGetValue(input, out int n) && n > 0) return $"Träger holen {name} aus dem Dorflager ({n} unterwegs)";
            int stock = _session?.Village?.Count(VillageRules.TeamOf(b), input) ?? 0;
            return stock > 0 ? $"Wartet auf {name} – Träger holen es aus dem Dorflager" : $"Wartet auf {name} – im Dorflager ist keins";
        }
        if (def.Id == FoodRules.Mill) return "Wartet auf den Müller";
        if (def.Id == SawmillRules.Sawmill) return "Wartet auf einen Säger";
        string text = def.Id == FoodRules.Hunter ? HuntingRules.StatusText(b, _session?.Buildings?.All, now) : FoodRules.StatusText(b, now); // 0.49: game shared between huts
        return string.IsNullOrEmpty(text) ? HeroWorkRules.ActivityText(def.Id) : text;
    }

    /// <summary>The reason when every worker employed here waits (null = somebody works, or nobody is employed).</summary>
    string WaitingAt(Building b)
    {
        string why = null;
        foreach (var u in _session?.Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Order != UnitOrder.Work || u.Target != b.Id) continue;
            if (string.IsNullOrEmpty(u.WaitReason)) return null;
            why ??= u.WaitReason;
        }
        return why;
    }

    /// <summary>0.34: what the Waffenschmiede does or waits for.</summary>
    string SmithStatus(Building b)
    {
        if (b.Food?.Working == true) return WeaponRules.StatusText(b);
        int team = VillageRules.TeamOf(b);
        int stock(string item) => _session?.Village?.Count(team, item) ?? 0;
        var made = WeaponRules.Products.Where(p => WeaponRules.Unlocked(p, _session?.Tech?.Of(team))).ToList(); // 0.45
        if (made.All(p => stock(p.Item) + FoodStoredCount(b, p.Item) >= WeaponRules.StockCap)) return WeaponRules.TextFull;
        if (WeaponRules.Choose(item => FoodStoredCount(b, item), stock, item => made.Any(p => p.Item == item)) >= 0) return WeaponRules.TextIdle;
        var missing = BuildingStock.Inputs(BuildingDatabase.Get(b.Def)).Where(i => FoodStoredCount(b, i) == 0).Select(ItemDatabase.NameOf).ToList();
        return missing.Count == 0 ? WeaponRules.TextIdle : $"Wartet auf Material ({string.Join(", ", missing)}) – Träger holen es aus dem Dorflager";
    }

    /// <summary>0.39: what the Schmelze or Köhlerei does or why it stands still.</summary>
    string SmeltStatus(Building b, Dictionary<string, int> carriers)
    {
        if (b.Food?.Working == true) return SmeltRules.StatusText(b) + (b.BurnItem != null ? $" · Feuer: {ItemDatabase.NameOf(b.BurnItem)}" : "");
        int team = VillageRules.TeamOf(b);
        int Stock(string item) => _session?.Village?.Count(team, item) ?? 0;
        var (product, batch) = (SmeltRules.Of(b).Output, SmeltRules.Of(b).OutputCount);
        bool full = _session?.Buildings != null && Stock(product) + batch > TechRules.StorageCapacity(_session.Buildings.All, _session.Tech, team, product);
        string problem = SmeltRules.Problem(b, i => FoodStoredCount(b, i), Stock, full);
        if (problem == null) return "Wartet auf einen Arbeiter";
        if (problem == WaitReasons.StoreFull) return $"{problem}: genug {ItemDatabase.NameOf(product)}";
        return problem == WaitReasons.Material && carriers.Count > 0 ? "Träger holen Material aus dem Dorflager" : problem;
    }

    /// <summary>0.40: what the Dampfmaschine burns or waits for (the fuels are chosen in FuelSection).</summary>
    string SteamStatus(Building b, Dictionary<string, int> carriers)
    {
        if (b.Off) return "Ausgeschaltet";
        string problem = SmeltRules.Problem(b, i => FoodStoredCount(b, i), i => _session?.Village?.Count(VillageRules.TeamOf(b), i) ?? 0, false);
        if (problem == null) return b.BurnItem != null && b.BurnLeft > 0 ? $"Feuer: {ItemDatabase.NameOf(b.BurnItem)}" : "Wartet auf den Heizer";
        return problem != WaitReasons.Material ? problem : carriers.Count > 0 ? "Träger holen Brennstoff aus dem Dorflager" : "Wartet auf Brennstoff aus dem Dorflager";
    }

    /// <summary>0.39: what the Werkzeugmacher does or waits for (the same order as the smith's).</summary>
    string ToolmakerStatus(Building b)
    {
        if (b.Food?.Working == true) return WeaponRules.StatusText(b);
        int team = VillageRules.TeamOf(b);
        var open = WeaponRules.ProductsOf(b.Def).Where(p => BuildingToggleRules.Enabled(b, p.Item)).ToList();
        if (open.Count == 0) return BuildingToggleRules.TextAllOff;
        open = open.OrderBy(p => ShopToolRules.IsShopTool(p.Item)).ToList(); // 0.45: hammers are extra, the workers' tools say what is missing
        // A worker at the door says it best (the authority knows the open orders).
        var here = _session?.Units?.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == b.Id && u.Home == 0);
        int Stock(string item) => (_session?.Village?.Count(team, item) ?? 0) + FoodStoredCount(b, item);
        if (here?.WaitReason == WaitReasons.EnoughTools || here == null && open.All(p => CartRules.IsCart(p.Item) || ShopToolRules.IsShopTool(p.Item) || Stock(p.Item) >= ToolMakingRules.ReserveLow)) return ToolMakingRules.TextFull;
        var lack = open[0].Inputs.Where(c => FoodStoredCount(b, c.Item) < c.Amount).ToList();
        if (lack.Count == 0) return here == null ? ToolMakingRules.TextIdle : ToolMakingRules.TextFull;
        string names = string.Join(", ", lack.Select(c => ItemDatabase.NameOf(c.Item)));
        return lack.Any(c => Stock(c.Item) < c.Amount) ? $"Wartet auf Material ({names}) – im Dorflager fehlt es"
            : here != null ? $"Wartet auf Material ({names}) – ein Träger muss es aus dem Dorflager bringen" : ToolMakingRules.TextIdle;
    }

    /// <summary>A short hint of what is special about the building ("" = none; the description is the tooltip).</summary>
    static string DetailOf(BuildingDef def) => def.Id switch
    {
        FoodRules.Forester => "Auf Arbeiter-Stufe 0–1 holt der Förster Setzlinge aus Beuteln gefällter Bäume in der Nähe selbst.",
        FoodRules.Mill => "Der Müller mahlt drinnen. Getreide und Brot bringen Träger.",
        FoodRules.Fisher => "Tiefes Wasser gibt mehr Fisch, weite Wege kosten Zeit. Viel befischte Stellen erholen sich nach einigen Minuten.", // 0.40
        SawmillRules.Sawmill => "Träger bringen das Holz aus dem Dorflager und holen die Bretter ab.",
        WeaponRules.Smith => "Schmiedet immer die Waffe, von der im Dorflager am wenigsten liegt (bis " + WeaponRules.StockCap + " je Sorte):\n" + string.Join("\n", WeaponRules.RecipeLines()), // 0.34
        SmeltRules.Kiln => $"4 Holz brennen {4 * SmeltRules.BurnSeconds(SmeltRules.Wood):0} s, 3 Holzkohle {3 * SmeltRules.BurnSeconds(SmeltRules.Charcoal):0} s.", // 0.39
        CraftRules45.Brickworks => "Steinziegel sind Baustoff für steinerne Häuser.", // 0.45
        CraftRules45.Weaving => "Wolle geben die Schafe der Weide.",
        IndustryRules46.Mechanics => "Zahnräder stecken in allen Maschinen ab der Dampfzeit.", // 0.46
        GreenhouseRules.Id => GreenhouseRules.TextDetail, // 0.49
        IndustryRules46.BlastFurnace => "Kohle liefert eine Mine an einem Kohlevorkommen.",
        ToolMakingRules.Toolmaker => ToolMakingRules.TextDetail + "\n" + string.Join("\n", WeaponRules.RecipeLines(def.Id)), // 0.39
        _ when DrillRules.IsDrill(def) => "Mehr Forschung macht ihn schneller, ab der Dampfzeit auch Strom.", // 0.46
        _ when MineRules.IsMine(def) => "Die Bergleute arbeiten drinnen. Träger holen die Ladungen ab.",
        _ => "",
    };

    // ---------------------------------------------------------------- actions

    void WorkPressed()
    {
        if (_buildingId == 0) return;
        bool start = HeroWorkId?.Invoke() != _buildingId;
        AudioManager.Play(Sfx.UiClick);
        WorkToggled?.Invoke(_buildingId, start);
        _update = 0;
    }

    /// <summary>0.31: a click takes the fullest stack of the item, a right click half of it (into the inventory).</summary>
    internal void Take(string item, bool half)
    {
        var b = _session?.Buildings?.Get(_buildingId);
        int slot = BuildingStock.TakeSlot(b, item);
        if (slot < 0) return;
        int count = 0;
        if (half)
            foreach (var s in b.Storage)
                if (s != null && s.Slot == slot) count = Math.Max(1, (s.Count + 1) / 2);
        _window?.TakeSlot(slot, count);
        _update = 0;
    }

    /// <summary>Takes a whole stack of the item as a click does (tests).</summary>
    public bool PressTake(string item, bool half = false)
    {
        if (!Visible || _cells.Find(c => c.Visible && c.Item == item) == null) return false;
        Take(item, half);
        return true;
    }

    public override void _Process(double delta)
    {
        if (!Visible || _session == null) return;
        _update -= delta;
        if (_update > 0) return;
        _update = 0.1; // workers, batch bar
        Show(_session.Buildings?.Get(_buildingId), _session);
    }

    /// <summary>0.31: one entry of the storage: the slot (icon, count) and "count / most" below.</summary>
    sealed partial class FlowCell : VBoxContainer
    {
        readonly WorkplaceSection _owner;
        public readonly Button Slot;
        public readonly Label Amount;
        public string Item { get; private set; }
        public bool Input { get; private set; }

        public FlowCell(WorkplaceSection owner, string name, float size)
        {
            _owner = owner;
            Name = name;
            MouseFilter = MouseFilterEnum.Ignore;
            AddThemeConstantOverride("separation", 2);
            Slot = SlotLook.Make("Slot", size);
            Slot.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            Slot.Pressed += () => _owner.Take(Item, false);
            Slot.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    _owner.Take(Item, true);
                    Slot.AcceptEvent();
                }
            };
            AddChild(Slot);
            Amount = CraftingStyle.Text("", 12, UiTheme.TextDim);
            Amount.HorizontalAlignment = HorizontalAlignment.Center;
            AddChild(Amount);
        }

        public void Show(StockEntry e, string tooltip)
        {
            Item = e.Item;
            Input = e.Input;
            SlotLook.Set(Slot, e.Count > 0 ? e.Item : null, e.Count, tooltip);
            Slot.TooltipText = tooltip; // also for an empty entry
            if (Slot.GetNodeOrNull<TextureRect>("SlotIcon") is { } icon)
            {
                icon.Texture = GameData.Icon(e.Item);
                icon.Modulate = new Color(1, 1, 1, e.Count > 0 ? 1f : 0.28f); // an empty entry shows the item faintly
            }
            Amount.Text = BuildingStock.CountText(e);
            bool full = e.Capacity > 0 && e.Count >= e.Capacity;
            Amount.AddThemeColorOverride("font_color", full ? UiTheme.Warning : UiTheme.TextDim);
        }
    }
}
