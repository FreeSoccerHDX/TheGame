using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>0.44: what the number keys 1–9 do right now (one rule for the whole game; DigitKeys44 asks it).</summary>
public enum DigitKeyMode { TroopGroups, Weapons, BuildCategories }

/// <summary>
/// 0.44: the number key rule. In a cave or in first person they pick the weapon and tool slots; with the build menu open
/// they pick its tabs; otherwise they select (Strg: store) troop groups. Learned hero abilities keep their own keys.
/// </summary>
public static class DigitKeyRules
{
    public const int MaxDigit = 9;

    public static DigitKeyMode Decide(bool underground, bool firstPerson, bool buildMenuOpen) =>
        underground || firstPerson ? DigitKeyMode.Weapons
        : buildMenuOpen ? DigitKeyMode.BuildCategories
        : DigitKeyMode.TroopGroups;

    /// <summary>Index of the tab for key <paramref name="digit"/> (1 = first) among <paramref name="count"/> tabs; -1 = none.</summary>
    public static int CategoryIndex(int digit, int count) => digit >= 1 && digit <= Math.Min(MaxDigit, count) ? digit - 1 : -1;

    /// <summary>The small line beside the hotbar: what 1–9 do now.</summary>
    public static string Label(DigitKeyMode mode, int slots, IReadOnlyCollection<int> groups = null, int cards = 0) => mode switch
    {
        DigitKeyMode.Weapons => $"1–{Math.Clamp(slots, 1, MaxDigit)}: Waffe und Werkzeug",
        DigitKeyMode.BuildCategories => cards > 0 ? $"1–{Math.Clamp(cards, 1, MaxDigit)}: Gebäude wählen · 0: anderer Reiter" : $"1–{Math.Clamp(slots, 1, MaxDigit)}: Baumenü-Reiter", // 0.49
        _ => "1–9: Truppengruppen · Strg+Ziffer speichert" + (groups is { Count: > 0 } ? " · belegt: " + string.Join(" ", groups.OrderBy(g => g)) : ""),
    };
}

/// <summary>0.44: the build menu's tabs for the number keys (BuildMenuDigits44.cs; a rebuilt menu only has to keep these).</summary>
public interface IDigitCategoryMenu
{
    /// <summary>0.49: a tab was chosen, the digits pick its cards now.</summary>
    bool PickingCards { get; }
    /// <summary>The cards the digits reach then.</summary>
    IReadOnlyList<string> DigitCards { get; }
    /// <summary>The tabs shown right now, in screen order.</summary>
    IReadOnlyList<string> DigitCategories { get; }
    /// <summary>Shows the tab for key 1–9; false = no tab there.</summary>
    bool SelectDigitCategory(int digit);
}
