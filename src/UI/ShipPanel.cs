using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// 0.40 (agent W): panel of the selected ship (or the one the hero is aboard of) above the hint bar: name, what it does,
/// health, the people aboard – a click on a name lets that one get off –, "Alle aussteigen", "Anhalten" and, for an empty
/// ship, "Abwracken". Several ships: their number, people and the common buttons. Lives on the unit layer (UnitView).
/// </summary>
public partial class ShipPanel : Control
{
    public static string HintText => KeyText.Resolve("{key:command} aufs Wasser: dorthin segeln · {key:command} aufs Schiff: an Bord gehen");
    public static string HintAboard => KeyText.Resolve("{key:command} aufs Wasser: dorthin segeln · {key:move}: steuern · Klick auf einen Namen: aussteigen");

    const float NameWidth = 128f;

    readonly PanelContainer _panel;
    readonly Label _title, _line, _seats, _hold, _trip;
    readonly HelpDot _help = new(); // 0.49: the controls
    readonly ProgressBar _health;
    readonly StyleBoxFlat _fill;
    readonly GridContainer _people;
    readonly HFlowContainer _buttons;
    readonly Button _off, _stop, _scrap;
    readonly Button _trade, _unload, _end; // 0.52
    List<Boat> _ships = new();
    string _key = "";
    bool _sure;

    /// <summary>Sends a command (UnitView).</summary>
    public Action<GameCommand> Send { get; set; }

    /// <summary>0.52: opens the trade window of a ship (ShipTradeWindow), and the name of a settlement.</summary>
    public Action<long> OpenTrade { get; set; }
    public Func<int, string> SiteName { get; set; } = _ => "";
    public string HoldText => _hold.Text;
    public string TripText => _trip.Visible ? _trip.Text : "";
    public Button TradeButton => _trade;
    public Button UnloadButton => _unload;
    public Button EndButton => _end;

    /// <summary>Its place over the hint bar or above the open build menu.</summary>
    public BottomSlide Slide { get; } = new();

    public override void _Process(double delta) => Slide.Step(_panel, delta);

    public bool IsShown => _panel.Visible;
    public string TitleText => _title.Text;
    public string LineText => _line.Text;
    public string SeatsText => _seats.Text;
    public Rect2 PanelRect => _panel.Visible ? _panel.GetGlobalRect() : new Rect2();
    public Button OffButton => _off;
    public List<Button> PeopleButtons => _people.GetChildren().OfType<Button>().Where(b => !b.IsQueuedForDeletion()).ToList();

