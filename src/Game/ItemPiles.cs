using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// CONTRACT. Owner: game-core agent. Signatures are fixed; members may be added.
// (Split out of WorldChanges.cs.) Pure C#.

/// <summary>Items lying in the world (dropped by the player or overflow while gathering).</summary>
public sealed class ItemPile
{
    /// <summary>Stable entity id, never reused within a save (concept 17).</summary>
    public long Id { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    public List<SlotData> Items { get; set; } = new();
    /// <summary>
    /// 0.34 regrowth (GameAuthority.Forestry.cs): game time at which the saplings lying in this pile take root; 0 = not
    /// rolled yet (no sapling, or rolled on the next look), -1 = never (the spot was blocked).
    /// </summary>
    public double SproutAt { get; set; }
    /// <summary>0.49: hero (player id) who left these goods behind when he was defeated; null = nobody's (GameAuthority.HeroDeath49.cs).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Owner { get; set; }

    /// <summary>0.49: does the pile hold goods this hero left behind? (Piles that joined name several heroes, "a|b".)</summary>
    public bool OwnedBy(string playerId) => !string.IsNullOrEmpty(playerId) && Owner != null && Array.IndexOf(Owner.Split('|'), playerId) >= 0;

    public void AddOwner(string playerIds)
    {
        foreach (var id in (playerIds ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
            if (!OwnedBy(id)) Owner = Owner == null ? id : Owner + "|" + id;
    }

    /// <summary>Deep copy (id, position and items), e.g. for events and snapshots that must not share the live object.</summary>
    public ItemPile Clone()
    {
        var copy = new ItemPile { Id = Id, X = X, Z = Z, SproutAt = SproutAt, Owner = Owner };
        foreach (var e in Items ?? new List<SlotData>())
        {
            if (e != null) copy.Items.Add(new SlotData { Slot = e.Slot, Item = e.Item, Count = e.Count, Wear = e.Wear });
        }
        return copy;
    }
}

/// <summary>
/// All item piles of a world; saved as entities/item_piles.json (atomic). Main thread only.
/// File: {"version":1,"nextId":N,"piles":[{"id":1,"x":..,"z":..,"items":[{"slot":0,"item":"item.wood","count":3}]}]}.
/// Piles have no stack limit; each item id appears once per pile.
/// </summary>
public sealed partial class PileStore // merging: ItemPilesMerge.cs (0.40)
{
    public const int FileVersion = 1;
    public const string FileName = "item_piles.json";
    /// <summary>Drops within this distance (metres) join an existing pile.</summary>
    public const double JoinRadius = 1.0;

    readonly List<ItemPile> _piles = new();
    ReadOnlyCollection<ItemPile> _snapshot;
    long _nextId = 1;
    bool _fileUnreadable;

    public event Action<ItemPile> Added;
    public event Action<ItemPile> Removed;
    public event Action<ItemPile> Changed;

    /// <summary>Snapshot of the piles (safe to iterate while dropping or taking; rebuilt after adds/removes).</summary>
    public IReadOnlyCollection<ItemPile> All => _snapshot ??= _piles.ToList().AsReadOnly();

    /// <summary>Id the next new pile gets (persisted, so ids are never reused).</summary>
    public long NextId => _nextId;

    /// <summary>Last load/save problem, or null.</summary>
    public string LastError { get; private set; }

    public ItemPile Get(long id) => _byId.TryGetValue(id, out var p) ? p : null;

    // 0.12: index by id and a grid of JoinRadius cells (thousands of piles with many workers).
    readonly Dictionary<long, ItemPile> _byId = new();
    readonly Dictionary<(long, long), List<ItemPile>> _grid = new();

    static (long, long) CellOf(double x, double z) => ((long)Math.Floor(x / JoinRadius), (long)Math.Floor(z / JoinRadius));

    void Index(ItemPile p)
    {
        _byId[p.Id] = p;
        var key = CellOf(p.X, p.Z);
        if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<ItemPile>(2);
        list.Add(p);
        _addedTotal++;
        var wide = WideOf(p.X, p.Z); // 0.40
        if (!_wide.TryGetValue(wide, out var all)) _wide[wide] = all = new List<ItemPile>();
        all.Add(p);
    }

    void Unindex(ItemPile p)
    {
        if (_byId.TryGetValue(p.Id, out var known) && known == p) _byId.Remove(p.Id);
        var key = CellOf(p.X, p.Z);
        if (_grid.TryGetValue(key, out var list) && list.Remove(p) && list.Count == 0) _grid.Remove(key);
        var wide = WideOf(p.X, p.Z); // 0.40
        if (_wide.TryGetValue(wide, out var all) && all.Remove(p) && all.Count == 0) _wide.Remove(wide);
    }

    void Reindex()
    {
        _byId.Clear();
        _grid.Clear();
        _wide.Clear();
        foreach (var p in _piles) Index(p);
    }

    /// <summary>
    /// Puts items on the ground. Joins an existing pile within 1.0 m instead of creating a new one
    /// (raises Changed), otherwise creates a pile with a new id (raises Added).
    /// Returns the pile, or null when there was nothing to drop.
    /// </summary>
    public ItemPile Drop(double x, double z, IEnumerable<ItemStack> items)
    {
        var stacks = new List<ItemStack>();
        if (items != null)
        {
            foreach (var s in items)
            {
                if (s.IsEmpty) continue;
                int i = s.Wear != 0 ? -1 : stacks.FindIndex(t => t.Item == s.Item && t.Wear == 0); // 0.13: used tools stay apart
                if (i >= 0) stacks[i] = new ItemStack(s.Item, SaturatingAdd(stacks[i].Count, s.Count));
                else stacks.Add(s);
            }
        }
        if (stacks.Count == 0) return null;

        var pile = NearestPile(x, z, JoinRadius) ?? FindMergeTarget(x, z, stacks); // 0.40: also the same items a little farther away (ItemPilesMerge.cs)
        bool created = pile == null;
        if (created) pile = new ItemPile { Id = _nextId++, X = x, Z = z };
        foreach (var s in stacks) AddTo(pile, s.Item, s.Count, s.Wear);

        if (created)
        {
            _piles.Add(pile);
            Index(pile);
            _snapshot = null;
            RaiseAdded(pile);
        }
        else
        {
            RaiseChanged(pile);
        }
        return pile;
    }

    /// <summary>
    /// Moves as much as fits into the inventory; removes the pile when empty (raises Removed),
    /// otherwise raises Changed if anything moved. Returns the stacks moved.
    /// </summary>
    public List<ItemStack> TakeInto(ItemPile pile, Inventory inventory)
    {
        var moved = new List<ItemStack>();
        if (pile == null || inventory == null || !_byId.TryGetValue(pile.Id, out var known) || known != pile) return moved;

        pile.Items ??= new List<SlotData>();
        int before = pile.Items.Count;
        foreach (var entry in pile.Items)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Item) || entry.Count <= 0) continue;
            int left = inventory.AddStack(new ItemStack(entry.Item, entry.Count) { Wear = entry.Wear }); // 0.13: keeps the wear of used tools
            int got = entry.Count - left;
            if (got <= 0) continue;
            entry.Count = left;
            int i = moved.FindIndex(t => t.Item == entry.Item);
            if (i >= 0) moved[i] = new ItemStack(entry.Item, moved[i].Count + got);
            else moved.Add(new ItemStack(entry.Item, got));
        }
        pile.Items.RemoveAll(e => e == null || string.IsNullOrEmpty(e.Item) || e.Count <= 0);
        Renumber(pile);

        if (pile.Items.Count == 0)
        {
            _piles.Remove(pile);
            Unindex(pile);
            _snapshot = null;
            RaiseRemoved(pile);
        }
        else if (moved.Count > 0 || pile.Items.Count != before)
        {
            RaiseChanged(pile);
        }
        return moved;
    }

