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
/// 0.52 the trade window of a ship (button "Handel" of the ship panel): the settlements as buttons, what the chosen one offers
/// with an amount as in the settlement's own window (FactionHud), "Losfahren", and "Ständig wiederholen" for a standing route.
/// It asks the server which settlements the ship reaches (ShipTradeCommand "reach") until all of them are known, and says why
/// one cannot be chosen: no way over the water, never visited, hostile.
/// </summary>
public partial class ShipTradeWindow : Control, INeedsMouse
{
    const float Wide = 710;
    WorldView _world;
    WorldSession _session;
    IGameActions _actions;
    readonly PanelContainer _window;
    readonly Label _title, _state, _info, _none;
    readonly HBoxContainer _sites;
    readonly VBoxContainer _rows;
    readonly ScrollContainer _scroll;
    readonly CheckButton _repeat;
    readonly List<Row> _offers = new();
    readonly Dictionary<int, Button> _tabs = new();
    ShipReachEvent _reach;
    long _ship;
    int _site = -1;
    double _ask, _refresh;

    /// <summary>0.54: the button says it when the ship cannot sail yet and waits for goods or stock.</summary>
    public const string TextGo = "Losfahren", TextWait = "Im Hafen warten";

    sealed class Row
    {
        public Label Give, Get, Info;
        public AmountSelector Count;
        public Button Go;
    }

    public bool IsOpen => _window.Visible;
    public bool NeedsMouse => _window.Visible;
    public int Site => _site;
    public string InfoText => _info.Text;
    public string NoneText => _none.Visible ? _none.Text : "";
    public bool Searching => _reach == null || _reach.Searching;
    public Rect2 PanelRect => _window.Visible ? _window.GetGlobalRect() : new Rect2();
    public CheckButton Repeat => _repeat;
    public Button GoButton(int offer) => offer >= 0 && offer < _offers.Count ? _offers[offer].Go : null;
    public AmountSelector CountOf(int offer) => _offers[offer].Count;
    public Button Tab(int site) => _tabs.GetValueOrDefault(site);

    public static ShipTradeWindow Ensure(Control hud)
    {
        var w = hud.GetNodeOrNull<ShipTradeWindow>("ShipTradeWindow");
        if (w == null) hud.AddChild(w = new ShipTradeWindow { Name = "ShipTradeWindow" });
        return w;
    }

