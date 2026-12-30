using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.52.1: the preview models. Most kinds are copies (ModelStore49.cs, below 1 ms); houses with levels, mines and models with
// moving parts were built anew at every choice in the build menu (15–35 ms), and the first preview of a session also waited
// for its shaders (up to 190 ms). These models are now built once, kept for the next choice and drawn once behind the
// loading screen.
public partial class BuildingView
{
    /// <summary>Preview models with the preview's look, by building id; out of the tree while not in the hand.</summary>
    readonly Dictionary<string, Node3D> _ghostModels = new();
    Node3D _ghostWarm;

    /// <summary>The preview model of a kind that cannot be copied.</summary>
    Node3D KeptGhost(BuildingDef def)
    {
        if (!_ghostModels.TryGetValue(def.Id, out var model) || !IsInstanceValid(model))
        {
            model = CreateModel(def);
            ApplyGhostMaterial(model);
            _ghostModels[def.Id] = model;
        }
        model.GetParent()?.RemoveChild(model);
        return model;
    }

    /// <summary>Takes the kept model out of a preview before that is freed.</summary>
    void KeepGhostModel()
    {
        foreach (var child in _ghost.GetChildren())
            if (child is Node3D n && _ghostModels.ContainsValue(n)) _ghost.RemoveChild(n);
    }

    void GhostMaterials()
    {
        _ghostMaterial ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        _ghostTint ??= (StandardMaterial3D)_ghostMaterial.Duplicate();
        _ghostEdge ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    }

    /// <summary>Small jobs for the loading screen: every preview model that is no copy, and one that is, stand around the hero until <see cref="EndGhostWarmUp"/>.</summary>
    public IEnumerable<Action> GhostWarmUp()
    {
        if (DisplayServer.GetName() == "headless") yield break;
        yield return () =>
        {
            GhostMaterials();
            _ghostWarm = new Node3D { Name = "GhostWarmUp" };
            AddChild(_ghostWarm);
            if (_view?.Player is { } p) _ghostWarm.GlobalPosition = p.GlobalPosition;
            foreach (var material in new Material[] { _ghostMaterial, _ghostEdge })
                _ghostWarm.AddChild(new MeshInstance3D { Mesh = new BoxMesh(), MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        };
        foreach (var def in BuildingDatabase.All.Where(d => ModelStore.NeedsOwn(d) && !RampRules.IsRamp(d) && !WayRules.IsLevelSite(d) && !DefenseRules.IsGate(d)).ToList())
            yield return () => _ghostWarm.AddChild(KeptGhost(def));
        yield return () =>
        {
            if (!ModelStore.Ready || BuildingDatabase.All.FirstOrDefault(d => !ModelStore.NeedsOwn(d)) is not { } plain || ModelStore.Copy(plain) is not { } copy) return;
            ApplyGhostMaterial(copy);
            _ghostWarm.AddChild(copy);
        };
        // Whole previews with foundation, entrance, frame and wires: a house, a way and stairs have parts of their own kinds.
        foreach (string id in new[] { "building.house", "building.path", "building.stairs" })
            if (BuildingDatabase.Get(id) is { } def && _view?.Player is { } hero)
                yield return () =>
                {
                    ShowGhost(def, (int)hero.WorldX + 2, (int)hero.WorldZ + 2, 0, true);
                    var look = (Node3D)_ghost.Duplicate();
                    HideGhost();
                    AddChild(look);
                    look.Reparent(_ghostWarm);
                    look.Visible = true;
                    WarmSite(def);
                };
    }

    /// <summary>The loading screen goes: the models leave the picture and wait for the build menu.</summary>
    public void EndGhostWarmUp()
    {
        if (_ghostWarm == null) return;
        foreach (var model in _ghostModels.Values)
            if (model.GetParent() == _ghostWarm) _ghostWarm.RemoveChild(model);
        _ghostWarm.QueueFree();
        _ghostWarm = null;
    }

    void FreeGhostModels()
    {
        foreach (var model in _ghostModels.Values)
            if (IsInstanceValid(model) && model.GetParent() == null) model.Free(); // else it goes with its parent
        _ghostModels.Clear();
    }
}
