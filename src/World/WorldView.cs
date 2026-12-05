using System;
using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.World;

/// <summary>
/// One loaded world: terrain streaming, water, camera and (in game) the player character.
/// Uses a floating origin: render coordinates are world coordinates minus (OriginX, OriginZ),
/// shifted in steps of 256 m whenever the camera focus leaves the ±384 m box. 256 is a
/// multiple of every texture period, so shaders that work in render coordinates show no seam.
/// </summary>
public partial class WorldView : Node3D
{
    public const int RebaseStep = 256;

    public WorldGenerator Generator { get; private set; }
    public TerrainStreamer Terrain { get; private set; }
    public CameraRig Rig { get; private set; }
    /// <summary>The local player; null in the menu's demo world.</summary>
    public PlayerCharacter Player { get; private set; }
    public long OriginX { get; private set; }
    public long OriginZ { get; private set; }
    /// <summary>Resource changes, item piles and inventory; null in the menu's demo world.</summary>
    public WorldSession Session { get; private set; }
    /// <summary>Trees and rocks as gatherable nodes; null without a session.</summary>
    public ResourceField Resources { get; private set; }
    public HarvestEffects Effects { get; private set; }
    public ItemPileView Piles { get; private set; }
    /// <summary>Placed buildings and the build preview (null without a session).</summary>
    public BuildingView Buildings { get; private set; }
    public SelectionHighlight Highlight { get; private set; }
    /// <summary>Other players' figures; null without a session.</summary>
    public RemotePlayerSet Remotes { get; private set; }
    /// <summary>Worker units, their selection and orders (0.11); null without a session.</summary>
    public UnitView Units { get; private set; }

    PlayerState _start;
    bool _withPlayer;
    MeshInstance3D _water;

    /// <param name="withPlayer">true in game (player character, camera follows it); false for the menu's orbiting demo.</param>
    /// <param name="session">Game state of the save (resource changes, piles, inventory); optional.</param>
    public void Setup(WorldGenerator generator, PlayerState start, bool withPlayer, WorldSession session = null)
    {
        Generator = generator;
        _start = start;
        _withPlayer = withPlayer;
        Session = session;
    }

    public override void _Ready()
    {
        double startX = _start.PlayerX ?? _start.FocusX;
        double startZ = _start.PlayerZ ?? _start.FocusZ;
        OriginX = Snap(startX);
        OriginZ = Snap(startZ);

        Terrain = new TerrainStreamer { Name = "Terrain" };
        Terrain.Init(Generator, this);
        if (Session != null) Terrain.AttachChanges(Session.Changes);
        AddChild(Terrain);

        if (Session != null)
        {
            Resources = new ResourceField(Generator, Session.Changes);
            Effects = new HarvestEffects { Name = "Effects" };
            Effects.Init(this);
            AddChild(Effects);
            Piles = new ItemPileView { Name = "Piles" };
            Piles.Init(this, Session.Piles);
            AddChild(Piles);
            Buildings = new BuildingView { Name = "Buildings" };
            Buildings.Init(this, Session.Buildings);
            AddChild(Buildings);
            AddChild(ConveyorView.For(this, Session.Buildings)); // stage 25: items on belts, inserter arms
            AddChild(PowerView.For(this, Session.Buildings)); // stage 24: wires, lamps, water wheels
            AddChild(EntityView.For(this, Session.Entities)); // stage 5: test entity (signpost)
            AddChild(Units = UnitView.For(this, Session.Units)); // 0.11: worker units
            Highlight = new SelectionHighlight { Name = "Highlight" };
            Highlight.Init(this);
            AddChild(Highlight);
            Remotes = new RemotePlayerSet { Name = "Remotes" };
            Remotes.Init(this);
            AddChild(Remotes);
        }

        _water = new MeshInstance3D
        {
            Name = "Water",
            Mesh = new PlaneMesh { Size = new Vector2(10240f, 10240f) },
            MaterialOverride = TerrainMaterials.Water,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_water);

        // The player moves before the camera in each frame (child order), so the camera never lags a frame.
        if (_withPlayer)
        {
            Player = new PlayerCharacter { Name = "Player" };
            Player.Init(this, startX, startZ, _start.Facing);
            AddChild(Player);
            Terrain.SetDetailPoint(Player.WorldX, Player.WorldZ);
        }

        Rig = new CameraRig { Name = "CameraRig", AutoOrbit = !_withPlayer };
        Rig.GroundAt = (x, z) => Generator.Height((double)x + OriginX, (double)z + OriginZ);
        Rig.ClampFocus = ClampLocal;
        if (Player != null) Rig.FollowTarget = () => Player.Position;
        AddChild(Rig);
        Rig.SetView(new Vector3((float)(startX - OriginX), 0f, (float)(startZ - OriginZ)), _start.Yaw, _start.Pitch, _start.Distance);
    }

