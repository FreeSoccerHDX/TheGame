using Godot;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// 0.36 (agent E, playtest feedback "K für Held sollte raus und bei E landen"): the combined window on E. The inventory
/// panel sits left, the hero (CharacterWindow: values, runes, equipment and gear slots, skill trees) right of it, both
/// with the same top and height, so they read as one window. "Held ◂" in the inventory header folds the hero half away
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
        Collapsed = !Collapsed;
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
        bool show = inv.IsOpen && _wantHero && !Collapsed && _hero != null && _session?.Actions != null;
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
        var screen = inv.GetViewportRect().Size; // like the character window on its own
        float invW = inv.PanelWidth;
        float heroW = Mathf.Min(CharacterWindow.PanelWidth, screen.X - 2 * Margin - invW - Gap);
        float h = Mathf.Min(CharacterWindow.PanelHeight, screen.Y - 40);
        float left = Mathf.Round((screen.X - (invW + Gap + heroW)) * 0.5f);
        float top = Mathf.Max(20f, Mathf.Round((screen.Y - h) * 0.45f));
        inv.SetDock(new Rect2(left, top, invW, h));
        _hero.Dock = new Rect2(left + invW + Gap, top, heroW, h);
        if (!_hero.IsOpen) _hero.Open();
    }
}
