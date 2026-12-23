using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.16 hero progression in the HUD (roadmap stages 38-39): a small panel just above the health display in the bottom
/// left corner with the hero's level, a slim experience bar, free skill points, and one button per unlocked ability
/// (Kampfschrei on ability_1, Wirbelschlag on ability_2; F3 and F4 since 0.49) with its cooldown counting down. Keys and clicks send
/// UseAbilityCommand; the server checks the cooldown. Reads session.Progress (the mirror's on a client). Created by
/// Main.BindHeroSkills as child "HeroBar" of the HUD.
/// </summary>
public partial class HeroBar : Control
{
    const float Left = 20;

    sealed class AbilityView
    {
        public AbilityDef Def;
        public Button Button;
        public Label Key;
        public Label Cooldown;
        public ColorRect Shade;
        public string Action;

        /// <summary>Key and tooltip by the current binding.</summary>
        public void Label()
        {
            string key = Core.InputSetup.DescribeAction(Action, 0, shortForm: true);
            if (Key.Text == key && Button.TooltipText.Length > 0) return;
            Key.Text = key;
            Button.TooltipText = $"{Def.Name} (Taste {KeyText.Resolve($"{{key:{Action}}}")})\n{Def.Description}\nAbklingzeit {AttributeFormat.Number(Def.Cooldown, 0)} s";
        }
    }

    readonly PanelContainer _panel;
    readonly Label _level;
    readonly ProgressBar _xp;
    readonly Label _xpText;
    readonly Label _points;
    readonly HBoxContainer _abilities;
    readonly HBoxContainer _orders;
    readonly List<AbilityView> _views = new(), _orderViews = new();
    double _orderScan;

    WorldSession _session;
    IGameActions _actions;
    HeroProgress _progress;
    int _shownLevel;
    int _shownVersion = -1;
    string _shownAbilities = "";
    double _stamp;
    Dictionary<string, double> _cooldowns = new();
    Dictionary<string, double> _active = new();

    /// <summary>Main: may the keys use abilities now?</summary>
    public Func<bool> CanUse { get; set; }
    /// <summary>Abilities sent by key or click (tests).</summary>
    public int Used { get; private set; }

    public static HeroBar Find(Control hud) => hud?.GetNodeOrNull<HeroBar>("HeroBar");

    public static HeroBar Ensure(Control hud, WorldSession session)
    {
        var b = Find(hud);
        if (b == null)
        {
            b = new HeroBar { Name = "HeroBar" };
            hud.AddChild(b);
            HudOrder.BelowWindows(hud, b); // 0.34: windows above the HUD bars
        }
        b.Bind(session);
        return b;
    }

