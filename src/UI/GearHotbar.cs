using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.34 first-person hotbar (agent D): whenever the first-person view is on (CaveFirstPerson.Active), the hero's four gear
/// slots (Waffe, Axt, Spitzhacke, Werkzeug; GearRules) stay at the bottom of the screen. Keys 1–4 and the mouse wheel select
/// a slot; the selected item is held in the hand of the first-person view (a model under the camera that swings while the
/// hero works or fights). The hero's actions pick the fitting slot by themselves (an attack the weapon, chopping the axe,
/// mining the pickaxe – the server always uses the matching gear), so the hand shows what is used. Client only: the
/// selection is no shared state. Child "GearHotbar" of the HUD.
/// 0.49: the slots look like those of the inventory (SlotLook), stand just above the key bar, and only the selected one is
/// named, in full above them.
/// </summary>
public partial class GearHotbar : Control
{
    const float Slot = 66f, Gap = 8f;
    /// <summary>Room for the name of the selected item above the slots, and for the key bar below them.</summary>
    const float NameHeight = 28f, BelowSlots = 46f;
    /// <summary>0.49: how high the hotbar reaches from the screen's lower edge (the cave prompt stands above it).</summary>
    public const float Reach = BelowSlots + Slot + NameHeight;
    static readonly StyleBoxFlat Chosen = UiTheme.Box(new Color(0.15f, 0.28f, 0.36f), 6, UiTheme.Warning, 2, 0, 0);

    WorldView _world;
    WorldSession _session;
    Node3D _hand;
    string _handItem;
    string _autoKey = "";
    float _swing;
    int _selected;

    /// <summary>The selected gear slot (0..3).</summary>
    public int Selected => _selected;
    /// <summary>The item held in the first-person hand ("" = nothing) (tests).</summary>
    public string HandItem => _hand != null && IsInstanceValid(_hand) && _hand.Visible ? _handItem ?? "" : "";
    /// <summary>True while the hotbar is shown (first person) (tests).</summary>
    public bool Shown => Visible;

    public static GearHotbar Ensure(Control hud)
    {
        var h = hud.GetNodeOrNull<GearHotbar>("GearHotbar");
        if (h == null)
        {
            h = new GearHotbar { Name = "GearHotbar" };
            hud.AddChild(h);
        }
        return h;
    }

