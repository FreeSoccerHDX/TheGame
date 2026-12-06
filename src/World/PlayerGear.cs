namespace ModularSandbox.World;

// 0.34 (agent D): what the first-person hotbar (UI/GearHotbar.cs) needs to animate the held item.
public partial class PlayerCharacter
{
    /// <summary>Phase (0..1) of the current work swing or attack (0 while idle).</summary>
    public float WorkPhase => _working ? _phase : 0f;
    /// <summary>The tool class shown in the hero's hand right now (null = none).</summary>
    public string ToolShown => _toolShown;
}
