using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.16 cave HUD: the boss's health bar at the top of the screen while the hero is in a cave with a living boss,
/// the name of the cave, and a prompt with a button above the key hints when the hero stands at an entrance, the
/// exit or the chest ("Höhle betreten", "Höhle verlassen", "Truhe öffnen").
/// </summary>
public partial class CaveHud : Control
{
    WorldView _world;
    WorldSession _session;
    CaveView _caves;
    PanelContainer _bossPanel, _promptPanel;
    Label _bossName, _caveName, _promptText;
    ProgressBar _bossBar;
    Button _promptButton;
    (int Cave, CaveAction Action, double X, double Z)? _usable;
    // 0.42: the bar while the hero stands in a mouth or the exit (CaveGateEvent from the authority).
    readonly PanelContainer _gatePanel;
    readonly Label _gateText;
    readonly ProgressBar _gateBar;
    IGameActions _gateActions;
    CaveGateEvent _gate;
    double _gateTime;

    /// <summary>0.49: the prompt (with the bar above it) as shown (empty = none); the feed stays above it where they meet.</summary>
    public Rect2 PromptRect
    {
        get
        {
            if (!IsVisibleInTree()) return new Rect2();
            var r = _promptPanel.Visible ? _promptPanel.GetGlobalRect() : new Rect2();
            if (!_gatePanel.Visible) return r;
            return r.Size.X > 0 ? r.Merge(_gatePanel.GetGlobalRect()) : _gatePanel.GetGlobalRect();
        }
    }

    /// <summary>0.54: lower edge of the cave's name and the boss bar at the top centre (0 = neither); the notices start below.</summary>
    public float TopBottom => !IsVisibleInTree() ? 0f : _bossPanel.Visible ? _bossPanel.GetGlobalRect().End.Y
        : _caveName.Visible && _caveName.Text.Length > 0 ? _caveName.GetGlobalRect().End.Y : 0f;

    /// <summary>Lower edge of the prompt from the bottom of the screen: over the hotbar, or over the panel of the selection and the build menu.</summary>
    float PromptBottom(bool firstPerson)
    {
        if (firstPerson) return -PromptLiftFirstPerson;
        var screen = GetViewportRect().Size;
        return HudLayout.Floor(screen.X * 0.5f - 280f, screen.X * 0.5f + 280f, 70f) - screen.Y;
    }

    /// <summary>0.42: the gate bar's text ("" = none) and fill 0..1 (tests).</summary>
    public string GateShown => _gatePanel.Visible ? _gateText.Text : "";
    public float GateFill => _gatePanel.Visible ? (float)_gateBar.Value : 0f;
    /// <summary>0.42: gate bars started so far (tests).</summary>
    public int GateStarts { get; private set; }

    /// <summary>Boss health shown right now (0..1; -1 = no bar) (tests).</summary>
    public float BossShown { get; private set; } = -1f;
    /// <summary>The prompt shown right now ("" = none) (tests).</summary>
    public string PromptShown { get; private set; } = "";
    /// <summary>0.31: the crosshair is shown (first person) (tests).</summary>
    public bool CrosshairShown => _crosshair.Visible;

    readonly Crosshair _crosshair;
    /// <summary>0.34: in first person the prompt sits higher (the hotbar of tools and weapon is at the bottom centre).</summary>
    public const float PromptLiftFirstPerson = GearHotbar.Reach + 14f; // above the hotbar and the name of its slot

    /// <summary>0.31: a small cross in the middle of the screen (first person: clicks aim there).</summary>
    sealed partial class Crosshair : Control
    {
        /// <summary>0.40: an enemy is under the crosshair (a click attacks it).</summary>
        public bool OnEnemy;
        /// <summary>0.52: what is left of spanning the crossbow (a ring round the cross fills).</summary>
        public float Reload;

