using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.45 models of the dwellings (rules: src/Game/Housing45.cs). One building, three looks by Building.Tier: the Hütte
// (low log hut with a thatched roof), the Haus (VillageModels.House, timber frame) and the Großes Haus (two floors, tiled
// roof with a dormer). The Langhaus (8×5, curved thatch on low log walls) and the Steinhaus (6×6, two floors of ashlar,
// slate roof). Same conventions as VillageModels: origin at the footprint centre on the ground, front towards −Z.
public static partial class VillageModels
{
    static StandardMaterial3D _slate;

    static StandardMaterial3D Slate => Mat(ref _slate, new Color(0.30f, 0.36f, 0.44f), 0.8f);

    static void Chimney(Node3D root, float x, float z, float bottom, float top, float side = 0.5f)
    {
        Box(root, new Vector3(side, top - bottom, side), Stone, new Vector3(x, (bottom + top) / 2, z));
        Box(root, new Vector3(side + 0.12f, 0.12f, side + 0.12f), StoneDark, new Vector3(x, top, z));
    }
}
