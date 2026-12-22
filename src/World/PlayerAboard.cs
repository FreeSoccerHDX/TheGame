using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.40 (agent W) the own hero aboard a ship: while the boat store lists him in a ship (BoatHero.Net = own net id) the
// figure is hidden (BoatView draws him on his seat) and its position is the drawn ship's, so camera, terrain loading,
// compass and minimap follow the ship without knowing it. WASD holds the helm (BoatCommand "steer", relative to the
// camera), a right click sails there ("sail"); clicks on land things do nothing until he is off again. Getting off is
// the server's decision (BoatHeroEvent, MainBoats.cs). Boarding on foot: BoardShip walks to the landing place and asks
// the server as soon as the ship is in reach.
public partial class PlayerCharacter
{
    const double SteerInterval = 0.2;
    const float DeckHeight = 0.35f;

    long _boardShip;
    /// <summary>The ship he waits for is on its way to him: seconds it may lie still before he walks to it instead.</summary>
    double _shipComes;
    double _steerTimer;
    Vector2 _steered;

    /// <summary>The ship the hero is aboard of, or null.</summary>
    public Boat Ship { get; private set; }

    /// <summary>The ship the server just put him ashore from: its seat can still be shown as taken for some frames.</summary>
    long _leftShip;

    /// <summary>
    /// 0.47: the server's word about the seat (BoatHeroEvent; 0 = ashore). The place on land and the emptied (or sunk) ship are
    /// two messages: when they came in different frames, he was drawn back onto the ship and stayed in the sea.
    /// </summary>
    public void SeatChanged(long boat) => _leftShip = boat == 0 ? _view?.Session?.Boats?.WithHero(LocalNet)?.Id ?? 0 : 0;

    int LocalNet => _view?.Session?.Actions?.LocalNetId ?? 0;

    /// <summary>First in every frame: true = aboard, nothing else of the hero runs.</summary>
    bool UpdateAboard(float dt, double delta)
    {
        var boats = _view?.Session?.Boats;
        var ship = boats == null || boats.Count == 0 ? null : boats.WithHero(LocalNet);
        if (ship == null) _leftShip = 0;
        else if (ship.Id == _leftShip) ship = null;
        if (ship == null)
        {
            if (Ship != null)
            {
                Ship = null;
                if (_model != null) _model.Visible = true;
                Teleport(WorldX, WorldZ); // the event with the place on land follows or was there already
            }
            UpdateBoarding(delta);
            return false;
        }
        bool fresh = Ship == null;
        double ox = WorldX, oz = WorldZ;
        if (fresh)
        {
            StopAllWork();
            _boardShip = 0;
            _steered = Vector2.Zero;
        }
        Ship = ship;
        var shown = _view.Boats?.Get(ship.Id);
        (WorldX, WorldZ) = shown != null && !fresh ? (shown.X, shown.Z) : (ship.X, ship.Z);
        if (fresh && Math.Abs(ox - WorldX) + Math.Abs(oz - WorldZ) < 60) _corr = new Vector2((float)(ox - WorldX), (float)(oz - WorldZ)); // the camera glides over
        Swimming = false;
        Sprinting = false;
        Elevation = DeckHeight;
        Facing = shown?.Heading ?? ship.Heading;
        _velocity = Vector2.Zero;
        _yOffset = 0;
        GroundSpeed = 0;
        _clickHeld = false;
        if (_model != null) _model.Visible = false;
        if (_marker != null) _marker.Visible = false;
        Steer(delta);
        UpdateHover(delta);
        SyncHighlight();
        _corr *= Mathf.Exp(-dt * 5f);
        if (_corr.LengthSquared() < 1e-4f) _corr = Vector2.Zero;
        UpdateTransform();
        UpdateDots();
        return true;
    }

    /// <summary>The ship under the cursor (its name and what the clicks do stand at the cursor).</summary>
    public Boat HoverShip { get; private set; }

    /// <summary>True = the hover is done: over a ship.</summary>
    bool HoverShipAt(bool valid, Vector2 screen)
    {
        HoverShip = valid && _view.Boats is { Boats.Count: > 0 } ? _view.Units?.PickShip(screen) : null;
        if (HoverShip == null) return false;
        _hover = null;
        _hoverPile = null;
        _hoverBuilding = null;
        if (HoverShip is not { } b) return true;
        bool own = b.Team == (_view.Units?.LocalTeam ?? 0);
        bool units = _view.Units?.Selected.Count > 0;
        HoverTitle = $"{b.Spec.Name} – {b.Aboard} von {b.Spec.Capacity} Plätzen besetzt";
        HoverCommand = b == Ship && !units ? ClickCommand.None : ClickCommand.Board;
        var who = units ? _view.Units.Commanded with { Ships = 0 } : new Commanded(0);
        HoverDetail = string.Join(" · ", new[]
        {
            own ? $"{BindingLabel("select")}: auswählen" : null,
            HoverCommand == ClickCommand.None ? null : ClickCommands.Line(BindingLabel("command"), "an Bord gehen", who),
        }.Where(t => t != null));
        HoverBlocked = !own;
        return true;
    }

    void StopAllWork()
    {
        ClearTarget();
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        StopPullSapling();
        StopAttack();
        ResetAir();
        ResetLevel();
    }

