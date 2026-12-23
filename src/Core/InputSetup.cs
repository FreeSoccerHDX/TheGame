using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.Core;

/// <summary>One rebindable input action: name, German label, menu group and default bindings.</summary>
public sealed record InputActionInfo(string Name, string Label, string Group, string[] Defaults);

/// <summary>
/// Registers the input actions in code. Physical keys, so WASD works on QWERTZ and AZERTY alike.
/// Bindings are stored as short codes: "key:W" (physical keycode, Godot key name) or
/// "mouse:1" (mouse button index: 1 left, 2 right, 3 middle, 8/9 side buttons). Player changes
/// live in <see cref="GameSettings.KeyBindings"/>; <see cref="ApplyBindings"/> rebuilds each
/// action from its defaults plus those overrides. Esc (ui_cancel) and the digits are fixed (Game.FixedKeys) and not listed here.
/// </summary>
public static class InputSetup
{
    public const string GroupMove = "Bewegung", GroupActions = "Aktionen", GroupCamera = "Kamera", GroupMultiplayer = "Mehrspieler",
        GroupInterface = "Oberfläche", GroupTroops = "Truppen";

    /// <summary>All rebindable actions in menu order.</summary>
    public static readonly IReadOnlyList<InputActionInfo> Actions = new InputActionInfo[]
    {
        new("move_forward", "Vorwärts", GroupMove, new[] { "key:W", "key:Up" }),
        new("move_back", "Rückwärts", GroupMove, new[] { "key:S", "key:Down" }),
        new("move_left", "Links", GroupMove, new[] { "key:A", "key:Left" }),
        new("move_right", "Rechts", GroupMove, new[] { "key:D", "key:Right" }),
        new("move_sprint", "Rennen", GroupMove, new[] { "key:Shift" }),
        new("jump", "Springen", GroupMove, new[] { "key:Space" }),
        new("dodge", "Ausweichrolle", GroupMove, new[] { "key:Z" }), // 0.49 (physical Z = the Y key on QWERTZ)
        // The mouse scheme (ClickCommands): "select" selects and opens, "command" sends the selected units or the hero
        // (held: he follows the pointer). Build tools: place / cancel. In caves "select" strikes and uses.
        new("select", "Auswählen / öffnen (in Höhlen: zuschlagen, benutzen)", GroupActions, new[] { "mouse:1" }),
        new("command", "Befehl: laufen, abbauen, bauen, angreifen …", GroupActions, new[] { "mouse:2" }),
        new("toggle_inventory", "Inventar", GroupActions, new[] { "key:E" }),
        new("toggle_crafting", "Herstellen", GroupActions, new[] { "key:C" }),
        new("toggle_build", "Bauen", GroupActions, new[] { "key:B" }),
        new("toggle_demolish", "Abreißen und Markieren", GroupActions, new[] { "key:Delete" }), // 0.39: demolish tool on/off (MainDemolish.cs)
        new("build_rotate", "Gebäude drehen", GroupActions, new[] { "key:R" }),
        new("build_pick", "Pipette: Gebäude unter der Maus noch einmal bauen", GroupActions, new[] { "key:K" }), // 0.49 (MainDemolish49.cs)
        // 0.11: selects the next idle worker (also the HUD button "Untätige Arbeiter").
        new("select_idle_workers", "Untätige Arbeiter", GroupActions, new[] { "key:Period" }),
        // 0.36: cycles through all own villagers (also those inside buildings); the camera jumps to each (UnitControl.SelectNextVillager).
        new("select_next_villager", "Nächster Bewohner", GroupActions, new[] { "key:Comma" }),
        new("unit_stop", "Auswahl: Stopp", GroupActions, new[] { "key:O" }), // 0.49 (UnitControlOrders49.cs)
        // The hero attacks the nearest enemy (a right click on an enemy does that too).
        new("attack_nearest", "Nächsten Gegner angreifen", GroupActions, new[] { "key:F" }),
        new("village_alarm", "Dorfalarm / Entwarnung", GroupActions, new[] { "key:I" }), // 0.49 (also in the raid banner)
        // 0.49: beside dragging with the middle mouse button (laptops have none): the block above the arrows, or the number pad.
        new("cam_rot_left", "Kamera links drehen", GroupCamera, new[] { "key:Home", "key:Kp 4" }),
        new("cam_rot_right", "Kamera rechts drehen", GroupCamera, new[] { "key:PageUp", "key:Kp 6" }),
        new("cam_tilt_up", "Kamera steiler", GroupCamera, new[] { "key:PageDown", "key:Kp 8" }),
        new("cam_tilt_down", "Kamera flacher", GroupCamera, new[] { "key:End", "key:Kp 2" }),
        // 0.12: back to the hero after the camera showed an idle worker (any hero movement does that too).
        new("cam_to_hero", "Kamera zum Helden", GroupCamera, new[] { "key:H" }),
        // 0.13: free camera (WASD pans the camera, the hero stands still); again or H returns. Physical Y = the Z key on QWERTZ.
        new("cam_free", "Freie Kamera", GroupCamera, new[] { "key:Y" }),
        // Held: the player list with pings (only in multiplayer, see Hud).
        new("show_players", "Spielerliste (halten)", GroupMultiplayer, new[] { "key:Tab" }),
        // Debug window with world, performance and network values (Hud.Debug).
        new("toggle_debug", "Debug-Fenster", GroupInterface, new[] { "key:F2" }),
        // 0.42: the help wiki (WikiWindow; also the "?" in the top left corner).
        new("toggle_help", "Hilfe", GroupInterface, new[] { "key:F1" }),
        new("toggle_fullscreen", "Vollbild an / aus", GroupInterface, new[] { "key:F11" }), // 0.49 (WindowKeeper49.cs)
        // 0.13: the map window with layers (MapWindow).
        new("toggle_map", "Karte", GroupInterface, new[] { "key:M" }),
        // 0.33: corner minimap on/off (Minimap.cs) and the list of visible waypoints (WaypointListWindow.cs).
        new("toggle_minimap", "Minikarte ein/aus", GroupInterface, new[] { "key:N" }),
        new("toggle_waypoint_list", "Wegpunkte-Liste", GroupInterface, new[] { "key:L" }),
        // 0.44 game speed (GameSpeedBar44.cs): alone only; pause, slower, faster (1×–3×).
        new("speed_pause", "Spiel anhalten / weiter", GroupInterface, new[] { "key:F5", "key:Pause" }),
        new("speed_down", "Spieltempo langsamer", GroupInterface, new[] { "key:F6" }),
        new("speed_up", "Spieltempo schneller", GroupInterface, new[] { "key:F7" }),
        // 0.16: the character window with attributes and rune slots (CharacterWindow).
        // 0.36: unbound by default – the hero is the right half of the inventory window (E, HeroInventoryDock); can still be bound.
        new("toggle_character", "Held (Inventar mit Heldenteil)", GroupInterface, Array.Empty<string>()),
        // 0.16: the hero's active abilities (unlocked in the skill trees; HeroBar).
        // 0.49: own keys; the digits belong to troop groups, cave weapons and the build menu.
        new("ability_1", "Fähigkeit 1 (Kampfschrei)", GroupActions, new[] { "key:F3" }),
        new("ability_2", "Fähigkeit 2 (Wirbelschlag)", GroupActions, new[] { "key:F4" }),
        // 0.19: chat and admin commands (ChatBox): Enter opens the input line.
        new("chat", "Chat / Befehle", GroupMultiplayer, new[] { "key:Enter" }),
        // 0.19: player factions and diplomacy (DiplomacyWindow).
        new("toggle_diplomacy", "Clans und Diplomatie", GroupMultiplayer, new[] { "key:P" }),
        // 0.42 signals to the own clan (PingOverlay.cs). Players asked for G, but G is "troop_hold" (Stellung halten): Q instead.
        new("ping", "Signal (tippen: an der Maus, halten: Auswahlrad)", GroupMultiplayer, new[] { "key:Q" }),
        // 0.30 military: commands for selected soldiers (UnitControlTroops.cs); Strg+1–9 / 1–9 groups are fixed.
        new("troop_patrol", "Truppen: Patrouille (Linksklick: Wegpunkte, Rechtsklick oder Eingabe: fertig)", GroupTroops, new[] { "key:T" }),
        new("troop_hold", "Truppen: Stellung halten an / aus", GroupTroops, new[] { "key:G" }),
        new("troop_stance", "Truppen: Haltung wechseln", GroupTroops, new[] { "key:V" }),
        // 0.45 orders of the hero to the soldiers near him (HeroBar.cs; data/skills.json "leader").
        new("hero_rally", "Held: Sammeln! (Soldaten folgen)", GroupTroops, new[] { "key:X" }),
        new("hero_charge", "Held: Angriff!", GroupTroops, new[] { "key:U" }),
        new("hero_hold", "Held: Halten!", GroupTroops, new[] { "key:J" }),
        // 0.31 "cave_view" (X) is gone since 0.34: caves are always in first person (CaveFirstPerson.cs).
    };

