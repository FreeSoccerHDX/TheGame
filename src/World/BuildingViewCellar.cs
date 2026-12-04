using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Cellars in the building view (level −1): buildings on −1 stand on the room floor; the terrain
/// is cut away over the cellar next to the figure (terrain shader uniforms cut_rect / cut_on):
/// over the stairs opening while the figure is above, over the whole room while it is on −1 or on
/// the cellar stairs. Level-0 buildings near the figure fade while it is in the cellar
/// (BuildingViewLevels.UpdateLevelVisibility).
/// </summary>
public partial class BuildingView
{
    /// <summary>Distance (m) from the figure to a cellar room within which its opening is cut into the terrain.</summary>
    const double CellarCutRange = 14.0;
    Vector4 _cutRect;
    bool _cutOn;

    /// <summary>True while the terrain is cut away over a whole cellar room (figure in the cellar).</summary>
    public bool CellarCutActive { get; private set; }

    float? CellarFloorUnder(Footprint f) => CellarRules.FloorAt(_store, Ground, f.CenterX, f.CenterZ);

    void UpdateCellarCut(PlayerCharacter p, bool inCellar)
    {
        bool on = false;
        bool room = false;
        Vector4 rect = default;
        if (p != null && IsInstanceValid(p))
        {
            double best = CellarCutRange;
            foreach (var (b, def) in CellarRules.All(_store))
            {
                var r = CellarRules.Room(b, def);
                double d = r.DistanceTo(p.WorldX, p.WorldZ);
                if (d >= best) continue;
                best = d;
                var f = b.GetFootprint(def);
                room = d <= 0.01 && (inCellar || (p.OnStructure && f.Contains(p.WorldX, p.WorldZ)));
                var c = room ? r : f;
                float m = room ? 0.2f : 0.02f; // the walls are 0.2 m thick
                rect = new Vector4((float)(c.X0 - _view.OriginX) - m, (float)(c.Z0 - _view.OriginZ) - m,
                    (float)(c.X1 - _view.OriginX) + m, (float)(c.Z1 - _view.OriginZ) + m);
                on = true;
            }
        }
        CellarCutActive = on && room;
        if (on == _cutOn && rect == _cutRect) return;
        _cutOn = on;
        _cutRect = rect;
        TerrainMaterials.Terrain.SetShaderParameter("cut_rect", rect);
        TerrainMaterials.Terrain.SetShaderParameter("cut_on", on ? 1f : 0f);
    }
}
