using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// Construction progress in the world (0.13): every construction site within SiteBarRange of the
// local figure (or the camera focus) shows a bar above it, facing the camera: dark frame, a fill that
// grows with VillageRules.Progress and "Name 45 %" above. All players see it (the progress comes with
// the building upserts). When a known site turns into a finished building the "finished" sound plays
// at the site (on every client that is near). 0.34: a running upgrade ("Lager – Ausbau Stufe 2: 45 %") and a tear-down
// ("Abreißen 45 %", red to dark) show the same bar.
public partial class BuildingView
{
    /// <summary>Bars are shown for sites within this distance (m) of the local figure.</summary>
    public const float SiteBarRange = 60f;
    const int BarW = 120, BarH = 14;

    sealed class SiteBar
    {
        public Node3D Root;
        public Sprite3D Bar;
        public Label3D Label;
        public int Percent = -1;
        public string Name;
        /// <summary>0.34: a tear-down bar (red fill).</summary>
        public bool Demolish;
    }

    readonly Dictionary<long, SiteBar> _bars = new();
    readonly HashSet<long> _knownSites = new();
    readonly List<long> _scratch = new();
    double _barTimer;
    bool _sitesPrimed;

    /// <summary>The progress (0..1) a site's bar shows, or null when it has no visible bar (tests).</summary>
    public float? SiteBarValue(long id) =>
        _bars.TryGetValue(id, out var bar) && bar.Root.Visible ? bar.Percent / 100f : null;

    /// <summary>Text above a site's bar ("Lager 45 %"), or null (tests).</summary>
    public string SiteBarText(long id) => _bars.TryGetValue(id, out var bar) && bar.Root.Visible ? bar.Label.Text : null;

    /// <summary>No bars and names above the sites (the village behind the update window).</summary>
    public bool SiteBarsHidden;

    void UpdateSiteBars(double delta)
    {
        if (_view == null || SiteBarsHidden) return;
        _barTimer -= delta;
        if (_barTimer > 0) return;
        _barTimer = 0.1;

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

        foreach (var (b, node) in _nodes.Values)
        {
            bool site = b.Construction != null;
            bool demolish = !site && DemolishRules.Running(b), upgrade = !site && !demolish && b.Upgrade != null; // 0.34
            bool ship = !site && !demolish && !upgrade && HarbourRules.Busy(b); // 0.40: the ship on the stocks of a harbour
            if (ship) _shipBars.Add(b.Id);
            else if (_shipBars.Remove(b.Id)) RemoveBar(b.Id);
            if (site || demolish || upgrade || ship)
            {
                if (site) _knownSites.Add(b.Id);
                else if (_knownSites.Remove(b.Id) && _sitesPrimed) WorkSounds.BuildDone(b.Id, node.Position + new Vector3(0f, 1f, 0f));
                var def = BuildingDatabase.Get(b.Def);
                var f = b.GetFootprint(def);
                double dx = f.CenterX - fx, dz = f.CenterZ - fz;
                bool near = dx * dx + dz * dz <= SiteBarRange * SiteBarRange;
                if (!near)
                {
                    if (_bars.TryGetValue(b.Id, out var far)) far.Root.Visible = false;
                    continue;
                }
                string name = demolish ? DemolishRules.TextBar
                    : ship ? HarbourRules.Current(b)?.Name ?? ""
                    : upgrade ? StoreRules.SiteBarText(b, def) : def?.Name ?? b.Def; // 0.36: store levels, missing materials
                if (!_bars.TryGetValue(b.Id, out var bar))
                {
                    bar = CreateBar(name);
                    _bars[b.Id] = bar;
                    AddChild(bar.Root);
                }
                if (bar.Name != name || bar.Demolish != demolish)
                {
                    bar.Name = name;
                    bar.Demolish = demolish;
                    bar.Percent = -1; // redraw with the new text and colour
                }
                bar.Root.Visible = true;
                bar.Root.Position = node.Position + new Vector3(0f, Math.Max(1.2f, BuildingModels.HeightOf(node, def) * node.Scale.Y) + 0.9f, 0f);
                SetBar(bar, demolish ? DemolishRules.Progress(b, def) : ship ? (float)HarbourRules.Progress(b) : upgrade ? (float)UpgradeRules.Progress(b, def) : VillageRules.Progress(b, def));
            }
            else if (_bars.ContainsKey(b.Id) && !_knownSites.Contains(b.Id))
            {
                RemoveBar(b.Id); // 0.34: the upgrade is done or the tear-down was cancelled
            }
            else if (_knownSites.Remove(b.Id))
            {
                RemoveBar(b.Id);
                // Finished while we watched: the "finished" sound at the site (not at load time).
                if (_sitesPrimed) WorkSounds.BuildDone(b.Id, node.Position + new Vector3(0f, 1f, 0f));
            }
        }
        _sitesPrimed = true;

        // Torn down sites and buildings that left the store.
        _scratch.Clear();
        foreach (var id in _knownSites) if (!_nodes.ContainsKey(id)) _scratch.Add(id);
        foreach (var id in _bars.Keys) if (!_nodes.ContainsKey(id) && !_scratch.Contains(id)) _scratch.Add(id);
        foreach (var id in _scratch)
        {
            _knownSites.Remove(id);
            RemoveBar(id);
        }
    }

