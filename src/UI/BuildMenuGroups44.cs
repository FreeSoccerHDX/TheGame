using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.44: grouped cards and the age rule of the build menu (rules: Game/BuildMenuGroups.cs).
// - Buildings with the same "group" share one card in the grid: it shows the variant chosen last (else the first available).
//   A left click on the card builds that variant at once; the small arrow on the card (or a right click on it) opens the
//   drop-down above the card with all shown variants. Choosing one there builds it and the group remembers it.
// - Cards of the next age are greyed with "ab <Zeitalter>", later ages stay hidden (Main sets HiddenOf and NextAgeOf).
// - SelectCategory(int) chooses the n-th shown tab (number keys, agent D).
public partial class BuildMenu
{
    /// <summary>0.44: "ab Dorf" for a building of exactly the next age (greyed card), null otherwise (set by Main).</summary>
    public Func<BuildingDef, string> NextAgeOf { get; set; }

    readonly Dictionary<string, string> _groupChoice = new(); // group key → building id chosen last
    readonly Dictionary<BuildCard, Button> _groupArrows = new();
    readonly Dictionary<string, BuildCard> _dropCards = new(); // building id → its card in the drop-down
    PanelContainer _drop;
    GridContainer _dropList; // 0.45: more columns when the variants do not fit above the card in one
    Label _dropTitle;
    string _dropGroup;
    BuildCard _dropFrom;

    /// <summary>The lock shown on a card: "ab Dorf" for the next age, else the lock from Main (age or tech), null = free.</summary>
    string CardLockText(BuildingDef def) => NextAgeOf?.Invoke(def) ?? LockOf?.Invoke(def);

    static string GroupKeyOf(BuildingDef def) => BuildMenuGroups.Key(def);

    /// <summary>The shown variants of a group in card order (age-hidden ones left out).</summary>
    List<BuildingDef> ShownVariants(string key) =>
        _cardList.Where(c => GroupKeyOf(c.Def) == key && !AgeHidden(c)).Select(c => c.Def).ToList();

    BuildingDef FrontOf(string key) =>
        BuildMenuGroups.Front(ShownVariants(key), null, d => CardLockText(d) != null, _groupChoice.GetValueOrDefault(key));

    /// <summary>The card stands in the grid: no group, or the variant its group shows.</summary>
    bool IsFront(BuildCard card) => GroupKeyOf(card.Def) is not { } key || FrontOf(key) == card.Def;

    /// <summary>Remembers the variant of its group (a click in the drop-down or Select).</summary>
    void RememberVariant(BuildingDef def)
    {
        if (GroupKeyOf(def) is { } key) _groupChoice[key] = def.Id;
    }