    /// <summary>Bindings per action shown in the options (primary and one alternative).</summary>
    public const int SlotsPerAction = 2;

    static readonly Dictionary<string, InputActionInfo> ByName = Actions.ToDictionary(a => a.Name);

    /// <summary>Creates all actions with their default bindings (safe to call again: resets them).</summary>
    public static void Register()
    {
        foreach (var a in Actions) SetEvents(a.Name, a.Defaults);
        Game.KeyText.Describer = action => DescribeAction(action, 0, shortForm: true); // 0.43: key placeholders in texts
    }

    public static InputActionInfo Find(string action) => action != null && ByName.TryGetValue(action, out var a) ? a : null;

    public static bool IsRebindable(string action) => Find(action) != null;

    /// <summary>German label of an action ("Vorwärts"), or the action name if unknown.</summary>
    public static string LabelOf(string action) => Find(action)?.Label ?? action;

    public static IReadOnlyList<string> DefaultBindings(string action) => Find(action)?.Defaults ?? Array.Empty<string>();

    /// <summary>
    /// Rebuilds every action: the override list if present (an empty list = unbound), else the
    /// defaults. Actions whose bindings did not change are left alone; changed ones are also
    /// released, so a key held during the change cannot get stuck.
    /// </summary>
    public static void ApplyBindings(IReadOnlyDictionary<string, List<string>> overrides)
    {
        foreach (var a in Actions)
        {
            IEnumerable<string> codes = overrides != null && overrides.TryGetValue(a.Name, out var list) && list != null ? list : a.Defaults;
            var wanted = codes.Where(IsValidCode).Distinct().Take(SlotsPerAction).ToList();
            if (InputMap.HasAction(a.Name) && CurrentBindings(a.Name).SequenceEqual(wanted)
                && InputMap.ActionGetEvents(a.Name).All(e => e.Device == AllDevices)) continue;
            SetEvents(a.Name, wanted);
            if (Input.IsActionPressed(a.Name)) Input.ActionRelease(a.Name);
        }
    }

