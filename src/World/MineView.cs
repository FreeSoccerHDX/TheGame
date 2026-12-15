using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Mines (0.13, src/Game/Mine.cs) as the units show them: a counter "3/3" with a worker symbol (0.42; a tower: bow) above every
/// mine with workers inside (UnitActivity.Inside; those are not drawn by <see cref="UnitView"/>),
/// muffled pick sounds from the portal while somebody works inside (positional, quiet, a few per
/// second at most) and a short sound when a worker goes in or comes out. Counted from the mirrored
/// units four times a second. Child of the <see cref="UnitView"/>.
/// </summary>
public partial class MineView : Node3D
{
    const double CountInterval = 0.25;
    const float LabelHeight = 3.6f;
    /// <summary>Pick sounds of one mine come every this many seconds (random within), faster with more workers.</summary>
    const double KnockMin = 1.6, KnockMax = 3.6;
    /// <summary>Sounds only for mines this close to the camera's ground point (m).</summary>
    const double HearRadius = 70;

    sealed class Shown
    {
        public Label3D Label;
        public Sprite3D Icon; // 0.42: worker or bow beside the count
        public int Count;
        public double NextKnock;
    }

    WorldView _view;
    UnitStore _units;
    BuildingStore _buildings;
    readonly Dictionary<long, Shown> _shown = new();
    readonly Dictionary<long, long> _inside = new(); // unit -> mine it is inside
    readonly Dictionary<long, int> _count = new();
    readonly HashSet<long> _seen = new();
    readonly Random _rng = new();
    double _timer, _time;
    bool _primed;

    /// <summary>Sounds played (tests): pick knocks, enter/leave.</summary>
    public int Knocks { get; private set; }
    public int Doors { get; private set; }

    public static MineView For(WorldView view, UnitStore units) =>
        new() { Name = "Mines", _view = view, _units = units, _buildings = view?.Session?.Buildings };

