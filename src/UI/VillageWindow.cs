using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// Window of a village building (0.11): town centre and storehouse, opened centred on the screen when
/// the player uses the building (Main.OnBuildingUsed), together with the inventory. Left: the team's
/// stockpile and "Alles einlagern" (VillageDepositCommand: every resource and food item of the
/// inventory goes into the stockpile; food becomes Nahrung). Right (town centre only): "Arbeiter
/// ausbilden" with cost, population, the amount selector, "Ausbilden" (TrainUnitCommand) and the
/// queue with the progress of the unit in training and "Abbrechen". Shows session.Village and the
/// building's Training state from session.Buildings, so everybody sees the same. Created lazily by
/// <see cref="OpenFor"/> as child "Village" of the HUD.
/// 0.13: a click on a stockpile entry selects it for "Entnehmen" (VillageWithdrawCommand, amount with the
/// AmountSelector, only real items, as much as fits the inventory); the town centre offers "Trinken" (from the
/// village water stock, TownDrinkCommand: water rises over a few seconds, the bar shows it; stops when the window closes or the
/// hero walks away; hidden while hunger and thirst are off) and the "Forschung" button is the only way into
/// the research window. 0.13: the job priorities sit behind the button "Arbeitsverteilung" (JobsPopup.cs, five
/// levels besides "Aus"); a short summary line stays visible.
/// </summary>
public partial class VillageWindow : Control
{
    const float ColumnWidth = 300;

    readonly PanelContainer _panel;
    readonly Label _title, _status;
    readonly VBoxContainer _stock; // 0.31: one group per top category (StockCategories)
    readonly ScrollContainer _stockScroll;
    // 0.32: tabs "Dorf" and "Lager" (town centre; a storehouse shows only "Lager") over one fixed page area.
    public const string TabVillage = "Dorf", TabStock = "Lager";
    const float StockWidth = 418, RowWidth = 196;
    /// <summary>0.32: one width for both tabs (the wider "Lager" page with its scroll bar fits in it).</summary>
    const float PageWidth = 830;
    /// <summary>Highest page area (smaller screens: less, see FitPageHeight).</summary>
    const float MaxPageHeight = 470, MinPageHeight = 240;
    /// <summary>The tab shown last (a new window opens on it); 0.33: kept in the settings across starts.</summary>
    static string _lastTab
    {
        get => GameSettings.Current.TownCentreTab == TabStock ? TabStock : TabVillage;
        set
        {
            var settings = GameSettings.Current;
            if (settings.TownCentreTab == value) return;
            settings.TownCentreTab = value;
            settings.Save();
        }
    }
    string _tab = TabVillage;
    readonly HBoxContainer _tabs;
    readonly Button _tabVillage, _tabStock;
    readonly MarginContainer _pages;
    readonly HBoxContainer _pageStock;
    readonly ScrollContainer _pageVillage;
    readonly Label _quickHint;
    const string QuickHint = "Shift+Klick auf einen Inventarplatz: ganzen Stapel einlagern · Strg+Klick: ein Stück";

    /// <summary>0.32: the page area has one height on both tabs: the screen height minus the window frame, at most MaxPageHeight.</summary>
    void FitPageHeight()
    {
        float screen = GetViewport()?.GetVisibleRect().Size.Y ?? 900;
        float h = Math.Clamp(screen - 250, MinPageHeight, MaxPageHeight);
        if (Math.Abs(_pages.CustomMinimumSize.Y - h) > 0.5f) _pages.CustomMinimumSize = new Vector2(PageWidth, h);
    }

    Button TabButton(string name, string tooltip)
    {
        var b = CraftingStyle.SmallButton(name, 140, 32, 15);
        b.Name = "Tab" + name;
        b.TooltipText = tooltip;
        b.Pressed += () =>
        {
            ShowTab(name);
            AudioManager.Play(Sfx.UiClick);
        };
        _tabs.AddChild(b);
        return b;
    }

    /// <summary>0.32: the shown tab (TabVillage or TabStock).</summary>
    public string Tab => _tab;

    /// <summary>0.32: shows a tab (a storehouse always shows "Lager"); the town centre remembers it for the next opening.</summary>
    public void ShowTab(string tab)
    {
        bool trains = VillageRules.Trains(BuildingDatabase.Get(_store?.Get(BuildingId)?.Def));
        _tab = !trains || tab == TabStock ? TabStock : TabVillage;
        if (trains) _lastTab = _tab;
        StyleTabs();
        _dirty = true;
    }

    void StyleTabs()
    {
        _pageStock.Visible = _tab == TabStock;
        _pageVillage.Visible = _tab == TabVillage;
        foreach (var (b, on) in new[] { (_tabVillage, _tab == TabVillage), (_tabStock, _tab == TabStock) })
        {
            b.AddThemeStyleboxOverride("normal", on ? CraftingStyle.RowSelected : CraftingStyle.Row);
            b.AddThemeColorOverride("font_color", on ? UiTheme.Text : UiTheme.TextDim);
        }
    }

    /// <summary>0.32: screen rectangle of a tab button (tests).</summary>
    public Rect2 TabRect(string tab) => (tab == TabStock ? _tabStock : _tabVillage).IsVisibleInTree() ? (tab == TabStock ? _tabStock : _tabVillage).GetGlobalRect() : new Rect2();
    /// <summary>0.32: the hint line about Shift/Ctrl+click (tests).</summary>
    public string QuickHintText => _quickHint.Text;
    readonly Dictionary<string, (VBoxContainer Box, Label Header, GridContainer Grid)> _stockGroups = new();
    bool _foodOpen; // 0.31: the Nahrung row unfolds to the single foods
    readonly Label _stockEmpty, _depositInfo;
    readonly Button _deposit;
    readonly VBoxContainer _trainColumn;
    readonly Label _trainCost, _population, _queueText, _reason;
    readonly AmountSelector _amount;
    readonly Button _train, _cancel;
    readonly Button _research;
    readonly Button _alarm; // 0.14
    // 0.13: taking items out of the stockpile and drinking at the town centre.
    readonly Dictionary<string, Button> _stockRows = new();
    readonly Label _takeTitle, _takeInfo;
    readonly AmountSelector _takeAmount;
    readonly Button _take;
    string _takeKey;
    int _takeCount = 1;
    readonly VBoxContainer _drinkColumn;
    readonly Label _drinkText;
    readonly ProgressBar _drinkBar;
    readonly Button _drink;
    IGameActions _actions;
    PlayerVitals _vitals;
    bool _thirsty;
    bool _drinking;
    long _drinkBuilding;
    float _drinkWater, _drinkRate;
    double _drinkSince;
    readonly ProgressBar _progress;
    // 0.12 job board: storage capacity line and the priorities per job category (town centre).
    readonly Label _capText;
    readonly VBoxContainer _jobsColumn;
    readonly Button _jobsButton; // 0.13: opens the JobsPopup
    readonly Label _jobsSummary;
    readonly JobsPopup _jobsPopup;
    double _jobsTimer;
    // 0.17 worker intelligence: level line and the rules window (WorkerRulesPopup.cs).
    readonly Label _intelLine;
    readonly Button _rulesButton;
    readonly WorkerRulesPopup _rulesPopup;

    WorldSession _session;
    BuildingStore _store;
    VillageStore _village;
    Inventory _inventory;
    InventoryWindow _inventoryWindow;
    bool _dirty = true;
    double _rangeCheck;
    double _stateTime;
    // Training bar: progress and trained count when the last state arrived, and the value shown (never runs backwards
    // within one worker). On the host the building object is the authority's own and its Progress is live, so the bar
    // extrapolates only from the remembered value instead of adding the elapsed time to a live value twice.
    double _baseProgress, _shownProgress;
    int _baseTrained = -1;
    int _count = 1;

