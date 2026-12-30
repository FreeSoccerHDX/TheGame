using System;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.44 (agent D): warning column history and the number key rule.</summary>
public static class Warn44Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("warn44: newest first, same warning merges within its time, else a new line", Merge);
        add("warn44: history keeps at most 30 lines, read state, worker reasons map to warnings", LimitAndRead);
        add("digits44: cave or first person weapons, build menu tabs, else troop groups; tab index and line", Digits);
    }

    static void Merge()
    {
        var log = new WarningLog();
        Assert.True(log.Add("x", "", 0) == null && log.Entries.Count == 0, "empty text ignored");
        var a = log.Add(WarningRules.KindAttack, "Lager wird angegriffen", 10, 5, 6);
        var b = log.Add(WarningRules.KindRaid, "Überfall", 12);
        Assert.Equal(b.Id, log.Entries[0].Id, "newest on top");
        Assert.True(!b.HasPlace && a.HasPlace, "place only when given");
        var again = log.Add(WarningRules.KindAttack, "Lager wird angegriffen", 10 + WarningLog.MergeSeconds, 7, 8);
        Assert.Equal(a.Id, again.Id, "same warning within the merge time keeps its line");
        Assert.Equal(2, log.Entries.Count, "no new line");
        Assert.Equal(a.Id, log.Entries[0].Id, "merged line moves to the top");
        Assert.Equal(2, again.Count, "counted");
        Assert.Equal("Lager wird angegriffen (2×)", again.Label, "label with count");
        Assert.Near(7, again.X, 1e-9, "place updated");
        var late = log.Add(WarningRules.KindAttack, "Lager wird angegriffen", 10 + 3 * WarningLog.MergeSeconds);
        Assert.True(late.Id != a.Id && log.Entries.Count == 3, "after the merge time a new line");
        var other = log.Add(WarningRules.KindDestroyed, "Lager wird angegriffen", 100);
        Assert.True(other.Id != late.Id, "another kind does not merge");
        var w = log.Add(WarningRules.KindStoreFull, WarningRules.TextStoreFull, 200, merge: WarningRules.WorkerMergeSeconds);
        Assert.Equal(w.Id, log.Add(WarningRules.KindStoreFull, WarningRules.TextStoreFull, 200 + WarningRules.WorkerMergeSeconds - 1, merge: WarningRules.WorkerMergeSeconds).Id, "worker merge time");
    }

    static void LimitAndRead()
    {
        var log = new WarningLog();
        for (int i = 0; i < 45; i++) log.Add("k", $"Warnung {i}", i * 100);
        Assert.Equal(WarningLog.MaxEntries, log.Entries.Count, "capped at 30");
        Assert.Equal("Warnung 44", log.Entries[0].Text, "newest kept");
        Assert.Equal("Warnung 15", log.Entries[^1].Text, "oldest dropped");
        Assert.Equal(30, log.Unread, "all unread");
        int v = log.Version;
        log.MarkRead(log.Entries[0].Id);
        Assert.True(log.Unread == 29 && log.Version > v, "one read");
        log.MarkAllRead();
        Assert.Equal(0, log.Unread, "all read");
        log.Add("k", "Warnung 44", 44 * 100 + 1);
        Assert.True(!log.Entries[0].Read && log.Unread == 1, "a repeat is unread again");
        log.Clear();
        Assert.Equal(0, log.Entries.Count, "cleared");

        Assert.Equal(WarningRules.KindNoWay, WarningRules.ForWaitReason(WaitReasons.NoWay)?.Kind, "no way");
        Assert.Equal(WarningRules.KindNoWay, WarningRules.ForWaitReason(WaitReasons.NoWayToTree)?.Kind, "no way to trees");
        Assert.Equal(WarningRules.KindStoreFull, WarningRules.ForWaitReason(WaitReasons.StoreFull)?.Kind, "store full");
        Assert.Equal(WarningRules.KindHunger, WarningRules.ForWaitReason(WaitReasons.Starving)?.Kind, "hunger");
        Assert.True(WarningRules.ForWaitReason(WaitReasons.Sleeping) == null && WarningRules.ForWaitReason(null) == null, "ordinary waits are no warning");
        Assert.True(WarningRules.IsDanger(WarningRules.KindRaid) && !WarningRules.IsDanger(WarningRules.KindStoreFull), "danger kinds");
        Assert.True(WarningRules.LevelOf(WarningRules.KindRaid) == WarningLevel.Attack && WarningRules.LevelOf(WarningRules.KindAttack) == WarningLevel.Attack
            && WarningRules.LevelOf(WarningRules.KindFallen) == WarningLevel.Loss && WarningRules.LevelOf(WarningRules.KindTownCentre) == WarningLevel.Loss
            && WarningRules.LevelOf(WarningRules.KindPower) == WarningLevel.Hint && WarningRules.LevelOf("other") == WarningLevel.Hint, "levels: attack, loss, hint");
        Assert.True(WarningRules.TextRaid("Osten", "kleine Bande").StartsWith("Überfall aus Osten"), "raid text");
    }

    static void Digits()
    {
        Assert.Equal(DigitKeyMode.Weapons, DigitKeyRules.Decide(true, false, false), "cave");
        Assert.Equal(DigitKeyMode.Weapons, DigitKeyRules.Decide(false, true, false), "first person");
        Assert.Equal(DigitKeyMode.Weapons, DigitKeyRules.Decide(true, true, true), "cave wins over the build menu");
        Assert.Equal(DigitKeyMode.BuildCategories, DigitKeyRules.Decide(false, false, true), "build menu");
        Assert.Equal(DigitKeyMode.TroopGroups, DigitKeyRules.Decide(false, false, false), "otherwise troops");
        Assert.Equal(0, DigitKeyRules.CategoryIndex(1, 5), "key 1 first tab");
        Assert.Equal(4, DigitKeyRules.CategoryIndex(5, 5), "key 5 fifth tab");
        Assert.Equal(-1, DigitKeyRules.CategoryIndex(6, 5), "no sixth tab");
        Assert.Equal(-1, DigitKeyRules.CategoryIndex(0, 5), "no key 0");
        Assert.Equal(8, DigitKeyRules.CategoryIndex(9, 12), "key 9 at most");
        Assert.Equal(-1, DigitKeyRules.CategoryIndex(10, 12), "no key 10");
        Assert.True(DigitKeyRules.Label(DigitKeyMode.Weapons, 4).StartsWith("1–4"), "weapon line");
        Assert.True(DigitKeyRules.Label(DigitKeyMode.BuildCategories, 6).Contains("Baumenü"), "build line");
        Assert.True(DigitKeyRules.Label(DigitKeyMode.TroopGroups, 9).StartsWith("1–9: Truppengruppe"), "troop line");
        // 0.49: digits a learned ability uses are left out of the weapon line.
        Assert.Equal("1, 3–4, 7", DigitKeyRules.Ranges(new[] { 4, 7, 3, 1 }), "ranges");
    }
}
