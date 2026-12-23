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

    /// <summary>
    /// The small line beside the hotbar: what the number keys do now. 0.49: <paramref name="taken"/> = digits a learned
    /// ability uses; only the others are named ("" = none is left); <paramref name="cards"/> = cards the digits pick in the build menu (0 = its tabs).
    /// </summary>
    public static string Label(DigitKeyMode mode, int slots, Func<int, bool> taken = null, int cards = 0)
    {
        string keys = Ranges(Enumerable.Range(1, Math.Clamp(slots, 1, MaxDigit)).Where(d => mode != DigitKeyMode.Weapons || taken?.Invoke(d) != true));
        if (keys.Length == 0) return "";
        return mode switch
        {
            DigitKeyMode.Weapons => $"{keys}: Waffe und Werkzeug",
            DigitKeyMode.BuildCategories => cards > 0 ? $"{Ranges(Enumerable.Range(1, Math.Clamp(cards, 1, MaxDigit)))}: Gebäude wählen · 0: anderer Reiter" : $"{keys}: Baumenü-Reiter",
            _ => $"{keys}: Truppengruppe wählen · Strg+Ziffer: Auswahl als Gruppe speichern",
        };
    }

    /// <summary>Digits as short text: "1–4", "3–4", "1, 3–4".</summary>
    public static string Ranges(IEnumerable<int> digits)
    {
        var list = digits.Distinct().OrderBy(d => d).ToList();
        var parts = new List<string>();
        for (int i = 0; i < list.Count;)
        {
            int j = i;
            while (j + 1 < list.Count && list[j + 1] == list[j] + 1) j++;
            parts.Add(i == j ? $"{list[i]}" : $"{list[i]}–{list[j]}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }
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
