using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.44 (agent D): the build menu's tabs for the number keys (DigitKeys44: with the menu open, 1–9 pick the tabs shown).
public partial class BuildMenu : IDigitCategoryMenu
{
    public IReadOnlyList<string> DigitCategories => _tabList.Where(t => t.Button.Visible).Select(t => t.Category).ToList();

    public bool SelectDigitCategory(int digit)
    {
        var tabs = DigitCategories;
        int i = DigitKeyRules.CategoryIndex(digit, tabs.Count);
        if (i < 0) return false;
        ShowCategory(tabs[i]);
        return true;
    }
}
