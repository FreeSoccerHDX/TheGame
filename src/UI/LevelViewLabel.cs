using Godot;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// Small HUD label of the level view filter (stage 11): „Ansicht: bis Ebene 0“ while a filter is
/// on, and for a moment after every change (also back to „Alle Ebenen“).
/// </summary>
public partial class LevelViewLabel : Label
{
    const ulong ShowAfterChangeMsec = 2500;

    public LevelViewLabel()
    {
        Name = "LevelView";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.CenterTop);
        GrowHorizontal = GrowDirection.Both;
        OffsetTop = 52;
        HorizontalAlignment = HorizontalAlignment.Center;
        AddThemeFontSizeOverride("font_size", 15);
        AddThemeColorOverride("font_color", UiTheme.Text);
        AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        AddThemeConstantOverride("outline_size", 4);
        Visible = false;
    }

    public override void _Process(double delta)
    {
        ulong changed = BuildingView.FilterChangedMsec;
        bool show = BuildingView.Filter != BuildingView.LevelFilter.All
            || (changed > 0 && Time.GetTicksMsec() - changed < ShowAfterChangeMsec);
        if (show) Text = BuildingView.FilterText;
        if (Visible != show) Visible = show;
    }
}
