using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>In-game overlay: world info, compass, control hints and short notifications.</summary>
public partial class Hud : Control
{
    readonly Label _name;
    readonly Label _coords;
    readonly Label _biome;
    readonly Label _perf;
    readonly Compass _compass;
    readonly Label _toast;
    readonly RichTextLabel _hint;

    // CONTRACT (stub). Owner: UI agent: create, place and style these in the constructor.
    public InventoryWindow Inventory { get; } = new() { Name = "Inventory", Visible = false };
    public PickupFeed Feed { get; } = new() { Name = "PickupFeed" };
    public InteractionPanel Interaction { get; } = new() { Name = "Interaction" };
    /// <summary>Player list in multiplayer: shown while "show_players" (Tab) is held and a directory is bound.</summary>
    public PlayerList Players { get; } = new() { Name = "Players", Visible = false };
    double _refresh;
    Tween _toastTween;

    /// <summary>Distance of the pickup feed from the right and bottom screen edge (bottom clears the hint bar).</summary>
    const float FeedRight = 20;
    const float FeedBottom = 64;

    public Hud()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        var info = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        info.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.78f), 8, new Color(1, 1, 1, 0.06f), 1, 16, 12));
        info.Position = new Vector2(18, 18);
        AddChild(info);
        var v = UiTheme.VBox(2);
        info.AddChild(v);
        _name = UiTheme.Label("", 21, UiTheme.Text, bold: true);
        _coords = UiTheme.Label("", 16, UiTheme.Text);
        _biome = UiTheme.Label("", 16, UiTheme.Text);
        _perf = UiTheme.Label("", 13, UiTheme.TextDim);
        v.AddChild(_name);
        v.AddChild(_coords);
        v.AddChild(_biome);
        v.AddChild(_perf);

        _compass = new Compass { CustomMinimumSize = new Vector2(84, 84), MouseFilter = MouseFilterEnum.Ignore };
        _compass.SetAnchorsPreset(LayoutPreset.TopRight);
        _compass.OffsetLeft = -104;
        _compass.OffsetTop = 18;
        _compass.OffsetRight = -20;
        _compass.OffsetBottom = 102;
        AddChild(_compass);

        var hint = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        hint.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.7f), 8, null, 0, 14, 7));
        hint.SetAnchorsPreset(LayoutPreset.CenterBottom);
        hint.GrowHorizontal = GrowDirection.Both;
        hint.GrowVertical = GrowDirection.Begin;
        hint.OffsetBottom = -16;
        AddChild(hint);
        // Keys in bright text, actions dimmed (see FormatHint).
        _hint = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            AutowrapMode = TextServer.AutowrapMode.Off,
            ScrollActive = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _hint.AddThemeFontSizeOverride("normal_font_size", 14);
        _hint.AddThemeFontSizeOverride("bold_font_size", 14);
        _hint.AddThemeFontOverride("bold_font", UiTheme.Bold);
        _hint.AddThemeColorOverride("default_color", UiTheme.TextDim);
        hint.AddChild(_hint);

        _toast = UiTheme.Label("", 18, UiTheme.Text, bold: true);
        _toast.SetAnchorsPreset(LayoutPreset.CenterTop);
        _toast.GrowHorizontal = GrowDirection.Both;
        _toast.OffsetTop = 22;
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.Modulate = new Color(1, 1, 1, 0);
        AddChild(_toast);

        // Top centre, just below the toast line; bound by Main in multiplayer only.
        AddChild(Players);
        Players.BoundChanged += ShowControlHint;

        // Gathering and inventory overlays. Order = draw order: work bar and feed below the
        // inventory window, the cursor tooltip on top.
        Feed.SetAnchorsPreset(LayoutPreset.BottomRight);
        Feed.OffsetLeft = Feed.OffsetRight = -FeedRight;
        Feed.OffsetTop = Feed.OffsetBottom = -FeedBottom;
        AddChild(Feed);
        AddChild(Inventory);
        AddChild(Interaction);
    }

    public override void _Process(double delta)
    {
        // While the inventory is open the feed only uses the space below its panel; the world
        // hover tooltip is hidden while the pointer is over the panel or dragging a slot.
        float maxFeed = float.PositiveInfinity;
        if (Inventory.IsOpen)
        {
            var panel = Inventory.PanelRect;
            if (panel.Size.Y > 0) maxFeed = Mathf.Max(0, Size.Y - FeedBottom - panel.End.Y - 10);
        }
        Feed.MaxHeight = maxFeed;
        Interaction.HoverSuppressed = Inventory.IsPointerOver;
        Players.Visible = WantPlayerList();
    }

    /// <summary>Held "show_players" with a bound directory, but not while typing in a text field.</summary>
    bool WantPlayerList()
    {
        if (!Players.IsBound || !IsVisibleInTree() || !Input.IsActionPressed("show_players")) return false;
        return GetViewport()?.GuiGetFocusOwner() is not (LineEdit or TextEdit);
    }

    public void UpdateFrom(WorldView world, string worldName, int seed, double delta)
    {
        _compass.SetYaw(world.Rig.Yaw);
        var player = world.Player;

        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = 0.15;

        double x = player?.WorldX ?? world.FocusWorldX, z = player?.WorldZ ?? world.FocusWorldZ;
        float h = world.Generator.Height(x, z);
        _name.Text = worldName;
        _coords.Text = $"X {UiTheme.Number(x)} · Z {UiTheme.Number(z)} · Höhe {h:0} m";
        string state = player == null ? "" : player.Swimming ? " · schwimmt" : player.GroundSpeed > 5.2f ? " · rennt" : player.GroundSpeed > 0.5f ? " · läuft" : "";
        _biome.Text = $"Biom: {world.Generator.BiomeName(x, z)}{state}";
        var t = world.Terrain;
        string fps = GameSettings.Current.ShowFps ? $"{Engine.GetFramesPerSecond():0} FPS · " : "";
        _perf.Text = $"{fps}{t.ReadyCount}/{t.DesiredCount} Kacheln · Seed {seed} · Zoom {world.Rig.Distance:0} m";
    }

    /// <summary>New world: rebuilds the control hint from the current bindings and hides the player list.</summary>
    public void Reset()
    {
        Players.Visible = false;
        ShowControlHint();
    }

    public override void _EnterTree() => GameSettings.Changed += OnSettingsChanged;

    public override void _ExitTree() => GameSettings.Changed -= OnSettingsChanged;

    /// <summary>Key bindings or "FPS anzeigen" changed: rebuild the hint and the info box at once.</summary>
    void OnSettingsChanged()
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
        Add(Bind("move_sprint"), "rennen");
        Add(Bind("move_to"), "laufen (halten folgt)");
        Add(Bind("interact"), "abbauen/aufheben");
        Add(Bind("toggle_inventory"), "Inventar");
        Add(Pair("cam_rot_left", "cam_rot_right"), "drehen");
        Add(Pair("cam_tilt_up", "cam_tilt_down"), "neigen");
        Add("Mausrad", "zoomen");
        if (players) Add(Bind("show_players"), "Spieler");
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

    public void Toast(string text)
    {
        _toast.Text = text;
        _toastTween?.Kill();
        _toast.Modulate = Colors.White;
        _toastTween = CreateTween();
        _toastTween.TweenInterval(1.4);
        _toastTween.TweenProperty(_toast, "modulate:a", 0f, 0.6f);
    }
}
