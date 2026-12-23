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
/// Build menu and build mode (roadmap stage 20, key B). A compact panel at the bottom centre lists
/// the buildings (icon, name, cost – missing items in red) under category tabs (BuildingDef.Category,
/// „Sonstiges“ without one; the last tab is remembered) and a tear-down toggle („Abreißen“).
/// Choosing a building enters build mode: a preview follows the mouse on the 1 m grid (green =
/// allowed, red = blocked, checked locally with the same rules as the authority), R turns it,
/// a left click sends a <see cref="PlaceBuildingCommand"/> through the session's actions (single
/// player, host and client alike) and ends build mode; with Shift held the building stays chosen
/// for the next one (0.12, several in a row like in AoE). A right click leaves build mode. In tear-down mode the
/// building under the mouse is outlined red and a left click sends a <see cref="RemoveBuildingCommand"/>.
/// While a mode is active the player character hands its world clicks to this menu
/// (<see cref="PlayerCharacter.BuildInput"/>), so gathering clicks do not fire.
/// </summary>
public partial class BuildMenu : Control
{
    public enum Mode { None, Place, Remove }

    const float BottomOffset = 66;

    WorldSession _session;
    WorldView _world;
    IGameActions _actions;
    Inventory _inventory;
    ResourceFieldLookup _lookup;
    ResourceField _lookupField;

    readonly PanelContainer _panel;
    readonly GridContainer _cards;
    readonly HFlowContainer _tabs; // 0.31: wraps into a second row instead of running over the edge
    readonly List<(string Category, Button Button)> _tabList = new();
    /// <summary>The chosen category tab (kept across games and menu openings).</summary>
    static string _category;
    readonly Button _removeButton;
    readonly Label _status;
    readonly Label _ageHint;
    readonly List<BuildCard> _cardList = new();
    Vector2 _pointer;

    BuildingDef _selected;
    int _rotation;
    bool _hasCell;
    int _cellX, _cellZ;
    string _problem;
    bool _farSpot;
    /// <summary>0.15: what else is wrong with a spot beyond the reach (reach ignored; null = nothing).</summary>
    string _farOther;

    /// <summary>Current mode (None = only the list is shown).</summary>
    public Mode Current { get; private set; }
    public bool IsOpen => Visible;
    /// <summary>True while the mouse is over the panel (the world hover and clicks ignore it).</summary>
    public bool IsPointerOver => IsOpen && (_panel.GetGlobalRect().HasPoint(_pointer) || PointerOverDrop); // 0.44: and the group drop-down
    /// <summary>Building type chosen for placing, or null.</summary>
    public BuildingDef Selected => Current == Mode.Place ? _selected : null;
    public int BuildRotation => _rotation;
    int _level;
    /// <summary>
    /// Level the chosen building goes on (stage 11): always automatic – the figure's level (on a
    /// platform +1, else 0) within the levels the building allows (platforms +1, stairs 0).
    /// </summary>
    public int BuildLevel => _level;
    int PlayerLevel => _world?.Player is { } pl && IsInstanceValid(pl) ? pl.Level : 0;
    /// <summary>The chosen category tab.</summary>
    public string Category => _category;
    /// <summary>Origin cell under the cursor (valid while a building is chosen and the cursor is on the ground).</summary>
    public (int X, int Z)? Cell => _hasCell ? (_cellX, _cellZ) : null;
    /// <summary>Why the preview spot is blocked (null = allowed).</summary>
    public string Problem => _problem;
    /// <summary>The status line text (hints, problems; tests).</summary>
    public string StatusText => _status.Text;
    /// <summary>Screen rectangle of the panel (empty while closed).</summary>
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();
    /// <summary>Test hook: aim at this screen position instead of the mouse cursor.</summary>
    public Vector2? PointerOverride { get; set; }
    /// <summary>Placements and tear-downs confirmed by the authority for the local player (for tests).</summary>
    public int PlacedCount { get; private set; }
    public int RemovedCount { get; private set; }

    public BuildMenu()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetTop = _panel.OffsetBottom = -BottomOffset;
        AddChild(_panel);

