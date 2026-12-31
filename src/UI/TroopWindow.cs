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
/// One compact row per troop kind (0.54: picture, name, values, cost as have / need, amount and "Ausbilden"; description,
/// attack interval and origin of the weapon in the tooltip; a kind not researched yet is a slim row at the end), the queue with the progress of the first soldier and "Letzten abbrechen" (refund), the
/// population line (housing, soldiers, upkeep, hungry warning), the rally point ("Sammelpunkt setzen":
/// the next right click on the ground sets it, see UnitView) and "Forschung" (0.37: the research page of the
/// Kriegsakademie; troop buildings no longer research themselves). Shows session.Buildings / Village / Units, so every member of the team sees the same; sends
/// TrainTroopsCommand / TroopCommand("rally"). Child "Troops" of the HUD.
/// </summary>
public partial class TroopWindow : Control, INeedsMouse
{
    static int Team => VillageRules.LocalTeam;

    readonly PanelContainer _panel;
    readonly Label _title, _population, _hungry, _queueText, _rally;
    readonly VBoxContainer _cards;
    readonly ProgressBar _bar;
    readonly Button _cancel, _rallyButton, _research;
    readonly Dictionary<string, Button> _train = new();
    readonly Dictionary<string, AmountSelector> _counts = new(); // 0.49
    readonly Dictionary<string, Control> _rows = new(); // 0.54: the row carries the long tooltip
    readonly Dictionary<string, Label> _locks = new(); // 0.33: "Benötigt: Forschung …" or why nothing can be trained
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
    readonly VBoxContainer _col;

