using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.44 (agent D): the build menu's tabs for the number keys (DigitKeys44: with the menu open, 1–9 pick the tabs shown).
// 0.49: a second digit picks a card of the tab (SelectDigitCategory in BuildMenuCompact49.cs).
public partial class BuildMenu : IDigitCategoryMenu
{
    public IReadOnlyList<string> DigitCategories => _tabList.Where(t => t.Button.Visible).Select(t => t.Category).ToList();
}