    /// <summary>Adds the arrow to a grid card of a group and its copy in the drop-down (BuildCards).</summary>
    void AddGroupParts(BuildCard card)
    {
        if (GroupKeyOf(card.Def) is not { } key) return;
        var arrow = new Button { Name = "GroupArrow", Text = "▾", FocusMode = FocusModeEnum.None, TooltipText = $"{BuildMenuGroups.GroupOf(card.Def)}: weitere Varianten (oder Rechtsklick)" };
        arrow.AddThemeFontSizeOverride("font_size", 14);
        arrow.AddThemeColorOverride("font_color", UiTheme.Text);
        arrow.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.1f, 0.13f, 0.16f, 0.95f), 4, new Color(1, 1, 1, 0.22f), 1, 4, 0));
        arrow.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(0.2f, 0.26f, 0.3f, 0.95f), 4, new Color(1, 1, 1, 0.4f), 1, 4, 0));
        arrow.AddThemeStyleboxOverride("pressed", UiTheme.Box(new Color(0.25f, 0.32f, 0.36f, 0.95f), 4, new Color(1, 1, 1, 0.5f), 1, 4, 0));
        arrow.SetAnchorsPreset(LayoutPreset.TopRight);
        arrow.GrowHorizontal = GrowDirection.Begin;
        arrow.OffsetRight = -3;
        arrow.OffsetTop = 3;
        arrow.CustomMinimumSize = new Vector2(22, 18);
        arrow.Pressed += () => ToggleGroup(key, card);
        card.AddChild(arrow);
        _groupArrows[card] = arrow;

        EnsureDrop();
        var copy = new BuildCard(card.Def) { Name = "Drop_" + card.Def.Id, Visible = false };
        copy.Pressed += () =>
        {
            CloseGroup();
            Select(copy.Def.Id);
        };
        _dropList.AddChild(copy);
        _dropCards[card.Def.Id] = copy;
    }

    const int DropGap = 4;

    void EnsureDrop()
    {
        if (_drop != null) return;
        _drop = new PanelContainer { Name = "GroupDrop", MouseFilter = MouseFilterEnum.Stop, Visible = false, TopLevel = false };
        _drop.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 8, new Color(1, 1, 1, 0.16f), 1, 6, 6), 12, 0.4f));
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        _drop.AddChild(col);
        _dropTitle = CraftingStyle.Text("", 14, UiTheme.TextDim, bold: true);
        col.AddChild(_dropTitle);
        _dropList = CraftingStyle.Quiet(new GridContainer { Name = "Variants" });
        _dropList.AddThemeConstantOverride("h_separation", DropGap);
        _dropList.AddThemeConstantOverride("v_separation", DropGap);
        col.AddChild(_dropList);
        AddChild(_drop);
    }

    void ClearGroupParts()
    {
        CloseGroup();
        foreach (var c in _dropCards.Values) c.QueueFree();
        _dropCards.Clear();
        _groupArrows.Clear();
    }

    /// <summary>Arrows only on groups with two or more shown variants (ShowCategory).</summary>
    void UpdateGroupArrows()
    {
        foreach (var (card, arrow) in _groupArrows)
            card.HasArrow = arrow.Visible = card.Visible && ShownVariants(GroupKeyOf(card.Def)).Count > 1;
        if (_dropGroup != null && (_dropFrom == null || !_dropFrom.Visible || !IsFront(_dropFrom))) CloseGroup();
    }

    void ToggleGroup(string key, BuildCard from)
    {
        if (_dropGroup == key && _drop?.Visible == true) CloseGroup();
        else OpenGroup(key, from);
    }

    /// <summary>Opens the drop-down of a group above its card in the grid.</summary>
    void OpenGroup(string key, BuildCard from)
    {
        if (key == null || from == null || _drop == null) return;
        var shown = ShownVariants(key);
        _dropGroup = key;
        _dropFrom = from;
        _dropTitle.Text = BuildMenuGroups.GroupOf(from.Def) ?? "";
        foreach (var (id, c) in _dropCards)
        {
            c.Visible = shown.Any(d => d.Id == id);
            if (!c.Visible) continue;
            c.Update(_session?.Inventory, Stock, CardLockText(c.Def));
            c.SetActive(Current == Mode.Place && c.Def == _selected);
        }
        // Card order inside the list = the order of the tab.
        foreach (var def in shown) if (_dropCards.TryGetValue(def.Id, out var c)) _dropList.MoveChild(c, _dropList.GetChildCount() - 1);
        _drop.Visible = true;
        PlaceDrop();
    }

    void CloseGroup()
    {
        _dropGroup = null;
        _dropFrom = null;
        if (_drop != null) _drop.Visible = false;
    }

    /// <summary>Above the card (the menu sits at the bottom), kept on the screen; laid out at once (tests read rectangles).</summary>
    void PlaceDrop()
    {
        if (_drop?.Visible != true || _dropFrom == null) return;
        var card = _dropFrom.GetGlobalRect();
        var screen = GetViewportRect().Size;
        var cards = _dropCards.Values.Where(c => c.Visible).ToList();
        if (cards.Count > 0)
        {
            var one = cards[0].GetCombinedMinimumSize();
            float frame = _drop.GetCombinedMinimumSize().Y - _dropList.GetCombinedMinimumSize().Y; // title and margins
            int columns = BuildMenuGroups.DropColumns(cards.Count, cards.Max(c => c.GetCombinedMinimumSize().Y), DropGap, card.Position.Y - 10 - frame, (int)((screen.X - 24) / (one.X + DropGap)));
            if (_dropList.Columns != columns) _dropList.Columns = columns;
        }
        _dropList.Notification((int)Container.NotificationSortChildren);
        var size = _drop.GetCombinedMinimumSize();
        _drop.Size = size;
        var at = new Vector2(card.Position.X + (card.Size.X - size.X) * 0.5f, card.Position.Y - size.Y - 6);
        at.X = Mathf.Clamp(at.X, 4, Mathf.Max(4, screen.X - size.X - 4));
        at.Y = Mathf.Max(4, at.Y);
        _drop.GlobalPosition = at;
        _drop.Notification((int)Container.NotificationSortChildren);
        foreach (var child in _drop.GetChildren()) if (child is Container c) c.Notification((int)Container.NotificationSortChildren);
        _dropList.Notification((int)Container.NotificationSortChildren);
    }

    /// <summary>Every frame while open: costs and the place (the grid may move).</summary>
    void TickGroupDrop()
    {
        if (_drop?.Visible != true) return;
        if (!Visible || _dropFrom == null || !IsInstanceValid(_dropFrom) || !_dropFrom.IsVisibleInTree())
        {
            CloseGroup();
            return;
        }
        foreach (var c in _dropCards.Values) if (c.Visible) c.Update(_session?.Inventory, Stock, CardLockText(c.Def));
        PlaceDrop();
    }

    /// <summary>A press outside the drop-down and its card closes it (the click itself goes on as usual).</summary>
    void GroupPointerPress(InputEvent e)
    {
        // A right click on a group card opens its drop-down (here, before the world and the HUD take the right click).
        if (Visible && e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } rb)
            foreach (var (card, arrow) in _groupArrows)
                if (arrow.Visible && card.IsVisibleInTree() && card.GetGlobalRect().HasPoint(rb.Position))
                {
                    ToggleGroup(GroupKeyOf(card.Def), card);
                    GetViewport().SetInputAsHandled();
                    return;
                }
        if (_drop?.Visible != true || e is not InputEventMouseButton { Pressed: true } mb) return;
        if (_drop.GetGlobalRect().HasPoint(mb.Position)) return;
        if (_dropFrom != null && _dropFrom.GetGlobalRect().HasPoint(mb.Position)) return;
        CloseGroup();
    }

    bool PointerOverDrop => _drop?.Visible == true && _drop.GetGlobalRect().HasPoint(_pointer);

    // ---------------------------------------------------------------- public (number keys, tests)

    /// <summary>The shown category tabs in menu order (number keys choose among these).</summary>
    public IReadOnlyList<string> ShownCategories => _tabList.Where(t => t.Button.Visible).Select(t => t.Category).ToList();

    /// <summary>0.44: chooses the n-th shown tab (0 = first; for the number keys); false if there is none.</summary>
    public bool SelectCategory(int index)
    {
        var shown = ShownCategories;
        if (index < 0 || index >= shown.Count) return false;
        CloseGroup();
        ShowCategory(shown[index]);
        return true;
    }

    /// <summary>The building ids of the grid cards of the chosen tab (one per group; tests).</summary>
    public IEnumerable<string> VisibleEntries => _cardList.Where(c => c.Visible).Select(c => c.Def.Id);

    /// <summary>The group name of a building ("Mauer"), null = own card.</summary>
    public static string GroupName(string defId) => BuildMenuGroups.GroupOf(BuildingDatabase.Get(defId));

    /// <summary>The variant a group card shows now (for any of its buildings; null = unknown or hidden).</summary>
    public string GroupFront(string defId) => BuildingDatabase.Get(defId) is { } def && GroupKeyOf(def) is { } key ? FrontOf(key)?.Id : null;

    /// <summary>The shown variants of the group of a building, in card order (tests).</summary>
    public IReadOnlyList<string> GroupVariants(string defId) =>
        BuildingDatabase.Get(defId) is { } def && GroupKeyOf(def) is { } key ? ShownVariants(key).Select(d => d.Id).ToList() : new List<string>();

    /// <summary>The drop-down of the group of this building is open (tests).</summary>
    public bool GroupOpen(string defId) => _drop?.Visible == true && BuildingDatabase.Get(defId) is { } def && GroupKeyOf(def) == _dropGroup;

    /// <summary>The variants shown in the open drop-down (tests).</summary>
    public IEnumerable<string> DropCards => _drop?.Visible == true ? _dropCards.Values.Where(c => c.Visible).Select(c => c.Def.Id) : Enumerable.Empty<string>();

    /// <summary>0.45: screen rectangle of the open drop-down (empty = closed; tests).</summary>
    public Rect2 DropRect => _drop?.Visible == true ? _drop.GetGlobalRect() : new Rect2();

    /// <summary>The lock text of a card in the open drop-down (null = free or not shown; tests).</summary>
    public string DropCardLock(string defId) => _drop?.Visible == true && _dropCards.TryGetValue(defId, out var c) && c.Visible ? c.LockText : null;

    /// <summary>Screen rectangle of the arrow on the group card of this building (empty if none is shown; tests).</summary>
    public Rect2 GroupArrowRect(string defId)
    {
        if (!IsOpen || BuildingDatabase.Get(defId) is not { } def || GroupKeyOf(def) is not { } key) return new Rect2();
        ShowCategory(CategoryOf(def));
        var front = FrontOf(key);
        var card = _cardList.FirstOrDefault(c => c.Def == front);
        return card != null && _groupArrows.TryGetValue(card, out var a) && a.IsVisibleInTree() ? a.GetGlobalRect() : new Rect2();
    }

    /// <summary>
    /// The rectangle a click must hit to choose a building: its grid card, or – for a variant behind its group card – the card in
    /// the group's drop-down, which this opens (CardRect).
    /// </summary>
    Rect2? VariantRect(BuildCard card)
    {
        if (GroupKeyOf(card.Def) is not { } key || AgeHidden(card) || IsFront(card)) return null;
        var front = _cardList.FirstOrDefault(c => c.Def == FrontOf(key));
        if (front == null) return null;
        if (_dropGroup != key || _drop?.Visible != true) OpenGroup(key, front);
        else PlaceDrop();
        return _dropCards.TryGetValue(card.Def.Id, out var d) && d.Visible ? d.GetGlobalRect() : new Rect2();
    }
}
