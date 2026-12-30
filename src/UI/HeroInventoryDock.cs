using Godot;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.36 (agent E, playtest feedback "K für Held sollte raus und bei E landen"): the combined window on E. The inventory
/// panel sits right (always at its one place, InventoryAnchor), the hero (CharacterWindow: values, runes, equipment
/// and gear slots, skill trees) left of it with the same top, so they read as one window. The build menu needs the room of
/// the hero half: while it is open only the items are shown. "Held ◂" in the inventory header folds the hero half away
/// (only the items, e.g. while walking or handing out things; remembered for the session), "Held ▸" opens it again.
/// While a building, station, machine, village or crafting window uses the inventory, the inventory is shown alone at
/// its old place on the right. × or Esc in either half closes both. Dragging or right-clicking a rune or equipment in the
/// inventory turns the hero half to the matching tab (CharacterWindow.ShowFor). Child "HeroDock" of the HUD (Main.BindRunes).
/// </summary>
public partial class HeroInventoryDock : Node
{
    const float Margin = 24, Gap = 8;

    Hud _hud;
    WorldSession _session;
    CharacterWindow _hero;
    bool _wantHero, _closingHero, _closingAll;

    /// <summary>The hero half is folded away (remembered while the game runs).</summary>
    public static bool Collapsed { get; set; }
    /// <summary>The hero half is shown in the combined window right now (tests).</summary>
    public bool HeroShown => _hero != null && _hero.IsOpen && _hero.Dock != null;
    /// <summary>The combined window was opened with E (hero half wanted).</summary>
    public bool Combined => _wantHero && _hud.Inventory.IsOpen;

    public static HeroInventoryDock Find(Node hud) => hud?.GetNodeOrNull<HeroInventoryDock>("HeroDock");

    public static HeroInventoryDock Ensure(Hud hud, WorldSession session, CharacterWindow hero)
    {
        var d = Find(hud);
        if (d == null)
        {
            d = new HeroInventoryDock { Name = "HeroDock" };
            d._hud = hud;
            hud.AddChild(d);
            hud.Inventory.Closed += d.OnInventoryClosed;
            hud.Inventory.HeroToggleRequested += d.ToggleCollapsed;
            hud.Inventory.DragStarted += d.ShowFor;
            hud.Inventory.SlotUsed += d.ShowFor;
        }
        d._session = session;
        if (d._hero != hero)
        {
            if (d._hero != null) d._hero.Closed -= d.OnHeroClosed;
            d._hero = hero;
            if (hero != null)
            {
                hero.Closed += d.OnHeroClosed;
                hero.KeyToggle = d.ToggleHero;
            }
        }
        return d;
    }

    /// <summary>Key E: opens the combined window (the hero half unless folded away) or closes it.</summary>
    public void Toggle()
    {
        if (_hud.Inventory.IsOpen)
        {
            CloseAll();
            return;
        }
        if (_session?.Inventory == null) return;
        _wantHero = true;
        _hud.Inventory.Open(_session.Inventory);
        Update();
    }

    /// <summary>The hero key (unbound by default since 0.36): the combined window with the hero half open, or closes it.</summary>
    public void ToggleHero()
    {
        if (HeroShown)
        {
            CloseAll();
            return;
        }
        Collapsed = false;
        _hud.Build.Close(); // it needs the room of the hero half
        if (_hud.Inventory.IsOpen && !_wantHero) _hud.Inventory.Close(); // a building window had it: the hero key wins
        if (!_hud.Inventory.IsOpen) Toggle();
        else
        {
            _wantHero = true;
            Update();
        }
    }

    /// <summary>"Held ◂ / ▸" in the inventory header.</summary>
    public void ToggleCollapsed()
    {
        if (_hud.Build.IsOpen) // folded away for the build menu: the click brings the hero half back
        {
            _hud.Build.Close();
            Collapsed = false;
        }
        else Collapsed = !Collapsed;
        Core.AudioManager.Play(Core.Sfx.UiClick);
        Update();
    }

    public void CloseAll()
    {
        _closingAll = true;
        if (_hero != null && _hero.Dock != null && _hero.IsOpen) _hero.Close();
        if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
        _closingAll = false;
        _wantHero = false;
        Update();
    }

    void ShowFor(string item)
    {
        if (HeroShown) _hero.ShowFor(item);
    }

    void OnInventoryClosed()
    {
        _wantHero = false;
        if (!_closingAll) Update();
    }

    void OnHeroClosed()
    {
        if (_closingHero || _closingAll || _hero?.Dock == null) return;
        _hero.Dock = null;
        if (_hud.Inventory.IsOpen) _hud.Inventory.Close(); // × or Esc of the hero half closes the whole window
    }

    /// <summary>Another window uses the inventory: it stands alone at its place on the right.</summary>
    bool OtherWindowOpen()
    {
        if (_hud.Storage.IsOpen || _hud.Crafting.IsOpen) return true;
        if (StationWindow.Find(_hud) is { IsOpen: true } || VillageWindow.Find(_hud) is { IsOpen: true }) return true;
        foreach (var c in _hud.GetChildren())
            if (c is MachineWindow { IsOpen: true }) return true;
        return false;
    }

    public override void _Process(double delta) => Update();

    void Update()
    {
        if (_hud == null) return;
        var inv = _hud.Inventory;
        bool other = inv.IsOpen && OtherWindowOpen();
        if (other) _wantHero = false; // a building window took the inventory: E opens the combined window again afterwards
        bool show = inv.IsOpen && _wantHero && !Collapsed && !_hud.Build.IsOpen && _hero != null && _session?.Actions != null;
        inv.SetHeroButton(inv.IsOpen && _wantHero ? show : null);
        if (!show)
        {
            inv.SetDock(null);
            if (_hero != null && _hero.Dock != null)
            {
                _closingHero = true;
                if (_hero.IsOpen) _hero.Close();
                _hero.Dock = null;
                _closingHero = false;
            }
            return;
        }
        // The inventory keeps its one place at the right edge (InventoryAnchor); the hero half stands left of it with the
        // same top; it may be higher than the items.
        inv.SetDock(new Rect2());
        var home = inv.HomeRect;
        float heroW = Mathf.Min(CharacterWindow.PanelWidth, home.Position.X - Gap - Margin);
        var (heroTop, heroH) = InventoryAnchor.HeroSpan(_hud.GetViewportRect().Size);
        _hero.Dock = new Rect2(home.Position.X - Gap - heroW, heroTop, heroW, heroH);
        HudOrder.After(_hud, _hero, inv); // 0.54: its slots take the drags, not the drop zone of the inventory
        if (!_hero.IsOpen) _hero.Open();
    }
}