    static void SetEvents(string action, IEnumerable<string> codes)
    {
        if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        else InputMap.ActionEraseEvents(action);
        foreach (var code in codes)
        {
            var e = EventFromCode(code);
            if (e != null) InputMap.ActionAddEvent(action, e);
        }
    }

    /// <summary>Binding codes currently in the InputMap for an action (empty if unknown).</summary>
    public static List<string> CurrentBindings(string action)
    {
        var list = new List<string>();
        if (!InputMap.HasAction(action)) return list;
        foreach (var e in InputMap.ActionGetEvents(action))
        {
            string code = CodeOf(e);
            if (code != null && !list.Contains(code)) list.Add(code);
        }
        return list;
    }

    // ---------------------------------------------------------------- binding codes

    /// <summary>
    /// Code of a key or mouse button event: "key:W" (physical key; falls back to the logical
    /// key if the event has none) or "mouse:2". Null for anything else (motion, wheel, joypad).
    /// </summary>
    public static string CodeOf(InputEvent e)
    {
        switch (e)
        {
            case InputEventKey k:
            {
                Key key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
                if (key == Key.None || key == Key.Unknown) return null;
                string name = OS.GetKeycodeString(key);
                return string.IsNullOrEmpty(name) ? null : "key:" + name;
            }
            case InputEventMouseButton mb when !IsWheel(mb.ButtonIndex) && mb.ButtonIndex != MouseButton.None:
                return "mouse:" + (int)mb.ButtonIndex;
            default:
                return null;
        }
    }

    /// <summary>InputMap device id that matches events from every device.</summary>
    public const int AllDevices = -1;