    /// <summary>0.45: the cards scroll when the window would not fit on the screen.</summary>
    void FitCards()
    {
        _col.CustomMinimumSize = new Vector2(Mathf.Clamp(GetViewportRect().Size.X - 56f, 560f, 900f), 0f); // 0.54: wide enough for values and costs in one line each
        float rest = _panel.GetCombinedMinimumSize().Y - _cardScroll.GetCombinedMinimumSize().Y;
        float cards = _cards.GetCombinedMinimumSize().Y;
        float height = Mathf.Max(Mathf.Min(160f, cards), Mathf.Min(cards, GetViewportRect().Size.Y - rest - Mathf.Max(16f, WindowPlacement.BarBottom(this)) - 8f)) /* 0.49: below the resource bar */;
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
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Line(0.08f), 1, 0, 0), 16, 0.4f));
        _panel.AnchorLeft = _panel.AnchorRight = _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        _col = col;
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        _title = CraftingStyle.Text("Kaserne", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        _population = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _population.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _population.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _population.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_population);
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
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(WikiWindow.Spot()); // 0.49: "?" beside ×
        header.AddChild(close);

        _hungry = CraftingStyle.Text("", 14, CraftingStyle.Missing, bold: true); // only while the food does not suffice
        _hungry.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hungry.Visible = false;
        col.AddChild(_hungry);

        _cards = CraftingStyle.Quiet(UiTheme.VBox(6));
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
        var locks = kinds.ToDictionary(k => k.Id, k => MilitaryRules.TroopLock(k, _session.Tech?.Of(Team)));
        kinds = kinds.OrderBy(k => locks[k.Id] != null).ToList(); // 0.54: what can be trained first
        string key = def.Id + "|" + string.Join(",", kinds.Select(k => k.Id + (locks[k.Id] != null ? "-" : "")));
        if (key != _shownKey)
        {
            _shownKey = key;
            BuildCards(kinds, locks);
        }
        _title.Text = def.Name;
        _tower.Show(b, _session); // 0.45
        _research.Visible = WarAcademyRules.Techs().Count > 0; // 0.37: always the Kriegsakademie's page

        var buildings = _session.Buildings.All;
        var (workers, cap) = _session.Village?.Population(Team) ?? (0, 0);
        int soldiers = _session.Units?.All.Count(u => u.Team == Team && MilitaryRules.IsSoldier(u)) ?? 0;
        int allQueued = VillageRules.Queued(buildings, Team) + MilitaryRules.Queued(buildings, Team);
        int upkeep = _session.Units == null ? 0 : MilitaryRules.Upkeep(_session.Units.All.Where(u => u.Team == Team && MilitaryRules.IsSoldier(u)));
        int food = _session.Village?.Count(Team, VillageRules.Food) ?? 0;
        _population.Text = $"Bewohner {workers}/{cap} · Soldaten {soldiers} · Unterhalt {upkeep} Nahrung/min";
        _hungry.Visible = upkeep > food;
        _hungry.Text = upkeep > food ? $"Nahrung reicht nicht für den Unterhalt: nur {food} im Lager" : ""; // soldiers eat from the stockpile, never from a backpack

        OutOfReach = RemoteView.OutOfReach(this, b, RemoteView.VillageRange(def)); // 0.40: the authority trains only with the hero nearby
        var q = b.Troops;
        int queued = q?.Queue?.Count ?? 0;
        var purse = PaySource.Of(_session.Village, Team, _session.Inventory); // 0.39: stockpile, then the own backpack
        foreach (var k in kinds)
        {
            if (_rows.TryGetValue(k.Id, out var row) && IsInstanceValid(row)) row.TooltipText = RowTooltip(k, locks[k.Id] != null, purse);
            if (!_train.TryGetValue(k.Id, out var btn) || !IsInstanceValid(btn)) continue;
            string problem = MilitaryRules.TrainProblem(k, queued, workers, allQueued, cap, purse);
            if (b.Construction != null) problem = "Noch im Bau";
            if (VillageRules.TeamOf(b) != Team) problem = DiplomacyRules.TextNotYours;
            if (OutOfReach && problem != DiplomacyRules.TextNotYours) problem = RemoteView.TextFar + "\n" + RemoteView.TipTrainFar; // 0.40
            var costRows = TableRules.CostRows(k.Cost, purse.Have); // 0.36: what the village has / needs
            // 0.49: a grey button says why in the row (no room to live, full queue); missing goods are red in the cost line.
            if (_locks.TryGetValue(k.Id, out var reason) && IsInstanceValid(reason))
            {
                reason.Visible = problem != null && !OutOfReach && TableRules.AllThere(costRows);
                reason.Text = reason.Visible ? problem : "";
            }
            _counts.TryGetValue(k.Id, out var count);
            if (count != null)
            {
                count.SetMax(problem != null ? 0 : MilitaryRules.TrainMax(k, queued, workers, allQueued, cap, purse));
                count.SetEnabled(problem == null);
            }
            int n = count?.Value ?? 1;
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

    void BuildCards(List<TroopDef> kinds, Dictionary<string, string> locks)
    {
        foreach (var c in _cards.GetChildren())
        {
            ((Control)c).Visible = false; // gone at the end of the frame, must not count for the height until then
            c.QueueFree();
        }
        _train.Clear();
        _rows.Clear();
        _locks.Clear();
        _costs.Clear();
        _counts.Clear();
        foreach (var k in kinds)
        {
            bool locked = locks[k.Id] != null;
            var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, Name = k.Id };
            box.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Section with { A = locked ? 0.5f : 0.9f }, 8, UiTheme.Line(0.05f), 1, 10, locked ? 4 : 6));
            _cards.AddChild(box);
            _rows[k.Id] = box;
            var row = CraftingStyle.Quiet(UiTheme.HBox(12));
            box.AddChild(row);
            var picture = CraftingStyle.Icon(PictureOf(k), locked ? 28 : 52);
            row.AddChild(picture);
            if (locked)
            {
                picture.Modulate = new Color(1f, 1f, 1f, 0.5f);
                row.AddChild(CraftingStyle.Text(k.Name, 15, UiTheme.TextDim, bold: true));
                var need = CraftingStyle.Text(locks[k.Id], 13, UiTheme.TextDim);
                need.Name = "Lock";
                need.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                need.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                need.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(need);
                _locks[k.Id] = need;
                continue;
            }

            var text = CraftingStyle.Quiet(UiTheme.VBox(2));
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(text);
            var head = Flow(text, 12);
            head.AddChild(CraftingStyle.Text(k.Name, 17, UiTheme.Text, bold: true));
            head.AddChild(CraftingStyle.Text(TimeText(k), 13, UiTheme.TextDim));
            Values(Flow(text, 12), k);
            var costs = Flow(text, 12);
            costs.Name = "Costs";
            _costs[k.Id] = costs;
            var reason = CraftingStyle.Text("", 13, CraftingStyle.Missing, bold: true);
            reason.Name = "Lock";
            reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            reason.Visible = false;
            text.AddChild(reason);
            _locks[k.Id] = reason;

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

    static HFlowContainer Flow(Control parent, int gap)
    {
        var flow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        flow.AddThemeConstantOverride("h_separation", gap);
        flow.AddThemeConstantOverride("v_separation", 2);
        parent.AddChild(flow);
        return flow;
    }

    /// <summary>0.54: picture of a troop kind: that of its research, else its weapon, else the first thing it costs.</summary>
    static string PictureOf(TroopDef k) =>
        TechDatabase.Get(k.Tech ?? "")?.Icon is { Length: > 0 } icon ? icon
        : (k.Cost.Find(c => GearRules.IsVillageWeapon(c.Item)) ?? k.Cost.FirstOrDefault())?.Item;

    static string TimeText(TroopDef k) => $"Dauer {k.TrainSeconds:0} s · Unterhalt {k.Upkeep} Nahrung/min";

    /// <summary>0.54: the values side by side: health, damage and armour with a symbol, the rest in short words (in full: MilitaryRules.StatsText).</summary>
    static void Values(HFlowContainer line, TroopDef k)
    {
        void Add(Control symbol, string text)
        {
            var part = CraftingStyle.Quiet(UiTheme.HBox(4));
            if (symbol != null) part.AddChild(symbol);
            part.AddChild(CraftingStyle.Text(text.Replace('.', ','), 13, UiTheme.Text));
            line.AddChild(part);
        }
        static Control Symbol(string file) => HudIcons.Icon(GameData.IconFile(file), 18);
        Add(new VitalsIcon
        {
            IconKind = VitalsIcon.Kind.Health, Tint = UiTheme.Danger, CustomMinimumSize = new Vector2(16, 16),
            SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore,
        }, $"{k.Health:0}");
        Add(Symbol("sword.png"), k.Siege ? $"{k.BuildingDamage:0} an Gebäuden" : $"{k.Damage:0}");
        if (k.SplashDamage > 0f) Add(null, $"{k.SplashDamage:0} am Einschlag");
        Add(Symbol("iron_cuirass.png"), $"{k.Armour:0}");
        if (k.MinRange > 0f) Add(null, $"Reichweite {k.MinRange:0} bis {k.Range:0} m");
        else if (k.Ranged) Add(null, $"Reichweite {k.Range:0} m");
        else if (!k.Siege) Add(null, $"Reichweite {k.Reach:0.0#} m");
        if (k.Flying) Add(null, "fliegt");
        if (k.ArmourPierce > 0f) Add(null, $"durchschlägt {k.ArmourPierce:0} Rüstung");
        if (k.BeastBonus > 1f) Add(null, $"+{(k.BeastBonus - 1f) * 100:0} % gegen Wölfe");
        if (k.MountedBonus > 1f) Add(null, $"+{(k.MountedBonus - 1f) * 100:0} % gegen Reiter");
        if (k.ChargeBonus > 1f) Add(null, $"Anritt ×{k.ChargeBonus:0}");
        if (k.Speed > 1.3f || k.Speed < 0.8f) Add(null, $"Tempo ×{k.Speed:0.0#}");
    }

    /// <summary>0.54: what the row leaves out: description, all values in words and where the weapons are made; a locked kind also time and cost.</summary>
    string RowTooltip(TroopDef k, bool locked, PaySource purse)
    {
        var lines = new List<string> { k.Description, MilitaryRules.StatsText(k) };
        if (k.Id == MilitaryRules.Archer) lines.Add(CraftSources.TextArchersNoArrows); // 0.40
        var tech = _session?.Tech?.Of(Team);
        foreach (var c in k.Cost.Where(c => GearRules.IsVillageWeapon(c.Item)))
            if (CraftSources.Short(c.Item, tech) is { Length: > 0 } made) lines.Add($"{ItemDatabase.NameOf(c.Item)} kommt aus: {made}"); // 0.49
        if (locked)
        {
            lines.Add(TimeText(k));
            lines.Add(UiTables.Rich(TableRules.CostRows(k.Cost, purse.Have)));
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 0.49: symbol and "have / need" of every material side by side, for the chosen number. 0.54: "have" counts the stockpile and
    /// the own backpack; a small basket marks what the backpack adds, the tooltip names both.
    /// </summary>
    static void CostLine(HFlowContainer line, IEnumerable<BuildCost> cost, int n, PaySource purse)
    {
        var list = cost.ToList();
        if (line.GetChildCount() != list.Count)
            foreach (var c in list)
            {
                var part = new HBoxContainer { MouseFilter = MouseFilterEnum.Pass };
                part.AddThemeConstantOverride("separation", 4);
                part.AddChild(CraftingStyle.Icon(VillageRules.IconItemOf(c.Item), 22));
                part.AddChild(CraftingStyle.Text("", 13, UiTheme.Text));
                part.AddChild(HudIcons.Icon(GameData.IconFile("tech_basket.png"), 16));
                line.AddChild(part);
            }
        for (int i = 0; i < list.Count; i++)
        {
            string item = list[i].Item;
            int have = purse.Have(item), pack = purse.Pack(item), need = list[i].Amount * n;
            var part = line.GetChild<Control>(i);
            part.TooltipText = VillageRules.NameOf(item) + "\n" + (pack > 0 ? $"Lager {purse.Stock(item)} + Inventar {pack}" : $"Lager {purse.Stock(item)}");
            part.GetChild<Control>(2).Visible = pack > 0;
            var label = part.GetChild<Label>(1);
            label.Text = $"{have}/{need}";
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
    public string PopulationText => _hungry.Visible ? _population.Text + " · " + _hungry.Text : _population.Text;
    /// <summary>0.33 (tests): the card's "Benötigt: Forschung …" line ("" when the kind is unlocked) and the train button state.</summary>
    public string LockText(string kind) => _locks.TryGetValue(kind, out var l) && IsInstanceValid(l) && l.Visible ? l.Text : "";
    public bool TrainDisabled(string kind) => !_train.TryGetValue(kind, out var b) || !IsInstanceValid(b) || b.Disabled;
    /// <summary>Tooltip of the button; a locked kind has none (0.54), there it is the tooltip of the row.</summary>
    public string TrainTooltip(string kind) => _train.TryGetValue(kind, out var b) && IsInstanceValid(b) ? b.TooltipText
        : _rows.TryGetValue(kind, out var r) && IsInstanceValid(r) ? r.TooltipText : "";
}