    // ---- mirroring (multiplayer) -----------------------------------------------------------

    /// <summary>
    /// Takes over a pile as the authority sent it, with the authority's id: an existing pile with
    /// that id is updated in place (same object, raises Changed), otherwise a copy is added
    /// (raises Added). The argument itself is never stored. A pile without items removes the pile
    /// of that id (raises Removed). Keeps <see cref="NextId"/> above every known id.
    /// Returns the stored pile, or null (removed or invalid id).
    /// </summary>
    public ItemPile Upsert(ItemPile pile)
    {
        if (pile == null || pile.Id <= 0 || !double.IsFinite(pile.X) || !double.IsFinite(pile.Z)) return null;
        var clean = new ItemPile { Id = pile.Id, X = pile.X, Z = pile.Z, SproutAt = double.IsFinite(pile.SproutAt) ? pile.SproutAt : 0, Owner = pile.Owner };
        foreach (var e in pile.Items ?? new List<SlotData>())
        {
            if (e != null && !string.IsNullOrEmpty(e.Item) && e.Count > 0) AddTo(clean, e.Item, e.Count, e.Wear); // 0.40: used tools stay used
        }
        if (clean.Items.Count == 0)
        {
            Remove(pile.Id);
            return null;
        }

        _nextId = Math.Max(_nextId, pile.Id + 1);
        var existing = Get(pile.Id);
        if (existing != null)
        {
            Unindex(existing);
            existing.X = clean.X;
            existing.Z = clean.Z;
            existing.SproutAt = clean.SproutAt;
            existing.Owner = clean.Owner;
            Index(existing);
            existing.Items ??= new List<SlotData>();
            existing.Items.Clear();
            existing.Items.AddRange(clean.Items);
            RaiseChanged(existing);
            return existing;
        }
        _piles.Add(clean);
        Index(clean);
        _snapshot = null;
        RaiseAdded(clean);
        return clean;
    }

