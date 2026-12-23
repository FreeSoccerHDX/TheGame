using System;

namespace Gnomeworks.Game;

// 0.34 timed tear-down ("Abreißen"). A click in tear-down mode on a finished building no longer removes it at once:
// RemoveBuildingCommand starts Building.Demolish at 0 (seconds of work done, saved and synced with the building). The hero
// hammers on it like on a construction site (HeroBuildCommand, the figure starts by itself) and workers with the "Bauen"
// job help (job board, BuildStep); a bar "Abreißen 0 … 100 %" stands above it (BuildingViewSiteBars.cs). Only at 100 %
// the building goes; its material goes to whoever did the work (0.40, GameAuthority.DemolishGoods.cs). The same command with Cancel = true stops
// it (nothing is lost). Construction sites still go at once with their full cost back. Godot-free (CoreTests).
public static class DemolishRules
{
    public const string TextBar = "Abreißen";
    public const string TextStarted = "Abriss begonnen – dein Held reißt mit ab, Arbeiter mit „Bauen“ helfen";
    public const string TextCancelled = "Abriss abgebrochen";
    public const string TextDone = "abgerissen";
    /// <summary>0.40: appended to TextDone: who has the goods.</summary>
    public const string TextCarried = " – die Arbeiter tragen das Material ins Lager", TextLies = " – das Material liegt dort";

    /// <summary>Seconds of work the tear-down needs: half the build time (at least 1 s).</summary>
    public static float Seconds(BuildingDef def) => Math.Max(1f, VillageRules.BuildSeconds(def) / 2f);

    /// <summary>0.49: "6 Bretter, 4 Steine" that come back for this building ("" = nothing).</summary>
    public static string RefundText(Building b, BuildingDef def) =>
        def == null ? "" : string.Join(", ", System.Linq.Enumerable.Select(BuildPriceRules.Refund(b, def), c => $"{c.Amount} {ItemDatabase.NameOf(c.Item)}"));

    /// <summary>True while the building is being torn down.</summary>
    public static bool Running(Building b) => b != null && b.Construction == null && b.Demolish != null;

    /// <summary>Progress 0..1 of the tear-down (0 = none running).</summary>
    public static float Progress(Building b, BuildingDef def = null)
    {
        if (b?.Demolish is not float done) return 0f;
        return Math.Clamp(done / Seconds(def ?? BuildingDatabase.Get(b.Def)), 0f, 1f);
    }

    /// <summary>The hero hammers here (site, repair, upgrade or tear-down): the click starts the work.</summary>
    public static bool HeroHammers(Building b) => b != null && (b.Construction != null || DefenseRules.NeedsRepair(b) || b.Upgrade != null || Running(b));
}
