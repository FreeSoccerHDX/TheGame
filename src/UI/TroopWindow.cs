using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.30 military: window of a troop building (Kaserne: Krieger and Speerträger; Schießstand: Bogenschützen).
/// One card per troop kind (description, values, cost, "Ausbilden" ×1 / ×5 with the reason when not
/// possible), the queue with the progress of the first soldier and "Letzten abbrechen" (refund), the
/// population line (housing, soldiers, upkeep, hungry warning), the rally point ("Sammelpunkt setzen":
/// the next right click on the ground sets it, see UnitView) and "Forschung" (0.37: the research page of the
/// Kriegsakademie; troop buildings no longer research themselves). Shows session.Buildings / Village / Units, so every member of the team sees the same; sends
/// TrainTroopsCommand / TroopCommand("rally"). Child "Troops" of the HUD.
/// </summary>
public partial class TroopWindow : Control, INeedsMouse
{
    static int Team => VillageRules.LocalTeam;

    readonly PanelContainer _panel;
    readonly Label _title, _subtitle, _population, _queueText, _rally;
    readonly VBoxContainer _cards;
    readonly ProgressBar _bar;
    readonly Button _cancel, _rallyButton, _research;
    readonly Dictionary<string, Button> _train = new();
    readonly Dictionary<string, AmountSelector> _counts = new(); // 0.49
    readonly Dictionary<string, Label> _locks = new(); // 0.33: "Benötigt: Forschung …" per card
    readonly Dictionary<string, HFlowContainer> _costs = new(); // 0.49: costs per card in one line with symbols (missing in red)

    WorldSession _session;
    long _building;
    string _shownKey = "";
    double _refresh;

    /// <summary>Building whose next right click on the ground becomes its rally point (0 = none; UnitView reads it).</summary>
    public static long PendingRally { get; set; }
    /// <summary>0.34: the troop building whose window is open (0 = none): UnitView draws its rally point (dotted line and flag).</summary>
    public static long OpenBuilding { get; private set; }

    public bool IsOpen => Visible;
    public long BuildingId => _building;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static TroopWindow Find(Control hud) => hud?.GetNodeOrNull<TroopWindow>("Troops");

