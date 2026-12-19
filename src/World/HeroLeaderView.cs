using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.45 the hero as leader in the world (rules: HeroLeader45.cs): a faint dashed ring on the ground around every hero of
/// the own clan who has soldiers in his aura, and while one of his orders works (HeroOrderEvent) a stronger ring in the
/// order's colour with "Angriff! 8 s" over him. Child of the WorldView, made by Main.BindHeroSkills.
/// </summary>
public partial class HeroLeaderView : Node3D
{
    const int Dashes = 40;

    sealed class Shown
    {
        public MultiMeshInstance3D Ring;
        public StandardMaterial3D Mat;
        public Label3D Label;
        public double X = double.NaN, Z, OriginX, OriginZ;
        public string Order;
        public double Until;
        public bool Troops;
    }

    readonly Dictionary<int, Shown> _heroes = new();
    WorldView _view;
    IGameActions _actions;
    double _scan;

    /// <summary>Orders heard from the server (tests).</summary>
    public int OrdersHeard { get; private set; }

    public static HeroLeaderView Find(WorldView view) => view?.GetNodeOrNull<HeroLeaderView>("HeroLeader");

    public static HeroLeaderView Ensure(WorldView view)
    {
        if (view?.Session == null) return null;
        var v = Find(view);
        if (v != null) return v;
        v = new HeroLeaderView { Name = "HeroLeader", _view = view, _actions = view.Session.Actions };
        if (v._actions != null) v._actions.EventReceived += v.OnEvent;
        view.AddChild(v);
        return v;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    double Now => _view.Session.Changes.Now;

    void OnEvent(GameEvent e)
    {
        if (e is not HeroOrderEvent o || LeaderRules.Order(o.Order) == null) return;
        var h = Of(o.NetId);
        (h.Order, h.Until) = (o.Order, Now + o.Seconds);
        OrdersHeard++;
        if (_view.Player != null && Math.Abs(_view.Player.WorldX - o.X) < 60 && Math.Abs(_view.Player.WorldZ - o.Z) < 60) Core.AudioManager.Play(Core.Sfx.AlarmBell);
    }

    /// <summary>The ring of a hero is shown (tests).</summary>
    public bool RingShown(int netId) => _heroes.TryGetValue(netId, out var h) && h.Ring.Visible;

    /// <summary>"Angriff! 8 s" over a hero, or "" (tests).</summary>
    public string LabelOf(int netId) => _heroes.TryGetValue(netId, out var h) && h.Label.Visible ? h.Label.Text : "";

    public static Color ColorOf(string order) => order switch
    {
        LeaderOrder.Rally => new Color(1f, 0.8f, 0.3f, 0.6f),
        LeaderOrder.Charge => new Color(1f, 0.38f, 0.25f, 0.6f),
        LeaderOrder.Hold => new Color(0.4f, 0.68f, 1f, 0.6f),
        _ => new Color(1f, 0.9f, 0.6f, 0.14f),
    };

    Shown Of(int netId)
    {
        if (_heroes.TryGetValue(netId, out var h)) return h;
        h = new Shown
        {
            Mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, AlbedoColor = ColorOf(null),
            },
            Label = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Shaded = false, FontSize = 36, OutlineSize = 10, PixelSize = 0.012f,
                OutlineModulate = new Color(0.08f, 0.06f, 0.03f, 0.9f), RenderPriority = 11, OutlineRenderPriority = 10, Visible = false,
            },
        };
        h.Ring = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.03f, 1f) }, InstanceCount = Dashes },
            MaterialOverride = h.Mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
        };
        AddChild(h.Ring);
        AddChild(h.Label);
        _heroes[netId] = h;
        return h;
    }

    public override void _Process(double delta)
    {
        using var prof = Profiler.Scope("units");
        var session = _view.Session;
        if (session?.Actions == null || _view.Player == null) return;
        int me = session.Actions.LocalNetId, team = VillageRules.LocalTeam;
        _scan -= delta;
        if (_scan <= 0)
        {
            _scan = 0.5;
            Scan(session, me, team);
        }
        foreach (var (net, h) in _heroes)
        {
            bool found = Place(net, me, team, out double x, out double z);
            bool ordering = found && h.Order != null && h.Until > Now;
            h.Ring.Visible = found && (ordering || h.Troops);
            h.Label.Visible = ordering;
            if (!h.Ring.Visible) continue;
            h.Mat.AlbedoColor = ColorOf(ordering ? h.Order : null);
            float y = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);
            if (ordering)
            {
                h.Label.Text = $"{LeaderRules.Order(h.Order)?.Name} {Math.Ceiling(h.Until - Now - 0.01):0} s";
                h.Label.Modulate = new Color(ColorOf(h.Order), 1f);
                h.Label.Position = new Vector3((float)(x - _view.OriginX), y + 2.75f, (float)(z - _view.OriginZ));
            }
            if (Math.Abs(x - h.X) + Math.Abs(z - h.Z) > 0.15 || double.IsNaN(h.X) || h.OriginX != _view.OriginX || h.OriginZ != _view.OriginZ) Lay(h, x, z);
        }
    }

    /// <summary>Which heroes of the clan have soldiers in their aura; heroes that left are dropped.</summary>
    void Scan(WorldSession session, int me, int team)
    {
        var soldiers = session.Units.All.Where(u => u.Team == team && MilitaryRules.IsSoldier(u)).ToList();
        double r = LeaderRules.Data.Radius;
        var nets = (_view.Remotes?.NetIds ?? Enumerable.Empty<int>()).Append(me).ToList();
        foreach (int net in nets)
        {
            bool near = soldiers.Count > 0 && Place(net, me, team, out double x, out double z)
                        && soldiers.Any(u => (u.X - x) * (u.X - x) + (u.Z - z) * (u.Z - z) <= r * r);
            if (near) Of(net).Troops = true;
            else if (_heroes.TryGetValue(net, out var h)) h.Troops = false;
        }
        foreach (int gone in _heroes.Keys.Where(k => !nets.Contains(k)).ToList())
        {
            _heroes[gone].Ring.QueueFree();
            _heroes[gone].Label.QueueFree();
            _heroes.Remove(gone);
        }
    }

    /// <summary>Where a hero of the own clan leads from (false: another clan, down, in a cave, not seen).</summary>
    bool Place(int net, int me, int team, out double x, out double z)
    {
        if (net == me) (x, z) = (_view.Player.WorldX, _view.Player.WorldZ);
        else
        {
            (x, z) = (0, 0);
            var r = _view.Remotes?.Get(net);
            if (r?.Info == null || r.IsDown || _view.Session.Teams.TeamOfNet(net, r.Info.PlayerId) != team || !_view.Remotes.TryGetPosition(net, out x, out z)) return false;
        }
        if (net == me && _view.Session.Vitals is { Health: <= 0 }) return false;
        return _view.Generator.Caves?.InCave(x, z) != true;
    }

    void Lay(Shown h, double x, double z)
    {
        (h.X, h.Z, h.OriginX, h.OriginZ) = (x, z, _view.OriginX, _view.OriginZ);
        double r = LeaderRules.Data.Radius;
        float length = (float)(Math.Tau * r / Dashes * 0.5);
        for (int i = 0; i < Dashes; i++)
        {
            double a = Math.Tau * i / Dashes, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
            float y = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, px, pz), 0f) + 0.12f;
            var basis = new Basis(Vector3.Up, -(float)a) * Basis.FromScale(new Vector3(1f, 1f, length));
            h.Ring.Multimesh.SetInstanceTransform(i, new Transform3D(basis, new Vector3((float)(px - _view.OriginX), y, (float)(pz - _view.OriginZ))));
        }
    }
}

public partial class RemotePlayer
{
    /// <summary>0.45: the hero lies defeated or is on his way to the town centre.</summary>
    public bool IsDown => _down || _awaitUp;
}