    /// <summary>
    /// Event for a binding code (physical key or mouse button), or null if the code is invalid.
    /// Device = -1 (all devices), so the action matches events from any keyboard or mouse.
    /// </summary>
    public static InputEvent EventFromCode(string code)
    {
        if (TryParseKey(code, out var key)) return new InputEventKey { PhysicalKeycode = key, Device = AllDevices };
        if (TryParseMouse(code, out var button)) return new InputEventMouseButton { ButtonIndex = button, Device = AllDevices };
        return null;
    }

    public static bool IsValidCode(string code) => TryParseKey(code, out _) || TryParseMouse(code, out _);

    /// <summary>0.49: valid and no fixed key (the digits, Game.FixedKeys).</summary>
    public static bool IsFreeCode(string code) => IsValidCode(code) && Game.FixedKeys.UseOf(code) == null;

    static bool TryParseKey(string code, out Key key)
    {
        key = Key.None;
        if (code == null || !code.StartsWith("key:", StringComparison.Ordinal) || code.Length <= 4) return false;
        string name = code[4..];
        key = OS.FindKeycodeFromString(name);
        if (key == Key.None && !Enum.TryParse(name, true, out key)) key = Key.None;
        // Esc stays reserved for menus and cancelling.
        return key != Key.None && key != Key.Unknown && key != Key.Escape;
    }

    static bool TryParseMouse(string code, out MouseButton button)
    {
        button = MouseButton.None;
        if (code == null || !code.StartsWith("mouse:", StringComparison.Ordinal)) return false;
        if (!int.TryParse(code.AsSpan(6), out int index) || index < 1 || index > 9) return false;
        button = (MouseButton)index;
        return !IsWheel(button);
    }

    static bool IsWheel(MouseButton b) => b is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;

    // ---------------------------------------------------------------- display names

    /// <summary>
    /// German display name of a binding code: the key label of the current keyboard layout
    /// ("W", "Umschalt", "Leertaste", "Pfeil hoch") or the mouse button ("Linke Maustaste"; short
    /// form "Linksklick" for the hint bar). Empty for null or invalid codes.
    /// </summary>
    public static string Describe(string code, bool shortForm = false)
    {
        if (TryParseMouse(code, out var button))
        {
            return button switch
            {
                MouseButton.Left => shortForm ? "Linksklick" : "Linke Maustaste",
                MouseButton.Right => shortForm ? "Rechtsklick" : "Rechte Maustaste",
                MouseButton.Middle => shortForm ? "Mittelklick" : "Mittlere Maustaste",
                MouseButton.Xbutton1 => "Maustaste 4",
                MouseButton.Xbutton2 => "Maustaste 5",
                _ => $"Maustaste {(int)button}",
            };
        }
        if (!TryParseKey(code, out var key)) return "";
        if (KeyNames.TryGetValue(key, out var german)) return german;
        // Letters, digits and punctuation: show the label of the player's keyboard layout.
        Key label = key;
        if (HasKeyboardLayout)
        {
            try
            {
                Key l = DisplayServer.KeyboardGetLabelFromPhysical(key);
                if (l != Key.None && l != Key.Unknown) label = l;
            }
            catch (Exception)
            {
                // A display server without layout support: keep the physical name.
            }
        }
        if (Symbols.TryGetValue(label, out var symbol)) return symbol; // 0.43: "." instead of "Period"
        string text = OS.GetKeycodeString(label);
        if (string.IsNullOrEmpty(text)) text = OS.GetKeycodeString(key);
        return text.Length == 1 ? text.ToUpperInvariant() : text;
    }

    /// <summary>
    /// False on the headless display server (dedicated server, automated clients): it has no
    /// keyboard layout and logs an error for every layout query.
    /// </summary>
    static bool HasKeyboardLayout => DisplayServer.GetName() != "headless";