    public ShipPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Create();
        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Field with { A = 0.88f }), 8, new Color(0.45f, 0.75f, 1f, 0.5f), 1, 14, 8));
        _panel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetTop = _panel.OffsetBottom = BottomSlide.Rest;
        AddChild(_panel);
        var v = UiTheme.VBox(4);
        _panel.AddChild(v);
        var head = UiTheme.HBox(12);
        v.AddChild(head);
        _title = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        head.AddChild(_title);
        _line = UiTheme.Label("", 14, UiTheme.TextDim);
        _line.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_line);
        _health = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(120, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _fill = UiTheme.Box(new Color(0.45f, 0.8f, 0.4f), 3, null, 0, 0, 0);
        _health.AddThemeStyleboxOverride("fill", _fill);
        head.AddChild(_health);
        head.AddChild(_help);
        var buttons = _buttons = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        buttons.AddThemeConstantOverride("h_separation", 6);
        buttons.AddThemeConstantOverride("v_separation", 4);
        v.AddChild(buttons);
        _seats = UiTheme.Label("", 14, UiTheme.AccentHover);
        _seats.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _seats.CustomMinimumSize = new Vector2(130, 0);
        buttons.AddChild(_seats);
        _hold = UiTheme.Label("", 14, UiTheme.AccentHover);
        _hold.MouseFilter = MouseFilterEnum.Pass;
        buttons.AddChild(_hold);
        _trade = Make("Handel …", 90, "Ware aus dem Hafen in einer Siedlung tauschen");
        _trade.Pressed += () =>
        {
            if (_ships.Count == 1) OpenTrade?.Invoke(_ships[0].Id);
        };
        buttons.AddChild(_trade);
        // 0.52: what a trading ship does, and how to stop it
        var trip = UiTheme.HBox(6);
        v.AddChild(trip);
        _trip = UiTheme.Label("", 14, UiTheme.Text);
        _trip.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        trip.AddChild(_trip);
        _unload = Make("Ausladen", 100, "Bringt die Ware über den Hafen ins Dorflager");
        _unload.Pressed += () => Each(b => new ShipTradeCommand("unload", b.Id));
        _end = Make("Fahrt beenden", 120, "Das Schiff hält an, die Ware bleibt an Bord.");
        _end.Pressed += () => Each(b => new ShipTradeCommand("end", b.Id));
        trip.AddChild(_unload);
        trip.AddChild(_end);
        _people = new GridContainer { Columns = 4 };
        _people.AddThemeConstantOverride("h_separation", 4);
        _people.AddThemeConstantOverride("v_separation", 4);
        v.AddChild(_people);
        _off = Make("Alle aussteigen", 130, "Nur nahe am Ufer oder an einem Steg");
        _off.Pressed += () => Each(b => new BoatCommand("off", b.Id));
        _stop = Make("Anhalten", 96, "");
        _stop.Pressed += () => Order(new BoatCommand("stop", Boats: _ships.Select(b => b.Id).ToList()));
        _scrap = Make("Abwracken", 110, "Die Hälfte des Materials kommt ins Dorflager.");
        _scrap.Pressed += () =>
        {
            if (!_sure)
            {
                _sure = true;
                _scrap.Text = "Wirklich?";
                return;
            }
            Each(b => new BoatCommand("scrap", b.Id));
        };
        foreach (var b in new[] { _off, _stop, _scrap }) buttons.AddChild(b);
    }

    static Button Make(string text, float width, string tip)
    {
        var b = CraftingStyle.SmallButton(text, width, 28, 14);
        b.FocusMode = FocusModeEnum.None;
        b.TooltipText = tip;
        return b;
    }

    void Order(GameCommand c)
    {
        Send?.Invoke(c);
        AudioManager.Play(Sfx.UiClick);
    }

    void Each(Func<Boat, GameCommand> command)
    {
        foreach (var b in _ships.ToList()) Order(command(b));
        _sure = false;
    }

    /// <summary>Shows these ships (empty: hidden); <paramref name="own"/> = the ship the local hero (net id <paramref name="me"/>) is aboard of.</summary>
    public void ShowShips(List<Boat> ships, Boat own, int me, int team)
    {
        _ships = ships;
        _panel.Visible = ships.Count > 0;
        if (ships.Count == 0)
        {
            (_key, _sure) = ("", false);
            return;
        }
        bool mine = ships.All(b => b.Team == team);
        var one = ships.Count == 1 ? ships[0] : null;
        int aboard = ships.Sum(b => b.Aboard), seats = ships.Sum(b => b.Spec.Capacity);
        double left = ships.Sum(b => (double)b.HealthLeft), max = ships.Sum(b => (double)b.Spec.Health);
        _title.Text = one != null ? one.Spec.Name : $"{ships.Count} Schiffe ausgewählt";
        _line.Text = one != null ? ShipTexts.Order(one) : $"{ships.Count(b => b.Moving)} unterwegs";
        _health.Value = max > 0 ? left / max : 0;
        _health.TooltipText = $"Zustand {Math.Ceiling(left):0} / {max:0}\nArbeiter im Hafen reparieren Schiffe in der Nähe.";
        _fill.BgColor = left < max * 0.35 ? UiTheme.Danger : left < max * 0.7 ? UiTheme.Warning : new Color(0.45f, 0.8f, 0.4f);
        _seats.Text = $"An Bord: {aboard} von {seats}";
        _off.Disabled = aboard == 0;
        _off.Visible = mine;
        _stop.Visible = mine;
        _stop.Disabled = !ships.Any(b => b.Order != BoatOrder.Idle);
        _scrap.Visible = mine && one != null && aboard == 0;
        if (!_scrap.Visible) _sure = false;
        if (!_sure) _scrap.Text = "Abwracken";
        // 0.52: hold and trade trip
        int cargo = ships.Sum(ShipTradeRules.Cargo);
        _hold.Visible = mine;
        _hold.Text = $"Laderaum: {cargo} von {ships.Sum(b => b.Spec.Hold)}";
        _hold.TooltipText = one != null ? ShipTradeRules.CargoText(one) : "";
        _trade.Visible = mine && one != null;
        bool trading = mine && one?.Trip != null;
        _trip.Text = trading || cargo > 0 && mine && one != null ? TradeText(one, SiteName) : "";
        _trip.AddThemeColorOverride("font_color", one?.Trip?.Wait is { Length: > 0 } ? UiTheme.Warning : UiTheme.Text);
        _end.Visible = trading;
        _unload.Visible = mine && one != null && !trading && cargo > 0;
        ((Control)_trip.GetParent()).Visible = _trip.Text.Length > 0;
        bool guest = one != null && one == own && !mine;
        if (guest) _line.Text += " · " + ShipTexts.NotHelm;
        _help.Visible = !guest;
        _help.Text = (one != null && one == own ? HintAboard : HintText).Replace(" · ", "\n");
        float room = GetViewportRect().Size.X;
        _people.Columns = room < 1200 ? 3 : 4; // 0.51: a column is as wide as its longest name
        ShowPeople(one, me, mine);
        // 0.54: on a small screen (big UI scale) the row of buttons wraps and long names are cut: the panel fits between bars and minimap.
        bool small = room < 900;
        foreach (var b in PeopleButtons)
        {
            b.ClipText = small;
            b.TextOverrunBehavior = small ? TextServer.OverrunBehavior.TrimEllipsis : TextServer.OverrunBehavior.NoTrimming;
            b.CustomMinimumSize = new Vector2(small ? SmallName : NameWidth, b.CustomMinimumSize.Y);
        }
        float width = 0;
        foreach (var c in _buttons.GetChildren().OfType<Control>())
            if (c.Visible) width += c.GetCombinedMinimumSize().X + 6;
        _buttons.CustomMinimumSize = new Vector2(small ? 3 * SmallName + 8 : width, 0);
    }

    /// <summary>0.52: state of a trade trip in one line: what it does, why it waits, what is aboard, how long until it is back.</summary>
    public static string TradeText(Boat b, Func<int, string> site)
    {
        int cargo = ShipTradeRules.Cargo(b);
        var t = b.Trip;
        if (t == null) return cargo > 0 ? $"An Bord: {ShipTradeRules.CargoText(b)}" : $"Laderaum für {b.Spec.Hold} Stück";
        string text = t.Wait.Length > 0 ? t.Wait : ShipTradeRules.StageText(t, cargo > 0 && t.Back, site(t.Faction));
        if (t.Wait.Length == 0 && cargo > 0) text += $" · {ShipTradeRules.CargoText(b)}";
        if (t.Eta > 0) text += t.Stage == TripStage.Home ? $" · im Hafen in {ShipTradeRules.TimeText(t.Eta)}" : $" · zurück in {ShipTradeRules.TimeText(t.Eta)}";
        if (t.Repeat && t.Runs > 0) text += Plural.Text(t.Runs, " · {0} Fahrt bisher", " · {0} Fahrten bisher");
        return text;
    }

    const float SmallName = 142;

    void ShowPeople(Boat b, int me, bool mine)
    {
        _people.Visible = b is { Aboard: > 0 };
        string head = (b?.Id ?? 0) + "|";
        string key = b == null ? "" : $"{head}{mine}|{string.Join(',', (b.Heroes ?? new()).Select(h => $"{h.Player}:{h.Net}"))}|{string.Join(',', (b.Crew ?? new()).Select(u => u.Id))}";
        if (key == _key) return;
        if (!_key.StartsWith(head, StringComparison.Ordinal)) _sure = false; // another ship
        _key = key;
        foreach (var c in _people.GetChildren())
        {
            _people.RemoveChild(c);
            c.QueueFree();
        }
        if (b == null) return;
        long id = b.Id;
        foreach (var h in b.Heroes ?? new())
        {
            bool self = h.Net == me && me != 0;
            var btn = Make(self ? "Dein Held" : h.Name is { Length: > 0 } ? h.Name : "Held", NameWidth, self ? "Aussteigen" : h.Net == 0 ? "Gerade nicht verbunden" : "Mitspieler");
            btn.ClipText = true;
            btn.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            btn.Disabled = !self;
            btn.Pressed += () => Order(new BoatCommand("off", id, Hero: true));
            _people.AddChild(btn);
        }
        foreach (var u in b.Crew ?? new())
        {
            var btn = Make(GnomeNames.Has(u) ? GnomeNames.Of(u.Id) : GnomeNames.Full(u), NameWidth, $"{GnomeNames.Full(u)} aussteigen lassen"); // 0.49: his name
            btn.Disabled = !mine;
            long unit = u.Id;
            btn.Pressed += () => Order(new BoatCommand("off", id, Units: new List<long> { unit }));
            _people.AddChild(btn);
        }
    }
}
