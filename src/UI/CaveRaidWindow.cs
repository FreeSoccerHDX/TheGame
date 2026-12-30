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
/// 0.53 the window of a cave for soldiers: how many of each kind go in, the chance to win and how many come back, "Trupp
/// schicken". The numbers come from the server (CaveRaidCommand "odds"), asked again with every change and every second.
/// </summary>
public partial class CaveRaidWindow : Control, INeedsMouse
{
    const float Wide = 520;
    WorldView _world;
    WorldSession _session;
    IGameActions _actions;
    readonly PanelContainer _window;
    readonly Label _title, _state, _none, _chance, _back;
    readonly ProgressBar _bar;
    readonly StyleBoxFlat _fill;
    readonly VBoxContainer _rows;
    readonly Button _send, _all, _nobody;
    readonly Dictionary<string, Row> _kinds = new();
    readonly HashSet<long> _chosen = new();
    CaveRaidOddsEvent _odds;
    int _cave = -1;
    double _ask;
    bool _stale;

    sealed class Row
    {
        public Control Root;
        public Label Name, Count;
        public Button Less, More;
    }

    public bool IsOpen => _window.Visible;
    public bool NeedsMouse => _window.Visible;
    public int Cave => _cave;
    public IReadOnlyCollection<long> Chosen => _chosen;
    /// <summary>The answer of the server for the soldiers chosen now (null = not here yet).</summary>
    public CaveRaidOddsEvent Odds => _stale ? null : _odds;
    public string ChanceText => _chance.Text;
    public string BackText => _back.Text;
    public string StateText => _state.Text;
    public Button SendButton => _send;
    public Rect2 PanelRect => _window.Visible ? _window.GetGlobalRect() : new Rect2();

    public static CaveRaidWindow Ensure(Control hud)
    {
        var w = hud.GetNodeOrNull<CaveRaidWindow>("CaveRaidWindow");
        if (w == null) hud.AddChild(w = new CaveRaidWindow { Name = "CaveRaidWindow" });
        return w;
    }