    public GearHotbar()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        SetAnchorsPreset(LayoutPreset.CenterBottom);
    }

    public void Bind(WorldView world, WorldSession session)
    {
        _world = world;
        _session = session;
        _selected = 0;
        _autoKey = "";
        DropHand();
    }

    /// <summary>Selects a slot (keys, wheel, tests).</summary>
    public void Select(int slot)
    {
        slot = ((slot % GearRules.SlotCount) + GearRules.SlotCount) % GearRules.SlotCount;
        if (slot == _selected) return;
        _selected = slot;
        QueueRedraw();
    }

    CaveFirstPerson FirstPerson => _world != null && IsInstanceValid(_world) ? _world.GetNodeOrNull<CaveFirstPerson>("CaveFirstPerson") : null;

    public override void _Process(double delta)
    {
        bool on = _session?.Inventory != null && FirstPerson?.Active == true && _world.Player != null && !_world.Player.Downed;
        if (on != Visible)
        {
            Visible = on;
            if (!on) DropHand();
        }
        if (!on) return;
        float w = GearRules.SlotCount * Slot + (GearRules.SlotCount - 1) * Gap;
        Size = new Vector2(w, NameHeight + Slot);
        Position = new Vector2(Mathf.Round((GetParentAreaSize().X - w) * 0.5f), GetParentAreaSize().Y - Reach);
        AutoSelect();
        UpdateHand((float)delta);
        QueueRedraw();
    }

    /// <summary>A new action of the hero selects its slot once (afterwards the player may pick another one).</summary>
    void AutoSelect()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        string key = "";
        int slot = -1;
        if (p.IsAttacking)
        {
            key = "attack";
            slot = CombatRules.HeroWeapon(inv).Slot;
        }
        else if (p.IsGathering && p.GatherTarget?.Def?.ToolClass is { } cls)
        {
            key = "gather:" + cls;
            slot = inv.GearSlotOf(cls);
        }
        if (key == _autoKey) return;
        _autoKey = key;
        if (slot >= 0) Select(slot);
    }

    void UpdateHand(float dt)
    {
        var cam = _world.Rig?.Camera;
        if (cam == null) return;
        var s = _session.Inventory.Gear(_selected);
        string item = s.IsEmpty ? null : s.Item;
        if (item != _handItem || _hand == null || !IsInstanceValid(_hand))
        {
            DropHand();
            _handItem = item;
            var def = ItemDatabase.Get(item);
            if (def != null && _world.Player.GetNodeOrNull<CharacterModel>("Model") is { } model && model.BuildHeldModel(def.ToolClass) is { } held)
            {
                _hand = new Node3D { Name = "FirstPersonHand" };
                held.RotationDegrees = new Vector3(-100f, 8f, 0f); // handle down to the hand, the striking end up and ahead
                _hand.AddChild(held);
                foreach (var m in held.FindChildren("*", "MeshInstance3D", true, false))
                    if (m is MeshInstance3D mi) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                cam.AddChild(_hand);
            }
        }
        if (_hand == null) return;
        bool working = _world.Player.IsWorking || _world.Player.IsAttacking;
        _swing = working ? _swing + dt : 0f;
        float phase = working ? _world.Player.WorkPhase : 0f;
        float chop = working ? Mathf.Sin(Mathf.Clamp(phase, 0f, 1f) * Mathf.Pi) : 0f;
        float bob = Mathf.Sin(_swing * 2f) * 0.01f;
        _hand.Position = new Vector3(0.34f, -0.36f + bob, -0.62f);
        _hand.RotationDegrees = new Vector3(-chop * 55f, 0f, -chop * 10f);
    }

    /// <summary>
    /// 0.40: the key is bound to a hero ability the hero has learned ("ability_1", "ability_2"): it belongs to the
    /// ability, not to a slot. The slots are chosen by what the hero does anyway, and by the mouse wheel.
    /// </summary>
    internal bool AbilityHasKey(Key key)
    {
        foreach (var a in SkillDatabase.Abilities)
        {
            string action = "ability_" + a.Key;
            if (!SkillRules.Unlocked(_session?.Progress?.Skills, a.Id) || !InputMap.HasAction(action)) continue;
            foreach (var e in InputMap.ActionGetEvents(action))
                if (e is InputEventKey k && (k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode) == key) return true;
        }
        return false;
    }

    void DropHand()
    {
        if (_hand != null && IsInstanceValid(_hand)) _hand.QueueFree();
        _hand = null;
        _handItem = null;
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || _world?.Player?.InputEnabled != true) return;
        if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k && !k.CtrlPressed && !k.AltPressed && !k.ShiftPressed)
        {
            var key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
            if (AbilityHasKey(key)) return; // 0.40: HeroBar uses the ability (before, the hotbar swallowed keys 1 and 2 in caves)
            if (key >= Key.Key1 && key <= Key.Key4 && DigitKeyHint.Mode == DigitKeyMode.Weapons) // 0.44: one rule for 1–9 (DigitKeyRules)
            {
                Select((int)(key - Key.Key1));
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (e is InputEventMouseButton { Pressed: true } mb && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            Select(_selected + (mb.ButtonIndex == MouseButton.WheelDown ? 1 : -1));
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Draw()
    {
        var inv = _session?.Inventory;
        if (inv == null) return;
        var font = UiTheme.Bold;
        const int keySize = 14, countSize = 17;
        for (int i = 0; i < GearRules.SlotCount; i++)
        {
            var origin = new Vector2(i * (Slot + Gap), NameHeight);
            var rect = new Rect2(origin, new Vector2(Slot, Slot));
            bool sel = i == _selected;
            var s = inv.Gear(i);
            DrawStyleBox(sel ? Chosen : s.IsEmpty ? SlotLook.Empty : SlotLook.Filled, rect);
            if (!s.IsEmpty && GameData.Icon(s.Item) is { } tex)
                DrawTextureRect(tex, new Rect2(origin + new Vector2(8f, 8f), new Vector2(Slot - 16f, Slot - 16f)), false);
            if (!s.IsEmpty)
            {
                DrawSetTransform(origin, 0f, Vector2.One);
                DurabilityBar.Draw(this, new Vector2(Slot, Slot), s.Item, s.Wear);
                DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
            if (!AbilityHasKey(Key.Key1 + i)) // 0.40: the key belongs to a learned ability
                Outlined(font, origin + new Vector2(6f, 17f), (i + 1).ToString(), HorizontalAlignment.Left, -1, keySize, UiTheme.TextDim);
            if (i == GearRules.Weapon && GearRules.IsRanged(ItemDatabase.Get(s.Item)))
                Outlined(font, origin + new Vector2(0f, Slot - 7f), inv.Count(GearRules.Arrows).ToString(), HorizontalAlignment.Right, Slot - 6f, countSize, inv.Count(GearRules.Arrows) == 0 ? UiTheme.Danger.Lightened(0.25f) : UiTheme.Text); // 0.40: red 0 = none left
        }
        Outlined(font, new Vector2(-NameRoom, NameHeight - 9f), SelectedName, HorizontalAlignment.Center, Size.X + 2f * NameRoom, countSize, UiTheme.Text);
    }

    const float NameRoom = 120f;

    /// <summary>0.49: name of the selected slot, as written above the slots ("Axt: leer" without a tool).</summary>
    public string SelectedName => _session?.Inventory?.Gear(_selected) is not { } s ? "" : s.IsEmpty ? $"{GearRules.SlotName(_selected)}: leer" : ItemDatabase.NameOf(s.Item);

    void Outlined(Font font, Vector2 at, string text, HorizontalAlignment align, float width, int size, Color color)
    {
        DrawStringOutline(font, at, text, align, width, size, 6, new Color(0f, 0f, 0f, 0.85f));
        DrawString(font, at, text, align, width, size, color);
    }

    public override void _ExitTree()
    {
        DropHand();
    }
}
