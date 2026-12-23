using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.49 light in the village at night: the windows glow by themselves (NightGlass49.cs); a small pool of real lights
// without shadows stands at the lanterns and in front of the inhabited houses next to the camera. The pool is as big as
// the graphics preset allows, moves with the view and fades its lights in and out, so nothing pops.
public partial class BuildingView
{
    const string Lantern = "building.deco_lantern";
    /// <summary>Lights end so far from the camera's focus (m); farther only the windows glow.</summary>
    const float LightReach = 110f;
    /// <summary>A house counts four times as far as a lantern: the lanterns get their light first.</summary>
    const float HouseHandicap = 2f;

    sealed class PoolLight
    {
        public OmniLight3D Node;
        public long Building; // 0 = free
        public float Energy, Target;
    }

    readonly List<PoolLight> _pool = new();
    readonly HashSet<long> _homes = new();
    readonly Dictionary<long, float> _litShown = new();
    readonly List<(float Distance, long Id)> _wanted = new();
    readonly HashSet<long> _wantedIds = new();
    Node3D _lightRoot;
    double _lightTimer, _homeTimer;
    long _lightOriginX, _lightOriginZ;

    /// <summary>Who lives where (the session's units); null = every house counts as inhabited.</summary>
    public UnitStore Residents { get; set; }
    /// <summary>Lights shining now (tests).</summary>
    public int NightLights { get; private set; }
    /// <summary>Somebody lives in the house, as far as the windows are concerned (tests).</summary>
    public bool Inhabited(long id) => Residents == null || _homes.Contains(id);
    /// <summary>Houses counted as inhabited in any case (tour pictures).</summary>
    public readonly HashSet<long> AlwaysLit = new();

    void UpdateNightLights(double delta)
    {
        float night = NightGlass.Night;
        if (night <= 0.01f && NightLights == 0 && _pool.TrueForAll(p => p.Building == 0)) return;
        _homeTimer -= delta;
        _lightTimer -= delta;
        if (_homeTimer <= 0)
        {
            _homeTimer = 1.0;
            FindHomes();
        }
        bool moved = _lightOriginX != _view.OriginX || _lightOriginZ != _view.OriginZ;
        if (_lightTimer <= 0 || moved)
        {
            _lightTimer = 0.25;
            (_lightOriginX, _lightOriginZ) = (_view.OriginX, _view.OriginZ);
            ChooseLights(night);
        }
        int on = 0;
        foreach (var p in _pool)
        {
            if (p.Building == 0) continue;
            p.Energy = Mathf.MoveToward(p.Energy, p.Target, (float)delta * 2.5f);
            float energy = p.Energy * night;
            p.Node.LightEnergy = energy;
            p.Node.Visible = energy > 0.01f;
            if (p.Node.Visible) on++;
            if (p.Target <= 0f && p.Energy <= 0f) p.Building = 0;
        }
        NightLights = on;
    }

    /// <summary>Houses with somebody who sleeps there; the windows of the others stay dark.</summary>
    void FindHomes()
    {
        _homes.Clear();
        foreach (long id in AlwaysLit) _homes.Add(id);
        if (Residents != null)
            foreach (var u in Residents.All)
            {
                if (u.Home != 0) _homes.Add(u.Home);
                else if (u.SleptAt != 0) _homes.Add(u.SleptAt);
            }
        foreach (var (b, node) in _nodes.Values)
        {
            if (b.Construction != null || !SleepRules.IsHouse(BuildingDatabase.Get(b.Def))) continue;
            float lit = Inhabited(b.Id) ? 1f : 0f;
            if (_litShown.TryGetValue(b.Id, out float shown) && shown == lit) continue;
            _litShown[b.Id] = lit;
            NightGlass.SetLit(node, lit);
        }
    }

    void ChooseLights(float night)
    {
        int max = GraphicsQuality.Current.NightLights;
        var focus = _view.Rig != null ? _view.Rig.Focus - GlobalPosition : Vector3.Zero;
        _wanted.Clear();
        if (night > 0.01f && max > 0)
            foreach (var (b, node) in _nodes.Values)
            {
                if (b.Construction != null) continue;
                bool lantern = b.Def == Lantern;
                if (!lantern && (!SleepRules.IsHouse(BuildingDatabase.Get(b.Def)) || !Inhabited(b.Id))) continue;
                float d = (node.Position - focus).Length();
                if (d < LightReach) _wanted.Add((lantern ? d : d * HouseHandicap, b.Id));
            }
        _wanted.Sort();
        if (_wanted.Count > max) _wanted.RemoveRange(max, _wanted.Count - max);
        _wantedIds.Clear();
        foreach (var (_, id) in _wanted) _wantedIds.Add(id);
        foreach (var p in _pool)
        {
            if (p.Building == 0) continue;
            bool keep = _wantedIds.Remove(p.Building) && _nodes.TryGetValue(p.Building, out var e) && PutLight(p, e.Building, e.Node);
            if (!keep) p.Target = 0f;
        }
        foreach (long id in _wantedIds)
        {
            var p = _pool.Find(x => x.Building == 0);
            if (p == null)
            {
                if (_pool.Count >= max + 8) break; // some may still fade out
                if (_lightRoot == null) AddChild(_lightRoot = new Node3D { Name = "NightLights" });
                p = new PoolLight
                {
                    Node = new OmniLight3D
                    {
                        ShadowEnabled = false, LightSpecular = 0.15f, OmniAttenuation = 1.25f, LightColor = new Color(1f, 0.62f, 0.28f), Visible = false, LightEnergy = 0f,
                        DistanceFadeEnabled = true, DistanceFadeBegin = 130f, DistanceFadeLength = 60f, DistanceFadeShadow = 50f,
                    },
                };
                _lightRoot.AddChild(p.Node);
                _pool.Add(p);
            }
            var (b, node) = _nodes[id];
            p.Building = id;
            p.Energy = 0f;
            PutLight(p, b, node);
        }
    }

    /// <summary>At the lantern's lamp, or in front of the house's door.</summary>
    static bool PutLight(PoolLight p, Building b, Node3D node)
    {
        if (b.Def == Lantern)
        {
            var model = node.GetNodeOrNull<Node3D>("Model");
            p.Node.Position = node.Transform * ((model?.Transform ?? Transform3D.Identity) * new Vector3(0f, 1.6f, -0.42f));
            p.Node.OmniRange = 7.5f;
            p.Target = 2.4f;
            return true;
        }
        var def = BuildingDatabase.Get(b.Def);
        if (def == null) return false;
        p.Node.Position = node.Transform * new Vector3(0f, 1.5f, -def.SizeZ * 0.5f - 0.9f);
        p.Node.OmniRange = 4.5f + def.SizeX * 0.35f;
        p.Target = 1.5f;
        return true;
    }
}
