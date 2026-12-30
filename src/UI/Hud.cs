using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>In-game overlay: debug window (F2), compass, control hints and short notifications.</summary>
public partial class Hud : Control
{
    readonly Compass _compass;
    /// <summary>0.32: the compass (waypoint marks on its rim).</summary>
    public Compass CompassView => _compass;
    readonly Label _fps;
    readonly Label _toast;
    readonly RichTextLabel _hint;
    readonly PanelContainer _hintBar; // 0.36: shown only while the debug window (F2) is open
    /// <summary>0.36: the key bar at the bottom is shown (only with F2).</summary>
    public bool KeyBarShown => _hintBar.Visible;

    // CONTRACT (stub). Owner: UI agent: create, place and style these in the constructor.
    public InventoryWindow Inventory { get; } = new() { Name = "Inventory", Visible = false };
    public PickupFeed Feed { get; } = new() { Name = "PickupFeed" };
    public InteractionPanel Interaction { get; } = new() { Name = "Interaction" };
    /// <summary>Player list in multiplayer: shown while "show_players" (Tab) is held and a directory is bound.</summary>
    public PlayerList Players { get; } = new() { Name = "Players", Visible = false };
    /// <summary>Debug window in the top left corner ("toggle_debug", F2). Others may add lines with <see cref="DebugPanel.AddLine"/>.</summary>
    public DebugPanel Debug { get; } = new() { Name = "Debug" };
    /// <summary>Handcrafting window ("toggle_crafting", C; roadmap stage 18). Places and styles itself.</summary>
    public CraftingWindow Crafting { get; } = new() { Name = "Crafting", Visible = false };
    /// <summary>Food and water display (roadmap stage 19). Places and styles itself.</summary>
    public VitalsDisplay Vitals { get; } = new() { Name = "Vitals" };
    /// <summary>Build menu and build mode ("toggle_build", B; stage 20). Places and styles itself.</summary>
    public BuildMenu Build { get; } = new() { Name = "Build", Visible = false };
    /// <summary>Storage window of a chest (stage 22). Places and styles itself.</summary>
    public StorageWindow Storage { get; } = new() { Name = "Storage", Visible = false };
    /// <summary>Clock and weather in the upper right corner (stage 29).</summary>
    public ClockDisplay Clock { get; } = new() { Name = "Clock" };
    /// <summary>Village resource bar at the top centre (0.11). Bound by Main to the session's stockpile.</summary>
    public ResourceBar Resources { get; } = new() { Name = "Resources" };
    /// <summary>0.15 performance overlays (F2 + F frame, F2 + T tick); also handles the F2 key itself.</summary>
    public ProfilerOverlay Profiling { get; }

    /// <summary>Network line of the debug window ("Einzelspieler", "Host · …", "Client · …"); set by Main.</summary>
    public Func<string> NetInfo { get; set; }

    WorldView _world;
    string _worldName = "";
    int _seed;
    double _refresh;
    Tween _toastTween;

    /// <summary>Distance of the pickup feed from the right and bottom screen edge (bottom clears the hint bar).</summary>
    const float FeedRight = Gnomeworks.Game.HudLayoutRules.RightEdge;
    const float FeedBottom = Gnomeworks.Game.HudLayoutRules.FeedBottom;

    public Hud()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        Debug.Position = new Vector2(18, 18);
        AddChild(Debug);
        AddDebugLines();
        Profiling = new ProfilerOverlay(this); // 0.15
        AddChild(Profiling);
        Debug.AddLine("Leistung", "profiler", Profiling.HintText);

        const float side = Gnomeworks.Game.HudLayoutRules.CompassSize; // 0.49: placed by HudLayout, left of the minimap
        _compass = new Compass { CustomMinimumSize = new Vector2(side, side), Size = new Vector2(side, side), MouseFilter = MouseFilterEnum.Stop }; // 0.15: clickable (turns the camera)
        AddChild(_compass);
        AddChild(Clock);
        Clock.AddDebugLines(Debug);

