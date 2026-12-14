using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Building window of forester, field and well: what the ground of the region means for them ("Boden: Savanne – Bäume
/// wachsen sehr langsam (25 %)"), orange where it is poor (BiomeRules.BuildingLine).
/// </summary>
public partial class GroundSection : PanelContainer, IBuildingWindowSection
{
    static readonly Color Poor = new(1f, 0.72f, 0.35f);
    readonly Label _line;

    /// <summary>Biome at a world position (Main.BindBiomes); null = no line.</summary>
    public static Func<double, double, Biome> BiomeAt { get; set; }
    /// <summary>The section shown last (tests).</summary>
    public static GroundSection Last { get; private set; }
    public string LineText => Visible ? _line.Text : "";

    public static void Register() => BuildingWindowSections.Register(() => new GroundSection());

    public GroundSection()
    {
        Name = "Ground";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        _line = CraftingStyle.Text("", 14, UiTheme.Text);
        _line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _line.CustomMinimumSize = new Vector2(230, 0);
        AddChild(_line);
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        bool bad = false;
        string text = b == null || def == null || BiomeAt == null ? null : BiomeRules.BuildingLine(def.Id, BiomeAt(b.X, b.Z), out bad);
        Visible = text != null;
        if (text == null) return;
        Last = this;
        _line.Text = text;
        _line.AddThemeColorOverride("font_color", bad ? Poor : UiTheme.Text);
    }
}
