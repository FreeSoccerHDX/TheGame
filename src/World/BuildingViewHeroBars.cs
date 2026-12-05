using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// Hero work in the world (0.13): while a hero works at a field, mill, hut, well, forester or mine (HeroWorkEvent,
// collected by Main in HeroWorkers) a bar like the construction site bar stands above the building, facing the
// camera, with the activity ("Feld bestellen 45 %"). Every player sees it. The authority only reports start,
// stop and "busy" changes, so the fill is a local estimate of the cycle (HeroWorkRules.CycleSeconds) that
// starts when the work becomes busy; while the hero waits it shows why ("Feld bestellen – wächst").
public partial class BuildingView
{
    sealed class HeroBar
    {
        public SiteBar Bar;
        public double Timer;
        public bool Busy;
        public string Text;
        public double StatusTimer;
        public string Status = "";
    }

    readonly Dictionary<long, HeroBar> _heroBars = new();
    readonly Dictionary<long, bool> _heroScratch = new();
    readonly List<long> _heroGone = new();

    /// <summary>Who works where (net id → building, busy), from Main's HeroWorkEvents; null = nobody.</summary>
    public IReadOnlyDictionary<int, (long Building, bool Busy)> HeroWorkers { get; set; }

    /// <summary>The progress (0..1) of the hero-work bar above a building, or null when none is shown (tests).</summary>
    public float? HeroBarValue(long id) =>
        _heroBars.TryGetValue(id, out var h) && h.Bar.Root.Visible ? h.Bar.Percent / 100f : null;

    /// <summary>Text of the hero-work bar above a building ("Feld bestellen 45 %"), or null (tests); <paramref name="anyRange"/>: also when too far to be drawn.</summary>
    public string HeroBarText(long id, bool anyRange = false) => _heroBars.TryGetValue(id, out var h) && (anyRange || h.Bar.Root.Visible) ? h.Bar.Label.Text : null;

    void UpdateHeroBars(double delta)
    {
        _heroScratch.Clear();
        var workers = HeroWorkers;
        if (workers != null)
            foreach (var (building, busy) in workers.Values)
                _heroScratch[building] = (_heroScratch.TryGetValue(building, out bool any) && any) || busy;

        _heroGone.Clear();
        foreach (var id in _heroBars.Keys)
            if (!_heroScratch.ContainsKey(id) || !_nodes.ContainsKey(id)) _heroGone.Add(id);
        foreach (var id in _heroGone)
            if (_heroBars.Remove(id, out var gone)) gone.Bar.Root.QueueFree();
        if (_heroScratch.Count == 0 || _view == null) return;

        double fx, fz;
        var p = _view.Player;
        if (p != null && IsInstanceValid(p))
        {
            fx = p.WorldX;
            fz = p.WorldZ;
        }
        else
        {
            fx = _view.FocusWorldX;
            fz = _view.FocusWorldZ;
        }
        var session = _view.Session;

        foreach (var (id, busy) in _heroScratch)
        {
            if (!_nodes.TryGetValue(id, out var entry)) continue;
            var (b, node) = entry;
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            double dx = f.CenterX - fx, dz = f.CenterZ - fz;
            if (!_heroBars.TryGetValue(id, out var h))
            {
                h = new HeroBar { Bar = CreateBar(HeroWorkRules.ActivityText(b.Def)) };
                _heroBars[id] = h;
                AddChild(h.Bar.Root);
            }
            h.Bar.Root.Visible = dx * dx + dz * dz <= SiteBarRange * SiteBarRange;
            h.Bar.Root.Position = node.Position + new Vector3(0f, Math.Max(1.2f, (def?.Height ?? 2f) * node.Scale.Y) + 0.9f, 0f);
            float progress;
            string text;
            if (busy)
            {
                if (!h.Busy) h.Timer = 0;
                h.Timer += delta;
                double cycle = Math.Max(0.5, HeroWorkRules.CycleSeconds(b.Def));
                progress = (float)(h.Timer % cycle / cycle);
                text = $"{h.Bar.Name} {(int)(progress * 100f)} %";
            }
            else
            {
                h.Timer = 0;
                progress = 0f;
                // Why he waits ("Getreide wächst …"); looked up twice a second (the field care part walks the units).
                h.StatusTimer -= delta;
                if (h.Busy || h.StatusTimer <= 0)
                {
                    h.StatusTimer = 0.5;
                    h.Status = session != null ? FieldCareRules.StatusText(b, session.Changes.Now, session.Units?.All) : "";
                }
                text = $"{h.Bar.Name} – {(h.Status.Length > 0 ? h.Status : "wartet")}";
            }
            h.Busy = busy;
            SetHeroBar(h, progress, text);
        }
    }

    static void SetHeroBar(HeroBar h, float progress, string text)
    {
        var bar = h.Bar;
        int percent = Math.Clamp((int)(progress * 100f), 0, 100);
        if (text != h.Text)
        {
            h.Text = text;
            bar.Label.Text = text;
        }
        if (percent == bar.Percent) return;
        bar.Percent = percent;
        var frame = new Color(0.08f, 0.06f, 0.04f, 0.92f);
        var empty = new Color(0.22f, 0.19f, 0.15f, 0.85f);
        var fill = new Color(0.42f, 0.72f, 0.95f); // blue: hero work (construction sites are yellow to green)
        var top = fill.Lightened(0.25f);
        int inner = BarW - 4, filled = (int)Math.Round(inner * (percent / 100f));
        bar.Image.Fill(frame);
        for (int y = 2; y < BarH - 2; y++)
        for (int x = 2; x < BarW - 2; x++)
            bar.Image.SetPixel(x, y, x - 2 < filled ? (y < 5 ? top : fill) : empty);
        bar.Texture.Update(bar.Image);
    }
}
