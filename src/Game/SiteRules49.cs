using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.49 building sites: a click makes a real, paid site at once.
//  - Reach: near the hero or near an own finished building (SiteRules.InReach); nobody has to stand there.
//  - Trees and rocks on the ground of a site do not block it: they are cleared first (Building.Clear), then it is built.
//  - Every refusal says what is in the way (SpotInfo), so the preview can outline it.

/// <summary>What a placement check found on the spot besides its answer (filled by GameAuthority.PlacementProblem and its relatives).</summary>
public sealed class SpotInfo
{
    /// <summary>Trees and rocks do not block: they are collected in <see cref="Nodes"/> (the site clears them first).</summary>
    public bool Clears { get; init; }
    /// <summary>Trees and rocks on the ground of the site.</summary>
    public List<ResourceId> Nodes { get; } = new();
    /// <summary>The building in the way (0 = none).</summary>
    public long Building { get; set; }
    /// <summary>The tree or rock in the way (only without <see cref="Clears"/>).</summary>
    public ResourceId? Node { get; set; }

    public SpotInfo() { }
    public SpotInfo(bool clears) => Clears = clears;
}

/// <summary>A tree or rock a site waits for.</summary>
public sealed class SiteNode
{
    /// <summary>ResourceId as text ("T:12,-7").</summary>
    public string Id { get; set; }
    /// <summary>The site marked it for clearing itself: cancelling the site takes the mark away again.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Own { get; set; }

    [JsonIgnore]
    public ResourceId? Node => ResourceId.TryParse(Id, out var id) ? id : null;

    public SiteNode Clone() => new() { Id = Id, Own = Own };
}

public static class SiteRules
{
    /// <summary>Sites may be placed and torn down this far (m) from the own hero …</summary>
    public const double HeroReach = 100;
    /// <summary>… or this far from an own finished building.</summary>
    public const double VillageReach = 60;

    /// <summary>Neither the hero nor the village is near.</summary>
    public const string TextTooFar = "Zu weit weg vom Helden und vom Dorf";

    /// <summary>"Im Weg: Hütte" – what stands on the spot; {0} = its name.</summary>
    public const string TextBlockedBy = "Im Weg: {0}";
    public const string TextBlockedRock = "Im Weg: Fels hinter {0}";
    public const string TextBlockedFigure = "Im Weg: eine Spielfigur";
    public const string TextBlockedNode = "Im Weg: {0}";
    public const string TextClearsFirst = "Wird vorher geräumt: {0}";
    public const string TextWaitsForClearing = "Erst räumen: {0}";
    /// <summary>Unmarking a tree a site needs.</summary>
    public const string TextNeededBySite = "Das räumt eine Baustelle frei – brich dort den Bau ab, wenn es stehen bleiben soll";
    public const string TextInvalid = "Dieses Gebäude kann so nicht gebaut werden";
    public const string TextHeroDown = "Dein Held ist besiegt – bauen geht erst wieder, wenn er aufsteht";

    /// <summary>True for every text that names something standing in the way.</summary>
    public static bool IsObstacle(string problem) => problem != null && problem.StartsWith("Im Weg: ", StringComparison.Ordinal);

    public static string BlockedBy(BuildingDef def, Building b) => string.Format(TextBlockedBy, def?.Name ?? b?.Def ?? "Gebäude");

    /// <summary>A site of this type can wait for the clearing (types finished at once cannot).</summary>
    public static bool MayClear(BuildingDef def) => def != null && VillageRules.BuildSeconds(def) > 0f;

    /// <summary>The hero (or a finished building of his team) is near enough to order a site or a tear-down there.</summary>
    public static bool InReach(Footprint f, double heroX, double heroZ, BuildingStore buildings, int team, double slack = 0)
    {
        if (f.DistanceTo(heroX, heroZ) <= HeroReach + slack) return true;
        if (buildings == null) return false;
        foreach (var b in buildings.Near(f.CenterX, f.CenterZ, VillageReach + slack + (f.W + f.D) * 0.5))
        {
            if (b.Construction != null || VillageRules.TeamOf(b) != team) continue;
            var o = b.GetFootprint();
            double dx = Math.Max(0, Math.Max(o.X0 - f.X1, f.X0 - o.X1)), dz = Math.Max(0, Math.Max(o.Z0 - f.Z1, f.Z0 - o.Z1));
            if (dx * dx + dz * dz <= (VillageReach + slack) * (VillageReach + slack)) return true;
        }
        return false;
    }

    /// <summary>A site that still waits for trees or rocks to be cleared.</summary>
    public static bool Waits(Building b) => b?.Construction != null && b.Clear is { Count: > 0 };

    /// <summary>"2 Bäume, 1 Felsen" of the nodes a site waits for ("" = none).</summary>
    public static string ClearText(Building b) =>
        b?.Clear == null ? "" : ClearMarkRules.CountText(b.Clear.Select(c => c.Node).Where(n => n != null).Select(n => n.Value));
}

/// <summary>Why cells of a drawn line cannot be built: counted per reason, the most frequent one first.</summary>
public sealed class LineProblems
{
    readonly Dictionary<string, int> _counts = new();
    readonly List<string> _order = new();

    /// <summary>Cells that stay empty.</summary>
    public int Count { get; private set; }

    public void Add(string reason)
    {
        if (string.IsNullOrEmpty(reason)) return;
        Count++;
        if (!_counts.TryGetValue(reason, out int n)) _order.Add(reason);
        _counts[reason] = n + 1;
    }

    /// <summary>The most frequent reason (the first one found wins a draw); null = none.</summary>
    public string First
    {
        get
        {
            string best = null;
            foreach (var r in _order)
                if (best == null || _counts[r] > _counts[best]) best = r;
            return best;
        }
    }

    /// <summary>"3 Felder blockiert: Zu steil" (with more reasons: the two most frequent ones); null = nothing blocked.</summary>
    public string Text()
    {
        if (Count == 0) return null;
        var top = _order.OrderByDescending(r => _counts[r]).Take(2).ToList();
        string reasons = top.Count == 1 ? top[0] : $"{top[0]} · {top[1]}";
        return Count == 1 ? $"1 Feld blockiert: {reasons}" : $"{Count} Felder blockiert: {reasons}";
    }
}