    /// <summary>Removes the pile with this id (raises Removed). False if there is none.</summary>
    public bool Remove(long id)
    {
        var pile = Get(id);
        if (pile == null) return false;
        _piles.Remove(pile);
        Unindex(pile);
        _snapshot = null;
        RaiseRemoved(pile);
        return true;
    }

    /// <summary>
    /// Replaces all piles (e.g. with a server snapshot): piles whose id is missing are removed
    /// (Removed), the others go through <see cref="Upsert"/> (same objects for known ids).
    /// A later entry with the same id wins. Keeps <see cref="NextId"/> above every id.
    /// </summary>
    public void ReplaceAll(IEnumerable<ItemPile> piles)
    {
        var next = new Dictionary<long, ItemPile>();
        var order = new List<long>();
        foreach (var p in piles ?? Enumerable.Empty<ItemPile>())
        {
            if (p == null || p.Id <= 0) continue;
            if (!next.ContainsKey(p.Id)) order.Add(p.Id);
            next[p.Id] = p;
        }
        foreach (var gone in _piles.Where(p => !next.ContainsKey(p.Id)).Select(p => p.Id).ToList()) Remove(gone);
        foreach (long id in order) Upsert(next[id]);
    }

    /// <summary>Piles within radius of (x, z), closest first.</summary>
    public IEnumerable<ItemPile> Near(double x, double z, double radius)
    {
        double r2 = radius * radius;
        return Around(x, z, radius) // 0.40: only the cells around, not every pile of the world
            .Select(p => (Pile: p, D2: (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z)))
            .Where(t => t.D2 <= r2)
            .OrderBy(t => t.D2)
            .ThenBy(t => t.Pile.Id)
            .Select(t => t.Pile)
            .ToList();
    }

