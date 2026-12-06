namespace ModularSandbox.World;

// 0.34: the hero's figure for other views (the rally flag in the hand, UnitControlTroops.cs).
public partial class PlayerCharacter
{
    /// <summary>The hero's figure (null before _Ready).</summary>
    public CharacterModel HeroModel => _model;
}