    public ShipTradeWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _window = new PanelContainer { Visible = false, MouseFilter = MouseFilterEnum.Stop };
        _window.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.AccentHover with { A = 0.35f }, 1, 0, 0), 18, 0.5f));
        AddChild(_window);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(20, 14, 18, 18));
        _window.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        col.CustomMinimumSize = new Vector2(Wide, 0);
        margin.AddChild(col);
        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        _title = CraftingStyle.Text("", 22, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(_title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);
        _state = Wrapped(14, UiTheme.TextDim);
        col.AddChild(_state);
        _none = Wrapped(15, UiTheme.Warning);
        col.AddChild(_none);
        _sites = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(_sites);
        _info = Wrapped(14, UiTheme.Text);
        col.AddChild(_info);
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(_scroll);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(6));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);
        _repeat = new CheckButton { SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Text = "Ständig wiederholen", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
        _repeat.TooltipText = "Das Schiff fährt nach jeder Rückkehr wieder los. Fehlen Waren, Vorrat oder Platz im Lager, wartet es im Hafen.";
        _repeat.AddThemeFontSizeOverride("font_size", 15);
        _repeat.AddThemeColorOverride("font_color", UiTheme.Text);
        col.AddChild(_repeat);
    }

    static Label Wrapped(int size, Color color)
    {
        var l = CraftingStyle.Text("", size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(Wide, 0); // else its height is that of a column of letters at first
        return l;
    }

    public void Bind(WorldView world, WorldSession session)
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        Close();
        (_world, _session, _actions, _reach, _ship) = (world, session, session?.Actions, null, 0);
        if (_actions != null) _actions.EventReceived += OnEvent;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
    }

    void OnEvent(GameEvent e)
    {
        if (e is not ShipReachEvent r || r.Boat != _ship || !_window.Visible) return;
        _reach = r;
        if (_site < 0 && !r.Searching) Choose(r.Sites.Where(s => s.Reached).OrderBy(s => Refusal(s.Faction) != null).ThenBy(s => s.Length).Select(s => s.Faction).DefaultIfEmpty(-1).First());
        Refresh();
    }

    public void Open(long ship)
    {
        if (_session?.Boats?.Get(ship) is not { } b) return;
        bool was = _window.Visible;
        if (_ship != ship) _reach = null;
        _ship = ship;
        BuildTabs();
        Choose(b.Trip is { Faction: >= 0 } t ? t.Faction : _reach == null ? -1 : _site);
        _repeat.ButtonPressed = b.Trip?.Repeat == true;
        _window.Visible = true;
        _ask = 0;
        Refresh();
        if (!was) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!_window.Visible) return;
        _window.Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    /// <summary>Esc closes the window first (_Input: before the unit control, which would deselect the ship with it).</summary>
    public override void _Input(InputEvent e)
    {
        if (!_window.IsVisibleInTree() || !e.IsActionPressed("ui_cancel") || GetViewport().GuiGetFocusOwner() is LineEdit) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    void BuildTabs()
    {
        foreach (var c in _sites.GetChildren()) c.QueueFree();
        _tabs.Clear();
        foreach (var site in _world?.Generator?.Factions?.Sites ?? Array.Empty<SettlementSite>())
        {
            if (_session.Factions?.Get(site.Id) is not { Abandoned: false }) continue;
            int id = site.Id;
            var b = CraftingStyle.SmallButton(site.Name, 110, 32, 15);
            b.FocusMode = FocusModeEnum.None;
            b.ToggleMode = true;
            b.Pressed += () =>
            {
                Choose(id);
                Refresh();
                AudioManager.Play(Sfx.UiClick);
            };
            _sites.AddChild(b);
            _tabs[id] = b;
        }
    }

    /// <summary>Shows the offers of a settlement (tests press the tab through here).</summary>
    public void Choose(int site)
    {
        _site = site;
        foreach (var c in _rows.GetChildren())
        {
            _rows.RemoveChild(c);
            c.QueueFree();
        }
        _offers.Clear();
        var a = _world?.Generator?.Factions?.Get(site) is { } s ? FactionDatabase.Archetype(s.Archetype) : null;
        for (int i = 0; i < (a?.Offers.Count ?? 0); i++) AddOffer(i, a.Offers[i]);
    }

    void AddOffer(int index, FactionOffer o)
    {
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        panel.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
        _rows.AddChild(panel);
        var pad = UiTheme.Margin(8, 4, 8, 4);
        panel.AddChild(pad);
        var r = CraftingStyle.Quiet(UiTheme.HBox(8));
        pad.AddChild(r);
        var texts = CraftingStyle.Quiet(UiTheme.VBox(1));
        texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        r.AddChild(texts);
        var swap = CraftingStyle.Quiet(UiTheme.HBox(8));
        texts.AddChild(swap);
        Label Part(string item)
        {
            swap.AddChild(CraftingStyle.Icon(item, 28));
            var l = CraftingStyle.Text("", 15, UiTheme.Text);
            l.VerticalAlignment = VerticalAlignment.Center;
            swap.AddChild(l);
            return l;
        }
        var give = Part(o.Give);
        swap.AddChild(CraftingStyle.Text("→", 18, UiTheme.TextDim));
        var get = Part(o.Get);
        var info = CraftingStyle.Text("", 12, UiTheme.TextDim);
        info.AutowrapMode = TextServer.AutowrapMode.WordSmart; // 0.54: what is missing may need a second line
        texts.AddChild(info);
        var count = new AmountSelector(compact: true) { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        count.Changed += _ => Refresh();
        r.AddChild(count);
        var go = CraftingStyle.SmallButton(TextGo, 130, 30, 14);
        go.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        go.FocusMode = FocusModeEnum.None;
        go.Pressed += () => Go(index);
        r.AddChild(go);
        _offers.Add(new Row { Give = give, Get = get, Info = info, Count = count, Go = go });
    }

    void Go(int offer)
    {
        _actions?.Send(new ShipTradeCommand("start", _ship, _site, offer, _offers[offer].Count.Value, _repeat.ButtonPressed));
        AudioManager.Play(Sfx.UiClick);
        Close();
    }

    /// <summary>Why the clan cannot trade with a settlement at all (no offer goes), or null.</summary>
    string Refusal(int site)
    {
        var s = _session?.Factions?.Get(site);
        var a = FactionDatabase.Archetype(s?.Archetype);
        if (a == null) return ShipTradeRules.TextGone;
        string first = null;
        for (int i = 0; i < a.Offers.Count; i++)
        {
            string why = ShipTradeRules.Refusal(s, i, VillageRules.LocalTeam);
            if (why == null) return null;
            first ??= why;
        }
        return first;
    }

    void Refresh()
    {
        if (!_window.Visible) return;
        var b = _session?.Boats?.Get(_ship);
        if (b == null || b.Team != VillageRules.LocalTeam)
        {
            Close();
            return;
        }
        var factions = _world?.Generator?.Factions;
        _title.Text = $"Handelsfahrt: {b.Spec.Name}";
        _state.Text = ShipPanel.TradeText(b, id => factions?.Get(id)?.Name ?? "");
        bool harbour = _reach == null || _reach.Searching || _reach.Harbour != 0;
        _none.Text = !harbour ? "Dieses Schiff erreicht keinen Hafen deines Clans"
            : _reach is { Searching: false } && !_reach.Sites.Any(s => s.Reached) ? ShipTradeRules.TextNone : "";
        _none.Visible = _none.Text.Length > 0;
        foreach (var (id, tab) in _tabs)
        {
            var way = _reach?.Sites.FirstOrDefault(s => s.Faction == id);
            tab.SetPressedNoSignal(id == _site);
            bool no = way is { Known: true, Reached: false } || !harbour;
            tab.AddThemeColorOverride("font_color", no ? UiTheme.TextDim with { A = 0.55f } : UiTheme.Text);
            tab.TooltipText = no ? ShipTradeRules.TextNoReach : "";
        }
        var r = _reach?.Sites.FirstOrDefault(s => s.Faction == _site);
        var f = _session.Factions?.Get(_site);
        var a = FactionDatabase.Archetype(f?.Archetype);
        bool reached = r is { Known: true, Reached: true };
        if (_site < 0 || f == null || a == null) _info.Text = Searching ? ShipTradeRules.TextSearching : harbour && !_none.Visible ? "Wähle eine Siedlung" : "";
        else
        {
            int team = VillageRules.LocalTeam;
            string stance = $"{a.Name} · Beziehung: {FactionRules.StanceText(FactionRules.Stance(f, team))} ({FactionRules.Relation(f, team):0})";
            _info.Text = stance + "\n" + (reached
                ? $"Landeplatz {r.Shore:0} m vor der Siedlung · eine Fahrt dauert etwa {ShipTradeRules.TimeText(ShipTradeRules.TripSeconds(b.Spec, b.Spec.Hold / 2, r.Length, r.Shore))}"
                : r is { Known: false } || Searching ? ShipTradeRules.TextSearching : ShipTradeRules.TextNoReach);
        }
        _info.Visible = _info.Text.Length > 0;
        _scroll.Visible = _offers.Count > 0;
        _repeat.Visible = _offers.Count > 0;
        for (int i = 0; i < _offers.Count && f != null && a != null && i < a.Offers.Count; i++) ShowOffer(b, f, a.Offers[i], i, reached);
        // The list scrolls when the window would not fit.
        float room = GetViewportRect().Size.Y - 330, need = _rows.GetCombinedMinimumSize().Y;
        _scroll.CustomMinimumSize = new Vector2(0, Mathf.Clamp(need, 60, Mathf.Max(110, room)));
        Place();
    }

    /// <summary>Centred, but above the ship panel at the lower edge.</summary>
    void Place()
    {
        _window.ResetSize();
        var view = GetViewportRect().Size;
        var size = _window.Size;
        float top = Mathf.Min((view.Y - size.Y) / 2, view.Y - 125 - size.Y);
        _window.Position = new Vector2((view.X - size.X) / 2, Mathf.Max(8, top)).Round();
    }

    void ShowOffer(Boat b, FactionState f, FactionOffer o, int i, bool reached)
    {
        int team = VillageRules.LocalTeam, stock = f.Stock != null && i < f.Stock.Count ? f.Stock[i] : 0, have = _session.Village?.Count(team, o.Give) ?? 0;
        int most = ShipTradeRules.MostSwaps(b.Spec, o, f);
        bool may = TeamRules.CanControl(_session.Teams, GameSettings.Current.MyId, team, ClanRight.Manage); // as the server
        string why = (may ? null : TeamRules.TextLeaderOnly) ?? ShipTradeRules.Refusal(f, i, team) ?? (most < 1 ? ShipTradeRules.TextTooMuch : !reached ? (Searching ? ShipTradeRules.TextSearching : ShipTradeRules.TextNoReach) : null);
        var row = _offers[i];
        row.Count.SetMax(why != null ? 0 : most);
        row.Count.SetEnabled(why == null && _actions != null);
        int n = row.Count.Value, get = FactionRules.GetCount(o, FactionRules.Stance(f, team));
        row.Give.Text = FactionRules.Amount(o.Give, o.GiveCount * n);
        row.Get.Text = FactionRules.Amount(o.Get, get * n) + (get > o.GetCount ? " ★" : "");
        int lack = o.GiveCount * n - have;
        bool waits = lack > 0 || stock < n;
        string miss = FactionRules.Amount(o.Give, Math.Max(0, lack));
        string goods = lack <= 0 ? $"{have} im Lager" : lack == 1 ? $"{have} im Lager, es fehlt {miss}" : $"{have} im Lager, es fehlen {miss}";
        row.Info.Text = why ?? (!waits ? $"{have} im Lager · Vorrat dort {stock} · höchstens {most} je Fahrt"
            : stock < n ? $"{goods} · Vorrat dort {stock} von {n}" : $"{goods} · Vorrat dort {stock}");
        row.Go.Text = why == null && waits ? TextWait : TextGo;
        row.Info.AddThemeColorOverride("font_color", why != null ? CraftingStyle.Missing : waits ? UiTheme.Warning : UiTheme.TextDim);
        row.Go.Disabled = why != null || _actions == null;
        row.Go.TooltipText = why ?? (waits ? $"Das Schiff fährt los, sobald Ware und Vorrat reichen\nHöchstens {most} je Fahrt" : $"{row.Give.Text} gegen {FactionRules.Amount(o.Get, get * n)}");
    }

    public override void _Process(double delta)
    {
        if (!_window.Visible) return;
        Place();
        _ask -= delta;
        if (_ask <= 0)
        {
            _ask = _reach is { Searching: false } ? 5 : 1;
            _actions?.Send(new ShipTradeCommand("reach", _ship));
        }
        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = 0.5;
        Refresh();
    }
}