    /// <summary>The helm: the wished direction goes out a few times a second while keys are held, and once when they are released.</summary>
    void Steer(double delta)
    {
        _steerTimer -= delta;
        Vector2 wish = Vector2.Zero;
        if (InputEnabled && !Downed && _view.Rig?.FreeMode != true)
        {
            var move = UI.TextFocus.Vector("move_left", "move_right", "move_forward", "move_back");
            if (move != Vector2.Zero)
            {
                float yaw = _view.Rig.Yaw;
                wish = new Vector2(Mathf.Cos(yaw), -Mathf.Sin(yaw)) * move.X - new Vector2(-Mathf.Sin(yaw), -Mathf.Cos(yaw)) * move.Y;
                if (wish.LengthSquared() > 1f) wish = wish.Normalized();
            }
        }
        if (wish == Vector2.Zero)
        {
            if (_steered == Vector2.Zero) return;
        }
        else if (_steerTimer > 0 && wish.DistanceTo(_steered) < 0.2f) return;
        _steerTimer = SteerInterval;
        _steered = wish;
        _view.Session.Actions?.Send(new BoatCommand("steer", Ship.Id, Math.Round(wish.X, 2), Math.Round(wish.Y, 2)));
    }

    /// <summary>World clicks while aboard (after building and the selection had their turn).</summary>
    void AboardInput(InputEvent e)
    {
        if (!e.IsActionPressed("command")) return;
        if (_view.PickGround(ScreenOf(e), out double x, out double z)) SailTo(x, z);
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The ship the hero is aboard of sails to (x, z).</summary>
    public void SailTo(double x, double z)
    {
        if (Ship == null || _view.Session?.Actions is not { } actions) return;
        actions.Send(new BoatCommand("sail", Ship.Id, x, z));
        _view.Units?.ShowOrderMarker(x, z);
    }

    // ---------------------------------------------------------------- boarding on foot

    /// <summary>The hero goes aboard: at once when the ship is in reach, else he walks to the shore beside it.</summary>
    public void BoardShip(Boat b)
    {
        if (b == null || Ship == b || _gen == null) return;
        _boardShip = 0;
        if (InReachOf(b))
        {
            SendBoard(b);
            return;
        }
        var at = ShoreRules.Landing(b.Spec, b.X, b.Z, (x, z) => TileBuilder.SurfaceHeight(_gen, x, z), null);
        bool free = b.Team == (_view.Units?.LocalTeam ?? 0) && b.Order == BoatOrder.Idle && b.Heroes is not { Count: > 0 };
        if (free && (at == null || SeaTo(at.Value.X, at.Value.Z)))
        {
            // Water between: the ship comes to him (the same the units get, GameAuthority.Ships.cs FetchPeople).
            StopAllWork();
            _view.Session?.Actions?.Send(new BoatCommand("sail", b.Id, WorldX, WorldZ));
            (_boardShip, _shipComes) = (b.Id, 3);
            Notice?.Invoke(string.Format(ShipTexts.Comes, b.Spec.TheName), false);
            return;
        }
        if (at == null)
        {
            Warn(ShipTexts.FarShore);
            return;
        }
        StopAllWork();
        WalkTo(at.Value.X, at.Value.Z, -1, true);
        (_boardShip, _shipComes) = (b.Id, 0);
    }

    /// <summary>More than a short swim of deep water on the straight way there?</summary>
    bool SeaTo(double x, double z)
    {
        double dx = x - WorldX, dz = z - WorldZ, d = Math.Sqrt(dx * dx + dz * dz), wet = 0;
        for (double s = 0; s < d; s += 2)
            if (TileBuilder.SurfaceHeight(_gen, WorldX + dx / d * s, WorldZ + dz / d * s) < ShoreRules.Wade && (wet += 2) > 14) return true;
        return false;
    }

    bool InReachOf(Boat b)
    {
        double dx = b.X - WorldX, dz = b.Z - WorldZ, r = ShoreRules.Reach(b.Spec);
        return dx * dx + dz * dz <= r * r;
    }

    void SendBoard(Boat b)
    {
        ClearTarget();
        _view.Session?.Actions?.Send(new BoatCommand("board", b.Id, Hero: true));
        AudioManager.Play(Sfx.UiClick);
    }

    void UpdateBoarding(double delta)
    {
        if (_boardShip == 0) return;
        var b = _view.Session?.Boats?.Get(_boardShip);
        if (b == null || Downed)
        {
            _boardShip = 0;
            return;
        }
        if (InReachOf(b))
        {
            _boardShip = 0;
            SendBoard(b);
        }
        else if (_shipComes > 0)
        {
            if (HasTarget || GroundSpeed > 1f) _boardShip = 0; // he does something else
            else if (b.Order != BoatOrder.Idle) _shipComes = 1;
            else if ((_shipComes -= delta) <= 0)
            {
                _boardShip = 0; // it lies as near as it gets: the rest on foot
                if (ShoreRules.Landing(b.Spec, b.X, b.Z, (x, z) => TileBuilder.SurfaceHeight(_gen, x, z), null) is { } at && !SeaTo(at.X, at.Z))
                {
                    WalkTo(at.X, at.Z, -1, true);
                    _boardShip = b.Id;
                }
            }
        }
        else if (!HasTarget) _boardShip = 0; // stopped, or sent somewhere else
    }
}