    public HeroBar()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Ignore };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.7f), 8, new Color(1, 1, 1, 0.06f), 1, 12, 7));
        AddChild(_panel);
        var row = UiTheme.HBox(10);
        row.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(row);

        var col = UiTheme.VBox(3);
        col.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(col);
        var top = UiTheme.HBox(8);
        top.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(top);
        _level = UiTheme.Label("Stufe 1", 14, UiTheme.Text, bold: true);
        _level.MouseFilter = MouseFilterEnum.Ignore;
        top.AddChild(_level);
        _points = UiTheme.Label("", 14, UiTheme.Warning, bold: true);
        _points.MouseFilter = MouseFilterEnum.Ignore;
        top.AddChild(_points);
        _xp = UiTheme.WorkBar(150, 7);
        _xp.AddThemeStyleboxOverride("fill", UiTheme.Box(new Color(0.93f, 0.74f, 0.32f), 4, null, 0, 0, 0));
        col.AddChild(_xp);
        _xpText = UiTheme.Label("", 14, UiTheme.TextDim);
        _xpText.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(_xpText);

        _abilities = UiTheme.HBox(6);
        _abilities.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(_abilities);
        _orders = UiTheme.HBox(6); // 0.45: orders to the soldiers near the hero
        _orders.MouseFilter = MouseFilterEnum.Ignore;
        _orders.Visible = false;
        row.AddChild(_orders);
    }

    public void Bind(WorldSession session)
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = session?.Actions;
        if (_actions != null) _actions.EventReceived += OnEvent;
        _session = session;
        _shownVersion = -1;
        _shownAbilities = "";
        Visible = session != null;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    /// <summary>Sounds of the local hero's abilities.</summary>
    void OnEvent(GameEvent e)
    {
        if (e is HeroAbilityEvent a && a.NetId == _actions?.LocalNetId)
            Core.AudioManager.Play(a.Ability == AbilityDef.Whirl ? Core.Sfx.CombatSwing : Core.Sfx.WarCry);
    }

    // ---------------------------------------------------------------- input

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Visible || e.IsEcho()) return;
        if (_orders.Visible && CanUse?.Invoke() == true && LeaderRules.Data.Orders.FirstOrDefault(o => e.IsActionPressed(LeaderRules.ActionOf(o.Id))) is { } order)
        {
            UseOrder(order.Id);
            GetViewport().SetInputAsHandled();
            return;
        }
        int key = e.IsActionPressed("ability_1") ? 1 : e.IsActionPressed("ability_2") ? 2 : 0;
        if (key == 0 || CanUse?.Invoke() != true) return;
        var a = SkillDatabase.AbilityOnKey(key);
        if (a == null || !SkillRules.Unlocked(_session?.Progress?.Skills, a.Id)) return;
        Use(a.Id);
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Sends UseAbilityCommand (key, click, tests).</summary>
    public void Use(string ability)
    {
        if (_session?.Actions == null) return;
        _session.Actions.Send(new UseAbilityCommand(ability));
        Used++;
    }

    /// <summary>0.45: sends HeroOrderCommand (key, click, tests).</summary>
    public void UseOrder(string order)
    {
        if (_session?.Actions == null) return;
        _session.Actions.Send(new HeroOrderCommand(order));
        Used++;
    }

    /// <summary>0.45: the orders show while the clan has soldiers and the hero is on the surface (twice a second).</summary>
    void RefreshOrders(double delta)
    {
        _orderScan -= delta;
        if (_orderScan > 0) return;
        _orderScan = 0.5;
        if (_orderViews.Count == 0)
            foreach (var o in LeaderRules.Data.Orders)
            {
                var v = AddAbility(new AbilityDef { Id = LeaderRules.ProgressKey(o.Id), Name = o.Name, Description = $"{o.Description}\nImmer: Soldaten nah am Helden haben {LeaderRules.AuraText()}.", Icon = o.Icon, Cooldown = o.Cooldown },
                    _orders, LeaderRules.ActionOf(o.Id), () => UseOrder(o.Id));
                _orderViews.Add(v);
            }
        bool cave = HeroUnderground?.Invoke() == true;
        _orders.Visible = !cave && _session.Units.All.Any(u => u.Team == VillageRules.LocalTeam && MilitaryRules.IsSoldier(u));
        foreach (var v in _views.Concat(_orderViews)) v.Label(); // rebound keys
    }

    /// <summary>0.45 (Main): the hero is in a cave.</summary>
    public Func<bool> HeroUnderground { get; set; }

    // ---------------------------------------------------------------- display

    /// <summary>The world clock (0.45: the cooldowns follow the game speed like on the server).</summary>
    double Now => _session?.Changes.Now ?? 0;

    /// <summary>Seconds until an ability is ready as this display counts them (0 = ready).</summary>
    public double CooldownLeft(string ability) => _cooldowns.TryGetValue(ability, out double s) ? Math.Max(0, s - (Now - _stamp)) : 0;

    /// <summary>Seconds an ability still works (Kampfschrei), 0 = not active.</summary>
    public double ActiveLeft(string ability) => _active.TryGetValue(ability, out double s) ? Math.Max(0, s - (Now - _stamp)) : 0;

    /// <summary>"Stufe 3 · 45/141 EP · 1 Skillpunkt · Kampfschrei bereit" (tests, logs).</summary>
    public string Describe()
    {
        var g = _session?.Progress;
        if (g == null) return "";
        string s = $"{_level.Text} · {_xpText.Text}" + (_points.Text.Length > 0 ? $" · {_points.Text}" : "");
        foreach (var v in _views)
        {
            double cd = CooldownLeft(v.Def.Id);
            s += $" · {v.Def.Name} " + (cd > 0 ? $"{Math.Ceiling(cd):0} s" : "bereit");
        }
        return s;
    }

    /// <summary>Screen rectangle of an ability button ("warcry", "whirl"), empty if not shown (tests).</summary>
    public Rect2 ButtonRect(string ability)
    {
        var v = _views.Concat(_orderViews).FirstOrDefault(x => x.Def.Id == ability);
        return Visible && v != null && IsInstanceValid(v.Button) && v.Button.IsVisibleInTree() ? v.Button.GetGlobalRect() : new Rect2();
    }

    /// <summary>Global rectangle of the panel (tests, screenshots).</summary>
    public Rect2 PanelRect => _panel.GetGlobalRect();

    public override void _Process(double delta)
    {
        using var prof = Profiler.Scope("ui");
        if (_session == null) return;
        var g = _session.Progress;
        if (g != _progress)
        {
            _progress = g;
            _shownVersion = -1;
        }
        if (g == null) return;
        if (g.Version != _shownVersion)
        {
            _shownVersion = g.Version;
            _stamp = Now;
            _cooldowns = g.Cooldowns.ToDictionary(kv => kv.Key, kv => kv.Value);
            _active = g.Active.ToDictionary(kv => kv.Key, kv => kv.Value);
            ShowProgress(g);
        }
        RefreshOrders(delta);
        foreach (var v in _views) ShowAbility(v);
        if (_orders.Visible) foreach (var v in _orderViews) ShowAbility(v);
        // Just above the health display (its panel grows upwards from the bottom left corner).
        var vitals = (GetParent() as Hud)?.Vitals;
        float bottom = vitals != null && vitals.Visible ? vitals.Panel.GetGlobalRect().Position.Y - 8 : GetViewportRect().Size.Y - 150;
        _panel.Size = _panel.GetCombinedMinimumSize();
        _panel.Position = new Vector2(Left, Mathf.Round(bottom - _panel.Size.Y));
    }

    /// <summary>0.36: the key that shows the hero (K if bound, else the inventory key E: the combined window).</summary>
    static string HeroKey()
    {
        string k = Core.InputSetup.DescribeAction("toggle_character", 0, shortForm: true);
        return !string.IsNullOrEmpty(k) ? k : Core.InputSetup.DescribeAction("toggle_inventory", 0, shortForm: true);
    }

    void ShowProgress(HeroProgress g)
    {
        int level = g.Level, need = SkillRules.XpForNext(level), from = SkillRules.XpToReach(level);
        if (_shownLevel > 0 && level > _shownLevel) Core.AudioManager.Play(Core.Sfx.CraftDone); // level-up
        _shownLevel = level;
        _level.Text = $"Stufe {level}";
        _xp.Value = need <= 0 ? 1 : Math.Clamp((g.Xp - from) / (double)need, 0, 1);
        _xpText.Text = need <= 0 ? "Höchste Stufe" : $"{g.Xp - from} / {need} EP";
        int points = g.Points;
        _points.Text = points > 0 ? $"{points} Skillpunkt{(points == 1 ? "" : "e")} ({HeroKey()})" : "";
        var unlocked = SkillRules.UnlockedAbilities(g.Skills);
        string key = string.Join(",", unlocked.Select(a => a.Id));
        if (key == _shownAbilities) return;
        _shownAbilities = key;
        foreach (var c in _abilities.GetChildren())
        {
            _abilities.RemoveChild(c);
            c.QueueFree();
        }
        _views.Clear();
        foreach (var a in unlocked) _views.Add(AddAbility(a, _abilities, "ability_" + a.Key, () => Use(a.Id)));
    }

    AbilityView AddAbility(AbilityDef a, Container parent, string action, Action use)
    {
        var v = new AbilityView { Def = a, Action = action };
        v.Button = new Button { Name = "Ability_" + a.Id, CustomMinimumSize = new Vector2(46, 46), FocusMode = FocusModeEnum.None, ClipContents = true };
        v.Button.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.06f, 0.11f, 0.15f, 0.95f), 7, new Color(1, 1, 1, 0.14f), 1, 0, 0));
        v.Button.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(0.12f, 0.22f, 0.29f, 0.95f), 7, UiTheme.AccentHover, 1, 0, 0));
        v.Button.AddThemeStyleboxOverride("pressed", UiTheme.Box(new Color(0.12f, 0.22f, 0.29f, 0.95f), 7, UiTheme.AccentHover, 2, 0, 0));
        v.Button.Pressed += use;
        parent.AddChild(v.Button);
        var icon = new TextureRect
        {
            Texture = GameData.IconFile(a.Icon), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        icon.SetAnchorsPreset(LayoutPreset.FullRect);
        icon.OffsetLeft = icon.OffsetTop = 4;
        icon.OffsetRight = icon.OffsetBottom = -4;
        v.Button.AddChild(icon);
        v.Shade = new ColorRect { Color = new Color(0, 0, 0, 0.6f), MouseFilter = MouseFilterEnum.Ignore };
        v.Shade.SetAnchorsPreset(LayoutPreset.FullRect);
        v.Button.AddChild(v.Shade);
        v.Cooldown = UiTheme.Label("", 15, UiTheme.Text, bold: true);
        v.Cooldown.SetAnchorsPreset(LayoutPreset.FullRect);
        v.Cooldown.HorizontalAlignment = HorizontalAlignment.Center;
        v.Cooldown.VerticalAlignment = VerticalAlignment.Center;
        v.Cooldown.MouseFilter = MouseFilterEnum.Ignore;
        UiTheme.Outlined(v.Cooldown, 4);
        v.Button.AddChild(v.Cooldown);
        v.Key = UiTheme.Label("", 14, UiTheme.Text, bold: true);
        v.Key.Position = new Vector2(4, 1);
        v.Key.MouseFilter = MouseFilterEnum.Ignore;
        UiTheme.Outlined(v.Key, 3);
        v.Button.AddChild(v.Key);
        v.Label();
        return v;
    }

    void ShowAbility(AbilityView v)
    {
        double cd = CooldownLeft(v.Def.Id), active = ActiveLeft(v.Def.Id);
        // Shade from the top: the share of the cooldown still to go.
        float share = v.Def.Cooldown > 0 ? (float)Math.Clamp(cd / v.Def.Cooldown, 0, 1) : 0;
        v.Shade.AnchorBottom = share;
        v.Shade.OffsetBottom = 0;
        v.Shade.Visible = share > 0;
        v.Cooldown.Text = active > 0 ? $"{Math.Ceiling(active):0}" : cd > 0 ? $"{Math.Ceiling(cd):0}" : "";
        v.Cooldown.AddThemeColorOverride("font_color", active > 0 ? UiTheme.Positive : UiTheme.Text);
    }
}
