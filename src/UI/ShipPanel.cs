using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.UI;

/// <summary>
/// 0.40 (agent W): panel of the selected ship (or the one the hero is aboard of) above the hint bar: name, what it does,
/// health, the people aboard – a click on a name lets that one get off –, "Alle aussteigen", "Anhalten" and, for an empty
/// ship, "Abwracken". Several ships: their number, people and the common buttons. Lives on the unit layer (UnitView).
/// </summary>
public partial class ShipPanel : Control
{
    public const string HintText = "Rechtsklick aufs Wasser: dorthin segeln · Rechtsklick aufs Schiff: an Bord gehen";
    public const string HintAboard = "Rechtsklick: dorthin segeln · Bewegungstasten: steuern · Klick auf einen Namen: aussteigen";

    /// <summary>Lower edge over the hint bar, and the right edge of the hero's bars (Leben, Sättigung, Wasser).</summary>
    const float Bottom = -62f, BarsRight = 373f;
    const float NameWidth = 128f;

    readonly PanelContainer _panel;
    readonly Label _title, _line, _hint, _seats;
    readonly ProgressBar _health;
    readonly StyleBoxFlat _fill;
    readonly GridContainer _people;
    readonly Button _off, _stop, _scrap;
    List<Boat> _ships = new();
    string _key = "";
    bool _sure;

    /// <summary>Sends a command (UnitView).</summary>
    public Action<GameCommand> Send { get; set; }

    public bool IsShown => _panel.Visible;
    public string TitleText => _title.Text;
    public string LineText => _line.Text;
    public string SeatsText => _seats.Text;
    public Rect2 PanelRect => _panel.Visible ? _panel.GetGlobalRect() : new Rect2();
    public Button OffButton => _off;
    public Button StopButton => _stop;
    public Button ScrapButton => _scrap;
    public List<Button> PeopleButtons => _people.GetChildren().OfType<Button>().Where(b => !b.IsQueuedForDeletion()).ToList();

    public ShipPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Create();
        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.88f), 8, new Color(0.45f, 0.75f, 1f, 0.5f), 1, 14, 8));
        _panel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetBottom = Bottom;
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
        var buttons = UiTheme.HBox(6);
        v.AddChild(buttons);
        _seats = UiTheme.Label("", 14, UiTheme.AccentHover);
        _seats.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _seats.CustomMinimumSize = new Vector2(130, 0);
        buttons.AddChild(_seats);
        _people = new GridContainer { Columns = 4 };
        _people.AddThemeConstantOverride("h_separation", 4);
        _people.AddThemeConstantOverride("v_separation", 4);
        v.AddChild(_people);
        _off = Make("Alle aussteigen", 130, "Alle gehen an Land. Das Schiff muss nahe am Ufer oder an einem Steg liegen.");
        _off.Pressed += () => Each(b => new BoatCommand("off", b.Id));
        _stop = Make("Anhalten", 96, "Das Schiff bleibt, wo es ist");
        _stop.Pressed += () => Order(new BoatCommand("stop", Boats: _ships.Select(b => b.Id).ToList()));
        _scrap = Make("Abwracken", 110, "Zerlegt das leere Schiff. Die Hälfte des Materials kommt ins Dorflager.");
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
        _hint = UiTheme.Label(HintText, 12, UiTheme.TextDim);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        v.AddChild(_hint);
    }

    static Button Make(string text, float width, string tip)
    {
        var b = CraftingStyle.SmallButton(text, width, 28, 13);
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
        _health.TooltipText = $"Zustand {Math.Ceiling(left):0} / {max:0}\nArbeiter im Hafen reparieren Schiffe, die in der Nähe liegen.";
        _fill.BgColor = left < max * 0.35 ? UiTheme.Danger : left < max * 0.7 ? UiTheme.Warning : new Color(0.45f, 0.8f, 0.4f);
        _seats.Text = $"An Bord: {aboard} von {seats}";
        _off.Disabled = aboard == 0;
        _off.Visible = mine;
        _stop.Visible = mine;
        _stop.Disabled = !ships.Any(b => b.Order != BoatOrder.Idle);
        _scrap.Visible = mine && one != null && aboard == 0;
        if (!_scrap.Visible) _sure = false;
        if (!_sure) _scrap.Text = "Abwracken";
        _hint.Text = one != null && one == own ? (mine ? HintAboard : ShipTexts.NotHelm) : HintText;
        float room = GetViewportRect().Size.X;
        _people.Columns = room < 1100 ? 3 : 4;
        _hint.Visible = room >= 1100; // large UI scale in a small window: every pixel counts
        ShowPeople(one, me, mine);
        // As small as its content, upwards from the hint bar; in a narrow window it moves right of the hero's bars.
        float wide = _panel.GetCombinedMinimumSize().X, shift = Mathf.Max(0f, Mathf.Min(BarsRight + wide * 0.5f, room - wide * 0.5f - 8f) - room * 0.5f);
        _panel.OffsetLeft = _panel.OffsetRight = shift;
        _panel.OffsetTop = _panel.OffsetBottom = Bottom;
    }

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
            var btn = Make(self ? "Dein Held" : h.Name is { Length: > 0 } ? h.Name : "Held", NameWidth, self ? "Aussteigen: dein Held geht hier an Land" : h.Net == 0 ? "Gerade nicht verbunden" : "Mitspieler");
            btn.ClipText = true;
            btn.Disabled = !self;
            btn.Pressed += () => Order(new BoatCommand("off", id, Hero: true));
            _people.AddChild(btn);
        }
        foreach (var u in b.Crew ?? new())
        {
            string name = MilitaryRules.IsSoldier(u) ? MilitaryRules.Get(u.Kind)?.Name ?? "Soldat" : "Arbeiter";
            var btn = Make($"{name} {u.Id}", NameWidth, $"{name} {u.Id} aussteigen lassen: geht hier an Land");
            btn.ClipText = true;
            btn.Disabled = !mine;
            long unit = u.Id;
            btn.Pressed += () => Order(new BoatCommand("off", id, Units: new List<long> { unit }));
            _people.AddChild(btn);
        }
    }
}
