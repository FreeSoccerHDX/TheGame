using System;
using System.Collections.Generic;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

// 0.40 (agent L): the cost of build mode per frame (docs/PERFORMANCE.md). Measured before: every building in the hand about
// 2 ms a frame, a wall line of 40 cells 26 ms, and the cost labels of all cards were rebuilt at every change of the stock
// (about 57 ms, also with the menu closed). Now:
//  - the preview's checks come from PlacementCache while ground, buildings and nodes stay as they are;
//  - a wall line is only drawn again when a cell, its colour or the world origin changed;
//  - card costs are looked at once per frame, only of an open menu, and only changed cards are rebuilt, a few per frame.
public partial class BuildMenu
{
    /// <summary>Cards whose labels may be built again in one frame (about 0.5 ms each).</summary>
    const int CardsPerFrame = 1;

    /// <summary>
    /// The node lookup of the authority in this process (null as a client): the preview asks the same one, so the nodes around
    /// a drawn line are known when it is placed (working them out for 40 cells took up to 20 ms in one frame).
    /// </summary>
    public INodeLookup AuthorityNodes
    {
        get => _authorityNodes;
        set
        {
            if (ReferenceEquals(_authorityNodes, value)) return;
            _authorityNodes = value;
            ResetPreview();
        }
    }
    INodeLookup _authorityNodes;
    /// <summary>The same for the ground on the half-metre grid (GameAuthority.GridGround).</summary>
    public Func<double, double, float> AuthorityGround { get; set; }

    PlacementCache _cache;
    (BuildingDef, int, int, int, int) _veinKey;
    (VeinKind, double) _vein;

    /// <summary>The remembered checks of the current world (null = no world; tests, bench).</summary>
    public PlacementCache Cache
    {
        get
        {
            if (_world?.Generator is not { } gen || _session == null) return null;
            if (_lookup == null || _lookupField != _world.Resources)
            {
                _lookupField = _world.Resources;
                _lookup = _lookupField != null ? new ResourceFieldLookup(_lookupField) : null;
                ResetPreview();
            }
            return _cache ??= new PlacementCache(PreviewGround(gen.Height), AuthorityNodes ?? _lookup, _session.Changes, _session.Buildings);
        }
    }

    /// <summary>Wall lines ask the authority's memory on the half-metre grid, where it is exact; other points the terrain itself.</summary>
    Func<double, double, float> PreviewGround(Func<double, double, float> terrain) => AuthorityGround is not { } grid ? terrain
        : (x, z) => x * 2 == Math.Floor(x * 2) && z * 2 == Math.Floor(z * 2) ? grid(x, z) : terrain(x, z);

    /// <summary>Forgets everything remembered (another world).</summary>
    void ResetPreview()
    {
        _cache?.Dispose();
        _cache = null;
        _lineKey = null;
        _snapKey = default;
        foreach (var mi in _linePreview) // 0.42: pieces of the last world's line
            if (IsInstanceValid(mi)) mi.QueueFree();
        _linePreview.Clear();
        _veinKey = default;
    }

    /// <summary>The answer of <see cref="CheckPlacement(BuildingDef, int, int, int, bool, int?)"/>, ground, buildings and nodes from memory.</summary>
    public string CheckPreview(BuildingDef def, int x, int z, int rotation, bool ignoreReach, int? level)
    {
        if (CheckSpot(def, x, z, rotation, ignoreReach, level, Cache) is { } problem) return problem;
        return BuildRules.CanAfford(def, _session.Inventory, Stock) ? null : $"{BuildRules.TextMissing}: {BuildRules.MissingText(def, _session.Inventory, Stock)}";
    }

    // ---------------------------------------------------------------- wall line

    /// <summary>What the drawn pieces of the line show (null = nothing drawn).</summary>
    object _lineKey;
    readonly List<(int X, int Z, bool Ok)> _lineCells = new();

    /// <summary>True if exactly this line is drawn already; else it is noted as drawn (the caller draws it).</summary>
    bool LineShown(int x0, int z0, int x1, int z1, List<(int X, int Z, bool Ok)> cells)
    {
        var key = (_selected, x0, z0, x1, z1, _lineActive, _world.OriginX, _world.OriginZ, Cache.Revision, PathWidth);
        bool same = key.Equals(_lineKey) && _lineCells.Count == cells.Count;
        for (int i = 0; same && i < cells.Count; i++) same = cells[i] == _lineCells[i];
        if (same) return true;
        _lineKey = key;
        _lineCells.Clear();
        _lineCells.AddRange(cells);
        _standingCells = null; // walls standing there: looked at for this drawing
        return false;
    }

    // ---------------------------------------------------------------- status line

    bool? _statusWarn;

    /// <summary>Sets the status line; text and colour only when they change (a new colour lays the label out again).</summary>
    void SetStatus(string text, bool warn)
    {
        if (_status.Text != text) _status.Text = text;
        if (_statusWarn == warn) return;
        _statusWarn = warn;
        _status.AddThemeColorOverride("font_color", warn ? UiTheme.Warning : UiTheme.TextDim);
    }

    // ---------------------------------------------------------------- card costs

    bool _costsStale = true;
    int _staleCard;
    string _hiddenShown;

    /// <summary>Stock, inventory, age or techs changed: the cards are checked on the next frame with an open menu.</summary>
    void CostsChanged()
    {
        _costsStale = true;
        _staleCard = 0;
    }

    /// <summary>Brings the cards up to date; at most <paramref name="limit"/> of them are rebuilt now, the rest on the next frames.</summary>
    void RefreshStaleCosts(int limit)
    {
        if (!_costsStale || (!Visible && limit != int.MaxValue)) return;
        var stock = Stock;
        int built = 0;
        for (; _staleCard < _cardList.Count; _staleCard++)
        {
            if (built >= limit) return;
            var card = _cardList[_staleCard];
            if (limit != int.MaxValue && !card.Visible) continue; // another tab: brought up to date when it is shown (ShowCategory)
            if (card.Update(_session?.Inventory, stock, CardLockText(card.Def))) built++; // 0.44: "ab Dorf" for the next age
        }
        _costsStale = false;
        _staleCard = 0;
        // 0.13: an age change shows new cards.
        string hidden = string.Concat(_cardList.ConvertAll(c => AgeHidden(c) ? '1' : c.LockText != null ? '2' : '0')); // 0.44: unlocks change the group cards
        if (hidden == _hiddenShown) return;
        _hiddenShown = hidden;
        if (_category != null) ShowCategory(_category);
    }
}
