using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.46 (package B): the red flash sign over every own building that wants to work and stands still for lack of power
/// (PowerNeedRules.Stopped). Child of PowerView; checked a few times a second, the signs hover gently.
/// </summary>
public partial class PowerSigns : Node3D
{
    const double CheckSeconds = 0.25;
    readonly Dictionary<long, (Sprite3D Sign, Vector3 At)> _signs = new();
    readonly HashSet<long> _want = new();
    readonly List<long> _gone = new();
    readonly WorldView _view;
    readonly BuildingStore _store;
    Texture2D _icon;
    double _check, _time;

    public PowerSigns() { }

    public PowerSigns(WorldView view, BuildingStore store)
    {
        Name = "PowerSigns";
        (_view, _store) = (view, store);
    }

    /// <summary>Buildings with a sign now (tests).</summary>
    public int Count => _signs.Count;
    public bool Shown(long buildingId) => _signs.ContainsKey(buildingId);

    public override void _Process(double delta)
    {
        if (_store == null) return;
        _time += delta;
        if ((_check -= delta) <= 0)
        {
            _check = CheckSeconds;
            Refresh();
        }
        if (_signs.Count == 0) return;
        var bob = Vector3.Up * (0.10f * Mathf.Sin((float)_time * 2.2f));
        foreach (var (sign, at) in _signs.Values) sign.GlobalPosition = at + bob;
    }

    void Refresh()
    {
        _want.Clear();
        foreach (var b in _store.All)
        {
            if (!b.PowerDraw || VillageRules.TeamOf(b) != VillageRules.LocalTeam) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!PowerNeedRules.Stopped(b, def) || _view?.Buildings?.GetNodeOrNull<Node3D>($"Building{b.Id}") is not { } node) continue;
            _want.Add(b.Id);
            var at = node.GlobalPosition + Vector3.Up * (def.Height + 1.1f);
            if (!_signs.TryGetValue(b.Id, out var s))
            {
                var sign = new Sprite3D
                {
                    Texture = _icon ??= GD.Load<Texture2D>("res://assets/icons/no_power.png"), PixelSize = 0.011f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    Shaded = false, NoDepthTest = true, RenderPriority = 3, AlphaCut = SpriteBase3D.AlphaCutMode.Disabled, VisibilityRangeEnd = 160,
                };
                AddChild(sign);
                s = (sign, at);
            }
            _signs[b.Id] = (s.Sign, at);
        }
        if (_signs.Count == _want.Count) return;
        _gone.Clear();
        foreach (long id in _signs.Keys) if (!_want.Contains(id)) _gone.Add(id);
        foreach (long id in _gone)
        {
            _signs[id].Sign.QueueFree();
            _signs.Remove(id);
        }
    }
}