    /// <summary>
    /// Replaces the content with entities/item_piles.json (missing file = no piles). Raises no events:
    /// build views from <see cref="All"/> afterwards. A newer or corrupt file is skipped (LastError set)
    /// and copied to "*.unreadable" before the next Save overwrites it.
    /// </summary>
    public void Load(string entitiesFolder)
    {
        _snapshot = null; // every exit path below leaves _piles in its final state
        _piles.Clear();
        _byId.Clear();
        _grid.Clear();
        _wide.Clear();
        _nextId = 1;
        _fileUnreadable = false;
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;

        try
        {
            var file = JsonSerializer.Deserialize<PileFileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion)
            {
                _fileUnreadable = true;
                LastError = $"{FileName}: version {file.Version} is newer than {FileVersion}, skipped";
                return;
            }
            if (file.Version < 1) throw new InvalidDataException($"invalid version {file.Version}");

            var ids = new HashSet<long>();
            var needId = new List<ItemPile>();
            long maxId = 0;
            foreach (var p in file.Piles ?? new List<ItemPile>())
            {
                if (p == null || !double.IsFinite(p.X) || !double.IsFinite(p.Z)) continue;
                var clean = new ItemPile { Id = p.Id, X = p.X, Z = p.Z, SproutAt = double.IsFinite(p.SproutAt) ? p.SproutAt : 0, Owner = p.Owner };
                foreach (var e in p.Items ?? new List<SlotData>())
                {
                    if (e != null && !string.IsNullOrEmpty(e.Item) && e.Count > 0) AddTo(clean, e.Item, e.Count, e.Wear); // 0.40
                }
                if (clean.Items.Count == 0) continue;
                if (clean.Id <= 0 || !ids.Add(clean.Id)) needId.Add(clean);
                else maxId = Math.Max(maxId, clean.Id);
                _piles.Add(clean);
            }
            _nextId = Math.Max(Math.Max(file.NextId, maxId + 1), 1);
            foreach (var p in needId) p.Id = _nextId++;
            Reindex();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _piles.Clear();
            Reindex();
            _nextId = 1;
            _fileUnreadable = true;
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>
    /// 0.20 async save: entities/item_piles.json. Deep copies are taken now (main thread); sorting, JSON and the write run on the
    /// writer thread (<see cref="SaveWriter"/>) on the copies only.
    /// </summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var copies = new List<ItemPile>(_piles.Count);
        foreach (var x in _piles) copies.Add(x.Clone());
        long nextId = _nextId;
        int count = copies.Count;
        return new SaveFile(Path.Combine(entitiesFolder, FileName), () =>
            {
                copies.Sort((a, b) => a.Id.CompareTo(b.Id));
                var file = new PileFileDto { Version = FileVersion, NextId = nextId, Piles = copies };
                return GameJson.Utf8(JsonSerializer.Serialize(file, GameJson.WriteIndented));
            },
            tmp =>
            {
                var back = JsonSerializer.Deserialize<PileFileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || back.NextId != nextId || (back.Piles?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written pile file failed");
            })
        {
            KeepUnreadable = _fileUnreadable,
            Written = () => _fileUnreadable = false,
        };
    }

    /// <summary>Writes entities/item_piles.json now (temp file → validate → replace); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        try
        {
            var f = CaptureSave(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }

    void RaiseAdded(ItemPile p) => Added?.Invoke(p);
    void RaiseRemoved(ItemPile p) => Removed?.Invoke(p);
    void RaiseChanged(ItemPile p) => Changed?.Invoke(p);

    ItemPile NearestPile(double x, double z, double radius)
    {
        ItemPile best = null;
        double bestD2 = radius * radius;
        var (cx, cz) = CellOf(x, z);
        long reach = (long)Math.Ceiling(radius / JoinRadius);
        for (long gz = cz - reach; gz <= cz + reach; gz++)
        for (long gx = cx - reach; gx <= cx + reach; gx++)
        {
            if (!_grid.TryGetValue((gx, gz), out var list)) continue;
            foreach (var p in list)
            {
                double d2 = (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z);
                if (d2 > bestD2 || (best != null && d2 == bestD2 && p.Id > best.Id)) continue;
                best = p;
                bestD2 = d2;
            }
        }
        return best;
    }

    /// <summary>Merges by item id (no stack limit in piles).</summary>
    static void AddTo(ItemPile pile, string item, int count, int wear = 0)
    {
        pile.Items ??= new List<SlotData>();
        foreach (var e in pile.Items)
        {
            if (wear != 0 || e == null || e.Item != item || e.Wear != 0) continue; // 0.13: a used tool keeps its own entry
            e.Count = SaturatingAdd(e.Count, count);
            return;
        }
        pile.Items.Add(new SlotData { Slot = pile.Items.Count, Item = item, Count = count, Wear = wear });
    }

    static void Renumber(ItemPile pile)
    {
        for (int i = 0; i < pile.Items.Count; i++) pile.Items[i].Slot = i;
    }

    static int SaturatingAdd(int a, int b) => (int)Math.Min((long)a + b, int.MaxValue);

    sealed class PileFileDto
    {
        public int Version { get; set; }
        public long NextId { get; set; }
        public List<ItemPile> Piles { get; set; }
    }
}