        // Optional small frame rate counter below the compass ("FPS anzeigen"; hidden while the debug window is open).
        _fps = HudText.Fit(UiTheme.Outlined(UiTheme.Label("", 14, UiTheme.TextDim), 4), 14);
        _fps.CustomMinimumSize = new Vector2(side + 10f, 0);
        _fps.HorizontalAlignment = HorizontalAlignment.Center;
        _fps.MouseFilter = MouseFilterEnum.Ignore;
        _fps.Visible = false;
        AddChild(_fps);

        var hint = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        hint.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Field with { A = 0.7f }), 8, null, 0, 14, 7));
        hint.SetAnchorsPreset(LayoutPreset.BottomWide); // 0.49: wraps; one line ran out of the window on both sides
        hint.GrowVertical = GrowDirection.Begin;
        hint.OffsetLeft = 16;
        hint.OffsetRight = -16;
        hint.OffsetBottom = -16;
        hint.Visible = false; // 0.36: the key bar only with the debug window (F2) open
        _hintBar = hint;
        AddChild(hint);
        // Keys in bright text, actions dimmed (see FormatHint).
        _hint = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            ScrollActive = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _hint.AddThemeFontSizeOverride("normal_font_size", 14);
        _hint.AddThemeFontSizeOverride("bold_font_size", 14);
        _hint.AddThemeFontOverride("bold_font", UiTheme.Bold);
        _hint.AddThemeColorOverride("default_color", UiTheme.TextDim);
        hint.AddChild(_hint);

        _toast = UiTheme.Outlined(UiTheme.Label("", 18, UiTheme.Text, bold: true));
        _toast.SetAnchorsPreset(LayoutPreset.CenterTop);
        _toast.GrowHorizontal = GrowDirection.Both;
        _toast.OffsetTop = 64; // below the resource bar (0.11)
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _toast.Modulate = new Color(1, 1, 1, 0);
        AddChild(_toast);

        // Top centre, just below the toast line; bound by Main in multiplayer only.
        AddChild(Players);
        Players.BoundChanged += ShowControlHint;

        // Gathering, inventory and crafting overlays. Order = draw order: vitals, work bar and feed
        // below the windows, the cursor tooltip on top.
        AddChild(Vitals);
        AddChild(Resources);
        Feed.SetAnchorsPreset(LayoutPreset.BottomRight);
        Feed.OffsetLeft = Feed.OffsetRight = -FeedRight;
        Feed.OffsetTop = Feed.OffsetBottom = -FeedBottom;
        AddChild(Feed);
        AddChild(Build);
        AddChild(Inventory);
        Build.InventoryRect = () => Inventory.PairCentred ? new Rect2() : InventoryAnchor.WithWindow(Inventory.HomeRect, Storage.PanelRect); // 0.54: the panel of the selection keeps its place under a centred pair
        Build.WindowRect = () => Storage.PanelRect; // 0.49
        AddChild(Crafting);
        AddChild(Storage);
        AddChild(Interaction);
    }

    /// <summary>The standard lines of the debug window (what the info box showed up to 0.5, and more).</summary>
    void AddDebugLines()
    {
        const string world = "Welt", game = "Spiel", perf = "Leistung", net = "Netz";
        Debug.AddLine(world, "pos", () =>
        {
            if (_world == null) return null;
            var (x, z) = Position2D();
            return $"X {UiTheme.Number(x)} · Z {UiTheme.Number(z)} · Höhe {_world.Generator.Height(x, z):0.0} m";
        });
        Debug.AddLine(world, "biome", () =>
        {
            if (_world == null) return null;
            var (x, z) = Position2D();
            var p = _world.Player;
            string state = p == null ? "" : p.Swimming ? " · schwimmt" : p.GroundSpeed > 5.2f ? " · rennt" : p.GroundSpeed > 0.5f ? " · läuft" : "";
            return $"Biom: {_world.Generator.BiomeName(x, z)}{state}";
        });
        Debug.AddLine(world, "seed", () => _world == null ? null
            : $"{Gnomeworks.Game.MapTypes.Label(_world.Generator.Map)} · Seed {_seed} · {UiTheme.Number(_world.Generator.Width)} × {UiTheme.Number(_world.Generator.Depth)} m");
        Debug.AddLine(game, "time", () =>
        {
            var s = _world?.Session;
            if (s == null) return null;
            var t = TimeSpan.FromSeconds(Math.Max(0, s.Changes.Now));
            return $"Spielzeit {(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
        });
        Debug.AddLine(game, "state", () =>
        {
            var s = _world?.Session;
            return s == null ? null : $"Veränderte Rohstoffe {UiTheme.Number(s.Changes.Count)} · Beutel {UiTheme.Number(s.Piles.All.Count)}";
        });
        Debug.AddLine(perf, "fps", () =>
        {
            double ms = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
            return $"{Engine.GetFramesPerSecond():0} FPS · Logik {ms:0.0} ms/Bild";
        });
        Debug.AddLine(perf, "draw", () =>
        {
            int calls = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            int objects = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
            return $"Draw Calls {UiTheme.Number(calls)} · Objekte {UiTheme.Number(objects)}";
        });
        Debug.AddLine(perf, "tiles", () =>
        {
            if (_world == null) return null;
            var t = _world.Terrain;
            return $"Kacheln {t.ReadyCount}/{t.DesiredCount} · Zoom {_world.Rig.Distance:0} m";
        });
        Debug.AddLine(perf, "memory", () =>
        {
            double mb = OS.GetStaticMemoryUsage() / (1024.0 * 1024.0);
            double gc = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            return $"Speicher {mb:0} MB · .NET {gc:0} MB · Nodes {UiTheme.Number((int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount))}";
        });
        Debug.AddLine(net, "net", () => NetInfo?.Invoke());
    }

    (double X, double Z) Position2D()
    {
        var p = _world.Player;
        return (p?.WorldX ?? _world.FocusWorldX, p?.WorldZ ?? _world.FocusWorldZ);
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        HudLayout.Update(this, _world); // 0.49: first of all, every part asks it for its borders
        // While a window is open the feed only uses the space below it; the world hover tooltip
        // is hidden while the pointer is over a window or dragging a slot.
        float lowest = 0;
        if (Inventory.IsOpen) lowest = Mathf.Max(lowest, Inventory.PanelRect.End.Y);
        if (Crafting.IsOpen) lowest = Mathf.Max(lowest, Crafting.PanelRect.End.Y);
        if (Storage.IsOpen) lowest = Mathf.Max(lowest, Storage.PanelRect.End.Y);
        lowest = Mathf.Max(lowest, HudColumn.ColumnBottom); // 0.33 (N2): never over the right column (minimap, event card, profiler)
        // 0.49: above the panel of the selection or the build menu where they reach under it.
        float floor = HudLayout.Floor(Size.X - FeedRight - PickupFeed.MaxWidth, Size.X - FeedRight, FeedBottom);
        if (GetNodeOrNull<CaveHud>("CaveHud")?.PromptRect is { } ask && ask.Size.X > 0 && ask.End.X > Size.X - FeedRight - PickupFeed.MaxWidth) floor = Mathf.Min(floor, ask.Position.Y - Gnomeworks.Game.HudLayoutRules.Gap);
        Feed.OffsetTop = Feed.OffsetBottom = floor - Size.Y;
        Feed.MaxHeight = Gnomeworks.Game.HudLayoutRules.FeedRoom(floor, lowest);
        var mouse = GetViewport().GetMousePosition();
        bool overMachine = GetNodeOrNull<MachineWindow>("Machine") is { IsOpen: true } mw && mw.PanelRect.HasPoint(mouse);
        bool overStation = GetNodeOrNull<StationWindow>("Station") is { IsOpen: true } sw && sw.PanelRect.HasPoint(mouse);
        Interaction.HoverSuppressed = ConfirmPanel.Find(this)?.IsOpen == true || Inventory.IsPointerOver || Crafting.IsPointerOver || Storage.IsPointerOver || Build.IsPointerOver || overMachine || overStation
            || HudNotices.Find(this)?.HasPoint(mouse) == true || Resources.PanelRect.HasPoint(mouse) || Resources.ListRect.HasPoint(mouse) || (GetNodeOrNull<VillageWindow>("Village") is { IsOpen: true } vw && vw.PanelRect.HasPoint(mouse))
            || (GetNodeOrNull<ResearchWindow>("Research") is { IsOpen: true } rw && rw.PanelRect.HasPoint(mouse)) // 0.12
            || (GetNodeOrNull<WikiWindow>("Wiki") is { IsOpen: true } ww && ww.PanelRect.HasPoint(mouse)); // 0.42 help
        Players.Visible = WantPlayerList();
        _toast.OffsetTop = Mathf.Max(64, Mathf.Max(HudNotices.BottomOf(this), Mathf.Max(AgeProgressBanner.BottomOf(this), RaidHud.BottomOf(this))) + 8); // 0.15: below a running age advance; 0.54: and the notices
        // The crafting window sits on the left: the debug window moves beside it while both are open.
        float debugX = Crafting.IsOpen && Crafting.PanelRect.Size.X > 0 ? Crafting.PanelRect.End.X + 12 : 18;
        if (Debug.Position.X != debugX) Debug.Position = new Vector2(debugX, 18);
    }

    /// <summary>0.49: the compass and the FPS line under it (HudLayout).</summary>
    internal void PlaceCompass(Vector2 at)
    {
        if (_compass.Position != at) _compass.Position = at;
        _fps.Position = at + new Vector2(-5f, _compass.Size.Y);
    }

    /// <summary>Held "show_players" with a bound directory, but not while typing in a text field.</summary>
    bool WantPlayerList()
    {
        if (!Players.IsBound || !IsVisibleInTree() || !Input.IsActionPressed("show_players")) return false;
        return GetViewport()?.GuiGetFocusOwner() is not (LineEdit or TextEdit);
    }

    public void UpdateFrom(WorldView world, string worldName, int seed, double delta)
    {
        _world = world;
        _worldName = worldName ?? "";
        _seed = seed;
        _compass.SetYaw(world.Rig.Yaw);
        _compass.Rig = world.Rig; // 0.15: compass clicks turn the camera
        Clock.UpdateFrom(world.Session?.Clock, delta);

        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = 0.15;

        Debug.Title = _worldName;
        if (Debug.IsOpen) Debug.Refresh();
        _hintBar.Visible = Debug.IsOpen;
        _fps.Visible = GameSettings.Current.ShowFps && !Debug.IsOpen;
        if (_fps.Visible) _fps.Text = $"{Engine.GetFramesPerSecond():0} FPS";
    }

    /// <summary>F2: opens or closes the debug window.</summary>
    public void ToggleDebug()
    {
        Debug.Title = _worldName;
        Debug.Toggle();
        Debug.MoveToFront(); // 0.52.1: with its ZIndex above every other window
        _hintBar.Visible = Debug.IsOpen;
        _fps.Visible = GameSettings.Current.ShowFps && !Debug.IsOpen;
    }

    /// <summary>New world: rebuilds the control hint from the current bindings and hides the player list.</summary>
    public void Reset()
    {
        Players.Visible = false;
        ShowControlHint();
    }

    public override void _EnterTree() => GameSettings.Changed += OnSettingsChanged;

    public override void _ExitTree() => GameSettings.Changed -= OnSettingsChanged;

    /// <summary>Key bindings or "FPS anzeigen" changed: rebuild the hint and refresh the counters at once.</summary>
    internal void OnSettingsChanged()
    {
        ShowControlHint();
        _refresh = 0;
    }

    /// <summary>Shows the control hint in the bottom bar.</summary>
    internal void ShowControlHint() => _hint.Text = FormatHint(HintItems(Players.IsBound));

    /// <summary>The hint line as plain text, e.g. "WASD laufen · Shift rennen · …" (<paramref name="players"/> adds "Tab Spieler").</summary>
    public static string HintText(bool players = false) => string.Join(" · ", HintItems(players).Select(i => $"{i.Key} {i.Action}"));

    /// <summary>
    /// (key, action) pairs of the hint bar, built from the current bindings
    /// (primary binding of each action; unbound actions are left out). "Spieler" (the player
    /// list key) only in multiplayer.
    /// </summary>
    static List<(string Key, string Action)> HintItems(bool players)
    {
        string Bind(string action) => InputSetup.DescribeAction(action, 0, shortForm: true);
        string Pair(string a, string b) => string.Join("/", new[] { Bind(a), Bind(b) }.Where(k => k.Length > 0));

        // WASD: single letters run together, longer names are separated by '/'.
        var moves = new[] { "move_forward", "move_left", "move_back", "move_right" }.Select(Bind).Where(k => k.Length > 0).ToList();
        string walk = moves.All(k => k.Length == 1) ? string.Concat(moves) : string.Join("/", moves);

        var items = new List<(string Key, string Action)>();
        void Add(string key, string action)
        {
            if (!string.IsNullOrEmpty(key)) items.Add((key, action));
        }

        Add(walk, "laufen");
        Add(Bind("move_sprint"), GameSettings.Current.SprintToggle ? "rennen an/aus" : "rennen"); // 0.34: "Sprinten: Umschalten"
        Add(Bind("jump"), "springen");
        Add(Bind(Gnomeworks.Game.DodgeRules.Action), "ausweichen"); // 0.49
        Add(Bind("command"), "Befehl: laufen, abbauen, bauen, angreifen");
        Add(Bind("select"), "auswählen und öffnen");
        Add(Bind("toggle_inventory"), "Inventar und Held"); // 0.36: one window
        Add(Bind("toggle_crafting"), "Herstellen");
        Add(Bind("toggle_build"), "Bauen");
        Add(Bind("toggle_demolish"), "abreißen/Bäume markieren"); // 0.39
        Add(Bind("toggle_map"), "Karte"); // 0.13
        Add(Bind("toggle_character"), "Held"); // 0.16 attributes and runes
        Add(Bind("toggle_diplomacy"), "Clan"); // 0.19 player factions; 0.30 clans
        Add(Bind("cam_free"), "freie Kamera"); // 0.13
        Add(Pair("cam_rot_left", "cam_rot_right"), "drehen");
        Add(Pair("cam_tilt_up", "cam_tilt_down"), "neigen");
        Add("Mausrad", "zoomen");
        if (players) Add(Bind("show_players"), "Spielerliste");
        Add("Esc", "Menü");
        return items;
    }

    /// <summary>BBCode of a hint line: keys bright, actions dimmed.</summary>
    static string FormatHint(List<(string Key, string Action)> items)
    {
        string bright = UiTheme.Text.ToHtml(false);
        string sep = $" [color=#{UiTheme.TextDim.ToHtml(false)}80]·[/color] ";
        var sb = new StringBuilder();
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append(sep);
            sb.Append($"[color=#{bright}]{Escape(items[i].Key)}[/color] {Escape(items[i].Action)}");
        }
        return sb.ToString();
    }

    static string Escape(string text) => text.Replace("[", "[lb]");

    /// <summary>0.49: the last short message (tests).</summary>
    internal string ToastText => _toast.Text;

    public void Toast(string text)
    {
        _toast.Text = text;
        _toast.CustomMinimumSize = new Vector2(BannerText.Width(_toast, text, GetViewportRect().Size.X), 0); // long ones wrap instead of leaving the screen
        _toastTween?.Kill();
        _toast.Modulate = Colors.White;
        _toastTween = CreateTween();
        _toastTween.TweenInterval(BannerText.Seconds(1.4, text));
        _toastTween.TweenProperty(_toast, "modulate:a", 0f, 0.6f);
    }
}