        var margin = CraftingStyle.Quiet(UiTheme.Margin(12, 8, 10, 10));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(6));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        header.AddChild(CraftingStyle.Text("Bauen", 22, UiTheme.Text, bold: true));
        _status = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _status.ClipText = true;
        _status.CustomMinimumSize = new Vector2(200, 0);
        header.AddChild(_status);
        var close = UiTheme.Button("×", 30, 30, 20);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("pressed", UiTheme.Box(new Color(1, 1, 1, 0.14f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        _removeButton = BuildCard.Toggle("Abreißen", "Gebäude zurückbauen, Material zurück.\nBäume und Felsen für die Arbeiter markieren:\nanklicken oder einen Rahmen ziehen.");
        _removeButton.Pressed += () => SetMode(Current == Mode.Remove ? Mode.None : Mode.Remove);
        _removeButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_removeButton);
        header.AddChild(close);

        BuildPayLine(col); // what pays for the chosen building (BuildMenuLayout.cs)

        // Category tabs, then the compact cards of the chosen tab (up to 8 per row, fewer beside the open inventory).
        col.AddChild(_placeBox = CraftingStyle.Quiet(UiTheme.VBox(6))); // 0.39: hidden in the demolish tool (a small panel, free view)
        _tabs = CraftingStyle.Quiet(new HFlowContainer { Name = "Tabs" });
        _tabs.AddThemeConstantOverride("h_separation", 4);
        _tabs.AddThemeConstantOverride("v_separation", 4);
        _placeBox.AddChild(_tabs);
        _cards = CraftingStyle.Quiet(new GridContainer { Columns = MaxColumns });
        _cards.AddThemeConstantOverride("h_separation", 6);
        _cards.AddThemeConstantOverride("v_separation", 6);
        _placeBox.AddChild(_cardScroll);
        _cardScroll.AddChild(_cards);
        _ageHint = CraftingStyle.Text("Weitere Gebäude in späteren Zeitaltern", 13, UiTheme.TextDim); // 0.44: the next age is shown greyed
        _ageHint.Visible = false;
        _placeBox.AddChild(_ageHint);
        BuildMarkRow(col); // 0.39: help and count of the demolish tool (BuildMenuMarks.cs)
        UpdateStatus();

        // 0.13: the placement problem right beside the mouse (where the player looks), not only in the status line.
        _hintPanel = new PanelContainer { Name = "CursorHint", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _hintLabel = CraftingStyle.Text("", 14, UiTheme.Text, bold: true);
        _hintLabel.MouseFilter = MouseFilterEnum.Ignore;
        _hintPanel.AddChild(_hintLabel);
        AddChild(_hintPanel);
    }

    // ---------------------------------------------------------------- 0.13: hint at the mouse cursor

    readonly PanelContainer _hintPanel;
    readonly Label _hintLabel;
    static readonly StyleBox HintBlocked = UiTheme.Box(new Color(0.32f, 0.05f, 0.05f, 0.9f), 6, new Color(1f, 0.42f, 0.38f, 0.75f), 1, 8, 3);
    static readonly StyleBox HintInfo = UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.88f), 6, new Color(1, 1, 1, 0.14f), 1, 8, 3);
    /// <summary>0.15: a fine spot beyond the reach (orange, the hero walks there).</summary>
    static readonly StyleBox HintFar = UiTheme.Box(new Color(0.30f, 0.17f, 0.03f, 0.92f), 6, new Color(1f, 0.68f, 0.25f, 0.8f), 1, 8, 3);
    /// <summary>Text of the hint beside the mouse ("" while hidden; tests).</summary>
    public string CursorHintText => _hintPanel.Visible ? _hintLabel.Text : "";
    /// <summary>The shown hint is a blocking problem (red), not an info (tests).</summary>
    public bool CursorHintBlocked { get; private set; }
    /// <summary>0.15: the shown hint is the orange "too far, the hero walks there" (tests).</summary>
    public bool CursorHintFar { get; private set; }
    /// <summary>0.15: look of the previewed spot: green, orange (too far, the hero walks there) or red (blocked; tests).</summary>
    public PlacementLook PreviewLook => _farSpot ? PlacementLook.Far : _problem != null ? PlacementLook.Blocked : PlacementLook.Ok;
    /// <summary>Screen rectangle of the hint beside the mouse (empty while hidden; tests).</summary>
    public Rect2 CursorHintRect => _hintPanel.Visible ? _hintPanel.GetGlobalRect() : new Rect2();
    /// <summary>Hint text for a free spot beyond the reach.</summary>
    public const string TextFarHint = ControlRules.TextFarWalk; // 0.15: orange "Zu weit weg – der Held läuft hin"

    /// <summary>
    /// Shows the problem of the previewed spot (red) or the far-spot info (neutral) beside the mouse, offset
    /// right of the cursor image; hidden without a visible preview, over a control or on an allowed spot.
    /// </summary>
    void UpdateCursorHint()
    {
        string text = null;
        bool blocked = false, far = false;
        bool preview = Visible && Current == Mode.Place && _hasCell && !IsPointerOver
            && _world?.Buildings is { } view && IsInstanceValid(view) && view.GhostVisible;
        if (preview && (PointerOverride != null || GetViewport().GuiGetHoveredControl() == null))
        {
            // 0.15: too far alone = orange; too far and blocked = red with "Zu weit weg" and the blocker below.
            var fb = _farSpot ? ControlRules.Placement(true, null)
                : _problem == null ? null
                : _problem == BuildRules.TextTooFar ? ControlRules.Placement(true, _farOther, PlacementDeferred != null)
                : ControlRules.Placement(false, _problem);
            if (fb != null && fb.Look != PlacementLook.Ok)
            {
                text = fb.Text;
                blocked = fb.Look == PlacementLook.Blocked;
                far = fb.Look == PlacementLook.Far;
            }
        }
        if (preview && (PointerOverride != null || GetViewport().GuiGetHoveredControl() == null) && VeinHere() is { } vein)
            text = text == null ? VeinRules.Text(vein.Kind, vein.Share) : $"{text}\n{VeinRules.Text(vein.Kind, vein.Share)}"; // 0.34: the ore (iron or coal) of a mine at this spot, at the cursor
        if (preview && (PointerOverride != null || GetViewport().GuiGetHoveredControl() == null) && DrillHere() is { } drill) text = text == null ? drill : $"{text}\n{drill}"; // 0.46: what a drill brings up there and how fast
        if (preview && (PointerOverride != null || GetViewport().GuiGetHoveredControl() == null) && FishHere() is { } fish) text = text == null ? fish : $"{text}\n{fish}"; // 0.40: what the water there yields
        if (preview && (PointerOverride != null || GetViewport().GuiGetHoveredControl() == null) && PreviewFootprint is { } pf && ExtraHint?.Invoke(_selected, pf) is { } extraHint)
            text = text == null ? extraHint : $"{text}\n{extraHint}"; // 0.42: e.g. how far the other portals are (MainPortals42.cs)
        text ??= LinePayHint(); // what the drawn line costs and who pays it (BuildMenuLayout.cs)
        if (preview && (PointerOverride != null || GetViewport().GuiGetHoveredControl() == null) && GroundHere(out bool poor) is { } ground) // forester, field, well
        {
            text = text == null ? ground : $"{text}\n{ground}";
            far |= poor && !blocked; // orange: a warning, it can be built
        }
        text ??= MarkHint(); // 0.39: what the dragged rectangle marks (BuildMenuMarks.cs)
        if (text == null)
        {
            _hintPanel.Visible = false;
            return;
        }
        if (_hintLabel.Text != text || CursorHintBlocked != blocked || CursorHintFar != far || !_hintPanel.Visible)
        {
            _hintLabel.Text = text;
            _hintLabel.AddThemeColorOverride("font_color", blocked ? new Color(1f, 0.86f, 0.84f) : far ? new Color(1f, 0.9f, 0.74f) : UiTheme.Text);
            _hintPanel.AddThemeStyleboxOverride("panel", blocked ? HintBlocked : far ? HintFar : HintInfo);
            _hintPanel.Size = Vector2.Zero; // shrink to the new text
            CursorHintBlocked = blocked;
            CursorHintFar = far;
            _hintPanel.Visible = true;
        }
        // The cursor image is GameCursor.SizeFor(factor) window pixels; in UI units that is size / factor.
        float factor = Mathf.Max(UiScale.Factor, 0.01f);
        float cursor = GameCursor.SizeFor(factor) / factor;
        Vector2 at = _pointer + new Vector2(cursor * 0.8f, cursor * 0.2f);
        var size = _hintPanel.GetCombinedMinimumSize();
        var screen = GetViewportRect().Size;
        if (at.X + size.X > screen.X - 4) at.X = _pointer.X - size.X - 8; // flip left at the right edge
        at.Y = Mathf.Clamp(at.Y, 4, Mathf.Max(4, screen.Y - size.Y - 4));
        _hintPanel.Position = at;
    }

    /// <summary>What the biome at the previewed spot means for the building ("Boden: Wüste – …"), null if nothing.</summary>
    string GroundHere(out bool poor)
    {
        poor = false;
        return _selected == null || _world?.Generator is not { } gen ? null
            : BiomeRules.BuildingLine(_selected.Id, gen.Biomes.At(_cellX + 0.5, _cellZ + 0.5), out poor);
    }

    /// <summary>Why a building is still locked for the local team ("Benötigt: Zeitalter Dorf"; 0.12, set by Main), null = no locks.</summary>
    public Func<BuildingDef, string> LockOf { get; set; }
    /// <summary>0.37: another reason the building may not stand on this footprint (null = none; Main sets it).</summary>
    public Func<BuildingDef, Footprint, string> ExtraProblem { get; set; }
    /// <summary>0.42: an info line at the cursor for the previewed footprint (null = none; Main sets it).</summary>
    public Func<BuildingDef, Footprint, string> ExtraHint { get; set; }
    /// <summary>0.42: the footprint of the previewed building while placing one (null = none).</summary>
    public Footprint? PreviewFootprint => Visible && Current == Mode.Place && _hasCell && _selected != null ? Footprint.Of(_selected, _cellX, _cellZ, _rotation) : null;
    /// <summary>0.42: the building type being placed (null = none).</summary>
    public BuildingDef PlacingDef => Visible && Current == Mode.Place ? _selected : null;
    /// <summary>0.34 "Gedankenlenkung" researched (set by Main): placing and tearing down without the hero's reach.</summary>
    public Func<bool> NoReachLimit { get; set; }
    bool Remote => NoReachLimit?.Invoke() == true;

    /// <summary>
    /// 0.13: buildings of a later age than the local team's (set by Main): their cards are not shown at all
    /// (tabs without a shown card disappear), a hint below the cards says that more come with the next age.
    /// </summary>
    public Func<BuildingDef, bool> HiddenOf { get; set; }

    /// <summary>True if a building's card is hidden because its age is not reached yet (tests).</summary>
    public bool CardHidden(string defId) => _cardList.FirstOrDefault(c => c.Def.Id == defId) is { } c && HiddenOf?.Invoke(c.Def) == true;

    /// <summary>The "next age" hint below the cards is shown (tests).</summary>
    public bool AgeHintShown => _ageHint.Visible;

    bool AgeHidden(BuildCard card) => HiddenOf?.Invoke(card.Def) == true;

    /// <summary>The lock text of a building's card (null = available; tests).</summary>
    public string CardLock(string defId)
    {
        RefreshStaleCosts(int.MaxValue); // 0.40
        return _cardList.FirstOrDefault(c => c.Def.Id == defId)?.LockText;
    }
    /// <summary>0.15: the role badge of a card ("Spieler", "Dorf", ""; tests).</summary>
    public string CardBadge(string defId) => _cardList.FirstOrDefault(c => c.Def.Id == defId)?.RoleBadge;

    /// <summary>A game started (or the world changed): lists the buildings and follows the new session.</summary>
    public void Bind(WorldSession session, WorldView world)
    {
        SetMode(Mode.None);
        if (_inventory != null) _inventory.Changed -= CostsChanged;
        if (_session?.Village != null) _session.Village.Changed -= OnVillageChanged;
        if (_session?.Tech != null) _session.Tech.Changed -= OnVillageChanged;
        _session = session;
        if (_session?.Village != null) _session.Village.Changed += OnVillageChanged;
        if (_session?.Tech != null) _session.Tech.Changed += OnVillageChanged; // 0.12: age changes unlock cards
        _world = world;
        _inventory = session?.Inventory;
        if (_inventory != null) _inventory.Changed += CostsChanged;
        ResetPreview(); // 0.40
        HookActions();
        BuildCards();
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (_session == null) return;
        if (_cardList.Count != BuildingDatabase.All.Count) BuildCards();
        Visible = true;
        LayOut();
        if (_selected != null) _level = LevelRules.DefaultLevel(_selected, PlayerLevel);
        RefreshCosts();
        UpdateMarkRow(); // 0.39: the key on the button
        AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        SetMode(Mode.None);
        CloseGroup(); // 0.44
        Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    /// <summary>Screen rectangle of a building's card (switches to its tab; empty if unknown or closed; for tests).</summary>
    public Rect2 CardRect(string defId)
    {
        var card = _cardList.FirstOrDefault(c => c.Def.Id == defId);
        if (!IsOpen || card == null) return new Rect2();
        ShowCategory(CategoryOf(card.Def));
        return VariantRect(card) ?? card.GetGlobalRect(); // 0.44: a variant behind its group card: opens the drop-down
    }

    /// <summary>Screen rectangle of a category tab (empty if unknown or closed; for tests).</summary>
    public Rect2 TabRect(string category)
    {
        var tab = _tabList.FirstOrDefault(t => t.Category == category).Button;
        return IsOpen && tab != null ? tab.GetGlobalRect() : new Rect2();
    }

    /// <summary>The categories of the tabs in menu order.</summary>
    public IReadOnlyList<string> Categories => _tabList.Select(t => t.Category).ToList();
    /// <summary>0.34: the text on a category tab ("" if unknown; tests).</summary>
    public string TabText(string category) => _tabList.FirstOrDefault(t => t.Category == category).Button?.Text ?? "";

    /// <summary>The building types the chosen tab offers, in card order (0.44: with the variants behind group cards; the grid: VisibleEntries).</summary>
    public IEnumerable<string> VisibleCards => _cardList.Where(c => c.Visible || (GroupKeyOf(c.Def) != null && CategoryOf(c.Def) == _category && !AgeHidden(c) && TabShown(_category))).Select(c => c.Def.Id);

    bool TabShown(string category) => _tabList.Any(t => t.Category == category && t.Button.Visible);

    /// <summary>Screen rectangle of the „Abreißen“ toggle (for tests).</summary>
    public Rect2 RemoveToggleRect => IsOpen ? _removeButton.GetGlobalRect() : new Rect2();

    /// <summary>Chooses a building type to place (enters build mode); null or unknown leaves it.</summary>
    public void Select(string defId)
    {
        var def = BuildingDatabase.Get(defId);
        if (def == null)
        {
            SetMode(Mode.None);
            return;
        }
        if (_selected != def) _seriesOpen = false; // 0.13: another building type starts a new series
        _selected = def;
        _rotation = BuildAngle.Normalize(_rotation, def); // 0.36: only gates keep a 45° turn
        _level = LevelRules.DefaultLevel(def, PlayerLevel);
        RememberVariant(def); // 0.44: the group card shows it from now on
        CloseGroup();
        if (_cardList.Any(c => c.Def == def)) ShowCategory(CategoryOf(def));
        SetMode(Mode.Place);
    }

    /// <summary>Turns the preview a quarter turn clockwise (0.36: gates by 45°, so they fit into diagonal walls).</summary>
    public void Rotate()
    {
        if (LevelSelected) // 0.37: R switches flatten / raise / lower (BuildMenuWays.cs)
        {
            NextLevelMode();
            return;
        }
        _rotation = BuildAngle.Next(_rotation, BuildAngle.AllowsDiagonal(_selected));
        _hasCell = false;
        UpdatePreview();
    }

    /// <summary>
    /// 0.44 (tests, scripts): turns with <see cref="Rotate"/> until the turn is <paramref name="rotation"/>, at most one full
    /// round. A mine snapped to a cliff turns back to the face at every preview update, so an open-ended loop never ended
    /// (r44a: the client hung silently); now it stops and says so. False = not reached.
    /// </summary>
    public bool RotateTo(int rotation)
    {
        for (int i = 0; i < 8 && _rotation != rotation; i++) Rotate();
        if (_rotation == rotation) return true;
        GD.Print($"[build] turn {rotation} not reached for {_selected?.Id ?? "-"} (stays {_rotation}{(_snap != null ? ", snapped to a cliff" : "")})");
        return false;
    }

    public void SetMode(Mode mode)
    {
        if (mode == Mode.Place && _selected == null) mode = Mode.None;
        if (mode != Mode.Place) _seriesOpen = false; // 0.13: the next placement starts a new series
        Current = mode;
        CancelMark(); // 0.39
        if (mode != Mode.Place) _hasCell = false;
        if (mode != Mode.Place || !WayRules.IsLine(_selected)) // 0.37: paths are drawn as lines too
        {
            _lineActive = false; // 0.14
            HideWallPreview();
        }
        var player = _world != null && IsInstanceValid(_world) ? _world.Player : null;
        if (player != null && IsInstanceValid(player))
        {
            player.BuildInput = mode == Mode.None ? null : HandleWorldInput;
            player.BuildRemoveMode = mode == Mode.Remove;
            if (mode == Mode.Place) // 0.39: marking trees does not stop the hero; a tear-down does (MainDemolish.cs)
            {
                player.StopGathering();
                player.StopPickup();
                player.StopDrinking();
                player.StopUsing();
            }
        }
        if (mode != Mode.Place && _world?.Buildings != null && IsInstanceValid(_world.Buildings)) _world.Buildings.HideGhost();
        foreach (var card in _cardList) card.SetActive(mode == Mode.Place && card.Def == _selected);
        BuildCard.SetToggleActive(_removeButton, mode == Mode.Remove);
        if (mode != Mode.Place || !RampRules.IsRamp(_selected)) ClearRamp(); // 0.14 (BuildMenuRamp.cs)
        if (mode != Mode.Place || !WayRules.IsLevelSite(_selected)) ClearLevel(); // 0.37 (BuildMenuWays.cs)
        if (mode != Mode.Place) HideWayLabels();
        UpdateStatus();
    }

    /// <summary>The turn the building gets at a cell: a tower puts its door on a usable side itself (DoorRules, like the authority).</summary>
    int DoorSide(int x, int z)
    {
        if (!DefenseRules.IsTower(_selected) || _level != 0) return _rotation;
        var key = (_selected, x, z, _rotation, _session.Buildings.LayoutVersion);
        if (key == _doorKey) return _doorSide;
        _doorKey = key;
        int side = DoorRules.TowerSide(_selected, Footprint.Of(_selected, x, z, _rotation), _rotation, VillageRules.LocalTeam, _session.Buildings, _world.Generator.Height);
        return _doorSide = side < 0 ? _rotation : side;
    }

    (BuildingDef, int, int, int, long) _doorKey;
    int _doorSide;

    /// <summary>
    /// Places the chosen building at origin cell (x, z) with the current rotation if the local
    /// check allows it: sends the command and returns null, otherwise the reason (nothing sent).
    /// The same path a left click in build mode takes.
    /// </summary>
    public string PlaceAt(int x, int z)
    {
        if (_selected == null || _session?.Actions == null) return BuildRules.TextNoRoom;
        string problem = CheckPlacement(_selected, x, z, _rotation);
        if (problem == null && HeroStandsIn(_selected, x, z, _rotation, _level)) problem = BuildRules.TextNoRoom; // 0.40: a click lets him walk out first (PlaceClick)
        if (problem != null)
        {
            AudioManager.Play(Sfx.Denied);
            ShowProblem(problem);
            return problem;
        }
        _session.Actions.Send(new PlaceBuildingCommand(_selected.Id, x, z, _rotation, _level));
        return null;
    }

    /// <summary>
    /// The path of a left click in build mode (0.12): places like <see cref="PlaceAt"/>; when the
    /// placement was sent and <paramref name="repeat"/> (Shift held) is false, build mode ends.
    /// </summary>
    public string PlaceClick(int x, int z, bool repeat)
    {
        // 0.13: placements of one stay in build mode (Shift) form a series; the hero builds its sites in order.
        if (!_seriesOpen)
        {
            _series++;
            _seriesOpen = true;
        }
        // 0.13: a free spot beyond the reach: the hero walks there and places it on arrival (Main, MainConstruction.cs).
        if (_selected != null && _session?.Actions != null && PlacementDeferred != null && (FarSpotOk(x, z) || HeroSpotOk(x, z)))
        {
            PlacementDeferred.Invoke(new PendingPlacement(_selected.Id, x, z, _rotation, _level, _series));
            DeferredCount++;
            AudioManager.Play(Sfx.BuildPlace);
            if (!repeat) SetMode(Mode.None);
            return null;
        }
        // Recorded before sending: in single player the authority answers within PlaceAt.
        var entry = (_selected?.Id, x, z, _level, _series, Time.GetTicksMsec());
        if (_selected != null) _clicked.Add(entry);
        string problem = PlaceAt(x, z);
        if (problem != null) _clicked.Remove(entry);
        if (problem == null && !repeat) SetMode(Mode.None);
        return problem;
    }

    // ---------------------------------------------------------------- 0.13: placements beyond the reach

    /// <summary>A click on a free spot beyond the reach (0.13): Main lets the hero walk there and place it (<see cref="PlaceDeferred"/>).</summary>
    public event Action<PendingPlacement> PlacementDeferred;

    /// <summary>Clicks that were deferred until the hero arrives (tests).</summary>
    public int DeferredCount { get; private set; }

    /// <summary>The chosen building may go there once the hero walks close: too far now, everything else fine.</summary>
    bool FarSpotOk(int x, int z) =>
        SpotProblem(_selected, x, z, _rotation) == BuildRules.TextTooFar && SpotProblem(_selected, x, z, _rotation, true, _level) == null;

    /// <summary>0.40: everything is fine, only the hero stands there himself: he walks out first, then it is placed.</summary>
    bool HeroSpotOk(int x, int z) => HeroStandsIn(_selected, x, z, _rotation, _level) && SpotProblem(_selected, x, z, _rotation) == null;

    bool HeroStandsIn(BuildingDef def, int x, int z, int rotation, int level) =>
        def != null && _world?.Player is { } p && IsInstanceValid(p) && p.StandsIn(def, Footprint.Of(def, x, z, rotation), level);

    /// <summary>
    /// The hero arrived at a deferred placement: checks the spot and the costs again and sends the placement
    /// (it counts as placed by a click of its series, so the hero builds it). Returns null or the reason.
    /// </summary>
    public string PlaceDeferred(PendingPlacement pp)
    {
        var def = BuildingDatabase.Get(pp?.Def);
        if (def == null || _session?.Actions == null) return BuildRules.TextNoRoom;
        string problem = CheckPlacement(def, pp.X, pp.Z, pp.Rotation, false, pp.Level);
        if (problem != null)
        {
            AudioManager.Play(Sfx.Denied);
            return problem;
        }
        _clicked.Add((def.Id, pp.X, pp.Z, pp.Level, pp.Series, Time.GetTicksMsec()));
        _session.Actions.Send(new PlaceBuildingCommand(def.Id, pp.X, pp.Z, pp.Rotation, pp.Level));
        return null;
    }

    // ---------------------------------------------------------------- 0.13: sites placed by a click

    int _series;
    bool _seriesOpen;
    readonly List<(string Def, int X, int Z, int Level, int Series, ulong At)> _clicked = new();

    /// <summary>
    /// A building the local player placed with a click in build mode was confirmed by the authority
    /// (building, series number: placements of one Shift series share it). Main lets the hero build it.
    /// </summary>
    public event Action<Building, int> PlacedByClick;

    void MatchClicked(Building b)
    {
        _clicked.RemoveAll(c => Time.GetTicksMsec() - c.At > 10000);
        int i = _clicked.FindIndex(c => c.Def == b.Def && c.X == b.X && c.Z == b.Z && c.Level == b.Level);
        if (i < 0) return;
        int series = _clicked[i].Series;
        _clicked.RemoveAt(i);
        PlacedByClick?.Invoke(b, series);
    }

    /// <summary>Sends the tear-down of a building in reach (a click beyond the reach: <see cref="RemoveClick"/>).</summary>
    public bool RemoveBuilding(Building building)
    {
        if (building == null || _session?.Actions == null) return false;
        var p = _world?.Player;
        if (p != null && !Remote && !BuildRules.InReach(building.GetFootprint(), p.WorldX, p.WorldZ)) // 0.34: "Gedankenlenkung"
        {
            AudioManager.Play(Sfx.Denied); // 0.34: the orange "Zu weit weg" shows at the mouse (hover tooltip), not down here
            return false;
        }
        if (building.Demolish != null && building.Construction == null)
        {
            _session.Actions.Send(new RemoveBuildingCommand(building.Id, Cancel: true)); // 0.34: a second click stops the tear-down
            return true;
        }
        _session.Actions.Send(new RemoveBuildingCommand(building.Id));
        if (building.Construction == null) DemolishRequested?.Invoke(building); // 0.34: the hero starts tearing it down (Main)
        return true;
    }

    /// <summary>0.34: a tear-down of a finished building was sent (Main lets the hero work on it once it runs).</summary>
    public event Action<Building> DemolishRequested;

    /// <summary>
    /// The local pre-check of a spot (same rules as the authority with the mirrored state): reach of
    /// the local player, ground, slope, buildings, resource nodes, the own figure, then the cost.
    /// </summary>
    public string CheckPlacement(BuildingDef def, int x, int z, int rotation) => CheckPlacement(def, x, z, rotation, false, null);

    /// <summary>
    /// <see cref="CheckPlacement(BuildingDef, int, int, int)"/>; 0.13: <paramref name="ignoreReach"/> = a spot beyond the reach
    /// counts (the hero walks there first), <paramref name="level"/> = the level of a deferred placement.
    /// </summary>
    public string CheckPlacement(BuildingDef def, int x, int z, int rotation, bool ignoreReach, int? level) =>
        SpotProblem(def, x, z, rotation, ignoreReach, level, ownHero: true);

    /// <summary>
    /// 0.40: as <see cref="CheckPlacement(BuildingDef, int, int, int, bool, int?)"/>, but the own hero is not in the way: the
    /// preview, the click and the wall line let him walk out of the footprint before it is placed.
    /// </summary>
    string SpotProblem(BuildingDef def, int x, int z, int rotation, bool ignoreReach = false, int? level = null, bool ownHero = false) =>
        CheckSpot(def, x, z, rotation, ignoreReach, level, null, ownHero) is { } problem ? problem
        : !BuildRules.CanAfford(def, _session.Inventory, Stock) ? $"{BuildRules.TextMissing}: {BuildRules.MissingText(def, _session.Inventory, Stock)}"
        : null;

    /// <summary>
    /// <see cref="CheckPlacement(BuildingDef, int, int, int, bool, int?)"/> without the cost. 0.40: with <paramref name="cache"/>
    /// the answers for ground, buildings and nodes come from memory while nothing there changed (the preview, BuildMenuPreview40.cs).
    /// </summary>
    internal string CheckSpot(BuildingDef def, int x, int z, int rotation, bool ignoreReach, int? level, PlacementCache cache, bool ownHero = false)
    {
        if (def == null || _session == null || _world == null) return BuildRules.TextNoRoom;
        if (LockOf?.Invoke(def) is { } locked) return locked; // 0.12: age or tech missing
        var p = _world.Player;
        var f = Footprint.Of(def, x, z, rotation);
        if (p != null)
        {
            bool remote = Remote; // 0.34: the authority skips both checks too (GameAuthority.ResearchPerks.cs)
            if (p.Swimming && !remote) return BuildRules.TextWater;
            if (!ignoreReach && !remote && !BuildRules.InReach(f, p.WorldX, p.WorldZ)) return BuildRules.TextTooFar;
        }
        var gen = _world.Generator;
        if (_lookup == null || _lookupField != _world.Resources)
        {
            _lookupField = _world.Resources;
            _lookup = _lookupField != null ? new ResourceFieldLookup(_lookupField) : null;
        }
        // 0.18: no building inside an NPC settlement (the authority refuses it the same way, GameAuthority.Factions.cs).
        if (gen?.Factions?.Touching(f, id => _session.Factions?.Get(id) is { Abandoned: true }) is { } site)
            return $"{FactionRules.TextNoBuild} ({site.Name})";
        if (ExtraProblem?.Invoke(def, f) is { } extra) return extra; // 0.37: e.g. no portal near enemy villages (MainPortals.cs)
        // 0.36: the way into a cave stays free (the authority refuses it the same way, GameAuthority.Caves.cs); before, the
        // preview showed such a spot as free and the placement was refused only by the server.
        int lvl = level ?? (def == _selected ? _level : LevelRules.DefaultLevel(def, PlayerLevel));
        if (lvl == 0 && gen?.Caves != null && gen.Caves.BlocksMouth(f.X0, f.Z0, f.X1, f.Z1)) return CaveRules.TextMouthBlocked;
        // 0.37: the other heroes too (the server refuses a footprint on any player; with the bigger buildings that happens more often).
        var players = p != null ? new List<(double, double)>() : null;
        if (p != null && (ownHero || PlacementDeferred == null)) players.Add((p.WorldX, p.WorldZ));
        if (players != null && _world.Remotes is { } remotes) players.AddRange(remotes.Positions);
        string problem = cache != null ? cache.Problem(def, x, z, rotation, lvl) ?? GameAuthority.PlayerProblem(def, f, lvl, players) // 0.40
            : GameAuthority.PlacementProblem(def, x, z, rotation, (gx, gz) => gen.Height(gx, gz), _lookup,
            _session.Changes, _session.Buildings, players, lvl);
        problem ??= DrillProblem(def, x, z, rotation); // 0.46 (BuildMenuDrill46.cs)
        problem ??= ShoreProblemOf(def, f, rotation); // 0.40: the harbour faces deep water (BuildMenuWater.cs, remembers its answers)
        if (problem != null) return problem;
        if (def.Id == FoodRules.Fisher && _world.Fishers is { } fishers && fishers.Preview(def, x, z, rotation) is { Site: null } no) return no.Problem; // 0.40: boats need navigable water
        return null;
    }

    // ---------------------------------------------------------------- frame and input

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouse m) _pointer = m.Position;
        GroupPointerPress(e); // 0.44: a press elsewhere closes the group drop-down
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        HookActions();
        if (PointerOverride is { } over) _pointer = over;
        using (Gnomeworks.Game.Profiler.Scope("build.costs")) RefreshStaleCosts(CardsPerFrame); // 0.40
        if (Visible)
        {
            LayOut();
            UpdatePayLine();
        }
        PlaceUnitPanels();
        TickGroupDrop(); // 0.44
        UpdateCursorHint(); // 0.13
        if (!Visible || Current == Mode.None) return;
        var player = _world?.Player;
        if (player == null || !IsInstanceValid(player) || !player.InputEnabled)
        {
            _world?.Buildings?.HideGhost();
            return;
        }
        // The player character may have been re-created: keep it handing clicks to us.
        if (player.BuildInput == null) SetMode(Current);
        if (Current == Mode.Place)
        {
            using (Gnomeworks.Game.Profiler.Scope("build.preview")) UpdatePreview(); // 0.40 profiler
            UpdateCursorHint();
        }
        else if (Current == Mode.Remove) TickMarks(delta); // 0.39 (BuildMenuMarks.cs)
    }

    void UpdatePreview()
    {
        var view = _world?.Buildings;
        if (Current != Mode.Place || _selected == null || view == null) return;
        if (WallMode)
        {
            UpdateWallPreview(); // 0.14: wall lines (BuildMenuWalls.cs)
            return;
        }
        Vector2 screen = PointerOverride ?? GetViewport().GetMousePosition();
        if (RampRules.IsRamp(_selected)) // 0.14: ramps are drawn with two clicks (BuildMenuRamp.cs)
        {
            view.HideGhost();
            UpdateRampPreview(screen);
            UpdateStatus();
            return;
        }
        if (WayRules.IsLevelSite(_selected)) // 0.37: levelling with two clicks (BuildMenuWays.cs)
        {
            view.HideGhost();
            UpdateLevelPreview(screen);
            UpdateStatus();
            return;
        }
        int level = LevelRules.DefaultLevel(_selected, PlayerLevel); // follows the figure (up or down the stairs)
        if (level != _level)
        {
            _level = level;
            _hasCell = false;
        }
        if (IsPointerOver || !_world.PickGround(screen, out double wx, out double wz))
        {
            view.HideGhost();
            HideWayLabels(); // 0.37
            return;
        }
        if (_level >= 1) (wx, wz) = PickOnLevel(screen, wx, wz);
        TurnToWater(wx, wz); // 0.40: a harbour turns to the shore (BuildMenuWater.cs)
        var (x, z) = Footprint.OriginFor(_selected, _rotation, wx, wz);
        if (_level == 0) (x, z) = SnapMine(x, z); // 0.35: a mine snaps to a cliff face nearby (BuildMenuMine.cs)
        _cellX = x;
        _cellZ = z;
        _hasCell = true;
        _problem = CheckPreview(_selected, x, z, _rotation, false, _level); // 0.40: from memory (BuildMenuPreview40.cs)
        _farOther = _problem == BuildRules.TextTooFar ? CheckPreview(_selected, x, z, _rotation, true, _level) : null; // 0.15: shown below "Zu weit weg"
        _farSpot = _problem == BuildRules.TextTooFar && PlacementDeferred != null && _farOther == null; // 0.13
        if (_farSpot) _problem = null;
        view.WarmSite(_selected); // 0.40
        view.ShowGhost(_selected, x, z, DoorSide(x, z), _problem == null, _level, _farSpot); // 0.15: orange while the hero must walk there
        if (LevelRules.IsConnector(_selected) || StairsPreview != null) UpdateStairsInfo(x, z); // 0.37: heights of stairs (BuildMenuWays.cs)
        if (_selected.Id == FoodRules.Fisher) _world.Fishers?.ShowPreview(_selected, x, z, _rotation, _problem == null); // 0.40: its jetty
        UpdateStatus();
    }

    /// <summary>World input while a mode is active (called by the player character); true = consumed.</summary>
    bool HandleWorldInput(InputEvent e)
    {
        if (!Visible || Current == Mode.None) return false;
        if (WallInput(e)) return true; // 0.14: wall lines (BuildMenuWalls.cs)
        if (MarkInput(e)) return true; // 0.39: demolish tool: click or rectangle (BuildMenuMarks.cs)
        if (e.IsActionPressed("build_rotate") && Current == Mode.Place)
        {
            Rotate();
            return true;
        }
        if (e.IsActionPressed("command"))
        {
            if (RampSelected && CancelRampStart()) return true; // 0.14: first drop the ramp's start point
            if (LevelSelected && CancelLevelStart()) return true; // 0.37
            SetMode(Mode.None);
            return true;
        }
        if (!e.IsActionPressed("select")) return false;
        if (e is InputEventMouse m) _pointer = m.Position;
        if (Current == Mode.Place && RampSelected) // 0.14 (BuildMenuRamp.cs)
        {
            RampClick(e is InputEventWithModifiers rm ? rm.ShiftPressed : Input.IsKeyPressed(Key.Shift));
        }
        else if (Current == Mode.Place && LevelSelected) // 0.37 (BuildMenuWays.cs)
        {
            LevelClick(e is InputEventWithModifiers lm ? lm.ShiftPressed : Input.IsKeyPressed(Key.Shift));
        }
        else if (Current == Mode.Place)
        {
            UpdatePreview();
            bool repeat = e is InputEventWithModifiers mod ? mod.ShiftPressed : Input.IsKeyPressed(Key.Shift);
            if (_hasCell) PlaceClick(_cellX, _cellZ, repeat);
        }
        return true;
    }

    // ---------------------------------------------------------------- events

    void HookActions()
    {
        var actions = _session?.Actions;
        if (ReferenceEquals(actions, _actions)) return;
        if (_actions != null) _actions.EventReceived -= OnGameEvent;
        _actions = actions;
        if (_actions != null) _actions.EventReceived += OnGameEvent;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnGameEvent;
        _actions = null;
        if (_inventory != null) _inventory.Changed -= CostsChanged;
        _inventory = null;
        ResetPreview(); // 0.40
        Marks = null; // 0.39
    }

    void OnGameEvent(GameEvent e)
    {
        if (_actions == null) return;
        switch (e)
        {
            case BuildingUpsertEvent u when u.ByNetId == _actions.LocalNetId && u.ByNetId != 0:
                if (_session?.Buildings.Get(u.Building?.Id ?? 0) != null && _placedSeen.Add(u.Building.Id))
                {
                    PlacedCount++;
                    MatchClicked(_session.Buildings.Get(u.Building.Id)); // 0.13
                    AudioManager.Play(Sfx.BuildPlace);
                    if (Current == Mode.Place && _selected != null && !BuildRules.CanAfford(_selected, _session.Inventory, Stock)) SetMode(Mode.None);
                }
                break;
            case BuildingsPlacedEvent l when l.ByNetId == _actions.LocalNetId && l.ByNetId != 0 && l.Buildings != null:
            {
                // 0.36: a drawn wall/fence line: one sound for the whole line (was one per segment).
                int fresh = 0;
                foreach (var b in l.Buildings)
                    if (b != null && _session?.Buildings.Get(b.Id) is { } placed && _placedSeen.Add(b.Id))
                    {
                        fresh++;
                        MatchClicked(placed); // the hero builds the line's sites as before
                    }
                if (fresh == 0) break;
                PlacedCount += fresh;
                LineSounds++;
                AudioManager.Play(Sfx.BuildPlace);
                if (Current == Mode.Place && _selected != null && !BuildRules.CanAfford(_selected, _session.Inventory, Stock)) SetMode(Mode.None);
                break;
            }
            case TerrainEditEvent te: // 0.14: the hero builds the confirmed ramp site (BuildMenuRamp.cs)
                OnRampEvent(te);
                OnLevelEvent(te); // 0.37: levelling site (BuildMenuWays.cs)
                break;
            case BuildingRemovedEvent r when r.ByNetId == _actions.LocalNetId && r.ByNetId != 0:
                RemovedCount++;
                AudioManager.Play(Sfx.BuildRemove);
                break;
        }
    }

    readonly HashSet<long> _placedSeen = new();
    /// <summary>0.36: place sounds played for whole drawn lines (one per line; tests).</summary>
    public int LineSounds { get; private set; }

    // ---------------------------------------------------------------- content

    /// <summary>Preferred order of the known tabs; other categories follow in data order, „Sonstiges“ last.</summary>
    static readonly string[] CategoryOrder = { "Dorf", "Nahrung", "Produktion", "Verteidigung", "Lager", "Handwerk", WaterRules.Category, "Logistik", "Energie", WayRules.Category }; // 0.49: the village first (the first tab opens); 0.37: "Wege und Ebenen" replaces "Ebenen"
    public const string OtherCategory = "Sonstiges";

    /// <summary>The tab of a building type: its category, or „Sonstiges“ without one.</summary>
    public static string CategoryOf(BuildingDef def) =>
        string.IsNullOrWhiteSpace(def?.Category) ? OtherCategory : def.Category.Trim();

    /// <summary>
    /// 0.34: the category key "Lager" (data/buildings.json) holds the player's own buildings – Truhe, Werkbank,
    /// Lagerfeuer, Ofen, Säge and every other player-only station – and its tab reads „Spieler“.
    /// </summary>
    public const string PlayerCategory = "Lager", PlayerTabLabel = "Spieler";

    /// <summary>The text of a category tab (0.34: "Lager" → „Spieler“).</summary>
    public static string TabLabel(string category) => category == PlayerCategory ? PlayerTabLabel : category == WayRules.Category ? WayRules.TabLabel : category; // 0.37

    void BuildTabs()
    {
        foreach (var (_, b) in _tabList) b.QueueFree();
        _tabList.Clear();
        var found = BuildingDatabase.All.Select(CategoryOf).Distinct().ToList();
        var ordered = CategoryOrder.Where(found.Contains)
            .Concat(found.Where(c => !CategoryOrder.Contains(c) && c != OtherCategory))
            .Concat(found.Contains(OtherCategory) ? new[] { OtherCategory } : Array.Empty<string>());
        foreach (var category in ordered)
        {
            var tab = BuildCard.Tab(TabLabel(category)); // 0.34
            string c = category;
            tab.Pressed += () => ShowCategory(c);
            _tabs.AddChild(tab);
            _tabList.Add((category, tab));
        }
        _widestTab = Math.Max(1, BuildingDatabase.All.GroupBy(CategoryOf).Select(BuildMenuGroups.EntryCount).DefaultIfEmpty(1).Max()); // 0.44: one card per group
        LayOut();
        if (_category == null || !_tabList.Any(t => t.Category == _category)) _category = _tabList.Count > 0 ? _tabList[0].Category : null;
        ShowCategory(_category);
    }

    /// <summary>Shows the cards of one category tab (the choice is remembered).</summary>
    public void ShowCategory(string category)
    {
        if (category == null || !_tabList.Any(t => t.Category == category)) return;
        // 0.13: tabs whose buildings all belong to later ages are hidden; a hidden tab falls back to the first shown one.
        foreach (var (c, b) in _tabList) b.Visible = _cardList.Any(card => CategoryOf(card.Def) == c && !AgeHidden(card));
        if (!_tabList.Any(t => t.Category == category && t.Button.Visible) && _tabList.FirstOrDefault(t => t.Button.Visible) is { Button: not null } first)
            category = first.Category;
        _category = category;
        foreach (var (c, b) in _tabList) BuildCard.SetTabActive(b, c == category);
        foreach (var card in _cardList)
        {
            card.Visible = CategoryOf(card.Def) == category && !AgeHidden(card) && IsFront(card); // 0.44: one card per group
            if (card.Visible) card.Update(_session?.Inventory, Stock, CardLockText(card.Def)); // 0.40: cards of hidden tabs wait until here; 0.44: "ab Dorf"
        }
        UpdateGroupArrows(); // 0.44
        _ageHint.Visible = _cardList.Any(AgeHidden);
        // Lay the cards out right away (tests read card rectangles in the same frame).
        _cardScroll.ScrollVertical = 0;
        _cards.Notification((int)Container.NotificationSortChildren);
    }

    void BuildCards()
    {
        ClearGroupParts(); // 0.44
        foreach (var c in _cardList) c.QueueFree();
        _cardList.Clear();
        foreach (var def in BuildMenuOrder.Sort(BuildingDatabase.All)) // 0.40: explicit order per tab; 0.15: others player buildings first, then village buildings (stable)
        {
            var card = new BuildCard(def);
            card.Pressed += () =>
            {
                if (Current == Mode.Place && _selected == card.Def) SetMode(Mode.None);
                else Select(card.Def.Id);
            };
            _cards.AddChild(card);
            _cardList.Add(card);
            AddGroupParts(card); // 0.44: arrow and drop-down copy of a group's variant
        }
        BuildTabs();
        RefreshCosts();
    }

    void RefreshCosts()
    {
        CostsChanged();
        RefreshStaleCosts(int.MaxValue); // 0.40: only what changed (BuildMenuPreview40.cs)
    }

    /// <summary>The local team's village stockpile (0.11: building costs are paid from it first).</summary>
    IReadOnlyDictionary<string, int> Stock => _session?.Village?.Of(VillageRules.LocalTeam);

    void OnVillageChanged(int team) => CostsChanged(); // 0.40: shown on the next frame (BuildMenuPreview40.cs)

    void ShowProblem(string text)
    {
        SetStatus(text, true); // 0.40
    }

    void UpdateStatus()
    {
        _lineKey = null; // 0.40: a wall line writes its own status again
        string text;
        bool warn = false;
        switch (Current)
        {
            case Mode.Place when RampRules.IsRamp(_selected): // 0.14 (BuildMenuRamp.cs)
                text = RampStatus(out warn);
                break;
            case Mode.Place when WayRules.IsLevelSite(_selected): // 0.37 (BuildMenuWays.cs)
                text = LevelStatus(out warn);
                break;
            case Mode.Place:
                if (_hasCell && _problem != null)
                {
                    text = $"{_selected?.Name}: {_problem}" + (_problem == BuildRules.TextTooFar && _farOther != null ? $" · {_farOther}" : ""); // 0.15
                    warn = true;
                }
                else if (_hasCell && _farSpot) text = $"{_selected?.Name} · weit weg: Held läuft hin · Umschalt: mehrere"; // 0.13; 0.42 shorter
                else text = $"{_selected?.Name}{(_level != 0 ? " · " + LevelText(_level) : "")}{StairsStatus()} · Umschalt: mehrere · {KeyLabel("build_rotate")}: drehen{(BuildAngle.AllowsDiagonal(_selected) ? $" ({BuildAngle.Degrees(_rotation)}°)" : "")} · Rechtsklick: fertig"; // 0.42 shorter
                if (DrillHere() is { } drill) text = $"{drill} · {text}"; // 0.46
                if (FishHere(rate: true) is { } fish) text = $"{fish} · {text}"; // 0.40
                if (_hasCell && VeinHere() is { } vein) text = $"{VeinRules.Text(vein.Kind, vein.Share)} · {text}"; // 0.34: the ore of a mine at this spot
                break;
            case Mode.Remove:
                text = DemolishKey is { Length: > 0 } dk ? $"Abreißen und Markieren · Rechtsklick oder {dk}: fertig" : "Abreißen und Markieren · Rechtsklick: fertig"; // 0.39
                break;
            default:
                text = "Wähle ein Gebäude";
                break;
        }
        SetStatus(text, warn); // 0.40
        UpdateMarkRow(); // 0.39 (BuildMenuMarks.cs)
        UpdatePayLine();
        UpdateWayHelp(); // 0.37: help text of the tools of "Wege und Ebenen" (BuildMenuWays.cs)
    }

    /// <summary>0.34: the vein (iron or coal, share) of the selected mine at the current cell (null = no mine with veins selected).</summary>
    public (VeinKind Kind, double Share)? VeinHere()
    {
        if (!_hasCell || _selected?.Mine?.Veins != true || _session?.Changes == null) return null;
        var key = (_selected, _session.Changes.Seed, _cellX, _cellZ, _rotation); // 0.40: asked twice a frame
        if (key != _veinKey) (_veinKey, _vein) = (key, MineRules.Vein(_selected.Mine, _session.Changes.Seed, Footprint.Of(_selected, _cellX, _cellZ, _rotation)));
        return _vein;
    }

    /// <summary>0.40: "Fischgrund: gut, Ø 12 m tief" for the selected fisher's hut at the current cell (null = another building or no water for boats).</summary>
    public string FishHere(bool rate = false)
    {
        if (!_hasCell || _selected?.Id != FoodRules.Fisher || _world?.Fishers is not { } fishers) return null;
        var p = fishers.Preview(_selected, _cellX, _cellZ, _rotation);
        return p.Site == null ? null : FishingRules.Text(p.Yield, rate);
    }

    static string LevelText(int level) => level == 0 ? "Ebene 0" : level > 0 ? $"Ebene +{level}" : $"Ebene −{-level}";

    /// <summary>
    /// The point under the cursor on the build level: the camera ray against the horizontal plane at
    /// the figure's height (standing on that level) or the ground below plus the level height.
    /// </summary>
    (double X, double Z) PickOnLevel(Vector2 screen, double wx, double wz)
    {
        var cam = _world?.Rig?.Camera;
        var p = _world?.Player;
        if (cam == null) return (wx, wz);
        float y = p != null && p.Level == _level && p.OnStructure
            ? p.Elevation
            : TileBuilder.SurfaceHeight(_world.Generator, wx, wz) + _level * LevelRules.Height;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        if (Mathf.Abs(d.Y) < 1e-4f) return (wx, wz);
        float t = (y - o.Y) / d.Y;
        if (t <= 0f) return (wx, wz);
        var hit = o + d * t;
        return (hit.X + _world.OriginX, hit.Z + _world.OriginZ);
    }

    static string KeyLabel(string action)
    {
        if (!InputMap.HasAction(action)) return "";
        foreach (var e in InputMap.ActionGetEvents(action))
        {
            if (e is InputEventKey key)
                return OS.GetKeycodeString(key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode);
        }
        return "";
    }
}