    public long BuildingId { get; private set; }
    public bool IsOpen => Visible;
    public Rect2 PanelRect => !IsOpen ? new Rect2() : _jobsPopup.IsOpen ? _panel.GetGlobalRect().Merge(_jobsPopup.GetGlobalRect())
        : _rulesPopup.IsOpen ? _panel.GetGlobalRect().Merge(_rulesPopup.GetGlobalRect()) : _panel.GetGlobalRect(); // 0.13: with the JobsPopup; 0.17: the rules
    /// <summary>0.17: the worker rules window, its button and the intelligence line (tests).</summary>
    public WorkerRulesPopup Rules => _rulesPopup;
    public Rect2 RulesButtonRect => UiReveal.Rect(_rulesButton); // 0.31: a long stock list may push it out of view
    public string IntelligenceText => _intelLine.Visible ? _intelLine.Text : "";
    /// <summary>0.17: the short job line under the window (with "(Regel)" where a rule sets the priority).</summary>
    public string JobsSummaryText => _jobsSummary.Text;
    /// <summary>Screen rectangles of the buttons (tests).</summary>
    public Rect2 DepositRect => UiReveal.Rect(_deposit); // 0.32: empty on the other tab
    public Rect2 TrainRect => UiReveal.Rect(_train);
    public Rect2 CancelRect => UiReveal.Rect(_cancel);
    public Rect2 ResearchRect => _research.GetGlobalRect();
    /// <summary>0.13: screen rectangles of a stockpile entry, "Entnehmen" and "Trinken" (tests).</summary>
    public Rect2 StockRowRect(string key) => _stockRows.TryGetValue(key ?? "", out var r) && r.IsVisibleInTree() ? r.GetGlobalRect() : new Rect2();
    /// <summary>0.31: the Nahrung row is unfolded (the single foods shown; tests).</summary>
    public bool FoodExpanded => _foodOpen;
    /// <summary>0.31: unfolds or folds the Nahrung row (tests; a click on the row does the same).</summary>
    public void SetFoodExpanded(bool open)
    {
        _foodOpen = open;
        RefreshStock();
    }
    /// <summary>0.31: shown category headers in order ("Nahrung", "Baustoffe" …; tests).</summary>
    public IEnumerable<string> StockCategoryNames => _stock.GetChildren().OfType<VBoxContainer>().Where(b => b.Visible).Select(b => b.Name.ToString().Replace("Group_", ""));
    /// <summary>0.31: the category a stockpile row sits in ("" = none; tests).</summary>
    public string StockRowCategory(string key) => _stockRows.TryGetValue(key ?? "", out var r) ? _stockGroups.FirstOrDefault(g => g.Value.Grid == r.GetParent() || g.Value.Box == r.GetParent()).Key ?? "" : "";
    public Rect2 TakeRect => UiReveal.Rect(_take);
    /// <summary>0.13: a button of the "Entnehmen" amount selector by its text ("+5", "Max", …), tests.</summary>
    public Rect2 TakeAmountButtonRect(string name) => _takeAmount.GetNodeOrNull<Button>(name)?.GetGlobalRect() ?? new Rect2();
    public Rect2 DrinkRect => UiReveal.Rect(_drink);
    /// <summary>0.13: the stockpile key selected for "Entnehmen" (null = none) and the chosen amount.</summary>
    public string TakeKey => _takeKey;
    public int TakeCount => _takeCount;
    public bool TakeEnabled => !_take.Disabled;
    /// <summary>0.13: the drinking section is shown (town centre, hunger and thirst on) / the hero drinks here now.</summary>
    public bool DrinkShown => _drinkColumn.Visible && IsOpen;
    public bool Drinking => _drinking;
    /// <summary>0.13: water shown by the drinking bar, 0..1 (-1 hidden).</summary>
    internal double DrinkBarValue => _drinkColumn.Visible ? _drinkBar.Value : -1;
    public bool CanTrain => _trainColumn.Visible && !_train.Disabled;
    /// <summary>0.12: screen rectangle of the priority button of a job category (tests).</summary>
    public Rect2 JobButtonRect(JobCategory c) => _jobsPopup.OptionRect(c, Math.Min(JobRules.Priority(_village?.JobsOf(Team), c) + 1, JobRules.MaxPriority)); // 0.13: the next higher choice in the JobsPopup
    /// <summary>0.13: the button "Arbeitsverteilung" (opens the JobsPopup).</summary>
    public Rect2 JobsButtonRect => _jobsButton.GetGlobalRect();
    /// <summary>0.13: the job distribution window of the town centre.</summary>
    public JobsPopup Jobs => _jobsPopup;
    /// <summary>0.12: text of the job section, e.g. "Holz Normal 2 | Stein Niedrig 0 | …" (tests).</summary>
    public string JobsText { get; private set; } = "";
    /// <summary>0.12: the capacity line of the stockpile (tests).</summary>
    public string CapacityText => _capText.Text;