        public override void _Draw()
        {
            var c = Size * 0.5f;
            var shade = new Color(0f, 0f, 0f, 0.55f);
            var col = OnEnemy ? new Color(1f, 0.25f, 0.18f, 1f) : new Color(1f, 0.95f, 0.85f, 0.9f);
            foreach (var (w, colr) in new[] { (4f, shade), (2f, col) })
            {
                DrawLine(c + new Vector2(-11, 0), c + new Vector2(-4, 0), colr, w);
                DrawLine(c + new Vector2(4, 0), c + new Vector2(11, 0), colr, w);
                DrawLine(c + new Vector2(0, -11), c + new Vector2(0, -4), colr, w);
                DrawLine(c + new Vector2(0, 4), c + new Vector2(0, 11), colr, w);
            }
            DrawCircle(c, 1.6f, col);
            if (Reload <= 0f) return;
            DrawArc(c, 19f, 0f, Mathf.Tau, 40, shade, 6f, true);
            DrawArc(c, 19f, -Mathf.Pi * 0.5f, Mathf.Tau * (1f - Reload) - Mathf.Pi * 0.5f, 40, new Color(1f, 0.82f, 0.35f), 3.5f, true);
        }
    }

    readonly Label _attackText;
    readonly ProgressBar _attackBar;
    readonly StyleBoxFlat _attackFill;

    /// <summary>0.40: the special attack announced right now ("Bodenstampfer – lauf aus dem Kreis!", "" = none) and its fill 0..1 (tests).</summary>
    public string AttackShown { get; private set; } = "";
    public float AttackFill => (float)_attackBar.Value;
    /// <summary>0.40: the crosshair is red: an enemy is under it (tests).</summary>
    public bool CrosshairOnEnemy => _crosshair.Visible && _crosshair.OnEnemy;

    void ShowAttack(BossTelegraph t)
    {
        string text = t != null ? BossAttackRules.Label(t.Kind) : "";
        if (text != AttackShown)
        {
            AttackShown = text;
            _attackText.Text = text;
            if (t != null)
            {
                var color = BossTelegraph.ColorOf(t.Kind);
                _attackText.AddThemeColorOverride("font_color", color.Lightened(0.25f));
                _attackFill.BgColor = color;
            }
        }
        _attackBar.Value = t?.Progress ?? 0;
        if (_attackText.Visible == (t != null)) return;
        _attackText.Visible = _attackBar.Visible = t != null;
        _bossPanel.ResetSize();
        _bossPanel.OffsetLeft = _bossPanel.OffsetRight = 0; // grows on both sides again: stays in the middle
        _bossPanel.OffsetTop = _bossPanel.OffsetBottom = 96;
    }

    /// <summary>0.42: the prompt says how to go through without a click.</summary>
    public const string TextWalkIn = "hineinlaufen und kurz stehen bleiben";

    public static CaveHud Ensure(Control hud)
    {
        var h = hud.GetNodeOrNull<CaveHud>("CaveHud");
        if (h == null)
        {
            h = new CaveHud { Name = "CaveHud" };
            hud.AddChild(h);
        }
        return h;
    }

