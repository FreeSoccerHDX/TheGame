using System;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// The job priorities of the town centre, directly on its tab "Arbeit" (0.39; 0.13–0.38: a popup "Arbeitsverteilung").
/// One row per job category (Holz, Stein, Nahrung, Bauen, Transport) with six choices – Aus, Sehr niedrig, Niedrig,
/// Normal, Hoch, Sehr hoch (JobRules) – and the number of workers in it. A click raises <see cref="Chosen"/>; the village
/// window sends the JobPriorityCommand and refreshes the rows from the synced priorities (JobConfigEvent), so every
/// player sees the same.
/// </summary>
public partial class JobsSection : PanelContainer
{
    readonly Button[,] _options = new Button[JobRules.CategoryCount, JobRules.MaxPriority + 1];
    readonly Label[] _counts = new Label[JobRules.CategoryCount];
    readonly Label[] _rules = new Label[JobRules.CategoryCount];
    readonly int[] _shown = new int[JobRules.CategoryCount];
    readonly int[] _ruled = new int[JobRules.CategoryCount];

    /// <summary>A choice was clicked: category, priority 0..JobRules.MaxPriority.</summary>
    public event Action<JobCategory, int> Chosen;
    /// <summary>0.49: "Zur Forschung" below worker level 2 (the priorities do nothing yet).</summary>
    public event Action ResearchRequested;

    readonly VBoxContainer _table;
    readonly HBoxContainer _lock;
    /// <summary>0.49: the table is grey because the workers do not choose work themselves yet (tests).</summary>
    public bool Locked => _lock.Visible;
    /// <summary>0.49: screen rectangle of "Zur Forschung" (tests).</summary>
    public Rect2 ResearchRect => UiReveal.Rect(_lock.GetChild<Button>(1));

    /// <summary>Screen rectangle of one choice (tests click it).</summary>
    public Rect2 OptionRect(JobCategory c, int priority) => UiReveal.Rect(_options[(int)c, Math.Clamp(priority, 0, JobRules.MaxPriority)]);

    /// <summary>Number of choices per category (tests: 6).</summary>
    public int OptionCount => _options.GetLength(1);

    /// <summary>The rows are on the screen (tests).</summary>
    public bool Shown => IsVisibleInTree();

