using System;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.38 (agent E): the notice after converting an older world (WorldUpgradeNotice): one combined text for several
/// conversions, a short summary first (one line per conversion and the backups), then the details as lists.
/// </summary>
public static class Dialogs38Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("dialogs38: world upgrade notice – one text for terrain and sizes, summary with both backups first, details as lists per conversion", Notice);
    }

    static void Notice()
    {
        var t = TerrainMigrationRules.Section(new TerrainMigrationReport(37, 4, 900, 12, 5, 23, 7, 40), "a_vor-gelaende-035.zip");
        var s = BuildingSizeRules.Section(new BuildingSizeReport(48, 9, 2, 14, 3, 31, 48), "b_vor-groesse-037.zip");
        string both = WorldUpgradeNotice.PlainText(new[] { t, s });
        string summary = WorldUpgradeNotice.Summary(new[] { t, s });
        Assert.True(summary.Contains("2 Schritten") && summary.Contains(TerrainMigrationRules.NoticeTitle) && summary.Contains(BuildingSizeRules.NoticeTitle), "summary names both conversions");
        Assert.True(summary.Contains("a_vor-gelaende-035.zip") && summary.Contains("b_vor-groesse-037.zip"), "summary names both backups");
        Assert.True(summary.Split('\n').Length <= 5, $"summary is short ({summary.Split('\n').Length} lines)");
        Assert.True(both.StartsWith(summary, StringComparison.Ordinal), "summary first");
        int terrainAt = both.IndexOf("\n\n" + TerrainMigrationRules.NoticeTitle, StringComparison.Ordinal);
        int sizesAt = both.IndexOf("\n\n" + BuildingSizeRules.NoticeTitle, StringComparison.Ordinal);
        Assert.True(terrainAt > 0 && sizesAt > terrainAt, "details per conversion in order");
        Assert.True(both.Contains("• Unter 37 Gebäuden") && both.Contains("• 4 Rampen wurden entfernt") && both.Contains("• 48 Gebäude sind in dieser Welt mitgewachsen") && both.Contains("• 9 Gebäude hatten"), $"details as bullet lists: {both}");
        var blocks = WorldUpgradeNotice.DetailBlocks(new[] { t, s });
        Assert.Equal(2, blocks.Count, "one detail block per conversion");
        Assert.True(blocks.All(b => b.Lines.All(x => x.StartsWith("• "))), "detail lines are bullets");
        // One conversion alone; a failed backup is said.
        string single = WorldUpgradeNotice.Summary(new[] { BuildingSizeRules.Section(BuildingSizeReport.None with { Grown = 1 }, null) });
        Assert.True(single.Contains("einmal angepasst") && single.Contains("1 Gebäude ist") && single.Contains("konnte nicht angelegt"), $"single notice: {single}");
        Assert.True(WorldUpgradeNotice.PlainText(Array.Empty<UpgradeNoticeSection>()) == "", "no conversion, no notice");
    }
}
