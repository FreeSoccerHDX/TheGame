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
/// </summary>
public partial class VillageWindow : Control
{
    const float ColumnWidth = 300;

    readonly PanelContainer _panel;
    readonly Label _title, _status;
    readonly GridContainer _stock;
    readonly Label _stockEmpty, _depositInfo;
    readonly Button _deposit;
    readonly VBoxContainer _trainColumn;
    readonly Label _trainCost, _population, _queueText, _reason;
    readonly AmountSelector _amount;
    readonly Button _train, _cancel;
    readonly Button _research;
    readonly ProgressBar _progress;
    // 0.12 job board: storage capacity line and the priorities per job category (town centre).
    readonly Label _capText;
    readonly VBoxContainer _jobsColumn;
    readonly Button[] _jobButtons = new Button[JobRules.CategoryCount];
    readonly Label[] _jobCounts = new Label[JobRules.CategoryCount];
    double _jobsTimer;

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
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();
    /// <summary>Screen rectangles of the buttons (tests).</summary>
    public Rect2 DepositRect => _deposit.GetGlobalRect();
    public Rect2 TrainRect => _train.GetGlobalRect();
    public Rect2 CancelRect => _cancel.GetGlobalRect();
    public Rect2 ResearchRect => _research.GetGlobalRect();
    public bool CanTrain => _trainColumn.Visible && !_train.Disabled;
    /// <summary>0.12: screen rectangle of the priority button of a job category (tests).</summary>
    public Rect2 JobButtonRect(JobCategory c) => _jobButtons[(int)c].GetGlobalRect();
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
        _research = CraftingStyle.SmallButton("Forschung", 0, 30, 14); // 0.12: opens the research window (ResearchWindow.cs)
        _research.Name = "Research";
        _research.TooltipText = "Forschung und Zeitalter (Taste T)";
        _research.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _research.Pressed += () =>
        {
            var hud = GetParent<Control>();
            Close();
            hud?.GetNodeOrNull<InventoryWindow>("Inventory")?.Close();
            ResearchWindow.Find(hud)?.Open();
        };
        header.AddChild(_research);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        var body = CraftingStyle.Quiet(UiTheme.HBox(16));
        col.AddChild(body);