    public bool InputEnabled
    {
        get => Rig.InputEnabled;
        set
        {
            Rig.InputEnabled = value;
            if (Player != null) Player.InputEnabled = value;
        }
    }

    public double FocusWorldX => (double)Rig.Focus.X + OriginX;
    public double FocusWorldZ => (double)Rig.Focus.Z + OriginZ;

    public PlayerState CaptureState()
    {
        var state = new PlayerState
        {
            FocusX = Math.Round(Player?.WorldX ?? FocusWorldX, 2),
            FocusZ = Math.Round(Player?.WorldZ ?? FocusWorldZ, 2),
            Yaw = Rig.Yaw,
            Pitch = Rig.Pitch,
            Distance = Rig.Distance,
        };
        if (Player != null)
        {
            state.PlayerX = Math.Round(Player.WorldX, 3);
            state.PlayerZ = Math.Round(Player.WorldZ, 3);
            state.Facing = Player.Facing;
        }
        if (Session != null)
        {
            state.Inventory = Session.Inventory.ToData();
            state.Vitals = Session.Vitals?.Clone();
        }
        return state;
    }

    /// <summary>Moves the player to a world position and puts the camera there without a sweep.</summary>
    public void TeleportPlayer(double x, double z)
    {
        if (Player == null) return;
        Player.Teleport(x, z);
        Rebase();
        Rig.SnapToTarget();
    }

    public override void _Process(double delta)
    {
        Rebase();
        if (Player != null) Terrain.SetDetailPoint(Player.WorldX, Player.WorldZ);
        var f = Rig.Focus;
        CanopyFade.Update(Rig.Camera, Player?.Position ?? f, Rig.Distance);
        _water.Position = new Vector3(Mathf.Round(f.X / RebaseStep) * RebaseStep, 0f, Mathf.Round(f.Z / RebaseStep) * RebaseStep);
    }

    void Rebase()
    {
        // In game the player decides: the camera follows it, and a teleport moves it far at once.
        var f = Player?.Position ?? Rig.Focus;
        if (Mathf.Abs(f.X) <= 384f && Mathf.Abs(f.Z) <= 384f) return;
        long sx = (long)Math.Round(f.X / RebaseStep) * RebaseStep;
        long sz = (long)Math.Round(f.Z / RebaseStep) * RebaseStep;
        OriginX += sx;
        OriginZ += sz;
        Rig.ShiftOrigin(new Vector3(-sx, 0f, -sz));
        Player?.OnOriginChanged();
        Remotes?.OnOriginChanged();
        Terrain.OnOriginChanged();
    }

    /// <summary>
    /// Ray from the camera through a screen position against the terrain (water counts as
    /// ground). Marches through the height field, then refines by bisection.
    /// </summary>
    public bool PickGround(Vector2 screen, out double worldX, out double worldZ)
    {
        worldX = worldZ = 0;
        var cam = Rig.Camera;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        if (d.Y > -0.005f) return false;

        float t = 0f;
        const float top = 400f; // above any terrain
        if (o.Y > top) t = (top - o.Y) / d.Y;
        float prev = t;
        for (int i = 0; i < 4000 && t < 5000f; i++)
        {
            if (Below(o + d * t))
            {
                float lo = prev, hi = t;
                for (int k = 0; k < 12; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Below(o + d * mid)) hi = mid;
                    else lo = mid;
                }
                var hit = o + d * hi;
                worldX = (double)hit.X + OriginX;
                worldZ = (double)hit.Z + OriginZ;
                return Generator.InBounds(worldX, worldZ);
            }
            prev = t;
            t += 0.75f + t * 0.004f;
        }
        return false;
    }

    bool Below(Vector3 p) => p.Y <= Mathf.Max(Generator.Height((double)p.X + OriginX, (double)p.Z + OriginZ), 0f);

    Vector3 ClampLocal(Vector3 p)
    {
        const double margin = 32.0;
        p.X = (float)(Math.Clamp((double)p.X + OriginX, Generator.MinX + margin, Generator.MaxX - margin) - OriginX);
        p.Z = (float)(Math.Clamp((double)p.Z + OriginZ, Generator.MinZ + margin, Generator.MaxZ - margin) - OriginZ);
        return p;
    }

    static long Snap(double v) => (long)Math.Round(v / RebaseStep) * RebaseStep;
}
