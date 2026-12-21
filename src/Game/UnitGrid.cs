using System;

namespace Gnomeworks.Game;

/// <summary>
/// 0.47 spatial index for units: square cells in an open-addressing hash, filled in one go (<see cref="Begin"/>,
/// <see cref="Add"/>, <see cref="End"/>) and asked with <see cref="Near"/>. A query visits the cells row by row
/// (z outer, x inner) and the units of a cell in the order they were added – the same order the per-system
/// grids of 0.19–0.46 (dictionaries of lists) gave, so results do not change. No allocations once the arrays are big
/// enough; the query is a struct enumerator (<c>foreach (var u in grid.Near(x, z, r))</c>).
/// Like the authority, one thread at a time.
/// </summary>
public sealed class UnitGrid
{
    readonly double _cell;
    // Hash of the cells: key, first index into _items, number of units, fill cursor while building.
    long[] _keys = new long[64];
    int[] _start = new int[64], _len = new int[64], _fill = new int[64];
    int _mask = 63, _used;
    // Units in the order of Add (and their slots), then grouped by cell in _items.
    Unit[] _added = new Unit[64], _items = new Unit[64];
    int[] _slotOf = new int[64];
    int _count;

    public UnitGrid(double cellSize)
    {
        _cell = cellSize > 0 ? cellSize : throw new ArgumentOutOfRangeException(nameof(cellSize));
        Array.Fill(_len, -1);
    }

    /// <summary>Units in the grid.</summary>
    public int Count => _count;

    /// <summary>Starts a new filling (the old content is gone).</summary>
    public void Begin()
    {
        Array.Clear(_added, 0, _count);
        Array.Clear(_items, 0, _count);
        _count = 0;
        if (_used == 0) return;
        Array.Fill(_len, -1);
        _used = 0;
    }

    public void Add(Unit u)
    {
        if (_count == _added.Length)
        {
            Array.Resize(ref _added, _count * 2);
            Array.Resize(ref _items, _count * 2);
            Array.Resize(ref _slotOf, _count * 2);
        }
        int cx = (int)Math.Floor(u.X / _cell), cz = (int)Math.Floor(u.Z / _cell);
        int slot = FindOrAdd(cx, cz);
        _len[slot]++;
        _added[_count] = u;
        _slotOf[_count] = slot;
        _count++;
    }

    /// <summary>Finishes the filling: the units are grouped by cell, in the order they were added.</summary>
    public void End()
    {
        int at = 0;
        for (int i = 0; i < _len.Length; i++)
        {
            if (_len[i] < 0) continue;
            _start[i] = at;
            _fill[i] = at;
            at += _len[i];
        }
        for (int i = 0; i < _count; i++) _items[_fill[_slotOf[i]]++] = _added[i];
    }

    /// <summary>Units of the cells that touch the square around (x, z) with half side <paramref name="radius"/> (check the distance yourself).</summary>
    public Query Near(double x, double z, double radius) => Near(x, z, radius, null);

    /// <summary>As <see cref="Near(double,double,double)"/>; with a store, only units that are still the store's (removed ones are skipped).</summary>
    public Query Near(double x, double z, double radius, UnitStore alive)
    {
        int x0 = (int)Math.Floor((x - radius) / _cell), x1 = (int)Math.Floor((x + radius) / _cell);
        int z0 = (int)Math.Floor((z - radius) / _cell), z1 = (int)Math.Floor((z + radius) / _cell);
        return new Query(this, x0, x1, z0, z1, alive);
    }

    static long Key(int cx, int cz) => ((long)cx << 32) | (uint)cz;

    static int Slot(long key, int mask) => (int)((ulong)key * 0x9E3779B97F4A7C15UL >> 40) & mask;

    /// <summary>Slot of a cell, or -1.</summary>
    int Find(int cx, int cz)
    {
        if (_used == 0) return -1;
        long key = Key(cx, cz);
        for (int i = Slot(key, _mask); ; i = (i + 1) & _mask)
        {
            if (_len[i] < 0) return -1;
            if (_keys[i] == key) return i;
        }
    }

    int FindOrAdd(int cx, int cz)
    {
        if ((_used + 1) * 2 > _keys.Length) Grow();
        long key = Key(cx, cz);
        int i = Slot(key, _mask);
        while (_len[i] >= 0 && _keys[i] != key) i = (i + 1) & _mask;
        if (_len[i] < 0)
        {
            _keys[i] = key;
            _len[i] = 0;
            _used++;
        }
        return i;
    }

    /// <summary>Doubles the hash; the cells added so far move (their units are re-pointed).</summary>
    void Grow()
    {
        var oldKeys = _keys;
        var oldLen = _len;
        int cap = oldKeys.Length * 2;
        _keys = new long[cap];
        _len = new int[cap];
        _start = new int[cap];
        _fill = new int[cap];
        Array.Fill(_len, -1);
        _mask = cap - 1;
        var moved = new int[oldKeys.Length];
        for (int o = 0; o < oldKeys.Length; o++)
        {
            if (oldLen[o] < 0) continue;
            int i = Slot(oldKeys[o], _mask);
            while (_len[i] >= 0) i = (i + 1) & _mask;
            _keys[i] = oldKeys[o];
            _len[i] = oldLen[o];
            moved[o] = i;
        }
        for (int k = 0; k < _count; k++) _slotOf[k] = moved[_slotOf[k]];
    }

    /// <summary>The units of a rectangle of cells (struct: no allocation in a foreach).</summary>
    public struct Query
    {
        readonly UnitGrid _g;
        readonly int _x0, _x1, _z1;
        readonly UnitStore _alive;
        int _gx, _gz, _i, _end;
        Unit _current;

        internal Query(UnitGrid g, int x0, int x1, int z0, int z1, UnitStore alive)
        {
            _g = g;
            _x0 = x0;
            _x1 = x1;
            _z1 = z1;
            _alive = alive;
            _gx = x0 - 1;
            _gz = z0;
            _i = _end = 0;
            _current = null;
        }

        public readonly Query GetEnumerator() => this;

        public readonly Unit Current => _current;

        public bool MoveNext()
        {
            if (_g == null) return false;
            while (true)
            {
                while (_i < _end)
                {
                    var u = _g._items[_i++];
                    if (_alive != null && _alive.Get(u.Id) != u) continue;
                    _current = u;
                    return true;
                }
                // next cell: x inner, z outer
                if (++_gx > _x1)
                {
                    _gx = _x0;
                    if (++_gz > _z1) return false;
                }
                int slot = _g.Find(_gx, _gz);
                if (slot < 0) continue;
                _i = _g._start[slot];
                _end = _i + _g._len[slot];
            }
        }
    }
}
