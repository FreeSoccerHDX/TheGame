using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.49 the hint at the mouse for everything that is drawn: wall, path and pier lines, ramps and levelling say there why
// they (or some of their cells) are refused, what is cleared first and that a line is at most 40 m long.

/// <summary>The local check of a drawn line: cells, cost, reasons.</summary>
public sealed class LineCheck
{
    /// <summary>Cells that will be built.</summary>
    public int Ok;
    /// <summary>Every cell without an own piece of the same type, and whether it will be built.</summary>
    public readonly List<(int X, int Z, bool Ok)> Cells = new();
    /// <summary>Cells where such a piece stands already.</summary>
    public int Standing;
    public readonly LineProblems Problems = new();
    /// <summary>What stands in the way of the blocked cells.</summary>
    public readonly List<SpotInfo> Blockers = new();
    /// <summary>Trees and rocks that are cleared first.</summary>
    public readonly List<ResourceId> Clears = new();
    /// <summary>"14 Äste" missing for the whole line (null = enough).</summary>
    public string Missing;
    /// <summary>The line is cut at its greatest length.</summary>
    public bool TooLong;
}

public partial class BuildMenu
{
    /// <summary>At the mouse when a line is drawn longer than possible.</summary>
    public static readonly string TextTooLong = $"Höchstens {DefenseRules.MaxWallSegments} m am Stück – danach am Ende weiterziehen";
    public const string TextGoOn = "Weiter am letzten Ende";

    /// <summary>The hint of the drawing tools (null = none).</summary>
    PlacementFeedback DrawnHint()
    {
        if (RampSelected) return _rampHasStart && _rampCursor ? ControlRules.Placement(_rampProblem, ClearsText(_spot)) : null;
        if (LevelSelected) return _levelHasStart && _levelCursor ? ControlRules.Placement(_levelProblem, ClearsText(_spot)) : null;
        if (!WallMode || Line is not { } line) return null;
        var lines = new List<string>();
        if (_lineActive && LinePayHint(line.Ok) is { } pay) lines.Add(pay);
        if (!_lineActive && LineSnapped) lines.Add(TextGoOn);
        // The single cell under the mouse needs no count.
        if (line.Problems.Count > 0) lines.Add(_lineActive && line.Cells.Count > 1 ? line.Problems.Text() : line.Problems.First);
        if (line.Clears.Count > 0) lines.Add(string.Format(SiteRules.TextClearsFirst, ClearMarkRules.CountText(line.Clears)));
        if (line.Missing != null) lines.Add($"{BuildRules.TextMissing}: {line.Missing}");
        if (line.TooLong) lines.Add(TextTooLong);
        if (lines.Count == 0) return null;
        bool nothing = line.Ok == 0 && (line.Problems.Count > 0 || line.Missing != null);
        bool warns = line.Problems.Count > 0 || line.Clears.Count > 0 || line.Missing != null || line.TooLong;
        return new PlacementFeedback(nothing ? PlacementLook.Blocked : warns ? PlacementLook.Clear : PlacementLook.Ok, lines);
    }
}
