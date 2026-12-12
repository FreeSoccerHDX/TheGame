using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// 0.35 terrain levels for older worlds. The generator (WorldGenerator.Version 3) replaces the terrain of EVERY world:
// flat plateaus with short, steep rock cliffs between them. A world saved with an older generator is converted once
// when it is loaded (by the owner of the world: single player, host, dedicated server; GameAuthority.TerrainMigration.cs):
// - a backup "<stamp>_vor-gelaende-035.zip" is written first and the player gets a notice (Main, MainTerrainMigration.cs);
// - every felled/mined state of trees and rocks is dropped (the forest is full again); planted trees stay where the
//   new ground still takes them, the others go into the village stock as saplings;
// - the ground under every building is flattened to its footprint with a soft edge (TerrainEdit kind "pad");
// - player ramps (finished or planned) are removed and their cost refunded (the dug stone stays);
// - workers, troops and item piles that now stand on a cliff or in water move to the nearest walkable spot; the hero too.
// The save then stores generator version 3, so this runs once. Godot-free (also compiled into CoreTests).

/// <summary>What one conversion did (log line, notice, tests).</summary>
public sealed record TerrainMigrationReport(int Pads, int RampsRemoved, int NodesDropped, int SaplingsKept, int SaplingsRefunded,
    int UnitsMoved, int PilesMoved, int ItemsRefunded)
{
    public override string ToString() => $"pads={Pads} ramps={RampsRemoved} nodes={NodesDropped} saplings kept={SaplingsKept} refunded={SaplingsRefunded} units moved={UnitsMoved} piles moved={PilesMoved} items refunded={ItemsRefunded}";
}

/// <summary>Rules and texts of the 0.35 terrain conversion.</summary>
public static class TerrainMigrationRules
{
    /// <summary>Backup kind (file "&lt;stamp&gt;_vor-gelaende-035.zip").</summary>
    public const string BackupReason = "vor-gelaende-035";
    public const string NoticeTitle = "Neues Gelände (0.35)";

    /// <summary>0.38: this conversion's part of the combined notice (WorldUpgradeNotice): short summary, details as a list.</summary>
    public static UpgradeNoticeSection Section(TerrainMigrationReport r, string backupFile)
    {
        var d = new List<string>
        {
            "Flache Ebenen mit kurzen, steilen Felskanten. Felswände über 40° sind nicht begehbar; zwischen zwei Ebenen gibt es immer Durchgänge (Hohlwege).",
            $"Unter {Count(r.Pads, "Gebäude", "Gebäuden")} wurde der Boden eingeebnet.",
            "Gefällte Bäume und abgebaute Felsen sind nachgewachsen (der Wald ist wieder voll).",
        };
        if (r.SaplingsKept + r.SaplingsRefunded > 0) d.Add($"Gepflanzte Bäume: {r.SaplingsKept} stehen weiter, {r.SaplingsRefunded} liegen als Setzlinge im Dorflager.");
        if (r.RampsRemoved > 0) d.Add($"{Count(r.RampsRemoved, "Rampe wurde", "Rampen wurden")} entfernt, die Kosten erstattet.");
        if (r.UnitsMoved + r.PilesMoved > 0) d.Add($"{Count(r.UnitsMoved, "Einheit", "Einheiten")} und {r.PilesMoved} Haufen standen an einer Felskante oder im Wasser und wurden daneben abgesetzt.");
        return new UpgradeNoticeSection(NoticeTitle, "flache Ebenen mit Felskanten, der Wald ist nachgewachsen.", d, backupFile);
    }

    /// <summary>The notice of this conversion alone as plain text (log, tests).</summary>
    public static string NoticeText(TerrainMigrationReport r, string backupFile) => WorldUpgradeNotice.PlainText(new[] { Section(r, backupFile) });

    static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    /// <summary>Soft edge (m) of the pad under a footprint: small for wall segments, wider for big buildings.</summary>
    public static float PadBlend(Footprint f) => (float)Math.Clamp(Math.Max(f.W, f.D) * 0.6, 2.5, 5.0);

    /// <summary>
    /// True if a figure can stand at (x, z): dry enough, not on a face steeper than the walking limit and (0.38) not inside
    /// solid rock (<paramref name="solid"/>: a mine's rock fill, MineBodyRules; null = none).
    /// </summary>
    public static bool Standable(Func<double, double, float> ground, double x, double z, float water = 0f, Func<double, double, bool> solid = null)
    {
        if (solid?.Invoke(x, z) == true) return false;
        float h = ground(x, z);
        if (!(h > water + 0.2f)) return false;
        float gx = (ground(x + 0.5, z) - ground(x - 0.5, z)), gz = (ground(x, z + 0.5) - ground(x, z - 0.5));
        return Math.Sqrt(gx * gx + gz * gz) <= WalkRules.MaxGrade * 0.8;
    }

    /// <summary>
    /// The nearest standable spot to (x, z) (rings of 0.75 m up to <paramref name="maxRadius"/>), skipping candidates where
    /// <paramref name="blocked"/> says no (buildings); null if (x, z) is fine or nothing was found. <paramref name="solid"/>
    /// (0.38: a mine's rock fill) is never standable, also not where the figure stands now.
    /// </summary>
    public static (double X, double Z)? SafeSpot(Func<double, double, float> ground, double x, double z, Func<double, double, bool> blocked = null,
        double maxRadius = 30, float water = 0f, Func<double, double, bool> solid = null)
    {
        if (Standable(ground, x, z, water, solid)) return null; // fine where it is (also inside a field or at a work site)
        for (double r = 0.75; r <= maxRadius; r += 0.75)
        {
            int n = Math.Max(8, (int)(r * 8));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n;
                double px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (Standable(ground, px, pz, water, solid) && blocked?.Invoke(px, pz) != true) return (px, pz);
            }
        }
        return null;
    }
}
