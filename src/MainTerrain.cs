using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.14 terrain edits (ramps) in the game flow: the authority side hands the session's edit store to the
// rules and to the generator (so every height query sees finished ramps), every game shows planned ramps
// and rebuilds the terrain under finished ones (RampView).
public partial class Main
{
    RampView _rampView;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage): the edits of the save apply.</summary>
    void InitTerrain(GameAuthority authority, WorldSession session, WorldGenerator gen)
    {
        session.Terrain ??= new TerrainEditStore();
        authority.Terrain = session.Terrain;
        gen.Edits = session.Terrain;
        authority.RampFinished -= OnRampFinished;
        authority.RampFinished += OnRampFinished;
        int done = 0;
        foreach (var e in session.Terrain.All) if (e.Done) done++;
        GD.Print($"[ramp] terrain edits: {session.Terrain.Count} ({done} finished)");
    }

    static void OnRampFinished(TerrainEdit e, int stone) =>
        GD.Print(System.FormattableString.Invariant($"[ramp] finished {e}, {e.Cut:0} m³ dug, {e.Fill:0} m³ filled, stone +{stone}"));

    /// <summary>A game started (BindVillage): planned ramps are shown, finished ones rebuild the terrain they touch.</summary>
    void BindTerrain()
    {
        if (_rampView != null && IsInstanceValid(_rampView)) _rampView.QueueFree();
        _rampView = null;
        if (_world == null || _session == null) return;
        var store = _world.Generator?.Edits ?? _session.Terrain;
        _rampView = new RampView { Name = "Ramps" };
        _world.AddChild(_rampView);
        _rampView.Bind(_world, store);
    }
}