        // ---- left: stockpile and "Alles einlagern"
        var left = CraftingStyle.Quiet(UiTheme.VBox(8));
        left.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        body.AddChild(left);
        left.AddChild(CraftingStyle.Text("Dorflager", 15, UiTheme.AccentHover, bold: true));
        var stockBox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        stockBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        left.AddChild(stockBox);
        var stockCol = CraftingStyle.Quiet(UiTheme.VBox(4));
        stockBox.AddChild(stockCol);
        _stock = new GridContainer { Name = "Stock", Columns = 2, MouseFilter = MouseFilterEnum.Ignore };
        _stock.AddThemeConstantOverride("h_separation", 14);
        _stock.AddThemeConstantOverride("v_separation", 4);
        stockCol.AddChild(_stock);
        _stockEmpty = CraftingStyle.Text("Das Dorflager ist leer.", 14, UiTheme.TextDim);
        stockCol.AddChild(_stockEmpty);
        _capText = CraftingStyle.Text("", 12, UiTheme.TextDim);
        _capText.Name = "Capacity";
        _capText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _capText.CustomMinimumSize = new Vector2(ColumnWidth - 24, 0);
        stockCol.AddChild(_capText);
        left.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsVertical = SizeFlags.ExpandFill }));
        _depositInfo = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _depositInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _depositInfo.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        left.AddChild(_depositInfo);
        _deposit = AccentButton("Alles einlagern", 180);
        _deposit.Name = "Deposit";
        _deposit.TooltipText = "Rohstoffe und Nahrung aus deinem Inventar ins Dorflager legen (Werkzeuge und Setzlinge bleiben)";
        _deposit.Pressed += DepositPressed;
        left.AddChild(_deposit);

        // ---- right: worker training (town centre)
        _trainColumn = CraftingStyle.Quiet(UiTheme.VBox(8));
        _trainColumn.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        body.AddChild(_trainColumn);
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

        // ---- third column: job priorities (town centre, 0.12)
        _jobsColumn = CraftingStyle.Quiet(UiTheme.VBox(8));
        _jobsColumn.Name = "Jobs";
        _jobsColumn.CustomMinimumSize = new Vector2(230, 0);
        body.AddChild(_jobsColumn);
        _jobsColumn.AddChild(CraftingStyle.Text("Arbeitsverteilung", 15, UiTheme.AccentHover, bold: true));
        var jobsBox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        jobsBox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        _jobsColumn.AddChild(jobsBox);
        var jcol = CraftingStyle.Quiet(UiTheme.VBox(6));
        jobsBox.AddChild(jcol);
        for (int i = 0; i < JobRules.CategoryCount; i++)
        {
            var cat = (JobCategory)i;
            var row = CraftingStyle.Quiet(UiTheme.HBox(8));
            var name = CraftingStyle.Text(JobRules.NameOf(cat), 14, UiTheme.Text);
            name.CustomMinimumSize = new Vector2(76, 0);
            row.AddChild(name);
            var button = CraftingStyle.SmallButton("Normal", 78, 26, 13);
            button.Name = "Job_" + JobRules.KeyOf(cat);
            button.FocusMode = FocusModeEnum.None;
            button.TooltipText = "Klicken: Vorrang ändern (Aus, Niedrig, Normal, Hoch)";
            button.Pressed += () => CyclePriority(cat);
            _jobButtons[i] = button;
            row.AddChild(button);
            var count = CraftingStyle.Text("0", 13, UiTheme.TextDim);
            count.TooltipText = "Arbeiter in dieser Tätigkeit";
            count.MouseFilter = MouseFilterEnum.Pass;
            _jobCounts[i] = count;
            row.AddChild(count);
            jcol.AddChild(row);
        }
        var hint = CraftingStyle.Text("Untätige Arbeiter suchen sich selbst Arbeit. Ist das Lager voll, ruhen sie sich aus.", 12, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(220, 0);
        _jobsColumn.AddChild(hint);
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
            && ReferenceEquals(_inventory, session?.Inventory)) return;
        Unsubscribe();
        _session = session;
        _store = session?.Buildings;
        _village = session?.Village;
        _inventory = session?.Inventory;
        if (IsInsideTree()) Subscribe();
    }

    void Subscribe()
    {
        if (_store != null) _store.Changed += OnBuildingChanged;
        if (_village != null) _village.Changed += OnVillageChanged;
        if (_inventory != null) _inventory.Changed += OnInventoryChanged;
    }

    void Unsubscribe()
    {
        if (_store != null) _store.Changed -= OnBuildingChanged;
        if (_village != null) _village.Changed -= OnVillageChanged;
        if (_inventory != null) _inventory.Changed -= OnInventoryChanged;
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
        _jobsColumn.Visible = VillageRules.Trains(def);
        _deposit.Visible = _depositInfo.Visible = VillageRules.IsDropOff(def);
        if (!same) _count = 1;
        HookInventoryWindow();
        Visible = true;
        _dirty = true;
        _rangeCheck = 0.25;
        _baseTrained = -1;
        StampTraining(b);
        Refresh();
        Place();
        if (!same) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        BuildingId = 0;
        UnhookInventoryWindow();
        AudioManager.Play(Sfx.InventoryClose);
    }

    void HookInventoryWindow()
    {
        var inv = GetParent()?.GetNodeOrNull<InventoryWindow>("Inventory");
        if (inv == _inventoryWindow) return;
        UnhookInventoryWindow();
        _inventoryWindow = inv;
        if (inv != null) inv.Closed += Close;
    }

    void UnhookInventoryWindow()
    {
        if (_inventoryWindow == null) return;
        _inventoryWindow.Closed -= Close;
        _inventoryWindow = null;
    }

    public override void _Process(double delta)
    {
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
        if (_dirty) Refresh();
        UpdateProgress();
        Place();
    }

    void Place()
    {
        var inv = _inventoryWindow != null && _inventoryWindow.IsOpen ? _inventoryWindow.PanelRect : new Rect2();
        WindowPlacement.CenterAvoiding(_panel, GetViewportRect().Size, inv);
    }

    // ---------------------------------------------------------------- content

    int Team => VillageRules.DefaultTeam;

    void Refresh()
    {
        _dirty = false;
        var b = _store?.Get(BuildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || def == null || _village == null) return;
        RefreshStock();
        RefreshDeposit();
        if (VillageRules.Trains(def))
        {
            RefreshTraining(b, def);
            RefreshJobs();
        }
        else _status.Text = "";
    }

    int Capacity(string key) => _store == null ? int.MaxValue : StorageRules.Capacity(_store.All, Team, key);

    void RefreshJobs()
    {
        var table = _village.JobsOf(Team);
        var counts = new int[JobRules.CategoryCount];
        foreach (var u in _session?.Units?.All ?? (IEnumerable<Unit>)Array.Empty<Unit>())
            if (u.Team == Team && JobRules.CategoryOf(u, id => BuildingDatabase.Get(_store.Get(id)?.Def)) is { } c) counts[(int)c]++;
        var parts = new List<string>();
        for (int i = 0; i < JobRules.CategoryCount; i++)
        {
            var cat = (JobCategory)i;
            int p = JobRules.Priority(table, cat);
            _jobButtons[i].Text = JobRules.PriorityText(p);
            _jobButtons[i].Disabled = _session?.Actions == null;
            _jobButtons[i].AddThemeColorOverride("font_color", p == 0 ? UiTheme.TextDim : p == JobRules.MaxPriority ? UiTheme.Positive : UiTheme.Text);
            _jobCounts[i].Text = counts[i] == 1 ? "1 Arbeiter" : $"{counts[i]} Arbeiter";
            parts.Add($"{JobRules.NameOf(cat)} {JobRules.PriorityText(p)} {counts[i]}");
        }
        JobsText = string.Join(" | ", parts);
    }

    void CyclePriority(JobCategory cat)
    {
        int p = JobRules.Priority(_village?.JobsOf(Team), cat);
        Send(new JobPriorityCommand(JobRules.KeyOf(cat), (p + 1) % (JobRules.MaxPriority + 1)));
        AudioManager.Play(Sfx.UiClick);
    }

    void RefreshStock()
    {
        foreach (var c in _stock.GetChildren())
        {
            _stock.RemoveChild(c);
            c.QueueFree();
        }
        var items = _village.Of(Team).Where(kv => kv.Value > 0)
            .OrderBy(kv => Array.IndexOf(VillageRules.BarKeys, kv.Key) is int i && i >= 0 ? i : 99)
            .ThenBy(kv => VillageRules.NameOf(kv.Key)).ToList();
        _stockEmpty.Visible = items.Count == 0;
        int capItems = Capacity("item.wood"), capFood = Capacity(VillageRules.Food);
        _capText.Text = capItems == int.MaxValue ? "" : $"Platz je Rohstoff: {UiTheme.Number(capItems)} · Nahrung: {UiTheme.Number(capFood)} (jedes Lager erweitert ihn)";
        _capText.Visible = _capText.Text.Length > 0;
        foreach (var (key, n) in items)
        {
            var line = CraftingStyle.Quiet(UiTheme.HBox(6));
            line.AddChild(CraftingStyle.Icon(VillageRules.IconItemOf(key), 24));
            var name = CraftingStyle.Text(VillageRules.NameOf(key), 14, UiTheme.Text);
            name.CustomMinimumSize = new Vector2(70, 0);
            line.AddChild(name);
            int cap = Capacity(key);
            double fill = StorageRules.Fill(n, cap);
            var count = CraftingStyle.Text(StorageRules.Text(n, cap), 15, fill >= 1 ? new Color(1f, 0.45f, 0.4f) : fill >= 0.9 ? UiTheme.Warning : UiTheme.Text, bold: true);
            count.CustomMinimumSize = new Vector2(84, 0);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            line.AddChild(count);
            _stock.AddChild(line);
        }
    }

    void RefreshDeposit()
    {
        var parts = new List<string>();
        foreach (var item in (_inventory?.ToData() ?? new List<SlotData>()).Where(s => s != null && s.Count > 0).Select(s => s.Item).Distinct())
        {
            if (!VillageRules.CanDeposit(item)) continue;
            int n = _inventory.Count(item);
            var (key, per) = VillageRules.KeyOf(item);
            parts.Add(key == VillageRules.Food ? $"{n} {ItemDatabase.NameOf(item)} (= {n * per} Nahrung)" : $"{n} {ItemDatabase.NameOf(item)}");
        }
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

    void Send(GameCommand command) => _session?.Actions?.Send(command);
}
