using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.15: a running age advance shown big below the resource bar (ages are big steps): "Aufstieg ins Zeitalter Dorf",
/// a wide progress bar with the percentage and "noch 4:32 · Dorfzentrum" (or why it waits). Fed only from the
/// session's research state (the authority's in single player, the mirror's on a client, synced every half second):
/// between updates the bar moves on smoothly at the server's speed (0.36: <see cref="ResearchJob.Rate"/>, never backwards;
/// <see cref="ProgressClock"/>), so it works for any
/// duration and research speed. Created by Main.BindTech as child "AgeProgress" of the HUD.
/// </summary>
public partial class AgeProgressBanner : PanelContainer
{
    const float Width = 460;

    readonly Label _title;
    readonly Label _percent;
    readonly ProgressBar _bar;
    readonly Label _info;
    readonly ProgressClock _clock = new();
    WorldSession _session;
    Func<Rect2> _below;
    int _team => VillageRules.LocalTeam; // 0.19: the local player faction
    double _now;

    /// <summary>The banner of the HUD, created on first use (bound to the session; <paramref name="below"/> = screen rectangle of the resource bar to sit under).</summary>
    public static AgeProgressBanner Ensure(Control hud, WorldSession session, Func<Rect2> below = null)
    {
        var b = hud.GetNodeOrNull<AgeProgressBanner>("AgeProgress");
        if (b == null)
        {
            b = new AgeProgressBanner { Name = "AgeProgress", Visible = false };
            hud.AddChild(b);
        }
        b._session = session;
        b._below = below;
        return b;
    }

    public static AgeProgressBanner Find(Control hud) => hud?.GetNodeOrNull<AgeProgressBanner>("AgeProgress");

    /// <summary>Lowest screen y the banner covers (0 while hidden): the toast and badges move below it.</summary>
    public static float BottomOf(Control hud) => Find(hud) is { Visible: true } b ? b.GetGlobalRect().End.Y : 0f;

    /// <summary>Title line ("" while hidden; tests).</summary>
    public string Title => Visible ? _title.Text : "";
    /// <summary>Info line ("noch 4:32 · Dorfzentrum"; tests).</summary>
    public string Info => Visible ? _info.Text : "";
    /// <summary>Shown fraction 0..1 (tests).</summary>
    public double Fraction => Visible ? _bar.Value : 0;
    /// <summary>The age id shown (null while hidden; tests).</summary>
    public string AgeId { get; private set; }
    /// <summary>Seconds left as shown (null while paused or hidden; tests).</summary>
    public double? Remaining { get; private set; }

    public AgeProgressBanner()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.06f, 0.10f, 0.13f, 0.92f), 10, UiTheme.Warning with { A = 0.75f }, 2, 18, 10), 10, 0.35f));
        var col = UiTheme.VBox(5);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);

        var head = UiTheme.HBox(10);
        head.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(head);
        _title = UiTheme.Label("", 21, UiTheme.Warning, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _title.MouseFilter = MouseFilterEnum.Ignore;
        head.AddChild(_title);
        _percent = UiTheme.Label("", 18, UiTheme.Text, bold: true);
        _percent.MouseFilter = MouseFilterEnum.Ignore;
        head.AddChild(_percent);

        _bar = UiTheme.WorkBar(Width - 36, 16);
        var fill = UiTheme.Box(UiTheme.Warning, 6, new Color(1, 1, 1, 0.3f), 0, 0, 0);
        fill.BorderWidthTop = 1;
        _bar.AddThemeStyleboxOverride("fill", fill);
        col.AddChild(_bar);

        _info = UiTheme.Label("", 15, UiTheme.TextDim);
        _info.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(_info);
        CustomMinimumSize = new Vector2(Width, 0);
    }

    public override void _Process(double delta)
    {
        _now += delta;
        var tech = _session?.Tech;
        var t = tech?.Of(_team);
        var job = ControlRules.AgeJob(t);
        if (job == null)
        {
            if (Visible) Visible = false;
            AgeId = null;
            Remaining = null;
            return;
        }
        double total = TechRules.SecondsOf(job.Id);
        bool running = TechRules.IsRunning(job, t);
        var building = _session.Buildings?.Get(job.BuildingId);
        bool site = building?.Construction != null;
        // 0.36: the speed comes from the authority with the job (ResearchJob.Rate), the clock never moves backwards.
        double rate = running && !site ? job.Rate : 0;
        double shown = Math.Clamp(_clock.Observe(job.Id, job.Progress, _now, rate), 0, total);
        double frac = total > 0 ? shown / total : 0;

        AgeId = job.Id;
        _title.Text = $"Aufstieg ins Zeitalter {TechRules.AgeName(job.Id)}";
        _percent.Text = $"{Math.Floor(frac * 100):0} %";
        _bar.Value = frac;
        string where = BuildingDatabase.Get(TechRules.BuildingOf(job.Id))?.Name ?? building?.Def ?? "";
        string place = where.Length > 0 ? $" · {where}" : "";
        if (site)
        {
            Remaining = null;
            _info.Text = $"Wartet – {(where.Length > 0 ? where : "das Gebäude")} wird noch gebaut";
        }
        else if (!running)
        {
            Remaining = null;
            var first = t.Queue.Find(j => j.BuildingId == job.BuildingId);
            _info.Text = $"Wartet auf {TechRules.NameOf(first?.Id)}{place}";
        }
        else if (_clock.Remaining(total, _now) is { } left)
        {
            Remaining = left;
            _info.Text = $"{ControlRules.RemainingText(left)}{place}";
        }
        else
        {
            Remaining = null;
            _info.Text = $"Pausiert{place}";
        }

        if (!Visible) Visible = true;
        float width = Mathf.Max(Width, GetCombinedMinimumSize().X); // a long name or place makes it wider, it stays centred
        Size = new Vector2(width, 0);
        var screen = GetViewportRect().Size;
        float top = 52f;
        if (_below?.Invoke() is { } anchor && anchor.Size.Y > 0) top = anchor.End.Y + 6f;
        Position = new Vector2((screen.X - width) * 0.5f, top);
    }
}
