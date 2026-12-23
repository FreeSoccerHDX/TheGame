using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>0.49: child nodes by name without a new NodePath per call (each one is an object with a finalizer).</summary>
public static class NodeParts
{
    static readonly Dictionary<string, NodePath> Paths = new();

    /// <summary>The child <paramref name="name"/> (a constant name), or null. Main thread only.</summary>
    public static T Part<T>(this Node node, string name) where T : class
    {
        if (!Paths.TryGetValue(name, out var path)) Paths[name] = path = name;
        return node.GetNodeOrNull<T>(path);
    }
}

// 0.49: wheels, fires, looms and lamps. Before, every frame walked over all buildings of the town and asked each machine for its
// parts by name. Now a list of the machines is kept (made again when a building comes, goes or once a second); a machine at
// rest is touched only when its state or its model changes, a running one turns only as far as anybody can see it turn.
public partial class PowerView
{
    enum Machine { None, WaterWheel, Steam, PowerPlant, Loom, Industry, Smelter, Lamp }

    sealed class Moving
    {
        public long Id;
        public Machine Kind;
        public Node3D Model;
        public float Shown = -1f;
    }

    /// <summary>Farther from the camera than this (m) a running machine stands still in the picture.</summary>
    const float AnimateRange = 260f;

    readonly List<Moving> _moving = new();
    bool _movingStale = true;

    /// <summary>Machines and lamps in the list (tests).</summary>
    public int MovingCount => _moving.Count;

    static Machine KindOf(string def) =>
        def == PowerRules.WaterWheel ? Machine.WaterWheel
        : def == PowerRules.SteamEngine ? Machine.Steam
        : def == PowerRules.PowerPlant ? Machine.PowerPlant
        : def == CraftRules45.Weaving ? Machine.Loom
        : IndustryModels46.Is(def) ? Machine.Industry
        : SmeltRules.Is(def) ? Machine.Smelter
        : def == PowerRules.Lamp || def == PowerRules.BurnerGenerator ? Machine.Lamp : Machine.None;

    void ListMachines()
    {
        _movingStale = false;
        int n = 0;
        foreach (var b in _store.All)
        {
            var kind = KindOf(b.Def);
            if (kind == Machine.None) continue;
            if (n < _moving.Count && _moving[n].Id == b.Id && _moving[n].Kind == kind) n++; // as before: keeps its model
            else
            {
                if (n < _moving.Count) _moving.RemoveRange(n, _moving.Count - n);
                _moving.Add(new Moving { Id = b.Id, Kind = kind });
                n++;
            }
        }
        if (n < _moving.Count) _moving.RemoveRange(n, _moving.Count - n);
    }

    void AnimateMachines(double delta)
    {
        if (_movingStale) ListMachines();
        if (_moving.Count == 0) return;
        var eye = _view?.Rig?.Camera?.GlobalPosition ?? Vector3.Zero;
        foreach (var m in _moving)
        {
            var b = _store.Get(m.Id);
            if (b == null) continue;
            float state = m.Kind switch
            {
                Machine.Lamp => b.Power,
                Machine.WaterWheel or Machine.Steam or Machine.PowerPlant => b.Power > 0.5f ? 1f : 0f,
                _ => b.Food?.Working == true ? 1f : 0f,
            };
            bool turns = m.Kind != Machine.Lamp && state > 0f;
            var model = m.Model;
            if (model == null || !IsInstanceValid(model) || !model.IsInsideTree())
            {
                m.Model = model = ModelOf(b); // the model was made again (level, reload)
                if (model == null) continue;
                m.Shown = -1f;
            }
            bool changed = m.Shown != state;
            if (!changed && (!turns || model.GlobalPosition.DistanceSquaredTo(eye) > AnimateRange * AnimateRange)) continue;
            m.Shown = state;
            switch (m.Kind)
            {
                case Machine.WaterWheel:
                    if (turns && model.Part<Node3D>("Wheel") is { } wheel) wheel.RotateX((float)delta * 1.2f);
                    break;
                case Machine.Steam: SteamModels.Animate(model, turns, delta); break; // 0.16
                case Machine.PowerPlant: PowerPlantModels.Animate(model, turns, delta); break; // 0.46
                case Machine.Loom: CraftModels45.AnimateLoom(model, turns, delta); break; // 0.45
                case Machine.Industry: IndustryModels46.Animate(model, turns, delta); break; // 0.46
                case Machine.Smelter: SmeltModels.Animate(model, turns, delta); break; // 0.39 fire and smoke
                case Machine.Lamp:
                    bool on = b.Power >= 0.99f || (b.Def == PowerRules.Lamp && b.Power > 0.5f);
                    if (model.Part<OmniLight3D>("Light") is { } light)
                    {
                        light.Visible = b.Power > 0.01f;
                        light.LightEnergy = 1.6f * b.Power;
                    }
                    if (model.Part<MeshInstance3D>(b.Def == PowerRules.Lamp ? "Bulb" : "Glow") is { } bulb) bulb.MaterialOverride = on ? PowerModels.BulbOn : PowerModels.BulbOff;
                    break;
            }
        }
    }
}
