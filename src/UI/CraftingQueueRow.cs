using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>One job of the queue: icon, name and count, progress of the running unit, cancel button.</summary>
public partial class CraftingQueueRow : PanelContainer
{
    public const float Height = 48;

    readonly Label _name;
    readonly Label _time;
    readonly ProgressBar _bar;
    readonly Label _waiting;

    public int Index { get; }
    public CraftJob Job { get; private set; }
    public Button Cancel { get; }

    public CraftingQueueRow(int index, CraftJob job, Action<int> cancel)
    {
        Index = index;
        Job = job;
        MouseFilter = MouseFilterEnum.Pass;
        CustomMinimumSize = new Vector2(0, Height);
        AddThemeStyleboxOverride("panel", UiTheme.Box(index == 0 ? new Color(0.10f, 0.175f, 0.225f) : new Color(0.075f, 0.13f, 0.17f), 6, new Color(1, 1, 1, 0.05f), 1, 7, 5));

        var h = CraftingStyle.Quiet(UiTheme.HBox(10));
        AddChild(h);
        var recipe = RecipeDatabase.Get(job.RecipeId);
        h.AddChild(CraftingStyle.Icon(recipe?.MainOutput, 34));

        var v = CraftingStyle.Quiet(UiTheme.VBox(3));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        v.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(v);
        var top = CraftingStyle.Quiet(UiTheme.HBox(6));
        v.AddChild(top);
        _name = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        CraftingStyle.Ellipsis(_name);
        top.AddChild(_name);
        _time = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _time.HorizontalAlignment = HorizontalAlignment.Right;
        top.AddChild(_time);

        _bar = UiTheme.WorkBar(0, 8);
        _bar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _bar.Visible = index == 0;
        v.AddChild(_bar);
        _waiting = CraftingStyle.Text("wartet", 12, UiTheme.TextDim);
        _waiting.Visible = index != 0;
        v.AddChild(_waiting);

        Cancel = CraftingStyle.SmallButton("×", 30, 30, 18);
        Cancel.TooltipText = index == 0 ? "Abbrechen (nichts geht verloren)" : "Aus der Warteschlange nehmen";
        Cancel.Pressed += () => cancel?.Invoke(Index);
        h.AddChild(Cancel);
        SetJob(job, 0);
    }

    /// <summary>Texts and progress at game time <paramref name="now"/>.</summary>
    public void SetJob(CraftJob job, double now)
    {
        Job = job;
        var recipe = RecipeDatabase.Get(job.RecipeId);
        string name = recipe?.DisplayName ?? job.RecipeId;
        _name.Text = job.Count > 1 ? $"{name} · noch {job.Count}" : name;
        UpdateProgress(now);
    }

    public void UpdateProgress(double now)
    {
        if (Index == 0)
        {
            _bar.Value = Job.Progress(now);
            _time.Text = Job.Count > 1
                ? $"{CraftingStyle.Seconds(Job.UnitSecondsLeft(now))} · gesamt {CraftingStyle.Seconds(Job.TotalSecondsLeft(now))}"
                : CraftingStyle.Seconds(Job.UnitSecondsLeft(now));
        }
        else
        {
            _time.Text = CraftingStyle.Seconds(Job.Count * Job.Duration);
        }
    }

    public double Progress => _bar.Value;
}
