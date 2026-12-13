using System;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

// 0.35: a mine snaps to a cliff face near the pointer (MineRules.SnapToCliff): the footprint on the flat foot of the
// face, the portal turned away from it, so the mine is set into the rock. Without a face near, it is placed as usual.
public partial class BuildMenu
{
    (int X, int Z, int Rot, int Level, string Def) _snapKey;
    MineRules.CliffSpot? _snap;
    (int, long) _snapRevision;

    /// <summary>The last snap of the mine preview (tests), or null.</summary>
    public MineRules.CliffSpot? MineSnap => _snap;

    /// <summary>0.36 (tests): sets the turn without a preview update (Rotate() lets a mine preview snap again, which may turn it).</summary>
    public void SetRotation(int rotation)
    {
        _rotation = ((rotation % 4) + 4) % 4;
        _hasCell = false;
    }

    /// <summary>The origin cell for the preview: snapped to a cliff for mines (also sets the rotation), else unchanged.</summary>
    (int X, int Z) SnapMine(int x, int z)
    {
        if (!MineRules.IsMine(_selected) || _world?.Generator == null || Cache == null)
        {
            _snap = null;
            return (x, z);
        }
        var key = (x, z, _rotation, _level, _selected.Id);
        if (key != _snapKey || Cache.Revision != _snapRevision) // 0.40: also when a building or the ground changed
        {
            _snapRevision = Cache.Revision;
            // Recomputed only when the pointer cell or the turn changes (the search reads a few hundred heights).
            var def = _selected;
            // 0.35: prefer stronger veins (0.34 VeinRules), but only of the kind under the pointer and never weaker than
            // there: a mine aimed at a vein stays on it (or moves to a cliff spot of the same vein that is as rich).
            Func<double, double, double> rich = null;
            double min = double.NegativeInfinity;
            if (def.Mine?.Veins == true && _session?.Changes is { } ch)
            {
                var pf = Footprint.Of(def, x, z, _rotation);
                var (kind, share) = VeinRules.At(ch.Seed, pf.CenterX, pf.CenterZ);
                int seed = ch.Seed;
                rich = (rx, rz) => VeinRules.At(seed, rx, rz) is var v && (v.Kind == kind || share <= 0) ? v.Share : 0;
                // 0.37 fix: with the bigger 0.37 mine and the fine ore noise (0.36, ~4 m) the share under the pointer cell is
                // itself a chance value: 2 m off the wall the vein was often a few points stronger than at every wall
                // spot, so the preview never snapped. Now the snap may lose up to 40 % of the pointer's share (same kind).
                if (share > 0) min = share * 0.6 - 0.01;
            }
            _snap = MineRules.SnapToCliff(def, x, z, _rotation, Cache.Ground, // 0.40: heights and checks from memory
                (cx, cz, rot) => CheckSpot(def, cx, cz, rot, true, 0, Cache) == null,
                rich, minRichness: min);
            _snapKey = _snap is { } s ? (x, z, s.Rotation, _level, def.Id) : key;
        }
        if (_snap is not { } spot) return (x, z);
        _rotation = spot.Rotation;
        return (spot.X, spot.Z);
    }
}