    public JobsSection()
    {
        Name = "JobsSection";
        MouseFilter = MouseFilterEnum.Pass;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var rows = CraftingStyle.Quiet(UiTheme.VBox(8));
        AddChild(rows);
        _lock = CraftingStyle.Quiet(UiTheme.HBox(12));
        _lock.Visible = false;
        var why = CraftingStyle.Text($"Die Priorität wirkt erst ab Arbeiter-{IntelligenceRules.LevelText(IntelligenceRules.BoardLevel)}. Bis dahin tun Arbeiter nur, was du ihnen befiehlst.", 14, UiTheme.Warning);
        why.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        why.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _lock.AddChild(why);
        var research = CraftingStyle.SmallButton("Zur Forschung", 140, 32, 14);
        research.Name = "JobsResearch";
        research.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        research.Pressed += () => ResearchRequested?.Invoke();
        _lock.AddChild(research);
        rows.AddChild(_lock);
        _table = CraftingStyle.Quiet(UiTheme.VBox(8));
        rows.AddChild(_table);
        for (int i = 0; i < JobRules.CategoryCount; i++)
        {
            var cat = (JobCategory)i;
            var row = CraftingStyle.Quiet(UiTheme.HBox(6));
            var name = CraftingStyle.Text(JobRules.NameOf(cat), 15, UiTheme.Text, bold: true);
            name.CustomMinimumSize = new Vector2(84, 0);
            row.AddChild(name);
            for (int p = 0; p <= JobRules.MaxPriority; p++)
            {
                int prio = p;
                var b = CraftingStyle.SmallButton(JobRules.PriorityText(p), p == 0 ? 52 : 88, 28, 13);
                b.Name = $"Job_{JobRules.KeyOf(cat)}_{p}";
                b.TooltipText = $"{JobRules.NameOf(cat)}: {JobRules.PriorityText(p)}";
                b.Pressed += () => Chosen?.Invoke(cat, prio);
                _options[i, p] = b;
                row.AddChild(b);
            }
            // 0.49: a rule that holds right now decides instead of the choice: said in the row it changes
            var rule = CraftingStyle.Text("", 13, UiTheme.Warning, bold: true);
            rule.Name = $"Rule_{JobRules.KeyOf(cat)}";
            rule.CustomMinimumSize = new Vector2(56, 0);
            rule.MouseFilter = MouseFilterEnum.Pass;
            _rules[i] = rule;
            row.AddChild(rule);
            var count = CraftingStyle.Text("0 Arbeiter", 13, UiTheme.TextDim);
            count.CustomMinimumSize = new Vector2(86, 0);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            _counts[i] = count;
            row.AddChild(count);
            _table.AddChild(row);
            _shown[i] = _ruled[i] = -1;
        }
        var hint = CraftingStyle.Text("Ab Arbeiter-Stufe 2 suchen sich untätige Arbeiter selbst Arbeit – bei höherer Priorität öfter. "
            + "„Aus“: niemand übernimmt diese Arbeit von selbst. Ist das Lager voll, warten sie (zählen als untätig).", 12, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(640, 0);
        rows.AddChild(hint);
    }

    /// <summary>What holds in every row ("Holz Sehr hoch (Regel) · Stein Aus · …"; tests).</summary>
    public string EffectiveText => string.Join(" · ", Enumerable.Range(0, JobRules.CategoryCount).Select(i =>
        $"{JobRules.NameOf((JobCategory)i)} {JobRules.PriorityText(Math.Max(0, _ruled[i] >= 0 ? _ruled[i] : _shown[i]))}{(_rules[i].Text.Length > 0 ? " " + _rules[i].Text : "")}"));

    /// <summary>
    /// Shows the current priorities and worker counts; <paramref name="ruled"/> = priority a holding rule sets instead (-1 =
    /// none); <paramref name="enabled"/> = commands can be sent, <paramref name="level"/> = the clan's worker level (0.49: below
    /// 2 the table is grey and says why).
    /// </summary>
    public void ShowState(int[] priorities, int[] counts, int[] ruled, bool enabled, int level)
    {
        bool locked = !IntelligenceRules.UsesBoard(level);
        _lock.Visible = locked;
        _table.Modulate = locked ? new Color(1, 1, 1, 0.45f) : Colors.White;
        enabled &= !locked;
        for (int i = 0; i < JobRules.CategoryCount; i++)
        {
            int cur = Math.Clamp(priorities[i], 0, JobRules.MaxPriority);
            for (int p = 0; p <= JobRules.MaxPriority; p++) _options[i, p].Disabled = !enabled;
            _counts[i].Text = counts[i] == 1 ? "1 Arbeiter" : $"{counts[i]} Arbeiter";
            if (_shown[i] == cur && _ruled[i] == ruled[i]) continue;
            _shown[i] = cur;
            _ruled[i] = ruled[i];
            string name = JobRules.NameOf((JobCategory)i);
            _rules[i].Text = ruled[i] >= 0 ? "(Regel)" : "";
            _rules[i].TooltipText = ruled[i] >= 0 ? $"Eine Arbeiterregel setzt die Priorität von „{name}“ gerade auf „{JobRules.PriorityText(ruled[i])}“.\nDeine Wahl gilt wieder, wenn die Regel nicht mehr greift." : "";
            for (int p = 0; p <= JobRules.MaxPriority; p++)
            {
                Style(_options[i, p], p, p == cur);
                if (p == ruled[i]) _options[i, p].AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.30f, 0.24f, 0.10f), 5, UiTheme.Warning, 2, 6, 2));
            }
        }
    }

    static void Style(Button b, int p, bool on)
    {
        if (on)
        {
            var bg = p == 0 ? new Color(0.30f, 0.20f, 0.18f) : UiTheme.Accent.Lerp(UiTheme.Positive, (p - 1) / (float)(JobRules.MaxPriority - 1) * 0.6f).Darkened(0.15f);
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(bg, 5, UiTheme.Text with { A = 0.7f }, 1, 6, 2));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(bg.Lightened(0.1f), 5, UiTheme.Text, 1, 6, 2));
            b.AddThemeColorOverride("font_color", UiTheme.Text);
            b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
            // 0.52.1: only a look from afar: the choice stays readable
            b.AddThemeStyleboxOverride("disabled", UiTheme.Box(bg.Darkened(0.25f), 5, UiTheme.Text with { A = 0.4f }, 1, 6, 2));
            b.AddThemeColorOverride("font_disabled_color", UiTheme.Text with { A = 0.85f });
        }
        else
        {
            b.AddThemeStyleboxOverride("disabled", UiTheme.Box(new Color(0.12f, 0.21f, 0.27f, 0.35f), 5, new Color(1, 1, 1, 0.03f), 1, 6, 2));
            b.AddThemeColorOverride("font_disabled_color", UiTheme.TextDim with { A = 0.5f });
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.12f, 0.21f, 0.27f), 5, new Color(1, 1, 1, 0.06f), 1, 6, 2));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(0.17f, 0.32f, 0.41f), 5, UiTheme.AccentHover, 1, 6, 2));
            b.AddThemeColorOverride("font_color", UiTheme.TextDim);
            b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
        }
    }
}
