using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.46 (package B): the town centre's tab "Strom": production, use and bottleneck of every power network of the own clan
/// (PowerOverview), the worst first, each with a bar and "Zeigen" (the camera pans there like a click on a warning).
/// The VillageWindow creates it, shows the tab button once the clan owns a power building and calls <see cref="Show"/>.
/// </summary>
public partial class PowerOverviewTab : ScrollContainer
{
    /// <summary>Pans the camera to a place (set by Main, MainPower46.cs).</summary>
    public static Action<double, double> Jump { get; set; }

    const int MaxRows = 20;
    readonly Label _sum, _rest;
    readonly VBoxContainer _rows;
    readonly List<Row> _list = new();

    sealed class Row
    {
        public PanelContainer Box;
        public Label Title, Numbers, Problem;
        public ProgressBar Bar;
        public Button Show;
        public StyleBoxFlat Fill;
        public double X, Z;
    }

    public PowerOverviewTab()
    {
        Name = "PagePower";
        HorizontalScrollMode = ScrollMode.Disabled;
        MouseFilter = MouseFilterEnum.Pass;
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(col);
        _sum = CraftingStyle.Text("", 16, UiTheme.Text, bold: true);
        col.AddChild(_sum);
        var rule = CraftingStyle.Text("Zuerst werden Gebäude versorgt, die Strom brauchen (hohe Priorität zuerst). Den Rest teilen sich Mühle, Sägewerk und Lampen.", 13, UiTheme.TextDim);
        rule.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(rule);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(6));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        col.AddChild(_rows);
        _rest = CraftingStyle.Text("", 13, UiTheme.TextDim);
        col.AddChild(_rest);
    }

    /// <summary>The team owns something of the power system (then the tab exists).</summary>
    public static bool Useful(int team, IEnumerable<Building> all) =>
        all != null && all.Any(b => VillageRules.TeamOf(b) == team && PowerRules.IsPowerNode(BuildingDatabase.Get(b.Def)) && !PowerRules.IsIndustry(BuildingDatabase.Get(b.Def)));

    public string SumText => _sum.Text;
    /// <summary>The shown networks: title, numbers, bottleneck and the button (tests).</summary>
    public List<(string Title, string Numbers, string Problem, Button Show)> Rows =>
        _list.Where(r => r.Box.Visible).Select(r => (r.Title.Text, r.Numbers.Text, r.Problem.Text, r.Show)).ToList();

    public void Show(WorldSession session, int team)
    {
        var nets = PowerOverview.Of(team, session?.Buildings?.All);
        int stopped = nets.Sum(n => n.Stopped.Count);
        _sum.Text = nets.Count == 0 ? "Noch kein Stromnetz"
            : $"{Plural.Text(nets.Count, "{0} Stromnetz", "{0} Stromnetze")} · Erzeugung {nets.Sum(n => n.Supply):0} kW · Verbrauch {nets.Sum(n => n.Demand):0} kW"
              + (stopped > 0 ? Plural.Text(stopped, " · {0} Gebäude steht still", " · {0} Gebäude stehen still") : "");
        _sum.AddThemeColorOverride("font_color", stopped > 0 ? UiTheme.Danger : UiTheme.Text);
        while (_list.Count < Math.Min(nets.Count, MaxRows)) _list.Add(NewRow());
        for (int i = 0; i < _list.Count; i++)
        {
            var r = _list[i];
            r.Box.Visible = i < nets.Count;
            if (!r.Box.Visible) continue;
            var n = nets[i];
            r.Title.Text = $"Netz {i + 1} · {n.Name}" + (n.Ids.Count > 1 ? $" und {n.Ids.Count - 1} weitere" : "");
            r.Numbers.Text = PowerOverview.Numbers(n);
            r.Problem.Text = PowerOverview.Bottleneck(n);
            var color = n.Level == 2 ? UiTheme.Danger : n.Level == 1 ? UiTheme.Warning : UiTheme.Positive;
            r.Problem.AddThemeColorOverride("font_color", color);
            r.Fill.BgColor = color;
            r.Bar.Value = n.Supply <= 0 ? n.Demand > 0 ? 1 : 0 : Math.Clamp(n.Demand / n.Supply, 0, 1);
            (r.X, r.Z) = n.Focus == null ? (double.NaN, double.NaN) : Centre(n.Focus);
            r.Show.Disabled = !double.IsFinite(r.X);
        }
        _rest.Visible = nets.Count > MaxRows;
        _rest.Text = $"… und {nets.Count - MaxRows} weitere Netze";
    }

    static (double, double) Centre(Building b)
    {
        var f = b.GetFootprint();
        return (f.CenterX, f.CenterZ);
    }

    Row NewRow()
    {
        var r = new Row { Box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, SizeFlagsHorizontal = SizeFlags.ExpandFill } };
        r.Box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        _rows.AddChild(r.Box);
        var line = CraftingStyle.Quiet(UiTheme.HBox(10));
        r.Box.AddChild(line);
        var col = CraftingStyle.Quiet(UiTheme.VBox(3));
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(col);
        col.AddChild(r.Title = CraftingStyle.Text("", 15, UiTheme.Text, bold: true));
        col.AddChild(r.Numbers = CraftingStyle.Text("", 14, UiTheme.TextDim));
        r.Bar = UiTheme.WorkBar(300, 10);
        r.Bar.MaxValue = 1;
        r.Bar.Step = 0.001;
        r.Bar.MouseFilter = MouseFilterEnum.Pass;
        r.Bar.TooltipText = "Wie viel von der Erzeugung gebraucht wird";
        r.Bar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        r.Fill = UiTheme.Box(UiTheme.Positive, 5, null, 0, 0, 0);
        r.Bar.AddThemeStyleboxOverride("fill", r.Fill);
        col.AddChild(r.Bar);
        col.AddChild(r.Problem = CraftingStyle.Text("", 14, UiTheme.Positive));
        r.Problem.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        r.Show = CraftingStyle.SmallButton("Zeigen", 90, 32, 14);
        r.Show.TooltipText = "Kamera zu diesem Netz schwenken";
        r.Show.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        r.Show.Pressed += () =>
        {
            AudioManager.Play(Sfx.UiClick);
            Jump?.Invoke(r.X, r.Z);
        };
        line.AddChild(r.Show);
        return r;
    }
}
