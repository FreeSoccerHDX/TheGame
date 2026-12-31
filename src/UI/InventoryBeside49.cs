using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: the inventory beside a building window. It opens by itself only where the player moves items (his own storage,
/// fuel, the tab "Lager" of the village store); everywhere else the window has the button "Inventar". What a window opened
/// by itself it closes again; an inventory the player opened stays. 0.54: also used by stations and machines (no button:
/// window and inventory belong together).
/// </summary>
public sealed class InventoryBeside
{
    readonly Control _window;
    readonly Button _button;
    WorldSession _session;
    bool _mine;

    /// <summary><paramref name="header"/>: the window's title row; the button goes in front of × (null = no button).</summary>
    public InventoryBeside(Control window, Container header = null)
    {
        _window = window;
        if (header == null) return;
        _button = CraftingStyle.SmallButton("Inventar", 0, 30, 13);
        _button.Name = "InventoryButton";
        _button.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _button.TooltipText = "Dein Inventar neben diesem Fenster öffnen oder schließen";
        _button.Pressed += Toggle;
        header.AddChild(_button);
    }

    public Button Button => _button;

    /// <summary>The inventory stands open beside the window.</summary>
    public bool InventoryOpen => Inventory?.IsOpen == true;

    InventoryWindow Inventory => _window.GetParent()?.GetNodeOrNull<InventoryWindow>("Inventory");

    /// <summary>The window opened or changed its page: items can be moved here (<paramref name="wanted"/>) or not; <paramref name="always"/>: window and inventory belong together, no button.</summary>
    public void Want(WorldSession session, bool wanted, bool always = false)
    {
        _session = session;
        if (_button != null) _button.Visible = !always;
        var inv = Inventory;
        if (inv == null) return;
        if (wanted && !inv.IsOpen && session?.Inventory != null)
        {
            inv.Open(session.Inventory);
            _mine = true;
        }
        else if (!wanted) Release();
        Update();
    }

    /// <summary>Closes the inventory if this window opened it by itself.</summary>
    public void Release()
    {
        bool mine = _mine;
        _mine = false;
        if (mine && Inventory is { IsOpen: true } inv) inv.Close();
    }

    /// <summary>Every frame while the window is open: the button shows the state.</summary>
    public void Update()
    {
        bool open = Inventory?.IsOpen == true;
        if (!open) _mine = false;
        _button?.AddThemeColorOverride("font_color", open ? UiTheme.AccentHover : UiTheme.Text);
    }

    void Toggle()
    {
        var inv = Inventory;
        if (inv == null || _session?.Inventory == null) return;
        _mine = false;
        if (inv.IsOpen) inv.Close();
        else inv.Open(_session.Inventory);
        AudioManager.Play(inv.IsOpen ? Sfx.InventoryOpen : Sfx.InventoryClose);
        Update();
    }
}
