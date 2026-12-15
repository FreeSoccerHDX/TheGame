using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.42 whose town centre is whose: every town centre carries a flag in its clan's colour (TeamLook) and a name over it –
/// "Dein Clan „X“", "Clan „X“", or "Siedlergemeinschaft (ohne Clan)" for the village of everybody without a clan
/// ("dein Dorf" when the local player has no clan). Rebuilt when buildings or clans change; created by
/// Main.BindDiplomacy as child "TownBanners" of the world view.
/// </summary>
public partial class TownBanners : Node3D
{
    sealed class Banner
    {
        public Node3D Root;
        public MeshInstance3D Cloth;
        public Label3D Label;
        public int Color = -1;
        public double X, Z;
    }

    WorldView _view;
    WorldSession _session;
    readonly Dictionary<long, Banner> _banners = new();
    bool _dirty = true;
    long _originX = long.MinValue, _originZ = long.MinValue;
    static CylinderMesh _poleMesh;
    static BoxMesh _clothMesh;
    static StandardMaterial3D _poleMat;
    static readonly Dictionary<int, StandardMaterial3D> ClothMats = new();

    public static TownBanners Ensure(WorldView view, WorldSession session)
    {
        if (view == null) return null;
        var b = view.GetNodeOrNull<TownBanners>("TownBanners");
        if (b == null)
        {
            b = new TownBanners { Name = "TownBanners" };
            view.AddChild(b);
        }
        b.Bind(view, session);
        return b;
    }

    void Bind(WorldView view, WorldSession session)
    {
        Unbind();
        _view = view;
        _session = session;
        if (_session?.Buildings != null)
        {
            _session.Buildings.Added += OnBuilding;
            _session.Buildings.Removed += OnBuilding;
            _session.Buildings.Changed += OnBuilding;
        }
        if (_session?.Teams != null) _session.Teams.Changed += MarkDirty;
        _dirty = true;
    }

    void Unbind()
    {
        if (_session?.Buildings != null)
        {
            _session.Buildings.Added -= OnBuilding;
            _session.Buildings.Removed -= OnBuilding;
            _session.Buildings.Changed -= OnBuilding;
        }
        if (_session?.Teams != null) _session.Teams.Changed -= MarkDirty;
    }

    public override void _ExitTree() => Unbind();

    void OnBuilding(Building b)
    {
        if (b?.Def == VillageRules.TownCenter) _dirty = true;
    }

    /// <summary>Clans changed, or the local player's team (Main.UpdateLocalTeam).</summary>
    public void MarkDirty() => _dirty = true;

    /// <summary>The text over a town centre (tests), null = none.</summary>
    public string TextOf(long buildingId) => _banners.TryGetValue(buildingId, out var b) ? b.Label.Text : null;
    /// <summary>The palette index of a town centre's flag (tests), -1 = none.</summary>
    public int ColorOf(long buildingId) => _banners.TryGetValue(buildingId, out var b) ? b.Color : -1;

    /// <summary>German text over the town centre of <paramref name="team"/>.</summary>
    public static string TextFor(TeamStore teams, int team, int localTeam)
    {
        string name = teams?.NameOf(team) ?? DiplomacyRules.DefaultTeamName;
        if (team == VillageRules.DefaultTeam)
            return localTeam == team ? $"{name} – dein Dorf" : $"{name} (ohne Clan)";
        return team == localTeam ? $"Dein Clan „{name}“" : $"Clan „{name}“";
    }

    public override void _Process(double delta)
    {
        if (_view == null || _session?.Buildings == null || !IsInstanceValid(_view)) return;
        if (_view.OriginX != _originX || _view.OriginZ != _originZ)
        {
            _originX = _view.OriginX;
            _originZ = _view.OriginZ;
            foreach (var b in _banners.Values) Place(b);
        }
        bool show = Multiplayer?.Invoke() == true || _session.Teams?.Teams.Count > 0;
        if (show != _shown)
        {
            _shown = show;
            _dirty = true;
        }
        if (!_dirty) return;
        _dirty = false;
        Rebuild();
    }

    /// <summary>Main: the world is shared (host or client). Single player without clans shows no banners.</summary>
    public System.Func<bool> Multiplayer { get; set; }
    bool _shown;

    void Rebuild()
    {
        var seen = new HashSet<long>();
        foreach (var b in _session.Buildings.All.Where(b => _shown && b.Def == VillageRules.TownCenter && b.Level == 0))
        {
            seen.Add(b.Id);
            if (!_banners.TryGetValue(b.Id, out var banner)) _banners[b.Id] = banner = Create();
            var f = b.GetFootprint();
            // At the north-west corner, a little outside the house.
            banner.X = f.X0 + 0.4;
            banner.Z = f.Z0 + 0.4;
            int team = VillageRules.TeamOf(b);
            int color = TeamLook.PaletteIndex(team, _session.Teams);
            if (color != banner.Color)
            {
                banner.Color = color;
                banner.Cloth.MaterialOverride = ClothMaterial(color);
                var (r, g, bl) = PlayerPalette.Rgb(color);
                banner.Label.Modulate = new Color(r, g, bl).Lightened(0.55f);
            }
            banner.Label.Text = TextFor(_session.Teams, team, VillageRules.LocalTeam);
            Place(banner);
        }
        foreach (long id in _banners.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            _banners[id].Root.QueueFree();
            _banners.Remove(id);
        }
    }

    void Place(Banner b)
    {
        var gen = _view.Generator;
        float ground = gen == null ? 0f : Mathf.Max(TileBuilder.SurfaceHeight(gen, b.X, b.Z), 0f);
        b.Root.Position = new Vector3((float)(b.X - _view.OriginX), ground, (float)(b.Z - _view.OriginZ));
    }

    Banner Create()
    {
        _poleMesh ??= new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.08f, Height = 6.5f, RadialSegments = 6 };
        _clothMesh ??= new BoxMesh { Size = new Vector3(1.6f, 1.0f, 0.05f) };
        _poleMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.25f, 0.15f), Roughness = 0.9f };
        var root = new Node3D { Name = "Banner" };
        root.AddChild(new MeshInstance3D { Name = "Pole", Mesh = _poleMesh, MaterialOverride = _poleMat, Position = new Vector3(0f, 3.25f, 0f) });
        var cloth = new MeshInstance3D { Name = "Cloth", Mesh = _clothMesh, Position = new Vector3(0.82f, 5.9f, 0f) };
        root.AddChild(cloth);
        var label = new Label3D
        {
            Name = "Label",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Shaded = false,
            FontSize = 44,
            OutlineSize = 12,
            PixelSize = 0.012f,
            OutlineModulate = new Color(0.06f, 0.05f, 0.04f, 0.9f),
            Position = new Vector3(0f, 7.4f, 0f),
            VisibilityRangeEnd = 160f,
        };
        root.AddChild(label);
        AddChild(root);
        return new Banner { Root = root, Cloth = cloth, Label = label };
    }

    static StandardMaterial3D ClothMaterial(int color)
    {
        if (ClothMats.TryGetValue(color, out var m)) return m;
        var (r, g, b) = PlayerPalette.Rgb(color);
        return ClothMats[color] = new StandardMaterial3D { AlbedoColor = new Color(r, g, b), Roughness = 0.8f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
    }
}