    /// <summary>Text of a mine's counter (tests), or null.</summary>
    public string LabelText(long mineId) => _shown.TryGetValue(mineId, out var s) && s.Label.Visible ? s.Label.Text : null;

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("mines"); // 0.15 profiler
        if (_view == null || _units == null || _buildings == null) return;
        _time += delta;
        _timer -= delta;
        if (_timer <= 0)
        {
            _timer = CountInterval;
            Recount();
        }
        Knock();
    }

    void Recount()
    {
        _count.Clear();
        _seen.Clear();
        foreach (var u in _units.All)
        {
            bool inside = u.Activity == UnitActivity.Inside && u.Order == UnitOrder.Work && u.Home == 0; // 0.34: not the sleepers
            _seen.Add(u.Id);
            bool was = _inside.TryGetValue(u.Id, out long at);
            if (inside)
            {
                _count[u.Target] = _count.GetValueOrDefault(u.Target) + 1;
                if (!was || at != u.Target)
                {
                    _inside[u.Id] = u.Target;
                    if (_primed) Door(u.Target);
                }
            }
            else if (was)
            {
                _inside.Remove(u.Id);
                Door(at);
            }
        }
        if (_inside.Count > _seen.Count)
        {
            var gone = new List<long>();
            foreach (long id in _inside.Keys)
                if (!_seen.Contains(id)) gone.Add(id);
            foreach (long id in gone) _inside.Remove(id);
        }
        _primed = true;
        foreach (var (id, s) in _shown)
            if (!_count.ContainsKey(id))
            {
                s.Count = 0;
                s.Label.Visible = false;
                s.Icon.Visible = false;
            }
        foreach (var (id, n) in _count)
        {
            var b = _buildings.Get(id);
            if (b == null) continue;
            if (!_shown.TryGetValue(id, out var s))
            {
                s = new Shown { Label = NewLabel(), NextKnock = _time + _rng.NextDouble() * KnockMin };
                s.Icon = NewIcon();
                s.Label.AddChild(s.Icon);
                AddChild(s.Label);
                _shown[id] = s;
            }
            s.Count = n;
            var def = BuildingDatabase.Get(b.Def);
            bool tower = DefenseRules.IsTower(def); // 0.34: archers in a tower
            s.Label.Text = MineRules.InsideText(n, UpgradeRules.WorkerSlots(b, def)); // 0.42: "1/2" and a symbol instead of "1 Bogenschütze oben"
            SetIcon(s.Icon, tower ? UI.HudIcons.Archer : WorkerIcon);
            s.Label.Visible = s.Icon.Visible = true;
            s.Label.Position = Top(b);
            if (b.Damage >= 1f) s.Label.Position += new Vector3(0f, 0.7f, 0f); // 0.31: above the health bar of a damaged building (watchtower)
        }
        // Mines that are gone.
        if (_shown.Count > _count.Count)
        {
            var gone = new List<long>();
            foreach (long id in _shown.Keys)
                if (_buildings.Get(id) == null) gone.Add(id);
            foreach (long id in gone)
            {
                _shown[id].Label.QueueFree();
                _shown.Remove(id);
            }
        }
    }

    /// <summary>Muffled pick knocks from the portal of every mine with workers inside (near the camera).</summary>
    void Knock()
    {
        var cam = _view.Rig?.Camera;
        foreach (var (id, s) in _shown)
        {
            if (s.Count <= 0 || _time < s.NextKnock) continue;
            double gap = KnockMin + _rng.NextDouble() * (KnockMax - KnockMin);
            s.NextKnock = _time + gap / Math.Sqrt(s.Count);
            var b = _buildings.Get(id);
            if (b == null || !MineRules.IsMine(BuildingDatabase.Get(b.Def))) continue; // 0.15: the mill's miller works inside too, without picks
            var at = PortalPos(b);
            if (cam != null && cam.GlobalPosition.DistanceTo(at) > HearRadius + 40) continue;
            AudioManager.PlayAt(Sfx.MineInside, at);
            Knocks++;
        }
    }

    void Door(long mineId)
    {
        var b = _buildings.Get(mineId);
        if (b == null) return;
        AudioManager.PlayAt(Sfx.MineDoor, PortalPos(b));
        Doors++;
    }

    Vector3 Top(Building b)
    {
        var f = b.GetFootprint();
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, f.CenterX, f.CenterZ), 0f);
        float height = Mathf.Max(LabelHeight, (BuildingDatabase.Get(b.Def)?.Height ?? 0f) + 0.8f); // 0.15: above a tall mill
        return new Vector3((float)(f.CenterX - _view.OriginX), ground + height, (float)(f.CenterZ - _view.OriginZ));
    }

    Vector3 PortalPos(Building b)
    {
        var (x, z) = MineRules.Portal(b, BuildingDatabase.Get(b.Def));
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);
        return new Vector3((float)(x - _view.OriginX), ground + 1f, (float)(z - _view.OriginZ));
    }

    /// <summary>0.42: the HUD's worker symbol (head and shoulders) for the workers inside.</summary>
    static Texture2D WorkerIcon => UI.HudIcons.Worker;

    /// <summary>The symbol right of the count, as high as the text (about 0.42 m), on top of everything like the text.</summary>
    static Sprite3D NewIcon() => new()
    {
        Name = "Icon",
        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
        NoDepthTest = true,
        Shaded = false,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        RenderPriority = 1,
        Visible = false,
    };

    static void SetIcon(Sprite3D icon, Texture2D tex)
    {
        if (icon.Texture == tex || tex == null) return;
        icon.Texture = tex;
        float h = Math.Max(1, tex.GetHeight());
        icon.PixelSize = 0.42f / h;
        icon.Offset = new Vector2(tex.GetWidth() * 0.5f + h * 0.08f, 0); // right of the count, a small gap
    }

    static Label3D NewLabel() => new()
    {
        Name = "Inside",
        HorizontalAlignment = HorizontalAlignment.Right, // 0.42: the count ends at the middle, the symbol follows
        Offset = new Vector2(-6, 0),
        FontSize = 64,
        PixelSize = 0.0065f,
        OutlineSize = 12,
        Modulate = new Color(1f, 0.92f, 0.7f),
        OutlineModulate = new Color(0.1f, 0.08f, 0.05f),
        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
        NoDepthTest = true,
        Visible = false,
    };
}