    readonly HashSet<long> _shipBars = new(); // 0.40

    void RemoveBar(long id)
    {
        if (!_bars.Remove(id, out var bar)) return;
        bar.Root.QueueFree();
    }

    static SiteBar CreateBar(string name)
    {
        var root = new Node3D { Name = "SiteBar" };
        var sprite = new Sprite3D
        {
            Name = "Bar",
            PixelSize = 0.018f,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Shaded = false,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            RenderPriority = 10,
        };
        root.AddChild(sprite);
        var label = new Label3D
        {
            Name = "Label",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Shaded = false,
            FontSize = 40,
            OutlineSize = 10,
            PixelSize = 0.008f,
            Modulate = new Color(1f, 0.97f, 0.88f),
            OutlineModulate = new Color(0.08f, 0.06f, 0.04f, 0.9f),
            Position = new Vector3(0f, 0.36f, 0f),
            RenderPriority = 11,
            OutlineRenderPriority = 10,
        };
        root.AddChild(label);
        return new SiteBar { Root = root, Bar = sprite, Label = label, Name = name };
    }

    void SetBar(SiteBar bar, float progress)
    {
        int percent = Math.Clamp((int)(progress * 100f), 0, 100);
        if (percent == bar.Percent) return;
        bar.Percent = percent;
        bar.Bar.Texture = BarPicture(bar.Demolish ? BarKind.Demolish : BarKind.Site, percent / 100f);
        bar.Label.Text = $"{bar.Name} {percent} %";
    }

    /// <summary>What a bar tells; each has its colours.</summary>
    enum BarKind { Site, Demolish, Hero, Health }

    const int BarInner = BarW - 4;
    readonly Dictionary<(BarKind Kind, int Filled), ImageTexture> _barPictures = new();

    /// <summary>
    /// The picture of a bar filled to <paramref name="share"/>, painted once per pixel of its length and shared by all bars
    /// (0.51). Every bar painted its own, pixel by pixel: 16 ms in one frame when the bars of 40 wall sites appeared.
    /// </summary>
    ImageTexture BarPicture(BarKind kind, float share)
    {
        int filled = Math.Clamp((int)Math.Round(BarInner * share), 0, BarInner);
        if (_barPictures.TryGetValue((kind, filled), out var known)) return known;
        share = filled / (float)BarInner;
        var fill = kind switch
        {
            BarKind.Demolish => new Color(0.85f, 0.32f, 0.22f).Lerp(new Color(0.55f, 0.2f, 0.16f), share), // 0.34: tear-down
            BarKind.Hero => new Color(0.42f, 0.72f, 0.95f), // blue: hero work (construction sites are yellow to green)
            BarKind.Health => new Color(0.9f, 0.22f, 0.16f).Lerp(new Color(0.4f, 0.85f, 0.3f), share),
            _ => new Color(0.95f, 0.72f, 0.22f).Lerp(new Color(0.45f, 0.85f, 0.35f), share),
        };
        using var image = Image.CreateEmpty(BarW, BarH, false, Image.Format.Rgba8);
        image.Fill(new Color(0.08f, 0.06f, 0.04f, 0.92f));
        image.FillRect(new Rect2I(2, 2, BarInner, BarH - 4), kind == BarKind.Health ? new Color(0.22f, 0.12f, 0.1f, 0.85f) : new Color(0.22f, 0.19f, 0.15f, 0.85f));
        if (filled > 0)
        {
            image.FillRect(new Rect2I(2, 2, filled, BarH - 4), fill);
            image.FillRect(new Rect2I(2, 2, filled, 3), fill.Lightened(0.25f));
        }
        return _barPictures[(kind, filled)] = ImageTexture.CreateFromImage(image);
    }
}
