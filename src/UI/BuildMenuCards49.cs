using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.49: making the cards of all buildings took 0.5–1.2 s in one frame of every loading. They depend only on the building
// data: they are made once, a few per frame while the main menu is shown, and stay for the next worlds as long as the data
// (mods) stay the same. What a world changes (costs, age, stock) is brought up to date by RefreshCosts as before.
public partial class BuildMenu
{
    List<BuildingDef> _cardDefs;

    /// <summary>How often the cards were made anew (tests: not for every world).</summary>
    public int CardBuilds { get; private set; }

    bool CardsCurrent()
    {
        if (_cardDefs == null) return false;
        int i = 0;
        foreach (var def in BuildMenuOrder.Sort(BuildingDatabase.All))
            if (i >= _cardDefs.Count || !ReferenceEquals(_cardDefs[i++], def)) return false;
        return i == _cardDefs.Count;
    }

    void StartCards()
    {
        ClearGroupParts(); // 0.44
        foreach (var c in _cardList) c.QueueFree();
        _cardList.Clear();
        _cardDefs = BuildMenuOrder.Sort(BuildingDatabase.All).ToList(); // 0.40: explicit order per tab
        CardBuilds++;
    }

    void AddCard(BuildingDef def)
    {
        var card = new BuildCard(def);
        card.Pressed += () =>
        {
            if (Current == Mode.Place && _selected == card.Def) SetMode(Mode.None);
            else Select(card.Def.Id);
        };
        _cards.AddChild(card);
        _cardList.Add(card);
        AddGroupParts(card); // 0.44: arrow and drop-down copy of a group's variant
    }

    void BuildCards()
    {
        if (CardsCurrent()) CloseGroup();
        else StartCards();
        while (_cardList.Count < _cardDefs.Count) AddCard(_cardDefs[_cardList.Count]);
        BuildTabs();
        RefreshCosts();
    }

    /// <summary>Makes cards ahead for at most about <paramref name="ms"/> milliseconds (no world is open). True = all are there.</summary>
    public bool PrepareCards(double ms)
    {
        if (_session != null) return true;
        if (_cardDefs == null) StartCards();
        long t0 = Stopwatch.GetTimestamp();
        while (_cardList.Count < _cardDefs.Count && Stopwatch.GetElapsedTime(t0).TotalMilliseconds < ms) AddCard(_cardDefs[_cardList.Count]);
        return _cardList.Count == _cardDefs.Count;
    }
}