    /// <summary>Opens the window for a building (creates it under the HUD on first use).</summary>
    public static TroopWindow OpenFor(Control hud, WorldSession session, long buildingId)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new TroopWindow { Name = "Troops", Visible = false };
            hud.AddChild(w);
        }
        w._session = session;
        w.Open(buildingId);
        return w;
    }

    ScrollContainer _cardScroll;

    /// <summary>0.45: the cards scroll when the window would not fit on the screen.</summary>
    void FitCards()
    {
        float rest = _panel.GetCombinedMinimumSize().Y - _cardScroll.GetCombinedMinimumSize().Y;
        float height = Mathf.Max(160f, Mathf.Min(_cards.GetCombinedMinimumSize().Y, GetViewportRect().Size.Y - rest - Mathf.Max(16f, WindowPlacement.BarBottom(this)) - 8f)) /* 0.49: below the resource bar */;
        if (Mathf.Abs(_cardScroll.CustomMinimumSize.Y - height) < 0.5f) return;
        _cardScroll.CustomMinimumSize = new Vector2(0f, height);
        _panel.ResetSize();
    }

    /// <summary>0.45: crew, range and repairs of the Burg (hidden for other buildings); the game starts the hero's repair.</summary>
    readonly TowerSection _tower = new();
    public TowerSection Tower => _tower;
    public static System.Action<long> RepairPressed { get; set; }

    public TroopWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.AnchorLeft = _panel.AnchorRight = _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        col.CustomMinimumSize = new Vector2(640, 0);
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        _title = CraftingStyle.Text("Kaserne", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        _subtitle = CraftingStyle.Text("Truppen ausbilden", 15, UiTheme.AccentHover);
        _subtitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _subtitle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_subtitle);
        _research = CraftingStyle.SmallButton("Forschung", 110, 30, 14);
        _research.Name = "Research";
        _research.FocusMode = FocusModeEnum.None;
        _research.TooltipText = "Kriegsforschung in der Kriegsakademie:\nneue Truppenarten, Waffen, Rüstung, Pfeile,\nWachtürme, Mauern und der Held."; // 0.37
        _research.Pressed += OpenResearch;
        header.AddChild(_research);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(WikiWindow.Spot()); // 0.49: "?" beside ×
        header.AddChild(close);

        _population = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _population.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_population);

        _cards = CraftingStyle.Quiet(UiTheme.VBox(8));
        _cardScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; // 0.45: four kinds at the Kaserne
        _cards.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _cardScroll.AddChild(_cards);
        col.AddChild(_cardScroll);

        _tower.RepairPressed += id => // 0.45: the Burg: who defends it
        {
            Close();
            RepairPressed?.Invoke(id);
        };
        col.AddChild(_tower);

        var qbox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        qbox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(qbox);
        var qcol = CraftingStyle.Quiet(UiTheme.VBox(6));
        qbox.AddChild(qcol);
        var qrow = CraftingStyle.Quiet(UiTheme.HBox(10));
        qcol.AddChild(qrow);
        var qtitle = CraftingStyle.Text("Warteschlange", 15, UiTheme.AccentHover, bold: true);
        qrow.AddChild(qtitle);
        _queueText = CraftingStyle.Text("", 14, UiTheme.Text);
        _queueText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _queueText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        qrow.AddChild(_queueText);
        _cancel = CraftingStyle.SmallButton("Letzten abbrechen", 150, 28, 13);
        _cancel.Name = "Cancel";
        _cancel.FocusMode = FocusModeEnum.None;
        _cancel.TooltipText = "Der zuletzt eingereihte Soldat wird gestrichen – die Kosten kommen ins Dorflager zurück";
        _cancel.Pressed += () => Send(new TrainTroopsCommand(_building, null, -1));
        qrow.AddChild(_cancel);
        _bar = new ProgressBar { Name = "Progress", MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 10) };
        qcol.AddChild(_bar);
        var rrow = CraftingStyle.Quiet(UiTheme.HBox(10));
        qcol.AddChild(rrow);
        _rally = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _rally.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rally.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        rrow.AddChild(_rally);
        _rallyButton = CraftingStyle.SmallButton("Sammelpunkt setzen", 170, 28, 13);
        _rallyButton.Name = "Rally";
        _rallyButton.FocusMode = FocusModeEnum.None;
        _rallyButton.TooltipText = "Dein Held nimmt die Sammelfahne in die Hand.\nDanach Linksklick auf den Boden: Dort steckt die Fahne,\nneue Truppen laufen dorthin. Rechtsklick oder Esc bricht ab.\nSolange dieses Fenster offen ist, zeigt eine gepunktete Linie den Sammelpunkt.";
        _rallyButton.Pressed += () =>
        {
            PendingRally = _building;
            Close();
        };
        rrow.AddChild(_rallyButton);
    }

    void Open(long buildingId)
    {
        bool was = Visible;
        _building = buildingId;
        Visible = true;
        OpenBuilding = buildingId; // 0.34
        _shownKey = "";
        Refresh();
        FitCards();
        WindowPlacement.CenterAvoiding(_panel, GetViewportRect().Size, new Rect2());
        if (!was) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OpenBuilding = 0; // 0.34
        AudioManager.Play(Sfx.InventoryClose);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (_session?.Actions == null || Building == null)
        {
            Close();
            return;
        }
        _refresh -= delta;
        if (_refresh <= 0)
        {
            _refresh = 0.2;
            Refresh();
        }
        FitCards();
        WindowPlacement.CenterAvoiding(_panel, GetViewportRect().Size, new Rect2());
    }

    /// <summary>0.40: the hero stands too far away to train here (the window shows the queue only; RemoteView).</summary>
    public bool OutOfReach { get; private set; }

    Building Building => _session?.Buildings?.Get(_building);

    void Refresh()
    {
        var b = Building;
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || def == null) return;
        var kinds = MilitaryRules.TrainedAt(def.Id).ToList();
        string key = def.Id + "|" + string.Join(",", kinds.Select(k => k.Id));
        if (key != _shownKey)
        {
            _shownKey = key;
            BuildCards(kinds);
        }
        _title.Text = def.Name;
        _tower.Show(b, _session); // 0.45
        _subtitle.Text = string.Join(", ", kinds.Select(k => k.Plural)) + " ausbilden";
        _research.Visible = WarAcademyRules.Techs().Count > 0; // 0.37: always the Kriegsakademie's page

        var buildings = _session.Buildings.All;
        var (workers, cap) = _session.Village?.Population(Team) ?? (0, 0);
        int soldiers = _session.Units?.All.Count(u => u.Team == Team && MilitaryRules.IsSoldier(u)) ?? 0;
        int allQueued = VillageRules.Queued(buildings, Team) + MilitaryRules.Queued(buildings, Team);
        int upkeep = _session.Units == null ? 0 : MilitaryRules.Upkeep(_session.Units.All.Where(u => u.Team == Team && MilitaryRules.IsSoldier(u)));
        int food = _session.Village?.Count(Team, VillageRules.Food) ?? 0;
        string pop = $"Bewohner {workers} / {cap} (davon {Plural.Soldiers(soldiers)}) · Unterhalt {upkeep} Nahrung pro Minute · Nahrung im Lager {food}";
        if (upkeep > food) pop += " · Achtung: die Nahrung reicht nicht für den Unterhalt";
        _population.Text = pop;
        _population.AddThemeColorOverride("font_color", upkeep > food ? UiTheme.Danger : UiTheme.TextDim);

        OutOfReach = RemoteView.OutOfReach(this, b, RemoteView.VillageRange(def)); // 0.40: the authority trains only with the hero nearby
        var q = b.Troops;
        int queued = q?.Queue?.Count ?? 0;
        var purse = PaySource.Of(_session.Village, Team, _session.Inventory); // 0.39: stockpile, then the own backpack
        foreach (var k in kinds)
        {
            if (!_train.TryGetValue(k.Id, out var btn) || !IsInstanceValid(btn)) continue;
            string problem = MilitaryRules.TrainProblem(k, queued, workers, allQueued, cap, purse);
            if (b.Construction != null) problem = "Noch im Bau";
            if (VillageRules.TeamOf(b) != Team) problem = DiplomacyRules.TextNotYours;
            string locked = MilitaryRules.TroopLock(k, _session.Tech?.Of(Team));
            if (locked != null && problem != DiplomacyRules.TextNotYours)
                problem = $"{k.Name} ist noch nicht freigeschaltet.\n{locked}\n(Knopf „Forschung“ oben rechts: Kriegsakademie)"; // 0.33 unlocks, 0.37 academy
            if (OutOfReach && locked == null && problem != DiplomacyRules.TextNotYours) problem = RemoteView.TextFar + "\n" + RemoteView.TipTrainFar; // 0.40
            if (_locks.TryGetValue(k.Id, out var lockLabel) && IsInstanceValid(lockLabel))
            {
                lockLabel.Visible = locked != null;
                lockLabel.Text = locked ?? "";
            }
            var costRows = TableRules.CostRows(k.Cost, purse.Have); // 0.36: what the village has / needs
            // 0.49: a grey button says why on the card (no room to live, full queue); missing goods are red in the cost line.
            if (locked == null && problem != null && !OutOfReach && lockLabel != null && IsInstanceValid(lockLabel) && TableRules.AllThere(costRows))
            {
                lockLabel.Visible = true;
                lockLabel.Text = problem;
            }
            _counts.TryGetValue(k.Id, out var count);
            if (count != null)
            {
                count.SetMax(problem != null ? 0 : MilitaryRules.TrainMax(k, queued, workers, allQueued, cap, purse));
                count.SetEnabled(problem == null);
            }
            int n = count?.Value ?? 1;
            if (_weapons.TryGetValue(k.Id, out var w) && IsInstanceValid(w.Label)) w.Label.Text = WeaponText(k, w.Need); // 0.49
            if (_costs.TryGetValue(k.Id, out var line) && IsInstanceValid(line)) CostLine(line, k.Cost, n, purse);
            btn.Text = n > 1 ? $"{n} ausbilden" : "Ausbilden";
            btn.Disabled = problem != null;
            string table = UiTables.Rich(costRows);
            btn.TooltipText = problem == null ? $"{k.Name} ausbilden ({k.TrainSeconds:0} s):\n{table}"
                : TableRules.AllThere(costRows) ? problem
                : problem.StartsWith(PayRules.TextMissing) ? $"{k.Name} ausbilden ({k.TrainSeconds:0} s):\n{table}" // 0.52.1: the red row says it
                : $"{problem}\n{table}";
        }

        if (queued == 0)
        {
            _queueText.Text = "Niemand in Ausbildung.";
            _bar.Value = 0;
        }
        else
        {
            var first = MilitaryRules.Get(q.Queue[0]);
            var names = q.Queue.GroupBy(id => id).Select(g => $"{g.Count()}× {MilitaryRules.Get(g.Key)?.Name ?? g.Key}");
            string status = string.IsNullOrEmpty(q.Status) ? "" : $" – {q.Status}";
            _queueText.Text = string.Join(", ", names) + status;
            _bar.Value = first == null ? 0 : Math.Clamp(q.Progress / Math.Max(0.1, first.TrainSeconds), 0, 1);
        }
        _cancel.Disabled = queued == 0 || OutOfReach;
        if (OutOfReach) _queueText.Text = RemoteView.TextFar + " · " + _queueText.Text;
        _rally.Text = q?.Rally == true ? $"Sammelpunkt: gesetzt ({q.RallyX:0}, {q.RallyZ:0}) – Fahne in der Welt" : "Sammelpunkt: keiner – neue Truppen bleiben am Gebäude";
        if (q?.Rally != true && def.Id == MilitaryRules.ArcheryRange) _rally.Text = "Sammelpunkt: keiner – neue Truppen bleiben am Schießstand";
        if (q?.Rally != true && def.Id == MilitaryRules.Stable) _rally.Text = "Sammelpunkt: keiner – neue Truppen bleiben am Stall";
        if (q?.Rally != true && CastleRules.IsCastle(def)) _rally.Text = "Sammelpunkt: keiner – neue Truppen bleiben an der Burg"; // 0.45
        _rallyButton.Text = q?.Rally == true ? "Sammelpunkt versetzen" : "Sammelpunkt setzen"; // 0.34
    }

    void BuildCards(List<TroopDef> kinds)
    {
        foreach (var c in _cards.GetChildren()) c.QueueFree();
        _train.Clear();
        _locks.Clear();
        _costs.Clear();
        _weapons.Clear();
        _counts.Clear();
        foreach (var k in kinds)
        {
            var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, Name = k.Id };
            box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
            _cards.AddChild(box);
            var row = CraftingStyle.Quiet(UiTheme.HBox(12));
            box.AddChild(row);
            var text = CraftingStyle.Quiet(UiTheme.VBox(2));
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(text);
            text.AddChild(CraftingStyle.Text(k.Name, 17, UiTheme.Text, bold: true));
            var desc = CraftingStyle.Text(k.Description, 13, UiTheme.TextDim);
            desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            text.AddChild(desc);
            text.AddChild(CraftingStyle.Text(MilitaryRules.StatsText(k), 13, UiTheme.Text));
            if (k.Id == MilitaryRules.Archer) text.AddChild(CraftingStyle.Text(CraftSources.TextArchersNoArrows, 12, UiTheme.TextDim)); // 0.40
            text.AddChild(CraftingStyle.Text($"Dauer {k.TrainSeconds:0} s · Unterhalt {k.Upkeep} Nahrung/min · Kosten", 13, UiTheme.AccentHover));
            var costs = new HFlowContainer { Name = "Costs", MouseFilter = MouseFilterEnum.Ignore };
            costs.AddThemeConstantOverride("h_separation", 12);
            text.AddChild(costs);
            _costs[k.Id] = costs;
            if (string.Join(" und ", k.Cost.Where(c => GearRules.IsVillageWeapon(c.Item)).Select(c => $"{ItemDatabase.Amount(c.Item, c.Amount)}")) is { Length: > 0 } weapons) // 0.34: troops need a weapon from the stockpile
            {
                var wl = CraftingStyle.Text("", 12, UiTheme.TextDim);
                _weapons[k.Id] = (wl, weapons);
                wl.Name = "WeaponNeed";
                wl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                text.AddChild(wl);
            }
            var lockText = CraftingStyle.Text("", 13, UiTheme.Danger, bold: true);
            lockText.Name = "Lock";
            lockText.Visible = false;
            text.AddChild(lockText);
            _locks[k.Id] = lockText;
            var buttons = CraftingStyle.Quiet(UiTheme.VBox(6));
            buttons.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(buttons);
            var count = new AmountSelector(compact: true);
            count.Changed += _ => Refresh();
            buttons.AddChild(count);
            _counts[k.Id] = count;
            var one = CraftingStyle.SmallButton("Ausbilden", 110, 30, 14);
            one.Name = "Train";
            one.FocusMode = FocusModeEnum.None;
            one.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover with { A = 0.6f }, 1, 12, 3));
            one.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1, 12, 3));
            string id = k.Id;
            one.Pressed += () => Send(new TrainTroopsCommand(_building, id, count.Value));
            buttons.AddChild(one);
            _train[k.Id] = one;
        }
    }

    /// <summary>0.49: the line below the cost of a troop kind and "1 Schwert und 1 Plattenrüstung".</summary>
    readonly Dictionary<string, (Label Label, string Need)> _weapons = new();

    /// <summary>0.49: where the weapons come from in the clan's age: "… Hergestellt: Waffenwerkbank oder Waffenschmiede" / "Waffenschmiede (Arbeiter) – braucht Zeitalter Handwerk".</summary>
    string WeaponText(TroopDef k, string need)
    {
        var tech = _session?.Tech?.Of(Team);
        var items = k.Cost.Where(c => GearRules.IsVillageWeapon(c.Item)).Select(c => c.Item).ToList();
        string item = items.Find(i => CraftSources.Of(i, tech).TrueForAll(s => s.Lock != null)) ?? items[0]; // the one nobody can make yet
        return $"Braucht {need} aus dem Dorflager oder deinem Inventar. Hergestellt: {CraftSources.Short(item, tech)}";
    }

    /// <summary>The line about the weapons of a troop kind (tests).</summary>
    internal string WeaponNeedText(string kind) => _weapons.TryGetValue(kind, out var w) && IsInstanceValid(w.Label) ? w.Label.Text : "";

    /// <summary>0.49: symbol and "have / need" of every material side by side, for the chosen number.</summary>
    static void CostLine(HFlowContainer line, IEnumerable<BuildCost> cost, int n, PaySource purse)
    {
        var list = cost.ToList();
        if (line.GetChildCount() != list.Count)
            foreach (var c in list)
            {
                var part = new HBoxContainer { MouseFilter = MouseFilterEnum.Pass, TooltipText = VillageRules.NameOf(c.Item) };
                part.AddThemeConstantOverride("separation", 4);
                part.AddChild(CraftingStyle.Icon(VillageRules.IconItemOf(c.Item), 22));
                part.AddChild(CraftingStyle.Text("", 13, UiTheme.Text));
                line.AddChild(part);
            }
        for (int i = 0; i < list.Count; i++)
        {
            int have = purse.Have(list[i].Item), need = list[i].Amount * n;
            var label = line.GetChild(i).GetChild<Label>(1);
            label.Text = $"{VillageRules.NameOf(list[i].Item)} {have}/{need}";
            label.AddThemeColorOverride("font_color", have >= need ? UiTheme.Text : CraftingStyle.Missing);
        }
    }

    void OpenResearch()
    {
        if (Building == null || GetParent() is not Control hud) return;
        Close();
        var w = ResearchWindow.Ensure(hud, _session);
        w.OpenFor(WarAcademyRules.WarAcademy); // 0.37: military research only in the Kriegsakademie (the team's first one)
    }

    void Send(GameCommand command)
    {
        _session?.Actions?.Send(command);
        _refresh = 0.05;
    }

    // ---------------------------------------------------------------- test hooks

    /// <summary>Screen rectangle of the "Ausbilden" button of a troop kind (empty if none).</summary>
    public Rect2 TrainRect(string kind) => IsOpen && _train.TryGetValue(kind, out var b) && IsInstanceValid(b) && b.IsVisibleInTree() ? b.GetGlobalRect() : new Rect2();
    public Rect2 ResearchRect => IsOpen && _research.IsVisibleInTree() ? _research.GetGlobalRect() : new Rect2();
    public Rect2 RallyRect => IsOpen ? _rallyButton.GetGlobalRect() : new Rect2();
    /// <summary>0.49: the amount selector of a troop kind (tests).</summary>
    public AmountSelector CountOf(string kind) => _counts.TryGetValue(kind, out var c) && IsInstanceValid(c) ? c : null;
    public string QueueText => _queueText.Text;
    public string PopulationText => _population.Text;
    /// <summary>0.33 (tests): the card's "Benötigt: Forschung …" line ("" when the kind is unlocked) and the train button state.</summary>
    public string LockText(string kind) => _locks.TryGetValue(kind, out var l) && IsInstanceValid(l) && l.Visible ? l.Text : "";
    public bool TrainDisabled(string kind) => !_train.TryGetValue(kind, out var b) || !IsInstanceValid(b) || b.Disabled;
    public string TrainTooltip(string kind) => _train.TryGetValue(kind, out var b) && IsInstanceValid(b) ? b.TooltipText : "";
}
