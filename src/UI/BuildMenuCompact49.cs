using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.49 the rows of the panel:
// - nothing chosen: title, "Rückgängig", "Abreißen", then what pays, tabs and cards;
// - a building in the hand: only a slim row (icon, name, cost, keys), so the ground stays visible; "Alle Gebäude" or a
//   digit brings tabs and cards back;
// - demolish tool: its own title and help, no cards, no cost line.
public partial class BuildMenu
{
    const float SlimIcon = 44, SlimWidth = 560, LeastSlimRoom = 560;
    /// <summary>The bars of the hero at the lower left (set by Hud).</summary>
    public System.Func<Rect2> VitalsRect { get; set; }

    HBoxContainer _header, _slim;
    Label _title, _slimName, _slimPay, _slimKeys;
    VBoxContainer _slimText;
    TextureRect _slimIcon;
    BuildingDef _slimDef;
    /// <summary>Tabs and cards although a building is in the hand.</summary>
    bool _allCards;

    /// <summary>Only the slim row is shown (tests).</summary>
    public bool Compact => _slim.Visible;

    Button CloseButton()
    {
        var close = UiTheme.Button("×", 30, 30, 20);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("pressed", UiTheme.Box(new Color(1, 1, 1, 0.14f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        return close;
    }

    void BuildSlimRow(Container col)
    {
        _slim = CraftingStyle.Quiet(UiTheme.HBox(10));
        _slim.Name = "SlimRow";
        _slim.Visible = false;
        col.AddChild(_slim);
        var back = new Panel { CustomMinimumSize = new Vector2(SlimIcon, SlimIcon), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        back.AddThemeStyleboxOverride("panel", CraftingStyle.IconBack);
        _slimIcon = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore };
        _slimIcon.SetAnchorsPreset(LayoutPreset.FullRect);
        _slimIcon.OffsetLeft = _slimIcon.OffsetTop = 3;
        _slimIcon.OffsetRight = _slimIcon.OffsetBottom = -3;
        back.AddChild(_slimIcon);
        _slim.AddChild(back);
        _slimText = CraftingStyle.Quiet(UiTheme.VBox(1));
        _slimText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _slimText.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _slim.AddChild(_slimText);
        var first = CraftingStyle.Quiet(UiTheme.HBox(12));
        _slimText.AddChild(first);
        _slimName = CraftingStyle.Text("", 17, UiTheme.Text, bold: true);
        first.AddChild(_slimName);
        _slimPay = CraftingStyle.Text("", 13, UiTheme.AccentHover);
        _slimPay.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _slimPay.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _slimPay.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        first.AddChild(_slimPay);
        _slimKeys = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _slimKeys.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _slimText.AddChild(_slimKeys);
        _slim.AddChild(_undoSlim = UndoButton());
        var all = BuildCard.Toggle("Alle Gebäude", "Zeigt wieder alle Reiter und Karten.\nOder eine Ziffer drücken: Reiter wählen.");
        all.CustomMinimumSize = new Vector2(126, 28);
        all.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        all.Pressed += ShowAllCards;
        _slim.AddChild(all);
        _slim.AddChild(CloseButton());
    }

    /// <summary>Tabs and cards again while a building is in the hand (a digit, "Alle Gebäude").</summary>
    public void ShowAllCards()
    {
        if (_allCards || Current != Mode.Place) return;
        _allCards = true;
        PickingCards = false;
        ShowRows();
        LayOut();
    }

    void ShowRows()
    {
        bool place = Current == Mode.Place, remove = Current == Mode.Remove, slim = place && !_allCards;
        _header.Visible = !slim;
        _slim.Visible = slim;
        _status.Visible = !slim && (place || remove);
        _payLine.Visible = !slim && !remove;
        _placeBox.Visible = !slim && !remove;
        string title = remove ? "Abreißen und Markieren" : "Bauen";
        if (_title.Text != title) _title.Text = title;
        if (slim) PickingCards = false; // the digits are tabs again
        if (!slim || _slimDef == _selected) return;
        _slimDef = _selected;
        _slimName.Text = _selected.Name;
        _slimIcon.Texture = BuildCard.IconOf(_selected);
    }

    void LayOutSlim(float room)
    {
        if (!_slim.Visible) return;
        float others = _slim.GetCombinedMinimumSize().X - _slimText.GetCombinedMinimumSize().X;
        var min = new Vector2(Mathf.Clamp(room - others, 200, SlimWidth), 0);
        if (_slimText.CustomMinimumSize != min) _slimText.CustomMinimumSize = min;
    }

    // ---------------------------------------------------------------- digits: first the tab, then the card

    bool _pickingCards;

    /// <summary>The digits choose the cards of the open tab (after a tab was chosen), else the tabs. 0 goes back to the tabs.</summary>
    public bool PickingCards
    {
        get => _pickingCards;
        private set
        {
            if (_pickingCards == value) return;
            _pickingCards = value;
            UpdateDigits();
        }
    }

    /// <summary>Names that do not fit on their card in the open tab (tests).</summary>
    public IReadOnlyList<string> CutNames => _cardList.Where(c => c.Visible && c.NameCut).Select(c => c.Def.Name).ToList();
    /// <summary>The cards a digit chooses while <see cref="PickingCards"/>, in order (tests).</summary>
    public IReadOnlyList<string> DigitCards => _cardList.Where(c => c.Visible).Take(DigitKeyRules.MaxDigit).Select(c => c.Def.Id).ToList();

    void UpdateDigits()
    {
        int n = 0;
        foreach (var (_, b) in _tabList) BuildCard.SetNumber(b, b.Visible && !_pickingCards && ++n <= DigitKeyRules.MaxDigit ? n : 0);
        n = 0;
        foreach (var c in _cardList) BuildCard.SetNumber(c, c.Visible && _pickingCards && ++n <= DigitKeyRules.MaxDigit ? n : 0);
    }

    /// <summary>A digit with the menu open: the first chooses the tab, the second its card; 0 = back to the tabs. False = nothing there.</summary>
    public bool SelectDigitCategory(int digit)
    {
        ShowAllCards();
        if (digit == 0)
        {
            bool back = PickingCards;
            PickingCards = false;
            return back;
        }
        if (!PickingCards)
        {
            var tabs = DigitCategories;
            int i = DigitKeyRules.CategoryIndex(digit, tabs.Count);
            if (i < 0) return false;
            ShowCategory(tabs[i]);
            PickingCards = true;
            return true;
        }
        var cards = _cardList.Where(c => c.Visible).ToList();
        int k = DigitKeyRules.CategoryIndex(digit, cards.Count);
        if (k < 0) return false;
        if (cards[k].LockText is { } locked)
        {
            Refuse($"{cards[k].Def.Name}: {locked}");
            return true;
        }
        Select(cards[k].Def.Id);
        return true;
    }

    // ---------------------------------------------------------------- pipette

    /// <summary>
    /// The pipette: takes the type and the turn of the building under the mouse into the hand (opens the menu). False = no
    /// building there, or one that cannot be built (told in the feed).
    /// </summary>
    public bool PickUnderMouse()
    {
        if (_session == null || IsPointerOver || _world?.Buildings?.Pick(PointerOverride ?? _pointer) is not { } b) return false;
        return PickLike(b);
    }

    /// <summary>The same for a known building (tests).</summary>
    public bool PickLike(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        var card = _cardList.FirstOrDefault(c => c.Def == def);
        if (def == null || card == null || AgeHidden(card) || CardLockText(def) != null)
        {
            Refuse(string.Format(TextNoCopy, def?.Name ?? "Das"));
            return false;
        }
        if (!IsOpen) Open();
        Select(def.Id);
        _rotation = BuildAngle.Normalize(b.Rotation, def);
        _hasCell = false;
        Gnomeworks.Core.AudioManager.Play(Gnomeworks.Core.Sfx.UiClick);
        UpdatePreview();
        return true;
    }

    public const string TextNoCopy = "{0} kannst du nicht bauen";
}