    public CaveHud()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _bossPanel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _bossPanel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.06f, 0.03f, 0.03f, 0.82f), 8, new Color(0.7f, 0.2f, 0.15f, 0.7f), 1, 16, 8));
        _bossPanel.SetAnchorsPreset(LayoutPreset.CenterTop);
        _bossPanel.GrowHorizontal = GrowDirection.Both;
        _bossPanel.OffsetTop = 96;
        AddChild(_bossPanel);
        var bv = UiTheme.VBox(4);
        bv.CustomMinimumSize = new Vector2(460, 0); // 0.40: the longest attack hint fits, so the panel keeps its width
        _bossPanel.AddChild(bv);
        _bossName = UiTheme.Label("", 18, new Color(1f, 0.85f, 0.75f), bold: true);
        _bossName.HorizontalAlignment = HorizontalAlignment.Center;
        bv.AddChild(_bossName);
        _bossBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(420, 16), MouseFilter = MouseFilterEnum.Ignore };
        _bossBar.AddThemeStyleboxOverride("background", UiTheme.Box(new Color(0.1f, 0.03f, 0.03f, 0.95f), 4, UiTheme.Line(0.12f), 1, 0, 0));
        _bossBar.AddThemeStyleboxOverride("fill", UiTheme.Box(new Color(0.78f, 0.16f, 0.12f), 4, null, 0, 0, 0));
        bv.AddChild(_bossBar);
        // 0.40: which special attack is coming and what to do, with a bar that is full at the impact.
        _attackText = UiTheme.Label("", 17, UiTheme.Text, bold: true);
        _attackText.HorizontalAlignment = HorizontalAlignment.Center;
        _attackText.MouseFilter = MouseFilterEnum.Ignore;
        bv.AddChild(_attackText);
        _attackBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(420, 7), MouseFilter = MouseFilterEnum.Ignore };
        _attackBar.AddThemeStyleboxOverride("background", UiTheme.Box(new Color(0.1f, 0.06f, 0.03f, 0.95f), 3, UiTheme.Line(0.12f), 1, 0, 0));
        _attackFill = UiTheme.Box(Colors.White, 3, null, 0, 0, 0);
        _attackBar.AddThemeStyleboxOverride("fill", _attackFill);
        bv.AddChild(_attackBar);
        ShowAttack(null);

        _caveName = UiTheme.Label("", 15, new Color(0.85f, 0.8f, 0.7f));
        _caveName.SetAnchorsPreset(LayoutPreset.CenterTop);
        _caveName.GrowHorizontal = GrowDirection.Both;
        _caveName.HorizontalAlignment = HorizontalAlignment.Center;
        _caveName.OffsetTop = 72;
        _caveName.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_caveName);

        _promptPanel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _promptPanel.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Field with { A = 0.86f }), 8, new Color(1f, 0.8f, 0.45f, 0.5f), 1, 14, 8));
        _promptPanel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _promptPanel.GrowHorizontal = GrowDirection.Both;
        _promptPanel.GrowVertical = GrowDirection.Begin;
        _promptPanel.OffsetBottom = -70;
        AddChild(_promptPanel);
        var row = UiTheme.HBox(12);
        _promptPanel.AddChild(row);
        _promptText = UiTheme.Label("", 16, UiTheme.Text);
        _promptText.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(_promptText);
        _promptButton = UiTheme.Button("", 0, 36, 16);
        _promptButton.Pressed += Press;
        row.AddChild(_promptButton);

        _gatePanel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _gatePanel.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Field with { A = 0.86f }), 8, new Color(1f, 0.8f, 0.45f, 0.5f), 1, 14, 8));
        _gatePanel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _gatePanel.GrowHorizontal = GrowDirection.Both;
        _gatePanel.GrowVertical = GrowDirection.Begin;
        AddChild(_gatePanel);
        var gv = UiTheme.VBox(5);
        _gatePanel.AddChild(gv);
        _gateText = UiTheme.Label("", 16, UiTheme.Warning, bold: true);
        _gateText.HorizontalAlignment = HorizontalAlignment.Center;
        gv.AddChild(_gateText);
        _gateBar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(300, 10), MouseFilter = MouseFilterEnum.Ignore };
        _gateBar.AddThemeStyleboxOverride("background", UiTheme.Box(new Color(0.1f, 0.08f, 0.05f, 0.95f), 4, UiTheme.Line(0.12f), 1, 0, 0));
        _gateBar.AddThemeStyleboxOverride("fill", UiTheme.Box(UiTheme.Warning, 4, null, 0, 0, 0));
        gv.AddChild(_gateBar);

        _crosshair = new Crosshair { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _crosshair.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_crosshair);
    }

    public void Bind(WorldView world, WorldSession session, CaveView caves)
    {
        _world = world;
        _session = session;
        _caves = caves;
        if (_gateActions != null) _gateActions.EventReceived -= OnGateEvent;
        _gateActions = session?.Actions;
        if (_gateActions != null) _gateActions.EventReceived += OnGateEvent;
        _gate = null;
    }

    public override void _ExitTree()
    {
        if (_gateActions != null) _gateActions.EventReceived -= OnGateEvent;
        _gateActions = null;
    }

    /// <summary>0.42: the authority started or ended the bar of standing in a mouth or the exit.</summary>
    void OnGateEvent(GameEvent e)
    {
        switch (e)
        {
            case CaveGateEvent { Op: "start" } g:
                _gate = g;
                _gateTime = g.Elapsed;
                GateStarts++;
                break;
            case CaveGateEvent:
            case CaveTravelEvent:
                _gate = null;
                break;
        }
    }

    void ShowGate(double delta, bool firstPerson)
    {
        if (_gate == null || _world?.Player is not { Downed: false })
        {
            _gatePanel.Visible = false;
            return;
        }
        _gateTime += delta;
        _gateText.Text = CaveGateRules.Text(_gate.Action);
        _gateBar.Value = Math.Clamp(_gateTime / Math.Max(0.05, _gate.Seconds), 0, 1);
        _gatePanel.OffsetBottom = PromptBottom(firstPerson) - 64;
        _gatePanel.Visible = true;
    }

    /// <summary>0.53: what the clan's squad does at this cave, or null.</summary>
    string RaidLine(int cave) => _session?.CaveRaids.Raids.Find(r => r.Cave == cave) is { } r ? CaveRaidRules.PhaseText(r) : null;

    /// <summary>The prompt's button (tests click it through <see cref="Press"/>).</summary>
    public void Press()
    {
        if (_usable is { } u) _caves?.Use(u.Cave, u.Action);
    }

    public override void _Process(double delta)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        if (p == null || gen?.Caves == null || _caves == null || !IsInstanceValid(_caves))
        {
            _bossPanel.Visible = _promptPanel.Visible = false;
            _crosshair.Visible = false;
            _caveName.Text = "";
            BossShown = -1f;
            PromptShown = "";
            return;
        }
        var site = gen.Caves.SiteAt(p.WorldX, p.WorldZ);
        _caveName.Text = site != null ? CaveRules.Label(site, _session?.Caves?.Get(site.Id)) : "";
        _crosshair.Visible = site != null && _world.Rig?.FirstPerson == true;
        _promptPanel.OffsetBottom = PromptBottom(_crosshair.Visible); // 0.34: room for the first-person hotbar (bottom centre)
        ShowGate(delta, _crosshair.Visible); // 0.42

        // Boss bar: the living boss of this cave.
        Unit boss = null;
        string bossKind = CaveThemes.BossKind(null, site?.Theme);
        if (site != null)
            foreach (var u in _session?.Units.All ?? Array.Empty<Unit>())
                if (u.Kind == bossKind && site.Contains(u.X, u.Z))
                {
                    boss = u;
                    break;
                }
        _bossPanel.Visible = boss != null;
        ShowAttack(boss != null ? _caves.Warning : null);
        bool onEnemy = _crosshair.Visible && _world.Units?.HoverEnemy != null;
        float reload = _world.Player?.ReloadShare ?? 0f;
        if (reload != _crosshair.Reload) // 0.52
        {
            _crosshair.Reload = reload;
            _crosshair.QueueRedraw();
        }
        if (onEnemy != _crosshair.OnEnemy)
        {
            _crosshair.OnEnemy = onEnemy;
            _crosshair.QueueRedraw();
        }
        if (boss != null)
        {
            float f = CombatRules.Fraction(boss);
            _bossBar.Value = f;
            _bossName.Text = $"{EnemyDatabase.Get(boss.Kind)?.Name ?? "Wächter"} · {Mathf.CeilToInt(CombatRules.Health(boss))} / {Mathf.CeilToInt(CombatRules.MaxHealth(boss))}";
            BossShown = f;
        }
        else BossShown = -1f;

        // Prompt.
        _usable = p.Downed ? null : _caves.UsableNear(p.WorldX, p.WorldZ, CaveDatabase.Data.UseReach);
        if (_usable is { } us)
        {
            var st = _session?.Caves?.Get(us.Cave);
            (string text, string button) = us.Action switch
            {
                CaveAction.OpenHaul => (CaveRaidRules.TextChest, CaveRaidRules.TextOpen), // 0.53
                CaveAction.Enter when !CaveRaidRules.HeroEnters => (RaidLine(us.Cave) ?? CaveFindRules.Label(gen.Caves.Get(us.Cave), st, _session?.CavesKnown), CaveRaidRules.TextSend),
                CaveAction.Enter => ($"{CaveFindRules.Label(gen.Caves.Get(us.Cave), st, _session?.CavesKnown)} · {TextWalkIn}", CaveRules.TextEnter), // 0.42: or walk in and stand
                CaveAction.Leave => ($"Ausgang · {TextWalkIn}", CaveRules.TextLeave),
                _ => (st?.Cleared == true ? (st.Chest.Count > 0 ? "Schatztruhe" : "Leere Truhe") : "Truhe des Wächters", CaveRules.TextChest),
            };
            _promptText.Text = text;
            _promptButton.Text = button;
            _promptButton.Disabled = us.Action == CaveAction.OpenChest && (st?.Cleared != true || st.Chest.Count == 0);
            _promptPanel.Visible = true;
            _promptPanel.MouseFilter = MouseFilterEnum.Stop;
            PromptShown = button;
        }
        else
        {
            _promptPanel.Visible = false;
            PromptShown = "";
        }
    }
}
