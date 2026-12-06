using Godot;

namespace ModularSandbox.World;

// 0.34 military control: the hero carries the rally flag of a troop building while the player moves it (UnitControlTroops.cs).
// A pole in the right hand (along +Y from the wrist, so it stands up past the shoulder) with a cloth at its top; the tool is hidden meanwhile.
public partial class CharacterModel
{
    Node3D _carriedFlag;

    /// <summary>True while the rally flag is shown in the hand (tests).</summary>
    public bool CarriesFlag => _carriedFlag?.Visible == true;

    /// <summary>Shows or hides the rally flag in the right hand.</summary>
    public void SetCarriedFlag(bool on)
    {
        if (_hand == null) return;
        if (on && _carriedFlag == null)
        {
            _carriedFlag = new Node3D { Name = "RallyFlag" };
            Part(_carriedFlag, new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 1.7f, RadialSegments = 6, Rings = 1 }, Wood, 0f, 0.5f, 0f);
            Part(_carriedFlag, new BoxMesh { Size = new Vector3(0.02f, 0.34f, 0.5f) }, new Color(1f, 0.78f, 0.25f), 0f, 1.15f, 0.26f);
            Part(_carriedFlag, new SphereMesh { Radius = 0.035f, Height = 0.07f, RadialSegments = 6, Rings = 3 }, new Color(0.95f, 0.76f, 0.26f), 0f, 1.37f, 0f);
            _hand.AddChild(_carriedFlag);
        }
        if (_carriedFlag != null) _carriedFlag.Visible = on;
        if (_activeTool != null) _activeTool.Visible = !on;
    }
}