    /// <summary>Finds or creates the window under the HUD and opens it for a village building.</summary>
    public static VillageWindow OpenFor(Control hud, WorldSession session, long buildingId)
    {
        var w = hud.GetNodeOrNull<VillageWindow>("Village");
        if (w == null)
        {
            w = new VillageWindow { Name = "Village", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session);
        w.Open(buildingId);
        return w;
    }

    /// <summary>The window under the HUD, or null if it was never opened.</summary>
    public static VillageWindow Find(Control hud) => hud?.GetNodeOrNull<VillageWindow>("Village");

    public VillageWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.AnchorLeft = _panel.AnchorRight = _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        _title = CraftingStyle.Text("Dorfzentrum", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        _status = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.ClipText = true;
        header.AddChild(_status);
        // 0.12: opens the research window (ResearchWindow.cs); 0.13: the only way in (no key any more).
        _research = AccentButton("Forschung und Zeitalter", 230);
        _research.Name = "Research";
        _research.TooltipText = "Forschungen und der Aufstieg ins nächste Zeitalter – bezahlt aus dem Dorflager";
        _research.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _research.Pressed += ResearchPressed;
        header.AddChild(_research);
        // 0.13: the job distribution is a window of its own (JobsPopup), only opened when wanted.
        _jobsButton = AccentButton("Arbeitsverteilung", 190);
        _jobsButton.Name = "JobsButton";
        _jobsButton.TooltipText = "Vorrang der Arbeiten für untätige Arbeiter (Holz, Stein, Nahrung, Bauen, Transport)";
        _jobsButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _jobsButton.Pressed += JobsPressed;
        header.AddChild(_jobsButton);
        // 0.14: "Alarm" sends every worker to the town centre (sheltered, they heal faster); again = "Entwarnung".
        _alarm = AccentButton("Alarm", 130);
        _alarm.Name = "Alarm";
        _alarm.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _alarm.Pressed += () =>
        {
            Send(new AlarmCommand(!AlarmOn));
            AudioManager.Play(Sfx.AlarmBell);
            _dirty = true;
        };
        header.AddChild(_alarm);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        // 0.32: the town centre has two tabs, "Dorf" (training, well, jobs and rules) and "Lager" (the stockpile);
        // both pages share one fixed area, so the window keeps its size and never grows past a small screen.
        _tabs = CraftingStyle.Quiet(UiTheme.HBox(6));
        _tabs.Name = "Tabs";
        col.AddChild(_tabs);
        _tabVillage = TabButton(TabVillage, "Arbeiter ausbilden, Dorfbrunnen, Arbeitsverteilung und Arbeiterregeln");
        _tabStock = TabButton(TabStock, "Das Dorflager: Vorräte ansehen, entnehmen und einlagern");
        _pages = CraftingStyle.Quiet(new MarginContainer { Name = "Pages" });
        _pages.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(_pages);

        // ---- page "Lager": stockpile (left), "Entnehmen" and "Alles einlagern" (right)
        _pageStock = CraftingStyle.Quiet(UiTheme.HBox(16));
        _pageStock.Name = "PageStock";
        _pages.AddChild(_pageStock);
        var left = CraftingStyle.Quiet(UiTheme.VBox(8));
        left.CustomMinimumSize = new Vector2(StockWidth, 0);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _pageStock.AddChild(left);
        left.AddChild(CraftingStyle.Text("Dorflager", 15, UiTheme.AccentHover, bold: true));
        var stockBox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, SizeFlagsVertical = SizeFlags.ExpandFill };
        stockBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        left.AddChild(stockBox);
        var stockCol = CraftingStyle.Quiet(UiTheme.VBox(4));
        stockBox.AddChild(stockCol);
        _stock = CraftingStyle.Quiet(UiTheme.VBox(6));
        _stock.Name = "Stock";
        _stock.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // 0.31: a long stockpile scrolls inside its own area; 0.32: the area fills the fixed page.
        _stockScroll = new ScrollContainer { Name = "StockScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = MouseFilterEnum.Pass };
        _stockScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _stockScroll.AddChild(_stock);
        stockCol.AddChild(_stockScroll);
        _stockEmpty = CraftingStyle.Text("Das Dorflager ist leer.", 14, UiTheme.TextDim);
        stockCol.AddChild(_stockEmpty);
        _capText = CraftingStyle.Text("", 12, UiTheme.TextDim);
        _capText.Name = "Capacity";
        _capText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _capText.CustomMinimumSize = new Vector2(StockWidth - 24, 0);
        stockCol.AddChild(_capText);

        var stockRight = CraftingStyle.Quiet(UiTheme.VBox(8));
        stockRight.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        _pageStock.AddChild(stockRight);
        // 0.13: "Entnehmen" of the selected stockpile entry.
        stockRight.AddChild(CraftingStyle.Text("Entnehmen und einlagern", 15, UiTheme.AccentHover, bold: true));
        var takeBox = new PanelContainer { Name = "Take", MouseFilter = MouseFilterEnum.Pass };
        takeBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        stockRight.AddChild(takeBox);
        var takeCol = CraftingStyle.Quiet(UiTheme.VBox(6));
        takeBox.AddChild(takeCol);
        _takeTitle = CraftingStyle.Text("Entnehmen", 14, UiTheme.Text, bold: true);
        takeCol.AddChild(_takeTitle);
        _takeAmount = new AmountSelector { Name = "TakeAmount" };
        _takeAmount.Changed += v =>
        {
            _takeCount = v;
            _dirty = true;
        };
        takeCol.AddChild(_takeAmount);
        _takeInfo = CraftingStyle.Text("", 12, UiTheme.TextDim);
        _takeInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _takeInfo.CustomMinimumSize = new Vector2(ColumnWidth - 24, 0);
        takeCol.AddChild(_takeInfo);
        _take = AccentButton("Entnehmen", 150);
        _take.Name = "TakeButton";
        _take.TooltipText = "Die gewählte Menge aus dem Dorflager ins Inventar nehmen";
        _take.Pressed += TakePressed;
        takeCol.AddChild(_take);
        stockRight.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsVertical = SizeFlags.ExpandFill }));
        _depositInfo = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _depositInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _depositInfo.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        _depositInfo.MaxLinesVisible = 4;
        stockRight.AddChild(_depositInfo);
        _deposit = AccentButton("Alles einlagern", 180);
        _deposit.Name = "Deposit";
        _deposit.TooltipText = "Rohstoffe und Nahrung aus deinem Inventar ins Dorflager legen (Werkzeuge und Setzlinge bleiben)";
        _deposit.Pressed += DepositPressed;
        stockRight.AddChild(_deposit);
        // 0.32: single stacks from the inventory (InventoryWindow.QuickMove / QuickMoveOne).
        _quickHint = CraftingStyle.Text(QuickHint, 12, UiTheme.AccentHover);
        _quickHint.Name = "QuickHint";
        _quickHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _quickHint.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        _quickHint.MouseFilter = MouseFilterEnum.Pass;
        _quickHint.TooltipText = "Shift + Linksklick auf einen Inventarplatz: der ganze Stapel kommt ins Dorflager.\n"
                                 + "Strg + Linksklick: nur ein Stück.\n"
                                 + "Was nicht mehr ins Lager passt, bleibt im Inventar.";
        stockRight.AddChild(_quickHint);

        // ---- page "Dorf": worker training (left), well, job distribution and rules (right)
        _pageVillage = new ScrollContainer { Name = "PageVillage", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, MouseFilter = MouseFilterEnum.Pass };
        _pages.AddChild(_pageVillage);
        var villageRow = CraftingStyle.Quiet(UiTheme.HBox(16));
        villageRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _pageVillage.AddChild(villageRow);
        _trainColumn = CraftingStyle.Quiet(UiTheme.VBox(8));
        _trainColumn.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        villageRow.AddChild(_trainColumn);
        _trainColumn.AddChild(CraftingStyle.Text("Arbeiter ausbilden", 15, UiTheme.AccentHover, bold: true));
        var trainBox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        trainBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        _trainColumn.AddChild(trainBox);
        var tcol = CraftingStyle.Quiet(UiTheme.VBox(8));
        trainBox.AddChild(tcol);
        var head = CraftingStyle.Quiet(UiTheme.HBox(10));
        tcol.AddChild(head);
        head.AddChild(CraftingStyle.Icon("item.stone_axe", 44));
        var htext = CraftingStyle.Quiet(UiTheme.VBox(1));
        htext.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(htext);
        htext.AddChild(CraftingStyle.Text("Arbeiter", 18, UiTheme.Text, bold: true));
        _trainCost = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _trainCost.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _trainCost.CustomMinimumSize = new Vector2(ColumnWidth - 90, 0);
        htext.AddChild(_trainCost);
        _population = CraftingStyle.Text("", 14, UiTheme.Text);
        tcol.AddChild(_population);
        _amount = new AmountSelector { Name = "Amount" };
        _amount.Changed += v =>
        {
            _count = v;
            _dirty = true;
        };
        tcol.AddChild(_amount);
        _train = AccentButton("Ausbilden", 140);
        _train.Name = "Train";
        _train.Pressed += TrainPressed;
        tcol.AddChild(_train);
        _reason = CraftingStyle.Text("", 13, UiTheme.Warning);
        _reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _reason.CustomMinimumSize = new Vector2(ColumnWidth - 30, 0);
        tcol.AddChild(_reason);
        var qrow = CraftingStyle.Quiet(UiTheme.HBox(8));
        _trainColumn.AddChild(qrow);
        _queueText = CraftingStyle.Text("", 14, UiTheme.Text);
        _queueText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        qrow.AddChild(_queueText);
        _cancel = CraftingStyle.SmallButton("Abbrechen", 0, 28, 13);
        _cancel.Name = "Cancel";
        _cancel.TooltipText = "Einen Arbeiter weniger – die Kosten kommen ins Dorflager zurück";
        _cancel.Pressed += () => Send(new TrainUnitCommand(BuildingId, -1));
        qrow.AddChild(_cancel);
        _progress = UiTheme.WorkBar(ColumnWidth, 10);
        _trainColumn.AddChild(_progress);

        var villageRight = CraftingStyle.Quiet(UiTheme.VBox(8));
        villageRight.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        villageRight.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        villageRow.AddChild(villageRight);
        // 0.13: drinking for free at the town centre.
        _drinkColumn = CraftingStyle.Quiet(UiTheme.VBox(8));
        _drinkColumn.Name = "Drink";
        villageRight.AddChild(_drinkColumn);
        _drinkColumn.AddChild(CraftingStyle.Text("Dorfbrunnen", 15, UiTheme.AccentHover, bold: true));
        var drinkBox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        drinkBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        _drinkColumn.AddChild(drinkBox);
        var dcol = CraftingStyle.Quiet(UiTheme.VBox(8));
        drinkBox.AddChild(dcol);
        _drinkText = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _drinkText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _drinkText.CustomMinimumSize = new Vector2(ColumnWidth - 30, 0);
        dcol.AddChild(_drinkText);
        var drow = CraftingStyle.Quiet(UiTheme.HBox(10));
        dcol.AddChild(drow);
        _drinkBar = UiTheme.WorkBar(120, 10);
        _drinkBar.Name = "DrinkBar";
        _drinkBar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _drinkBar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        drow.AddChild(_drinkBar);
        _drink = AccentButton("Trinken", 130);
        _drink.Name = "DrinkButton";
        _drink.TooltipText = "Aus dem Wasservorrat trinken – dauert ein paar Sekunden, Weggehen bricht ab";
        _drink.Pressed += DrinkPressed;
        drow.AddChild(_drink);

        // ---- job priorities (town centre, 0.12; 0.13: a window of its own behind the button "Arbeitsverteilung", JobsPopup.cs)
        _jobsColumn = CraftingStyle.Quiet(UiTheme.VBox(6));
        _jobsColumn.Name = "Jobs";
        villageRight.AddChild(_jobsColumn);
        _jobsColumn.AddChild(CraftingStyle.Text("Arbeit und Regeln", 15, UiTheme.AccentHover, bold: true));
        var jobsBox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        jobsBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        _jobsColumn.AddChild(jobsBox);
        var jcol = CraftingStyle.Quiet(UiTheme.VBox(8));
        jobsBox.AddChild(jcol);
        _jobsSummary = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _jobsSummary.Name = "JobsSummary";
        _jobsSummary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _jobsSummary.CustomMinimumSize = new Vector2(ColumnWidth - 30, 0);
        jcol.AddChild(_jobsSummary);
        _jobsPopup = new JobsPopup();
        _jobsPopup.Chosen += ChoosePriority;
        AddChild(_jobsPopup);
        // 0.17: worker intelligence level (skill tree "Führung") and the button of the rules window.
        _intelLine = CraftingStyle.Text("", 13, new Color(0.56f, 0.71f, 0.94f));
        _intelLine.Name = "Intelligence";
        _intelLine.MouseFilter = MouseFilterEnum.Pass; // 0.30: tooltip
        _intelLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _intelLine.CustomMinimumSize = new Vector2(ColumnWidth - 30, 0);
        jcol.AddChild(_intelLine);
        _rulesButton = CraftingStyle.SmallButton("Arbeiterregeln", 150, 30, 14);
        _rulesButton.Name = "RulesButton";
        _rulesButton.TooltipText = "Wenn-Dann-Regeln für die Arbeiter (ab Arbeiter-Intelligenz Stufe 3, Skillbaum „Führung“)";
        _rulesButton.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _rulesButton.Pressed += () =>
        {
            _jobsPopup.Close();
            _rulesPopup.Toggle();
            _dirty = true;
        };
        jcol.AddChild(_rulesButton);
        _rulesPopup = new WorkerRulesPopup();
        _rulesPopup.Changed += rules => Send(new SetWorkerRulesCommand(rules));
        AddChild(_rulesPopup);
        StyleTabs();
    }

    static Button AccentButton(string text, float width)
    {
        var b = UiTheme.Button(text, width, 36, 17);
        b.FocusMode = FocusModeEnum.None;
        b.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover with { A = 0.6f }, 1, 12, 4));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1, 12, 4));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 1, 12, 4));
        b.AddThemeStyleboxOverride("disabled", UiTheme.Box(new Color(0.10f, 0.15f, 0.18f, 0.7f), 6, null, 0, 12, 4));
        return b;
    }

    // ---------------------------------------------------------------- open / close

    void Bind(WorldSession session)
    {
        if (ReferenceEquals(_session, session) && ReferenceEquals(_store, session?.Buildings) && ReferenceEquals(_village, session?.Village)
            && ReferenceEquals(_inventory, session?.Inventory) && ReferenceEquals(_actions, session?.Actions) && ReferenceEquals(_vitals, session?.Vitals)) return;
        Unsubscribe();
        _session = session;
        _store = session?.Buildings;
        _village = session?.Village;
        _inventory = session?.Inventory;
        _actions = session?.Actions;
        _vitals = session?.Vitals;
        _drinking = false;
        if (IsInsideTree()) Subscribe();
    }

    void Subscribe()
    {
        if (_store != null) _store.Changed += OnBuildingChanged;
        if (_village != null) _village.Changed += OnVillageChanged;
        if (_inventory != null) _inventory.Changed += OnInventoryChanged;
        if (_actions != null) _actions.EventReceived += OnGameEvent;
        if (_vitals != null) _vitals.Changed += OnVitalsChanged;
    }

    void Unsubscribe()
    {
        if (_store != null) _store.Changed -= OnBuildingChanged;
        if (_village != null) _village.Changed -= OnVillageChanged;
        if (_inventory != null) _inventory.Changed -= OnInventoryChanged;
        if (_actions != null) _actions.EventReceived -= OnGameEvent;
        if (_vitals != null) _vitals.Changed -= OnVitalsChanged;
    }

    public override void _EnterTree() => Subscribe();
    public override void _ExitTree() => Unsubscribe();

    void OnBuildingChanged(Building b)
    {
        if (b.Id != BuildingId) return;
        _dirty = true;
        StampTraining(b);
    }

    void OnVillageChanged(int team) => _dirty = true;
    void OnInventoryChanged() => _dirty = true;

    /// <summary>Vitals change every tick on a host: refresh only when "Trinken" becomes possible or pointless.</summary>
    void OnVitalsChanged()
    {
        bool room = _vitals != null && VitalsRules.HasRoom(_vitals.Water);
        if (room == _thirsty) return;
        _thirsty = room;
        _dirty = true;
    }

    /// <summary>0.13: drinking at the town centre started or ended (TownDrinkEvent from the authority).</summary>
    void OnGameEvent(GameEvent e)
    {
        if (e is not TownDrinkEvent d) return;
        if (VillageRules.IsWell(BuildingDatabase.Get(_store?.Get(d.BuildingId)?.Def))) return; // 0.31: drinking at a well (PlayerWellDrink.cs)
        _drinking = d.Active;
        _drinkBuilding = d.BuildingId;
        _drinkWater = d.Water;
        _drinkRate = d.PerSecond;
        _drinkSince = Time.GetTicksMsec() / 1000.0;
        _dirty = true;
    }

    public void Open(long buildingId)
    {
        var b = _store?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null || !(VillageRules.IsDropOff(def) || VillageRules.Trains(def))) return;
        bool same = Visible && BuildingId == buildingId;
        BuildingId = buildingId;
        _title.Text = def.Name;
        _trainColumn.Visible = VillageRules.Trains(def);
        _research.Visible = VillageRules.Trains(def);
        _alarm.Visible = VillageRules.Trains(def);
        _drinkColumn.Visible = VillageRules.CanDrinkAt(def) && _session?.NeedsEnabled != false;
        _jobsColumn.Visible = _jobsButton.Visible = VillageRules.Trains(def);
        if (!VillageRules.Trains(def)) _jobsPopup.Close();
        if (!VillageRules.Trains(def)) _rulesPopup.Close(); // 0.17
        _deposit.Visible = _depositInfo.Visible = _quickHint.Visible = VillageRules.IsDropOff(def);
        _tabs.Visible = VillageRules.Trains(def); // 0.32: a storehouse has only the stockpile
        _tab = VillageRules.Trains(def) ? _lastTab : TabStock;
        StyleTabs();
        if (!same)
        {
            _count = 1;
            _takeCount = 1;
            if (_takeKey != null && !VillageRules.CanWithdraw(_takeKey)) _takeKey = null;
        }
        HookInventoryWindow();
        Visible = true;
        _dirty = true;
        _rangeCheck = 0.25;
        _baseTrained = -1;
        StampTraining(b);
        FitPageHeight(); // 0.32
        Refresh();
        Place();
        if (!same) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        if (_drinking) Send(new TownDrinkCommand(_drinkBuilding, true)); // 0.13: leaving the window stops drinking
        Visible = false;
        _jobsPopup.Visible = false; // 0.13: closes with the window
        _rulesPopup.Visible = false; // 0.17
        BuildingId = 0;
        UnhookInventoryWindow();
        AudioManager.Play(Sfx.InventoryClose);
    }

    void HookInventoryWindow()
    {
        var inv = GetParent()?.GetNodeOrNull<InventoryWindow>("Inventory");
        if (inv != null) // 0.32: Shift/Ctrl+click on an inventory slot puts it into the stockpile
        {
            inv.QuickMove = DepositStack;
            inv.QuickMoveOne = DepositOne;
            inv.QuickMoveHint = "Shift+Klick: Stapel einlagern · Strg+Klick: ein Stück";
        }
        if (inv == _inventoryWindow) return;
        UnhookInventoryWindow();
        _inventoryWindow = inv;
        if (inv != null) inv.Closed += Close;
    }

    void UnhookInventoryWindow()
    {
        if (_inventoryWindow == null) return;
        if (_inventoryWindow.QuickMove == DepositStack) _inventoryWindow.QuickMove = null; // 0.32
        if (_inventoryWindow.QuickMoveOne == DepositOne) _inventoryWindow.QuickMoveOne = null;
        if (_inventoryWindow.QuickMove == null) _inventoryWindow.QuickMoveHint = null;
        _inventoryWindow.Closed -= Close;
        _inventoryWindow = null;
    }

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible) return;
        _rangeCheck -= delta;
        if (_rangeCheck <= 0)
        {
            _rangeCheck = 0.25;
            var b = _store?.Get(BuildingId);
            var def = BuildingDatabase.Get(b?.Def);
            double range = GameAuthority.StationRange + Math.Max(def?.SizeX ?? 1, def?.SizeZ ?? 1) * 0.5 + 1.0;
            if (b == null || b.Construction != null || (GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p
                && StationRules.Distance(b, p.WorldX, p.WorldZ) > range))
            {
                Close();
                return;
            }
        }
        _jobsTimer -= delta;
        if (_jobsTimer <= 0)
        {
            _jobsTimer = 1.0; // worker counts and capacities change without a village event
            _dirty = true;
        }
        FitPageHeight(); // 0.32
        if (_dirty) Refresh();
        UpdateProgress();
        UpdateDrink();
        Place();
    }

    void Place()
    {
        var inv = _inventoryWindow != null && _inventoryWindow.IsOpen ? _inventoryWindow.PanelRect : new Rect2();
        WindowPlacement.CenterAvoiding(_panel, GetViewportRect().Size, inv);
        if (_jobsPopup.Visible) _jobsPopup.PlaceOver(_panel.GetRect(), GetViewportRect().Size); // 0.13
        if (_rulesPopup.Visible) _rulesPopup.PlaceOver(_panel.GetRect(), GetViewportRect().Size); // 0.17
    }

    // ---------------------------------------------------------------- content

    int Team => VillageRules.LocalTeam;

    void Refresh()
    {
        _dirty = false;
        var b = _store?.Get(BuildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || def == null || _village == null) return;
        RefreshStock();
        RefreshTake();
        RefreshDeposit();
        if (VillageRules.Trains(def))
        {
            RefreshTraining(b, def);
            RefreshJobs();
            RefreshDrink();
            RefreshAlarm();
        }
        else _status.Text = "";
    }

    int Capacity(string key) => _store == null ? int.MaxValue : TechRules.StorageCapacity(_store.All, _session?.Tech, Team, key); // 0.15: with the research bonus

    /// <summary>0.14: true while own workers shelter in the town centre (the authority's alarm order).</summary>
    public bool AlarmOn => (_session?.Units?.All ?? Array.Empty<Unit>()).Any(u => u.Team == Team && u.Order == UnitOrder.Flee && u.Want == "alarm");

    /// <summary>Rectangle of the alarm button (tests).</summary>
    public Rect2 AlarmButtonRect => _alarm.GetGlobalRect();

    void RefreshAlarm()
    {
        bool on = AlarmOn;
        _alarm.Text = on ? "Entwarnung" : "Alarm";
        _alarm.TooltipText = on ? "Die Arbeiter gehen wieder an ihre Arbeit" : "Alle Arbeiter laufen zum Dorfzentrum und warten dort (heilen schneller)";
        _alarm.Disabled = _session?.Actions == null;
    }

    void RefreshJobs()
    {
        var table = _village.JobsOf(Team);
        var counts = new int[JobRules.CategoryCount];
        foreach (var u in _session?.Units?.All ?? (IEnumerable<Unit>)Array.Empty<Unit>())
            if (u.Team == Team && JobRules.CategoryOf(u, id => BuildingDatabase.Get(_store.Get(id)?.Def)) is { } c) counts[(int)c]++;
        var parts = new List<string>();
        var summary = new List<string>();
        var prios = new int[JobRules.CategoryCount];
        for (int i = 0; i < JobRules.CategoryCount; i++)
        {
            var cat = (JobCategory)i;
            int p = JobRules.Priority(table, cat);
            prios[i] = p;
            parts.Add($"{JobRules.NameOf(cat)} {JobRules.PriorityText(p)} {counts[i]}");
            summary.Add($"{JobRules.NameOf(cat)} {JobRules.PriorityText(p)}");
        }
        _jobsPopup.ShowState(prios, counts, _session?.Actions != null);
        // 0.17: a holding rule sets the priority of a category ("Holz Sehr hoch (Regel)"); the level line and the rules window.
        var rules = _village.RulesOf(Team);
        var ov = IntelligenceRules.Overrides(rules, rules?.Level ?? IntelligenceRules.BaseLevel);
        for (int i = 0; i < JobRules.CategoryCount; i++)
            if (ov[i] >= 0) summary[i] = $"{JobRules.NameOf((JobCategory)i)} {JobRules.PriorityText(ov[i])} (Regel)";
        int intelLevel = rules?.Level ?? IntelligenceRules.BaseLevel;
        _intelLine.Text = IntelligenceRules.Summary(rules) + "\n" + IntelligenceRules.Description(intelLevel); // 0.30: what the level means
        _intelLine.TooltipText = IntelligenceRules.Tooltip(rules); // 0.30: start of the world and the next level
        _rulesPopup.ShowState(rules, _session?.Actions != null);
        _jobsSummary.Text = "Arbeitsverteilung: " + string.Join(" · ", summary);
        JobsText = string.Join(" | ", parts);
    }

    /// <summary>0.13: a choice in the JobsPopup.</summary>
    void ChoosePriority(JobCategory cat, int priority)
    {
        Send(new JobPriorityCommand(JobRules.KeyOf(cat), Math.Clamp(priority, 0, JobRules.MaxPriority)));
        AudioManager.Play(Sfx.UiClick);
    }

    void JobsPressed()
    {
        _rulesPopup.Close(); // 0.17: one window at a time
        _jobsPopup.Toggle();
        AudioManager.Play(Sfx.UiClick);
        _dirty = true;
    }

    void RefreshStock()
    {
        int foodPoints = _village.Count(Team, VillageRules.Food); // 0.15: one "Nahrung" row (sum) above the real food items
        var items = _village.Of(Team).Where(kv => kv.Value > 0 && kv.Key != VillageRules.Food)
            .Append(new KeyValuePair<string, int>(VillageRules.Food, foodPoints)).Where(kv => kv.Value > 0)
            .OrderBy(kv => Array.IndexOf(VillageRules.BarKeys, kv.Key) is int i && i >= 0 ? i : 99)
            .ThenBy(kv => VillageRules.NameOf(kv.Key)).ToList();
        _stockEmpty.Visible = items.Count == 0;
        int capItems = Capacity("item.wood"), capFood = Capacity(FoodRules.Bread), capWater = Capacity(VillageRules.Water);
        // 0.32: every food item has its own (lower) limit; Nahrung is only their sum.
        _capText.Text = capItems == int.MaxValue ? "" : $"Platz je Rohstoff: {UiTheme.Number(capItems)} · je Lebensmittel: {UiTheme.Number(capFood)} · Wasser: {UiTheme.Number(capWater)} (jedes Lager erweitert ihn)";
        _capText.Visible = _capText.Text.Length > 0;
        // 0.13: the rows are buttons (select for "Entnehmen") and stay while their key stays, so a click is never
        // lost to the periodic refresh. 0.31: grouped by top category (StockCategories); the Nahrung row is the
        // group's header and unfolds to the single foods.
        var keys = items.Select(kv => kv.Key).ToHashSet();
        foreach (var gone in _stockRows.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _stockRows[gone].GetParent()?.RemoveChild(_stockRows[gone]);
            _stockRows[gone].QueueFree();
            _stockRows.Remove(gone);
        }
        if (_takeKey != null && !keys.Contains(_takeKey)) _takeKey = null;
        var counts = items.ToDictionary(kv => kv.Key, kv => kv.Value);
        var groups = StockCategories.Group(items.Select(kv => kv.Key)
            .OrderBy(k => k == VillageRules.Food ? 0 : 1)
            .ThenBy(k => VillageRules.IsFood(k) ? -(long)counts[k] * VillageRules.FoodValue(k) : 0)); // foods: the biggest share first
        var shown = groups.Select(g => g.Category).ToHashSet();
        foreach (var (cat, g) in _stockGroups) g.Box.Visible = shown.Contains(cat);
        int groupIndex = 0;
        foreach (var (cat, groupKeys) in groups)
        {
            var g = StockGroup(cat);
            _stock.MoveChild(g.Box, groupIndex++);
            bool food = cat == StockCategories.Food;
            g.Header.Visible = !food; // the Nahrung row is its own header
            int index = 0;
            foreach (var key in groupKeys)
            {
                int n = counts[key];
                if (!_stockRows.TryGetValue(key, out var row))
                {
                    row = StockRow(key);
                    _stockRows[key] = row;
                }
                Container parent = key == VillageRules.Food ? g.Box : g.Grid;
                if (row.GetParent() != parent)
                {
                    row.GetParent()?.RemoveChild(row);
                    parent.AddChild(row);
                }
                if (key == VillageRules.Food) g.Box.MoveChild(row, 1); // below the (hidden) header, above the foods
                else g.Grid.MoveChild(row, index++);
                int cap = Capacity(key); // 0.32: every food item has its own cap; the Nahrung row (sum) has none
                if (key == VillageRules.Food)
                {
                    row.TooltipText = (_foodOpen ? "Klick: Lebensmittel zuklappen" : "Klick: alle Lebensmittel einzeln zeigen")
                        + "\nSumme aller Lebensmittel in Nahrungspunkten:\n" + VillageRules.FoodBreakdown(_village.Of(Team))
                        + $"\nJedes Lebensmittel hat ein eigenes Limit ({UiTheme.Number(Capacity(FoodRules.Bread))} Stück je Sorte)."; // 0.32
                    if (row.GetNodeOrNull<Label>("Line/Name") is { } name) name.Text = (_foodOpen ? "▾ " : "▸ ") + VillageRules.NameOf(key);
                }
                double fill = StorageRules.Fill(n, cap);
                var count = row.GetNode<Label>("Line/Count");
                count.Text = StorageRules.Text(n, cap);
                count.AddThemeColorOverride("font_color", fill >= 1 ? new Color(1f, 0.45f, 0.4f) : fill >= 0.9 ? UiTheme.Warning : UiTheme.Text);
                row.CustomMinimumSize = new Vector2(RowWidth, 30); // 0.32: fixed (long names are cut, the tooltip has them), so the window keeps its width
                bool selected = key == _takeKey;
                row.AddThemeStyleboxOverride("normal", selected ? RowSelected : RowNormal);
                row.AddThemeStyleboxOverride("hover", selected ? RowSelected : RowHover);
            }
            g.Grid.Visible = !food || _foodOpen;
        }
    }

    /// <summary>0.31: the box of a top category: a small header and a two-column grid of rows.</summary>
    (VBoxContainer Box, Label Header, GridContainer Grid) StockGroup(string category)
    {
        if (_stockGroups.TryGetValue(category, out var g)) return g;
        var box = CraftingStyle.Quiet(UiTheme.VBox(2));
        box.Name = "Group_" + category;
        var header = CraftingStyle.Text(category, 13, UiTheme.AccentHover, bold: true);
        header.Name = "Header";
        box.AddChild(header);
        var grid = new GridContainer { Name = "Grid", Columns = 2, MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 4);
        box.AddChild(grid);
        _stock.AddChild(box);
        g = (box, header, grid);
        _stockGroups[category] = g;
        return g;
    }

    static StyleBoxFlat RowNormal => UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 4, 2);
    static StyleBoxFlat RowHover => UiTheme.Box(new Color(1, 1, 1, 0.07f), 6, null, 0, 4, 2);
    static StyleBoxFlat RowSelected => UiTheme.Box(UiTheme.Accent with { A = 0.35f }, 6, UiTheme.AccentHover with { A = 0.7f }, 1, 4, 2);

    /// <summary>0.13: one stockpile entry (icon, name, count) as a flat button; real items can be selected for "Entnehmen".</summary>
    Button StockRow(string key)
    {
        bool takeable = VillageRules.CanWithdraw(key);
        var row = new Button { Name = "Row_" + key, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(RowWidth, 30) };
        row.AddThemeStyleboxOverride("normal", RowNormal);
        row.AddThemeStyleboxOverride("hover", RowHover);
        row.AddThemeStyleboxOverride("pressed", RowSelected);
        row.AddThemeStyleboxOverride("disabled", RowNormal);
        row.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        row.Disabled = !takeable && key != VillageRules.Food; // 0.31: the Nahrung row folds and unfolds
        row.MouseDefaultCursorShape = takeable || key == VillageRules.Food ? CursorShape.PointingHand : CursorShape.Arrow;
        row.TooltipText = takeable ? $"{VillageRules.NameOf(key)} auswählen, um es ins Inventar zu nehmen"
            : key == VillageRules.Water ? "Wasser trinkst du am Dorfbrunnen (unten); Brunnen füllen es auf"
            : "Summe aller Lebensmittel in Nahrungspunkten – die einzelnen Lebensmittel kannst du entnehmen";
        row.Pressed += () => SelectTake(key);
        var line = CraftingStyle.Quiet(UiTheme.HBox(4));
        line.Name = "Line";
        line.SetAnchorsPreset(LayoutPreset.FullRect);
        line.OffsetLeft = 3;
        line.OffsetRight = -3;
        row.AddChild(line);
        var icon = CraftingStyle.Icon(VillageRules.IconItemOf(key), 22);
        icon.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(icon);
        var name = CraftingStyle.Text(VillageRules.NameOf(key), 14, UiTheme.Text);
        name.Name = "Name";
        name.CustomMinimumSize = new Vector2(40, 0);
        name.ClipText = true; // 0.32: the row has a fixed width
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(name);
        var count = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        count.Name = "Count";
        count.CustomMinimumSize = new Vector2(62, 0);
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(count);
        return row;
    }

    void SelectTake(string key)
    {
        if (key == VillageRules.Food) // 0.31: unfold / fold the single foods
        {
            _foodOpen = !_foodOpen;
            _dirty = true;
            AudioManager.Play(Sfx.UiClick);
            return;
        }
        if (!VillageRules.CanWithdraw(key)) return;
        if (_takeKey != key) _takeCount = 1;
        _takeKey = key;
        _dirty = true;
        AudioManager.Play(Sfx.UiClick);
    }

    void RefreshTake()
    {
        bool can = _takeKey != null && VillageRules.CanWithdraw(_takeKey);
        if (!can)
        {
            _takeTitle.Text = "Entnehmen";
            _takeInfo.Text = "Klicke oben auf einen Rohstoff, um ihn ins Inventar zu nehmen.";
            _takeAmount.SetMax(0);
            _takeAmount.SetEnabled(false);
            _take.Disabled = true;
            _take.Text = "Entnehmen";
            return;
        }
        int stock = _village.Count(Team, _takeKey);
        int space = _inventory?.SpaceFor(_takeKey) ?? 0;
        int max = Math.Min(stock, space);
        _takeTitle.Text = $"{VillageRules.NameOf(_takeKey)} entnehmen";
        _takeCount = Math.Clamp(_takeCount, 1, Math.Max(1, max));
        _takeAmount.SetEnabled(max > 0);
        _takeAmount.SetMax(max);
        _takeAmount.SetValue(_takeCount);
        _takeInfo.Text = space <= 0 ? "Kein Platz im Inventar." : $"Im Lager {UiTheme.Number(stock)} · Platz im Inventar {UiTheme.Number(space)}";
        _takeInfo.AddThemeColorOverride("font_color", space <= 0 ? UiTheme.Warning : UiTheme.TextDim);
        _take.Disabled = max <= 0 || _session?.Actions == null;
        _take.Text = max > 0 ? $"{_takeCount} entnehmen" : "Entnehmen";
    }

    void RefreshDrink()
    {
        var b = _store?.Get(BuildingId);
        _drinkColumn.Visible = VillageRules.CanDrinkAt(BuildingDatabase.Get(b?.Def)) && _session?.NeedsEnabled != false;
        if (!_drinkColumn.Visible) return;
        float water = _session?.Vitals?.Water ?? PlayerVitals.Max;
        bool room = VitalsRules.HasRoom(water);
        bool stock = _village.Count(Team, VillageRules.Water) > 0;
        bool atWell = !VillageRules.TownCentreDrinkAllowed(_store?.All, Team); // 0.31: once there is a well, the hero drinks there
        _drink.Text = _drinking ? "Aufhören" : "Trinken";
        _drink.Disabled = _session?.Actions == null || (!_drinking && (!room || !stock || atWell));
        _drink.TooltipText = _drinking ? "Mit dem Trinken aufhören" : atWell ? VillageRules.TextUseWell : !room ? "Du hast keinen Durst"
            : !stock ? VillageRules.TextNoWaterStock + " – baue einen Brunnen und gib ihm einen Arbeiter"
            : "Aus dem Wasservorrat trinken – dauert ein paar Sekunden, Weggehen bricht ab";
        UpdateDrink();
    }

    /// <summary>Water bar and text; while drinking extrapolated from the start event (the authority reports about once a second).</summary>
    void UpdateDrink()
    {
        if (!_drinkColumn.Visible) return;
        float water = _session?.Vitals?.Water ?? PlayerVitals.Max;
        if (_drinking)
            water = Math.Max(water, Math.Min(PlayerVitals.Max, _drinkWater + (float)(_drinkRate * (Time.GetTicksMsec() / 1000.0 - _drinkSince))));
        _drinkBar.Value = water / PlayerVitals.Max;
        int stock = _village?.Count(Team, VillageRules.Water) ?? 0;
        string text = _drinking ? $"Du trinkst … dein Wasser {water:0} / {PlayerVitals.Max:0} · Vorrat {stock} Wasser"
            : !VillageRules.TownCentreDrinkAllowed(_store?.All, Team) ? $"Dein Wasser {water:0} / {PlayerVitals.Max:0}.\n{VillageRules.TextUseWell} (kostenlos)." // 0.31
            : !VitalsRules.HasRoom(water) ? $"Dein Wasser {water:0} / {PlayerVitals.Max:0} – du hast keinen Durst. Vorrat: {stock} Wasser."
            : stock <= 0 ? $"Dein Wasser {water:0} / {PlayerVitals.Max:0} – {VillageRules.TextNoWaterStock}. Brunnen füllen den Vorrat."
            : $"Dein Wasser {water:0} / {PlayerVitals.Max:0} – trinke aus dem Wasservorrat ({stock} Wasser), es dauert ein paar Sekunden.";
        if (_drinkText.Text != text) _drinkText.Text = text;
    }

    void RefreshDeposit()
    {
        var parts = new List<string>();
        foreach (var item in (_inventory?.ToData() ?? new List<SlotData>()).Where(s => s != null && s.Count > 0).Select(s => s.Item).Distinct())
        {
            if (!VillageRules.CanDeposit(item)) continue;
            int n = _inventory.Count(item);
            int per = VillageRules.FoodValue(item);
            parts.Add(VillageRules.IsFood(item) ? $"{n} {ItemDatabase.NameOf(item)} (= {n * per} Nahrung)" : $"{n} {ItemDatabase.NameOf(item)}");
        }
        if (_inventory != null) // 0.13: unused spare tools (the best of each class stays with the hero)
            for (int i = 0; i < _inventory.SlotCount; i++)
                if (VillageRules.IsSpareTool(_inventory, i)) parts.Add($"1 {ItemDatabase.NameOf(_inventory[i].Item)}");
        _depositInfo.Text = parts.Count == 0 ? "Nichts zum Einlagern im Inventar." : "Aus dem Inventar: " + string.Join(", ", parts);
        _deposit.Disabled = parts.Count == 0 || _session?.Actions == null;
    }

    void RefreshTraining(Building b, BuildingDef def)
    {
        var t = b.Training ?? new TrainingState();
        var cost = def.TrainCost ?? new List<BuildCost>();
        _trainCost.Text = $"Kosten: {VillageRules.CostText(cost)} · {CraftingStyle.Seconds(def.TrainSeconds)} je Arbeiter";
        var (workers, cap) = _village.Population(Team);
        int queued = VillageRules.Queued(_store.All, Team);
        _population.Text = $"Arbeiter {workers} / {cap}" + (queued > 0 ? $" · {queued} in Ausbildung" : "");
        int max = Math.Min(VillageRules.MaxQueue - t.Queued, cap - workers - queued);
        foreach (var k in cost)
            if (k.Amount > 0) max = Math.Min(max, _village.Count(Team, k.Item) / k.Amount);
        max = Math.Max(0, max);
        _count = Math.Clamp(_count, 1, Math.Max(1, max));
        _amount.SetEnabled(max > 0);
        _amount.SetMax(max);
        _amount.SetValue(_count);
        string reason = "";
        if (t.Queued >= VillageRules.MaxQueue) reason = $"{VillageRules.TextQueueFull} (höchstens {VillageRules.MaxQueue}).";
        else if (cap - workers - queued <= 0) reason = VillageRules.TextNoRoom + ".";
        else if (max <= 0)
            reason = "Dem Dorf fehlen: " + string.Join(", ", cost.Where(k => _village.Count(Team, k.Item) < k.Amount)
                .Select(k => $"{k.Amount - _village.Count(Team, k.Item)} {VillageRules.NameOf(k.Item)}"));
        _train.Disabled = max <= 0 || _session?.Actions == null;
        _train.Text = max > 0 && _count > 1 ? $"{_count} ausbilden" : "Ausbilden";
        _reason.Text = reason;
        _reason.Visible = reason.Length > 0;
        _queueText.Text = t.Queued > 0 ? $"In Ausbildung: {t.Queued}" + (t.Status.Length > 0 ? $" · {t.Status}" : "") : "Niemand in Ausbildung";
        _cancel.Visible = t.Queued > 0;
        _progress.Visible = t.Queued > 0;
        _status.Text = t.Status ?? "";
        _status.AddThemeColorOverride("font_color", t.Status?.Length > 0 ? UiTheme.Warning : UiTheme.TextDim);
    }

    void UpdateProgress()
    {
        var b = _store?.Get(BuildingId);
        var def = BuildingDatabase.Get(b?.Def);
        var t = b?.Training;
        if (t == null || t.Queued <= 0 || def == null || !_progress.Visible) return;
        if (t.Trained != _baseTrained) StampTraining(b);
        double running = t.Status?.Length > 0 ? 0 : Math.Max(0, Time.GetTicksMsec() / 1000.0 - _stateTime);
        double seconds = Math.Max(0.1, def.TrainSeconds);
        // Wait at the end until the authority reports the worker (no jump back to an earlier value).
        double value = Math.Clamp(Math.Max(t.Progress, _baseProgress + running) / seconds, 0, 0.995);
        _shownProgress = Math.Max(_shownProgress, value);
        _progress.Value = _shownProgress;
    }

    /// <summary>Value of the training bar 0..1 (tour checks that it never runs backwards).</summary>
    internal double TrainingBarValue => _progress.Visible ? _progress.Value : -1;

    /// <summary>Remembers the training state that just arrived; a new worker in training starts the bar from its value.</summary>
    void StampTraining(Building b)
    {
        var t = b?.Training;
        _stateTime = Time.GetTicksMsec() / 1000.0;
        _baseProgress = t?.Progress ?? 0;
        if (t == null || t.Trained != _baseTrained || t.Queued <= 0)
        {
            _baseTrained = t?.Trained ?? -1;
            _shownProgress = Math.Clamp(_baseProgress / Math.Max(0.1, BuildingDatabase.Get(b?.Def)?.TrainSeconds ?? 1), 0, 1);
        }
    }

    /// <summary>Presses "Alles einlagern" like a click (MP test; pushed clicks can miss an unfocused client window).</summary>
    internal bool PressDeposit()
    {
        if (!IsOpen || _deposit.Disabled) return false;
        DepositPressed();
        return true;
    }

    bool DepositStack(int slot) => DepositSlot(slot, 0);
    bool DepositOne(int slot) => DepositSlot(slot, 1);

    /// <summary>0.32: Shift+click (whole stack, count 0) / Ctrl+click (one item) on an inventory slot while the window is open.</summary>
    bool DepositSlot(int slot, int count)
    {
        if (!IsOpen || _session?.Actions == null || _inventory == null || _inventory[slot].IsEmpty) return false;
        Send(new VillageDepositCommand(BuildingId, null, slot, count));
        AudioManager.Play(Sfx.UiClick);
        return true;
    }

    /// <summary>0.32: Shift+click (count 0) or Ctrl+click (count 1) on an inventory slot as the inventory window hands it over (tests, MP).</summary>
    internal bool PressDepositSlot(int slot, int count) => DepositSlot(slot, count);

    void DepositPressed()
    {
        Send(new VillageDepositCommand(BuildingId));
        AudioManager.Play(Sfx.UiClick);
    }

    void TrainPressed()
    {
        Send(new TrainUnitCommand(BuildingId, Math.Max(1, _count)));
        AudioManager.Play(Sfx.UiClick);
        _count = 1;
    }

    void ResearchPressed()
    {
        var hud = GetParent<Control>();
        Close();
        hud?.GetNodeOrNull<InventoryWindow>("Inventory")?.Close();
        ResearchWindow.Find(hud)?.OpenFor(VillageRules.TownCenter, BuildingId); // 0.31: ages and general techs of this town centre
        AudioManager.Play(Sfx.UiClick);
    }

    /// <summary>0.13: presses "Forschung und Zeitalter" like a click (tests; pushed clicks can miss an unfocused client window).</summary>
    internal bool PressResearch()
    {
        if (!IsOpen || !_research.Visible) return false;
        ResearchPressed();
        return true;
    }

    void TakePressed()
    {
        if (_takeKey == null || _take.Disabled) return;
        Send(new VillageWithdrawCommand(BuildingId, _takeKey, Math.Max(1, _takeCount)));
        AudioManager.Play(Sfx.UiClick);
        _takeCount = 1;
    }

    /// <summary>0.13: selects a stockpile entry and presses "Entnehmen" with that amount (MP test).</summary>
    internal bool PressTake(string key, int count)
    {
        if (!IsOpen || !VillageRules.CanWithdraw(key)) return false;
        SelectTake(key);
        Refresh();
        if (_take.Disabled) return false;
        _takeCount = Math.Clamp(count, 1, Math.Max(1, _takeAmount.Max));
        TakePressed();
        return true;
    }

    void DrinkPressed()
    {
        Send(new TownDrinkCommand(BuildingId, _drinking));
        AudioManager.Play(Sfx.UiClick);
    }

    /// <summary>0.13: presses "Trinken" like a click (MP test).</summary>
    internal bool PressDrink()
    {
        if (!IsOpen || !_drinkColumn.Visible || _drink.Disabled) return false;
        DrinkPressed();
        return true;
    }

    void Send(GameCommand command) => _session?.Actions?.Send(command);
}
