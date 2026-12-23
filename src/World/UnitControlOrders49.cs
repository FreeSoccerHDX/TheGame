using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks.World;

/// <summary>
/// 0.49 unit control:
/// <list type="bullet">
/// <item>"unit_stop" and the button "Stopp": the selection drops what it does (UnitOrderCommand Idle with Hold).</item>
/// <item>Shift + right click (world and map) puts the order behind the current one; dotted lines with flags show what
///   follows (<see cref="TroopMarkers"/>, drawn with the patrol routes).</item>
/// <item>Every selection and every kind of order has a short sound, once per command.</item>
/// <item>Groups: Ctrl+digit says what was stored, the digit twice moves the camera there, the groups are kept per world.</item>
/// <item>A click on a note that names a gnome ("Platz belegt durch …") selects him and shows him.</item>
/// <item>"." and the button of the top bar go through the free workers, then through those waiting at a full store.</item>
/// </list>
/// </summary>
public partial class UnitView
{
    static readonly Color QueueColor = new(0.62f, 0.86f, 1f, 0.85f);

    /// <summary>Something to tell the player at the message feed: text, warning.</summary>
    public event Action<string, bool> Notice;

    // ---------------------------------------------------------------- orders

    /// <summary>"Stopp" for the selected units; returns the command or null.</summary>
    public UnitOrderCommand StopSelected()
    {
        var actions = _view.Session?.Actions;
        if (actions == null || _selected.Count == 0) return null;
        var cmd = new UnitOrderCommand(_selected.OrderBy(id => id).ToList(), UnitOrder.Idle, 0, 0, Hold: true);
        actions.Send(cmd);
        LastOrder = cmd;
        _patrolMode = false;
        _patrolPoints.Clear();
        OrderSound(UnitOrder.Idle);
        _panelRefresh = 0.15;
        return cmd;
    }

    /// <summary>Sends an order of the selection with its marker and sound.</summary>
    void SendOrder(UnitOrderCommand cmd, double x, double z)
    {
        _view.Session.Actions.Send(cmd);
        LastOrder = cmd;
        ShowMarker(x, z);
        OrderSound(cmd.Order, cmd.Node?.Kind == ResourceKind.Rock);
        _markerRefresh = 0.15;
    }

    // ---------------------------------------------------------------- sounds

    /// <summary>Least time between two sounds of the selection or of orders (real milliseconds).</summary>
    const ulong SoundGapMs = 120;
    ulong _lastSound;

    void PlayThrottled(string id, float volume)
    {
        ulong now = Time.GetTicksMsec();
        if (_lastSound != 0 && now - _lastSound < SoundGapMs) return;
        _lastSound = now;
        AudioManager.Play(id, volume);
    }

    void SelectSound()
    {
        if (_selected.Count > 0) PlayThrottled(Sfx.UiClick, 0f);
    }

    void OrderSound(UnitOrder order, bool rock = false)
    {
        switch (order)
        {
            case UnitOrder.Gather:
                PlayThrottled(rock ? Sfx.MineRock : Sfx.ChopWood, -4f);
                break;
            case UnitOrder.Build:
                PlayThrottled(Sfx.BuildHit, -4f);
                break;
            case UnitOrder.Haul:
                PlayThrottled(Sfx.Pickup, -4f);
                break;
            case UnitOrder.Attack:
                PlayThrottled(Sfx.CombatSwing, -4f);
                break;
            case UnitOrder.Idle:
                PlayThrottled(Sfx.Drop, 3f);
                break;
            default:
                PlayThrottled(Sfx.StepRock, 5f);
                break;
        }
    }

    // ---------------------------------------------------------------- what follows (queue)

    /// <summary>Orders waiting behind the current one of the selected units, as drawn (tests): one list of spots per group of units with the same way.</summary>
    public List<List<(double X, double Z)>> QueuePaths()
    {
        var groups = new List<(List<(double X, double Z)> Sum, int N)>();
        foreach (var u in _selected.Select(_store.Get).Where(u => u?.Queue is { Length: > 0 }).OrderBy(u => u.Id))
        {
            var way = new List<(double X, double Z)> { NowAt(u) };
            way.AddRange(u.Queue.Select(q => (q.X, q.Z)));
            int g = groups.FindIndex(gr => gr.Sum.Count == way.Count && gr.Sum.Zip(way).All(p => Math.Abs(p.First.X / gr.N - p.Second.X) + Math.Abs(p.First.Z / gr.N - p.Second.Z) < 8));
            if (g < 0)
            {
                if (groups.Count < 6) groups.Add((way, 1));
                continue;
            }
            var (sum, n) = groups[g];
            groups[g] = (sum.Zip(way, (a, b) => (a.X + b.X, a.Z + b.Z)).ToList(), n + 1);
        }
        return groups.Select(g => g.Sum.Select(p => (p.X / g.N, p.Z / g.N)).ToList()).ToList();
    }

    /// <summary>Where the current order takes the unit (else where it stands).</summary>
    (double X, double Z) NowAt(Unit u) => u.Order switch
    {
        UnitOrder.Move or UnitOrder.Gather or UnitOrder.Haul or UnitOrder.Attack => (u.GoalX, u.GoalZ),
        UnitOrder.Build when _view.Session?.Buildings?.Get(u.Target)?.GetFootprint() is { } f => (f.CenterX, f.CenterZ),
        _ => (u.X, u.Z),
    };

    void DrawQueues()
    {
        foreach (var way in QueuePaths())
        {
            _troopMarkers.Path(way, loop: false, QueueColor, flags: false);
            foreach (var (x, z) in way.Skip(1)) _troopMarkers.Flag(x, z, QueueColor);
        }
    }