    /// <summary>
    /// Binding code for a key or mouse button typed by the player: a key name ("V", "Shift",
    /// "Space"), a German name from the options ("Leertaste", "Pfeil hoch", "Linksklick",
    /// "Rechte Maustaste") or the label of the player's keyboard layout. Null if it names no key.
    /// </summary>
    public static string CodeFromName(string name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        for (int i = 1; i <= 9; i++)
        {
            string code = "mouse:" + i;
            if (!IsValidCode(code)) continue;
            if (Same(Describe(code), name) || Same(Describe(code, shortForm: true), name)) return code;
        }
        foreach (var (key, german) in KeyNames)
            if (Same(german, name)) return "key:" + OS.GetKeycodeString(key);
        foreach (var (key, sign) in Symbols) // 0.43: "." – the physical key that shows this sign on the player's layout
        {
            if (sign != name) continue;
            foreach (var candidate in Symbols.Keys.Prepend(key))
            {
                string code = "key:" + OS.GetKeycodeString(candidate);
                if (IsValidCode(code) && Describe(code) == name) return code;
            }
        }
        Key k =OS.FindKeycodeFromString(name.Length == 1 ? name.ToUpperInvariant() : name);
        if (k != Key.None && k != Key.Unknown && k != Key.Escape)
        {
            // Letters and digits: the typed label of the player's layout (Z on QWERTZ is physical Y).
            try
            {
                Key physical = HasKeyboardLayout ? DisplayServer.KeyboardGetKeycodeFromPhysical(k) : k;
                foreach (Key candidate in new[] { k, physical })
                {
                    string code = "key:" + OS.GetKeycodeString(candidate);
                    if (IsValidCode(code) && Same(Describe(code), name)) return code;
                }
            }
            catch (Exception)
            {
                // No layout information (headless): use the key name as it is.
            }
            return "key:" + OS.GetKeycodeString(k);
        }
        return null;
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Display name of an action's binding in a slot (0 = primary), or "" if unbound.</summary>
    public static string DescribeAction(string action, int slot = 0, bool shortForm = false)
    {
        var codes = CurrentBindings(action);
        return slot < codes.Count ? Describe(codes[slot], shortForm) : "";
    }

    /// <summary>0.43: punctuation keys (labels of the player's layout) shown as their sign, not as Godot's name.</summary>
    static readonly Dictionary<Key, string> Symbols = new()
    {
        [Key.Period] = ".", [Key.Comma] = ",", [Key.Minus] = "-", [Key.Plus] = "+", [Key.Equal] = "=", [Key.Semicolon] = ";",
        [Key.Colon] = ":", [Key.Apostrophe] = "'", [Key.Slash] = "/", [Key.Backslash] = "\\", [Key.Bracketleft] = "[",
        [Key.Bracketright] = "]", [Key.Quoteleft] = "`", [Key.Numbersign] = "#", [Key.Less] = "<", [Key.Greater] = ">",
    };

    static readonly Dictionary<Key, string> KeyNames = new()
    {
        [Key.Shift] = "Umschalt", // 0.43: German key names in all game texts ("Umschalt", "Strg")
        [Key.Ctrl] = "Strg",
        [Key.Alt] = "Alt",
        [Key.Meta] = "Win",
        [Key.Space] = "Leertaste",
        [Key.Enter] = "Eingabe",
        [Key.KpEnter] = "Num Eingabe",
        [Key.Tab] = "Tab",
        [Key.Backspace] = "Rücktaste",
        [Key.Delete] = "Entf",
        [Key.Insert] = "Einfg",
        [Key.Home] = "Pos1",
        [Key.End] = "Ende",
        [Key.Pageup] = "Bild auf",
        [Key.Pagedown] = "Bild ab",
        [Key.Up] = "Pfeil hoch",
        [Key.Down] = "Pfeil runter",
        [Key.Left] = "Pfeil links",
        [Key.Right] = "Pfeil rechts",
        [Key.Capslock] = "Feststelltaste",
        [Key.Numlock] = "Num",
        [Key.Scrolllock] = "Rollen",
        [Key.Print] = "Druck",
        [Key.Pause] = "Pause",
        [Key.Menu] = "Menü",
        [Key.Kp0] = "Num 0",
        [Key.Kp1] = "Num 1",
        [Key.Kp2] = "Num 2",
        [Key.Kp3] = "Num 3",
        [Key.Kp4] = "Num 4",
        [Key.Kp5] = "Num 5",
        [Key.Kp6] = "Num 6",
        [Key.Kp7] = "Num 7",
        [Key.Kp8] = "Num 8",
        [Key.Kp9] = "Num 9",
        [Key.KpAdd] = "Num +",
        [Key.KpSubtract] = "Num -",
        [Key.KpMultiply] = "Num *",
        [Key.KpDivide] = "Num /",
        [Key.KpPeriod] = "Num ,",
    };
}
