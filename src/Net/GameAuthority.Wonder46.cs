using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 (package G) the wonder (rules: src/Game/Wonder46.cs): notices about its sections, the record of the village when it is
// finished, its bonus, the section it loses when enemies beat it down, and the few counters of the clan the record needs.
// No messages of its own: sections and the record travel with the building, the texts are ordinary notices.
public sealed partial class GameAuthority
{
    /// <summary>A section got finished: building, its number, the wonder was finished for the first time (tests, logs).</summary>
    public event Action<Building, int, bool> WonderSectionDone;
    /// <summary>Enemies beat a wonder down: building, the lost section (0 = none) (tests, logs).</summary>
    public event Action<Building, int> WonderFell;

    readonly List<(int Team, BuildingDef Def)> _wonders = new();
    double _wonderTimer;

    /// <summary>Bonus of a finished wonder (GameAuthority.Modifier).</summary>
    double WonderModifier(int team, string key)
    {
        if (_wonders.Count == 0) return 0;
        double sum = 0;
        foreach (var (t, def) in _wonders)
            if (t == team) sum += WonderRules.Bonus(def, key);
        return sum;
    }

    void TickWonders(double dt)
    {
        _wonderTimer -= dt;
        if (_wonderTimer > 0) return;
        _wonderTimer = 1;
        ListWonders();
        PlanWonderRaids(); // 0.49 (GameAuthority.Wonder49.cs)
    }

    void ListWonders()
    {
        _wonders.Clear();
        if (Buildings == null) return;
        foreach (var b in Buildings.All)
            if (WonderRules.Is(b.Def) && WonderRules.Works(b)) _wonders.Add((VillageRules.TeamOf(b), BuildingDatabase.Get(b.Def)));
    }

    /// <summary>The own clan hears <paramref name="own"/>, everybody else <paramref name="others"/> (null = nothing).</summary>
    void WonderNotice(int team, string own, string others)
    {
        foreach (int id in _players.Keys)
            if ((TeamOf(id) == team ? own : others) is { } text) Sink?.Send(id, new NoticeEvent(text, false));
    }

    string ClanNameOf(int team) => Teams?.NameOf(team) is { Length: > 0 } n ? n : $"Clan {team}";

    /// <summary>The first section was placed.</summary>
    void WonderPlaced(Building b, BuildingDef def)
    {
        if (!WonderRules.Is(def)) return;
        int team = VillageRules.TeamOf(b);
        var tally = Village?.TallyOf(team);
        WonderNotice(team, WonderRules.TextBegun(def), tally?.WonderTold == true ? null : WonderRules.TextBegunOther(ClanNameOf(team), def));
        if (tally != null) tally.WonderTold = true;
    }

    /// <summary>A section is finished (already counted in the building's state, not sent yet).</summary>
    void WonderRaised(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (!WonderRules.Is(def)) return;
        int team = VillageRules.TeamOf(b), done = WonderRules.Done(b);
        bool complete = WonderRules.Complete(b), first = complete && b.Wonder?.Record == null;
        if (first)
        {
            var t = Village?.TallyOf(team) ?? new ClanTally();
            (b.Wonder ??= new WonderState()).Record = new WonderRecord
            {
                Day = Clock?.Day ?? 1, Population = Village?.Population(team).Workers ?? 0, Buildings = t.Buildings, Raids = t.Raids, Goods = t.Goods,
            };
        }
        ListWonders();
        WonderNotice(team, complete ? WonderRules.TextComplete(def) : WonderRules.TextDone(def, done), first ? WonderRules.TextCompleteOther(ClanNameOf(team), def) : null);
        WonderSectionDone?.Invoke(b, done, first);
    }

    /// <summary>HurtBuilding: at the lowest health the wonder loses a section instead of falling.</summary>
    void WonderBeaten(Building b, BuildingDef def)
    {
        if (b.Construction != null || b.Wonder?.Fallen == true) return;
        int team = VillageRules.TeamOf(b);
        bool running = b.Upgrade != null;
        int lost = WonderRules.Lose(b);
        if (running)
        {
            // What is still reserved in the stockpile stays there; what lay at the site is gone with the section.
            if (Village != null && b.UpgradeWait != null)
            {
                foreach (var (item, n) in b.UpgradeWait) if (n > 0) Village.Add(team, item, n);
                SyncVillage(team, b.UpgradeWait.Keys.ToArray());
            }
            EndUpgrade(b);
        }
        ListWonders();
        BroadcastBuilding(b, 0);
        ClanNotice(team, lost > 0 ? string.Format(WonderRules.TextLost, def.Name, WonderRules.SectionText(def, lost)) : string.Format(WonderRules.TextBeaten, def.Name), topic: WarningRules.KindDestroyed, x: b.X, z: b.Z);
        WonderFell?.Invoke(b, lost);
    }

    // ---------------------------------------------------------------- counters of the clan

    void TallyBuilt(Building b)
    {
        if (Village != null && WonderRules.Counts(BuildingDatabase.Get(b?.Def))) Village.TallyOf(VillageRules.TeamOf(b)).Buildings++;
    }

    void TallyRaid(int team)
    {
        if (Village != null) Village.TallyOf(team).Raids++;
    }
}