    public CaveRaidWindow()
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
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);
        _state = Wrapped(14, UiTheme.TextDim);
        col.AddChild(_state);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(6));
        col.AddChild(_rows);
        _none = Wrapped(15, UiTheme.Warning);
        _none.Text = "Dein Clan hat keine freien Soldaten. Bilde welche in der Kaserne oder am Schießstand aus.";
        col.AddChild(_none);
        var pick = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(pick);
        _all = Small("Alle", 80, () => ChooseAll(true));
        _nobody = Small("Keiner", 80, () => ChooseAll(false));
        pick.AddChild(_all);
        pick.AddChild(_nobody);
        _chance = CraftingStyle.Text("", 20, UiTheme.Text, bold: true);
        col.AddChild(_chance);
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(Wide, 14), MouseFilter = MouseFilterEnum.Ignore };
        _bar.AddThemeStyleboxOverride("background", UiTheme.Box(new Color(0.06f, 0.08f, 0.1f, 0.95f), 4, new Color(1, 1, 1, 0.12f), 1, 0, 0));
        _bar.AddThemeStyleboxOverride("fill", _fill = UiTheme.Box(Colors.White, 4, null, 0, 0, 0));
        col.AddChild(_bar);
        _back = Wrapped(14, UiTheme.Text);
        col.AddChild(_back);
        _send = UiTheme.Button(CaveRaidRules.TextSend, 0, 40, 17);
        _send.FocusMode = FocusModeEnum.None;
        _send.Pressed += Send;
        col.AddChild(_send);
        var hint = Wrapped(12, UiTheme.TextDim);
        hint.Text = "Mehr, stärkere und gesunde Soldaten erhöhen die Chance und senken die Verluste. Wer zurückkommt, ist verwundet und erholt sich mit der Zeit. Nach einem Sieg trägt der Trupp die Schatztruhe zum Dorfzentrum.";
        col.AddChild(hint);
    }

    static Label Wrapped(int size, Color color)
    {
        var l = CraftingStyle.Text("", size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(Wide, 0);
        return l;
    }

    static Button Small(string text, float width, Action press)
    {
        var b = CraftingStyle.SmallButton(text, width, 30, 14);
        b.FocusMode = FocusModeEnum.None;
        b.Pressed += () =>
        {
            press();
            AudioManager.Play(Sfx.UiClick);
        };
        return b;
    }

    public void Bind(WorldView world, WorldSession session)
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        Close();
        (_world, _session, _actions, _odds, _cave) = (world, session, session?.Actions, null, -1);
        if (_actions != null) _actions.EventReceived += OnEvent;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
    }

    void OnEvent(GameEvent e)
    {
        if (e is not CaveRaidOddsEvent o || o.Cave != _cave || !_window.Visible) return;
        if (o.Count != Soldiers().Count(u => _chosen.Contains(u.Id))) return; // the answer to an older choice
        (_odds, _stale) = (o, false);
        Refresh();
    }

    /// <summary>Opens the window; with soldiers those are chosen, else every healthy one.</summary>
    public void Open(int cave, IEnumerable<long> units)
    {
        if (_world?.Generator?.Caves?.Get(cave) == null) return;
        bool was = _window.Visible;
        _cave = cave;
        _odds = null;
        _chosen.Clear();
        var free = Soldiers();
        var asked = units?.ToHashSet();
        foreach (var u in free)
            if (asked is { Count: > 0 } ? asked.Contains(u.Id) : CombatRules.Fraction(u) >= 0.5f) _chosen.Add(u.Id);
        _window.Visible = true;
        Ask();
        Refresh();
        if (!was) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!_window.Visible) return;
        _window.Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    /// <summary>Esc closes the window first (before the unit control, which would deselect the soldiers with it).</summary>
    public override void _Input(InputEvent e)
    {
        if (!_window.IsVisibleInTree() || !e.IsActionPressed("ui_cancel") || GetViewport().GuiGetFocusOwner() is LineEdit) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Own soldiers who can go, the healthiest first.</summary>
    List<Unit> Soldiers() => (_session?.Units?.All ?? Enumerable.Empty<Unit>()).Where(u => u.Team == VillageRules.LocalTeam && CaveRaidRules.Free(u))
        .OrderByDescending(CombatRules.Fraction).ThenBy(u => u.Id).ToList();

    void ChooseAll(bool on)
    {
        _chosen.Clear();
        if (on) _chosen.UnionWith(Soldiers().Select(u => u.Id));
        Ask();
        Refresh();
    }

    /// <summary>One more (the healthiest) or one less (the weakest) of a kind; Shift = five.</summary>
    public void Change(string kind, int by)
    {
        var of = Soldiers().Where(u => u.Kind == kind).ToList();
        for (int i = 0; i < Math.Abs(by); i++)
        {
            var u = by > 0 ? of.Find(o => !_chosen.Contains(o.Id)) : of.FindLast(o => _chosen.Contains(o.Id));
            if (u == null) break;
            if (by > 0) _chosen.Add(u.Id);
            else _chosen.Remove(u.Id);
        }
        Ask();
        Refresh();
    }

    void Ask()
    {
        _stale = true;
        _ask = 1;
        _actions?.Send(new CaveRaidCommand("odds", _cave, _chosen.OrderBy(id => id).ToList()));
    }

    void Send()
    {
        if (_send.Disabled) return;
        _actions?.Send(new CaveRaidCommand("start", _cave, _chosen.OrderBy(id => id).ToList()));
        AudioManager.Play(Sfx.UiClick);
        Close();
    }

    Row RowOf(TroopDef def)
    {
        if (_kinds.TryGetValue(def.Id, out var row)) return row;
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        panel.AddThemeStyleboxOverride("panel", CraftingStyle.Row);
        _rows.AddChild(panel);
        var pad = UiTheme.Margin(10, 4, 10, 4);
        panel.AddChild(pad);
        var r = CraftingStyle.Quiet(UiTheme.HBox(8));
        pad.AddChild(r);
        row = new Row { Root = panel, Name = CraftingStyle.Text("", 15, UiTheme.Text), Count = CraftingStyle.Text("", 16, UiTheme.Text, bold: true) };
        row.Name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.Name.VerticalAlignment = VerticalAlignment.Center;
        row.Count.CustomMinimumSize = new Vector2(70, 0);
        row.Count.HorizontalAlignment = HorizontalAlignment.Center;
        row.Count.VerticalAlignment = VerticalAlignment.Center;
        string kind = def.Id;
        row.Less = Small("−", 34, () => Change(kind, Input.IsKeyPressed(Key.Shift) ? -5 : -1));
        row.More = Small("+", 34, () => Change(kind, Input.IsKeyPressed(Key.Shift) ? 5 : 1));
        row.Less.TooltipText = row.More.TooltipText = "Mit Umschalt fünf auf einmal";
        r.AddChild(row.Name);
        r.AddChild(row.Less);
        r.AddChild(row.Count);
        r.AddChild(row.More);
        return _kinds[def.Id] = row;
    }

    void Refresh()
    {
        if (!_window.Visible) return;
        var site = _world?.Generator?.Caves?.Get(_cave);
        if (site == null)
        {
            Close();
            return;
        }
        var free = Soldiers();
        _chosen.RemoveWhere(id => !free.Any(u => u.Id == id));
        _title.Text = CaveRules.Label(site, _session.Caves?.Get(_cave));
        var raid = _session.CaveRaids.Raids.Find(r => r.Cave == _cave);
        _state.Text = raid != null ? $"Dein Trupp: {CaveRaidRules.PhaseText(raid)}" : _odds != null ? $"{_odds.Foes} Gegner warten darin" : "";
        _state.Visible = _state.Text.Length > 0;
        foreach (var def in MilitaryRules.Kinds)
        {
            var of = free.Where(u => u.Kind == def.Id).ToList();
            if (of.Count == 0)
            {
                if (_kinds.TryGetValue(def.Id, out var gone)) gone.Root.Visible = false;
                continue;
            }
            var row = RowOf(def);
            row.Root.Visible = true;
            int hurt = of.Count(u => CombatRules.Fraction(u) < 0.95f), n = of.Count(u => _chosen.Contains(u.Id));
            row.Name.Text = hurt > 0 ? $"{def.Plural} ({hurt} verwundet)" : def.Plural;
            row.Count.Text = $"{n} / {of.Count}";
            row.Less.Disabled = n == 0;
            row.More.Disabled = n == of.Count;
        }
        _none.Visible = free.Count == 0;
        _all.Visible = _nobody.Visible = free.Count > 0;
        bool some = _chosen.Count > 0;
        string problem = _odds?.Problem ?? (some ? null : CaveRaidRules.TextNoSoldiers);
        if (some && _odds != null)
        {
            _chance.Text = $"Siegchance {CaveRaidRules.Percent(_odds.Chance)}";
            _back.Text = $"Von {_chosen.Count} kommen etwa zurück: {Math.Round(_odds.BackWon):0} nach einem Sieg, {Math.Round(_odds.BackLost):0} nach einer Niederlage.";
            _bar.Value = _odds.Chance;
            var color = _odds.Chance >= 0.7 ? new Color(0.45f, 0.78f, 0.35f) : _odds.Chance >= 0.4 ? new Color(0.95f, 0.75f, 0.25f) : new Color(0.88f, 0.32f, 0.25f);
            _fill.BgColor = color;
            _chance.AddThemeColorOverride("font_color", color.Lightened(0.2f));
        }
        else
        {
            _chance.Text = "Siegchance –";
            _back.Text = "";
            _bar.Value = 0;
            _chance.AddThemeColorOverride("font_color", UiTheme.TextDim);
        }
        if (problem != null) _back.Text = problem;
        _back.AddThemeColorOverride("font_color", problem != null ? CraftingStyle.Missing : UiTheme.Text);
        _send.Disabled = problem != null || _stale || _actions == null;
        Place();
    }

    /// <summary>Centred, but above the panel of the selection at the lower edge.</summary>
    void Place()
    {
        _window.ResetSize();
        var view = GetViewportRect().Size;
        var size = _window.Size;
        float top = Mathf.Min((view.Y - size.Y) / 2, view.Y - 125 - size.Y);
        _window.Position = new Vector2((view.X - size.X) / 2, Mathf.Max(8, top)).Round();
    }

    public override void _Process(double delta)
    {
        if (!_window.Visible) return;
        Place();
        _ask -= delta;
        if (_ask > 0) return;
        _chosen.RemoveWhere(id => _session?.Units?.Get(id) is not { } u || !CaveRaidRules.Free(u));
        bool stale = _stale;
        Ask();
        _stale = stale; // the same soldiers: the button stays usable while the numbers are renewed
        Refresh();
    }
}
