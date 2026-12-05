using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.13: the job distribution of the town centre as a small window of its own, opened with the button
/// "Arbeitsverteilung" of the <see cref="VillageWindow"/> (it used to be a column that was always visible).
/// One row per job category (Holz, Stein, Nahrung, Bauen, Transport) with six choices – Aus, Sehr niedrig,
/// Niedrig, Normal, Hoch, Sehr hoch (JobRules) – and the number of workers in it. A click raises
/// <see cref="Chosen"/>; the village window sends the JobPriorityCommand and refreshes the rows from the
/// synced priorities (JobConfigEvent), so every player sees the same. Child of the village window, placed
/// over its panel (<see cref="PlaceOver"/>); closes with it.
/// </summary>
public partial class JobsPopup : PanelContainer
{
    readonly Button[,] _options = new Button[JobRules.CategoryCount, JobRules.MaxPriority + 1];
    readonly Label[] _counts = new Label[JobRules.CategoryCount];
    readonly int[] _shown = new int[JobRules.CategoryCount];

    /// <summary>A choice was clicked: category, priority 0..JobRules.MaxPriority.</summary>
    public event Action<JobCategory, int> Chosen;

    public bool IsOpen => Visible;
    public Rect2 PanelRect => IsOpen ? GetGlobalRect() : new Rect2();

    /// <summary>Screen rectangle of one choice (tests click it).</summary>
    public Rect2 OptionRect(JobCategory c, int priority) => _options[(int)c, Math.Clamp(priority, 0, JobRules.MaxPriority)].GetGlobalRect();

    /// <summary>Number of choices per category (tests: 6).</summary>
    public int OptionCount => _options.GetLength(1);

    public JobsPopup()
    {
        Name = "JobsPopup";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.AccentHover with { A = 0.35f }, 1, 0, 0), 18, 0.5f));
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        var title = CraftingStyle.Text("Arbeitsverteilung", 22, UiTheme.Text, bold: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.Name = "Close";
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(box);
        var rows = CraftingStyle.Quiet(UiTheme.VBox(8));
        box.AddChild(rows);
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
                var b = CraftingStyle.SmallButton(JobRules.PriorityText(p), p == 0 ? 52 : 96, 28, 13);
                b.Name = $"Job_{JobRules.KeyOf(cat)}_{p}";
                b.TooltipText = $"{JobRules.NameOf(cat)}: {JobRules.PriorityText(p)}";
                b.Pressed += () => Chosen?.Invoke(cat, prio);
                _options[i, p] = b;
                row.AddChild(b);
            }
            var count = CraftingStyle.Text("0 Arbeiter", 13, UiTheme.TextDim);
            count.CustomMinimumSize = new Vector2(86, 0);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            _counts[i] = count;
            row.AddChild(count);
            rows.AddChild(row);
            _shown[i] = -1;
        }
        var hint = CraftingStyle.Text("Untätige Arbeiter suchen sich selbst Arbeit – bei höherem Vorrang öfter. "
            + "„Aus“: niemand übernimmt diese Arbeit von selbst. Ist das Lager voll, warten sie (zählen als untätig).", 12, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(640, 0);
        col.AddChild(hint);
    }

    /// <summary>Centres the popup over a panel (a little below its header), kept on the screen.</summary>
    public void PlaceOver(Rect2 panel, Vector2 screen)
    {
        var size = GetCombinedMinimumSize();
        Size = size;
        var pos = new Vector2(panel.Position.X + (panel.Size.X - size.X) / 2, panel.Position.Y + 56);
        pos.X = Mathf.Clamp(pos.X, 8, Math.Max(8, screen.X - size.X - 8));
        pos.Y = Mathf.Clamp(pos.Y, 8, Math.Max(8, screen.Y - size.Y - 8));
        Position = pos.Round();
    }

    public void Open()
    {
        if (Visible) return;
        Visible = true;
        AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    /// <summary>Shows the current priorities and worker counts; <paramref name="enabled"/> = commands can be sent.</summary>
    public void ShowState(int[] priorities, int[] counts, bool enabled)
    {
        for (int i = 0; i < JobRules.CategoryCount; i++)
        {
            int cur = Math.Clamp(priorities[i], 0, JobRules.MaxPriority);
            for (int p = 0; p <= JobRules.MaxPriority; p++) _options[i, p].Disabled = !enabled;
            _counts[i].Text = counts[i] == 1 ? "1 Arbeiter" : $"{counts[i]} Arbeiter";
            if (_shown[i] == cur) continue;
            _shown[i] = cur;
            for (int p = 0; p <= JobRules.MaxPriority; p++) Style(_options[i, p], p, p == cur);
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
        }
        else
        {
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.12f, 0.21f, 0.27f), 5, new Color(1, 1, 1, 0.06f), 1, 6, 2));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(0.17f, 0.32f, 0.41f), 5, UiTheme.AccentHover, 1, 6, 2));
            b.AddThemeColorOverride("font_color", UiTheme.TextDim);
            b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
        }
    }
}