    // ---------------------------------------------------------------- idle workers

    long _lastIdle;

    /// <summary>Selects the next free worker of the own team after the last one shown; the ones waiting at a full store come after them.</summary>
    public void SelectNextIdle() => SelectNextOf(_store.All.Where(u => u.Team == LocalTeam && UnitRules.CountsAsIdle(u)), UnitRules.WaitsAtFullStore);

    /// <summary>Selects the next worker that waits because the store is full.</summary>
    public void SelectNextWaiting() => SelectNextOf(_store.All.Where(u => u.Team == LocalTeam && UnitRules.WaitsAtFullStore(u)), _ => false);

    void SelectNextOf(IEnumerable<Unit> units, Func<Unit, bool> last)
    {
        var list = units.OrderBy(last).ThenBy(u => u.Id).ToList();
        if (list.Count == 0) return;
        int at = list.FindIndex(u => u.Id == _lastIdle);
        if (at < 0) at = list.FindLastIndex(u => u.Id < _lastIdle && !last(u)); // the last one works again: the next after him
        _lastIdle = list[(at + 1) % list.Count].Id;
        SelectOnly(_lastIdle);
        SelectSound();
    }

    // ---------------------------------------------------------------- groups

    /// <summary>Twice the same digit within this time (real milliseconds) shows the group.</summary>
    const ulong GroupTwiceMs = 450;
    int _groupTapped;
    ulong _groupTappedAt;
    string _groupsPath;

    /// <summary>The stored groups (tests).</summary>
    public IReadOnlyDictionary<int, List<long>> Groups => _groups;

    /// <summary>The file the groups of this world are kept in (null = not kept); loads them.</summary>
    public void KeepGroupsIn(string path)
    {
        _groupsPath = path;
        _groups.Clear();
        if (path == null || !File.Exists(path)) return;
        try
        {
            foreach (var (n, ids) in JsonSerializer.Deserialize<Dictionary<int, List<long>>>(File.ReadAllText(path)) ?? new())
                if (n is >= 1 and <= 9 && ids is { Count: > 0 }) _groups[n] = ids.Distinct().ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[units] groups not read from {path}: {ex.Message}");
        }
    }

    void SaveGroups()
    {
        if (_groupsPath == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_groupsPath)!);
            File.WriteAllText(_groupsPath, JsonSerializer.Serialize(_groups));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[units] groups not saved to {_groupsPath}: {ex.Message}");
        }
    }

    /// <summary>Ctrl + digit: the selection becomes group <paramref name="n"/>; false = nothing own selected.</summary>
    public bool StoreGroup(int n)
    {
        var own = _selected.Where(id => _store.Get(id) is { } u && u.Team == LocalTeam).OrderBy(id => id).ToList();
        if (own.Count == 0) return false;
        _groups[n] = own;
        SaveGroups();
        AudioManager.Play(Sfx.Pickup, -4f);
        Notice?.Invoke(own.Count == 1 ? $"Gruppe {n}: 1 Einheit" : $"Gruppe {n}: {own.Count} Einheiten", false);
        return true;
    }

    /// <summary>Digit: selects the living units of group <paramref name="n"/>; pressed twice the camera goes there. False = no such group.</summary>
    public bool RecallGroup(int n)
    {
        if (!_groups.TryGetValue(n, out var ids)) return false;
        var alive = ids.Select(_store.Get).Where(u => u != null && u.Team == LocalTeam).ToList();
        if (alive.Count == 0) return false;
        _selected.Clear(); _ships.Clear();
        foreach (var u in alive) _selected.Add(u.Id);
        RefreshPanel();
        SelectSound();
        ulong now = Time.GetTicksMsec();
        if (_groupTapped == n && now - _groupTappedAt <= GroupTwiceMs)
        {
            double cx = alive.Average(u => u.X), cz = alive.Average(u => u.Z);
            LookAt(alive.MinBy(u => (u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz)).Id); // the one in the middle: a mean point may lie in the sea
        }
        (_groupTapped, _groupTappedAt) = (n, now);
        return true;
    }

    // ---------------------------------------------------------------- names

    /// <summary>The own unit a text speaks of ("Platz belegt durch Fiete Moosbart"), or null.</summary>
    public Unit NamedIn(string text) => GnomeNames.In(text, _store.All.Where(u => u.Team == LocalTeam));

    /// <summary>The order note under a screen point that names an own gnome: his id (0 = none).</summary>
    public long NamedNoteAt(Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        if (cam == null) return 0;
        for (int i = _orderNotes.Count - 1; i >= 0; i--)
        {
            var l = _orderNotes[i].Label;
            if (!l.IsInsideTree() || cam.IsPositionBehind(l.GlobalPosition) || NamedIn(l.Text) is not { } who) continue;
            if (NoteRect(cam, l).HasPoint(screen)) return who.Id;
        }
        return 0;
    }

    /// <summary>The screen rectangle of a billboard text of fixed size.</summary>
    static Rect2 NoteRect(Camera3D cam, Label3D l)
    {
        float scale = l.PixelSize * cam.GetViewport().GetVisibleRect().Size.Y * 0.5f / Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
        var font = l.Font ?? ThemeDB.FallbackFont;
        var size = font.GetStringSize(L.T(l.Text), HorizontalAlignment.Left, -1, l.FontSize) * scale + new Vector2(8f, 6f);
        return new Rect2(cam.UnprojectPosition(l.GlobalPosition) - size * 0.5f, size);
    }
}
