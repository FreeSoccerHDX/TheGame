using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// Gathering (concept 6.8) and picking up items for the player character.
/// A command on a tree or rock (PlayerCommand.cs) walks there and works on it until it
/// is used up; on an item pile it walks there and picks it up. WASD or another command
/// cancels. Every swing yields one unit at the strike of the animation; drops go into the
/// inventory, what does not fit lands in an item pile. Piles within the pickup radius are also
/// collected automatically, except one the player has just dropped. On water it walks
/// to the shore (or swims) until the point is within drinking reach and takes a sip
/// (roadmap stage 19). On a building it walks next to it and raises
/// <see cref="BuildingUsed"/> (stage 20; Main lets the hero do there what fits).
/// In build mode (<see cref="InBuildMode"/>) there is no hover and no gathering click.
/// </summary>
/// <remarks>
/// Multiplayer: nothing here changes shared state. The strike of a swing sends a
/// <see cref="StrikeNodeCommand"/>, pickups send <see cref="TakePileCommand"/>s; the authority's
/// events (<see cref="IGameActions.EventReceived"/>) drive effects, sounds, floating texts and the
/// end of a job – for the hits of every player, so others chopping are seen and heard. Single
/// player and host get the events synchronously, a client one round trip later. Hover texts,
/// block reasons and the highlight read the local (on a client: mirrored) state.
/// </remarks>
public partial class PlayerCharacter
{
    WorldSession _session;
    ResourceField _field;
    HarvestEffects _fx;

    ResourceNode _hover;
    ItemPile _hoverPile;
    double _hoverTimer;
    ResourceNode _job;
    ItemPile _pileJob;
    int _pileTries;
    bool _working;
    bool _struck;
    bool _proxyBegun;
    float _phase;
    int _approachTries;
    float _toolHide;
    string _toolShown;
    float _shownProgress;
    double _pickupTimer;
    double _warnTimer;
    // Drinking: the clicked water point, walking attempts; last food/water seen in a VitalsEvent
    // (an increase means we ate or drank: sound and floating text).
    bool _drinking;
    double _drinkX, _drinkZ;
    int _drinkTries;
    float _lastFood = float.NaN, _lastWater = float.NaN;
    // Using a building: the clicked building (by id) and walking attempts.
    long _useId;
    int _useTries;
    Building _hoverBuilding;
    Building _hlBuilding;
    bool _hlBuildingRemove;
    /// <summary>Piles (ids) the player dropped and has not stepped away from yet: no auto pickup.</summary>
    readonly HashSet<long> _disarmed = new();

    // Multiplayer: the actions whose events we follow, a running clock for throttles,
    // the last strike sent and pending pile takes (pile id → clock when sent).
    IGameActions _actions;
    bool _exitHooked;
    double _clock;
    double _lastStrikeSent = double.NegativeInfinity;
    readonly Dictionary<long, double> _takeSent = new();
    // Stacking of the floating texts of one strike and one pickup sound per frame.
    ulong _gainFrame = ulong.MaxValue, _pickupSoundFrame = ulong.MaxValue;
    ResourceId? _gainFrom;
    int _gainLine;

    /// <summary>A strike is sent only if this share of the work cycle passed since the last one (the authority accepts 0.75).</summary>
    const double StrikeSpacing = 0.8;
    /// <summary>A take of the same pile is not sent again within this time (the answer may still be on its way).</summary>
    const double TakeRepeat = 0.5;
    /// <summary>Hits of other players farther away than this are neither shown nor heard.</summary>
    const double RemoteFxRange = 150.0;

    // What the selection highlight currently shows (calls go out only on changes).
    ResourceNode _hlHover;
    bool _hlBlocked;
    ItemPile _hlHoverPile;
    ResourceNode _hlTarget;
    ItemPile _hlTargetPile;

    /// <summary>Tree or rock under the mouse cursor (refreshed about 15 times a second).</summary>
    public ResourceNode HoverNode => _hover;
    /// <summary>Item pile under the mouse cursor.</summary>
    public ItemPile HoverPile => _hoverPile;
    public string HoverTitle { get; private set; } = "";
    public string HoverDetail { get; private set; } = "";
    public bool HoverBlocked { get; private set; }
    /// <summary>A node is being approached or worked on.</summary>
    public bool IsGathering => _job != null;
    /// <summary>Standing at the node and swinging the tool.</summary>
    public bool IsWorking => _working;
    public ResourceNode GatherTarget => _job;
    /// <summary>Item pile the player walks to for pickup, or null.</summary>
    public ItemPile PickupTarget => _pileJob;
    public string WorkLabel { get; private set; } = "";
    /// <summary>0..1: how much of the current node is used up (smoothed for the progress bar).</summary>
    public float WorkProgress => _shownProgress;
    /// <summary>Number of tool hits so far (for tests).</summary>
    public int StrikeCount { get; private set; }
    /// <summary>Water under the mouse cursor (no tree, rock or pile there); HoverTitle/HoverDetail describe it.</summary>
    public bool HoverWater { get; private set; }
    /// <summary>World position of the hovered water point (valid while <see cref="HoverWater"/>).</summary>
    public (double X, double Z) HoverWaterPoint { get; private set; }
    /// <summary>0.40: hover of world things of other parts (cave mouths, World/CaveMouthClicks.cs): id, title and detail, or null.</summary>
    public Func<Vector2, (string Id, string Title, string Detail)?> WorldHover { get; set; }
    /// <summary>0.40: the thing <see cref="WorldHover"/> found under the mouse cursor ("cave:3"), or null.</summary>
    public string HoverPlace { get; private set; }
    /// <summary>Building under the mouse cursor (no pile in front of it), or null.</summary>
    public Building HoverBuilding => _hoverBuilding;
    /// <summary>The building the player walks to in order to use it, or null.</summary>
    public Building UseTarget => _useId != 0 ? _session?.Buildings.Get(_useId) : null;
    /// <summary>Remove mode of the build menu: hovering a building describes tearing it down.</summary>
    public bool BuildRemoveMode { get; set; }
    /// <summary>0.39: the clan marked this node for clearing; the building waits for the hero to tear it down (set by Main).</summary>
    public Func<ResourceId, bool> NodeMarked { get; set; }
    public Func<long, bool> DemolishWaits { get; set; }
    /// <summary>Number of BuildingUsed raised so far (for tests).</summary>
    public int BuildingUseCount { get; private set; }
    /// <summary>Walking to water to drink.</summary>
    public bool IsDrinking => _drinking;
    /// <summary>Number of sips sent to the authority so far (for tests).</summary>
    public int DrinkCount { get; private set; }
    /// <summary>Food and water allow sprinting (stage 19; from the local or mirrored values).</summary>
    public bool CanSprint => VitalsRules.CanSprint(_session?.Vitals, Balancing.Current);
    /// <summary>Speed multiplier from food and water (1, or Balancing.StarvingSpeedFactor at 0).</summary>
    public float VitalsSpeedFactor => VitalsRules.SpeedFactor(_session?.Vitals, Balancing.Current);

    /// <summary>Group of the local player character (the HUD finds it for the water hover text).</summary>
    public const string LocalGroup = "local_player";

    /// <summary>Items that went into the inventory (gathering or pickup).</summary>
    public event Action<string, int> ItemsGained;
    /// <summary>Short message for the player; true = warning.</summary>
    public event Action<string, bool> Notice;
    /// <summary>The hero arrived at the building he was sent to (Main lets him build, work, deliver … there).</summary>
    public event Action<Building> BuildingUsed;
    internal void RaiseBuildingUsed(Building building)
    {
        BuildingUseCount++;
        // Shift + right click on a damaged building repairs it before anything else (Main.OnBuildingUsed).
        RepairClick = _repairUseId != 0 && building != null && _repairUseId == building.Id && DefenseRules.NeedsRepair(building);
        _repairUseId = 0;
        OpensOnArrival = _openUseId != 0 && building != null && _openUseId == building.Id;
        _openUseId = 0;
        BuildingUsed?.Invoke(building);
        RepairClick = false;
        OpensOnArrival = false;
    }

    long _repairUseId, _openUseId;
    /// <summary>True while BuildingUsed runs for a Shift + right click on a damaged building: the hero repairs it.</summary>
    public bool RepairClick { get; private set; }
    /// <summary>True while BuildingUsed runs for <see cref="WalkToAndOpen"/>.</summary>
    public bool OpensOnArrival { get; private set; }

    /// <summary>Scripts and tests: the hero walks there and the window opens (a player: right click, then left click).</summary>
    public bool WalkToAndOpen(Building building)
    {
        if (!StartUsing(building)) return false;
        _openUseId = building.Id;
        return true;
    }

    /// <summary>Walks to a damaged building and repairs it (Shift + right click). False = nothing to repair.</summary>
    public bool StartRepair(Building building)
    {
        if (!DefenseRules.NeedsRepair(building) || !StartUsing(building)) return false;
        _repairUseId = building.Id;
        return true;
    }

    void InitGathering(WorldView view)
    {
        _session = view.Session;
        _field = view.Resources;
        _fx = view.Effects;
        if (_session?.Vitals != null)
        {
            _lastFood = _session.Vitals.Food;
            _lastWater = _session.Vitals.Water;
        }
        AddToGroup(LocalGroup);
        HookActions();
        if (!_exitHooked)
        {
            _exitHooked = true;
            TreeExiting += UnhookActions;
        }
    }

    /// <summary>Follows the events of the session's actions (set by Main; may be replaced, e.g. when a host opens).</summary>
    void HookActions()
    {
        var actions = _session?.Actions;
        if (ReferenceEquals(actions, _actions)) return;
        UnhookActions();
        _actions = actions;
        if (_actions != null) _actions.EventReceived += OnGameEvent;
    }

    void UnhookActions()
    {
        if (_actions != null) _actions.EventReceived -= OnGameEvent;
        _actions = null;
    }

    // ---------------------------------------------------------------- public control

    /// <summary>Set by Main: the ruin under a screen position, and the click on it (its window).</summary>
    public Func<Vector2, Ruin> RuinPick { get; set; }
    public Action<Ruin> RuinUse { get; set; }
    /// <summary>0.34 "Gedankenlenkung": true = no build reach (tear-down hover is never blocked by distance).</summary>
    public Func<bool> NoReachLimit { get; set; }

    /// <summary>"select" in a cave (first person): strike or pick up what is under the crosshair.</summary>
    public bool Interact(Vector2 screen)
    {
        if (_session == null) return false;
        if (PickPile(screen) is { } pile) return StartPickup(pile);
        return PickNode(screen) is { } node && StartGathering(node);
    }

    /// <summary>
    /// Walks (or swims) towards the water point until it is within drinking reach, then sends a
    /// <see cref="DrinkCommand"/> (one sip). False if the point is no water or the player is not thirsty.
    /// </summary>
    public bool StartDrinking(double x, double z)
    {
        if (_session == null || !IsWater(x, z)) return false;
        if (!VitalsRules.HasRoom(_session.Vitals.Water))
        {
            Warn(VitalsRules.TextNotThirsty);
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        if (HasTarget) ClearTarget(); // 0.40
        _drinking = true;
        _drinkX = x;
        _drinkZ = z;
        _drinkTries = 0;
        return true;
    }

    /// <summary>Building under a screen position (ray against the footprint boxes), or null.</summary>
    public Building PickBuilding(Vector2 screen) => _view.Buildings?.Pick(screen);

    /// <summary>Walks next to the building, then raises <see cref="BuildingUsed"/>.</summary>
    public bool StartUsing(Building building)
    {
        if (building == null || _session == null || _session.Buildings.Get(building.Id) == null) return false;
        if (Swimming)
        {
            Warn(GameAuthority.TextInWater);
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        StopGathering();
        StopPickup();
        StopDrinking();
        if (HasTarget) ClearTarget(); // 0.40: not first to where an earlier click sent him
        _walkingOut = false;
        _repairUseId = _openUseId = 0;
        _useId = building.Id;
        _useTries = 0;
        return true;
    }

    /// <summary>Stops walking to a building.</summary>
    public void StopUsing()
    {
        if (_useId == 0) return;
        _useId = 0;
        if (HasTarget) ClearTarget();
    }

    /// <summary>Distance at which a building is used: the figure stands next to its footprint.</summary>
    public const double UseReach = 1.3;

    void UpdateUseJob(bool moveInput)
    {
        if (_useId == 0) return;
        var b = _session.Buildings.Get(_useId);
        if (!InputEnabled || moveInput || Swimming || b == null)
        {
            StopUsing();
            return;
        }
        var f = b.GetFootprint();
        if (UseAtPortal(b)) return; // 0.13: the hero works at a mine from its portal
        if (WalkOutFirst(b, f)) return; // 0.40: never from inside the site (PlayerStepAside.cs)
        if (f.DistanceTo(WorldX, WorldZ) <= UseReach)
        {
            StopUsing();
            LookAt(f.CenterX, f.CenterZ);
            RaiseBuildingUsed(b);
            return;
        }
        if (!HasTarget)
        {
            if (++_useTries > 3)
            {
                Warn("Kein Weg dorthin");
                StopUsing();
                return;
            }
            // 0.52.1: a site: a free spot beside it, first one he reaches straight. The point below can lie in the piece of a
            // fence he has just finished: he was sent to the other side and ran round the whole fence, back and forth.
            if (_useTries == 1 && !OnStructure && WorkedFromOutside(b) && SpotBeside(new[] { f }) is { } spot)
            {
                WalkTo(spot.X, spot.Z);
                return;
            }
            // The closest point beside the footprint, from another side on later tries.
            double cx = Math.Clamp(WorldX, f.X0, f.X1), cz = Math.Clamp(WorldZ, f.Z0, f.Z1);
            double ux = WorldX - cx, uz = WorldZ - cz, d = Math.Sqrt(ux * ux + uz * uz);
            if (d < 1e-3)
            {
                ux = WorldX - f.CenterX;
                uz = WorldZ - f.CenterZ;
                d = Math.Max(1e-3, Math.Sqrt(ux * ux + uz * uz));
            }
            double angle = (_useTries - 1) * 0.9;
            double rx = ux / d * Math.Cos(angle) - uz / d * Math.Sin(angle), rz = ux / d * Math.Sin(angle) + uz / d * Math.Cos(angle);
            double stand = Radius + 0.45;
            WalkTo(cx + rx * stand, cz + rz * stand);
        }
    }

    /// <summary>
    /// 0.13: a finished mine is used from its portal (the hero works there like a miner, visible in front of
    /// it), not from the nearest side of the footprint, which may lie in the rock. True = handled.
    /// </summary>
    bool UseAtPortal(Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        if (!MineRules.IsMine(def) || b.Construction != null || BuildRemoveMode) return false;
        var (px, pz) = MineRules.Portal(b, def);
        double dx = px - WorldX, dz = pz - WorldZ;
        if (dx * dx + dz * dz <= 0.8 * 0.8)
        {
            StopUsing();
            var f = b.GetFootprint(def);
            LookAt(f.CenterX, f.CenterZ);
            RaiseBuildingUsed(b);
            return true;
        }
        if (!HasTarget)
        {
            if (++_useTries > 3)
            {
                Warn("Kein Weg dorthin");
                StopUsing();
                return true;
            }
            WalkTo(px, pz);
        }
        return true;
    }

    /// <summary>"Kiste – öffnen", "Werkbank – herstellen", "Lagerfeuer – kochen"; null = nothing to use (0.13, BuildingUseRules).</summary>
    public static string UseVerb(BuildingDef def) => BuildingUseRules.Verb(def);

    /// <summary>The building takes a click: something to hammer on or a window to open.</summary>
    public static bool CanUse(Building b) => b != null && (b.Construction != null || DefenseRules.HeroRepairs(b) || b.Upgrade != null || DemolishRules.Running(b) || BuildingUseRules.OpensWindow(BuildingDatabase.Get(b.Def))); // 0.34: tear-down; 0.13: work buildings; 0.31: towers; 0.38: houses, Holzfällerhütte (BuildingUseRules.InfoWindow)

    void DescribeBuilding(Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        string name = def?.Name ?? b.Def;
        if (BuildRemoveMode)
        {
            if (DemolishRules.Running(b)) // 0.34: a second click stops the tear-down
            {
                HoverTitle = $"{name} – wird abgerissen ({(int)(DemolishRules.Progress(b, def) * 100)} %)";
                HoverDetail = $"{BindingLabel("select")}: Abriss abbrechen (nichts geht verloren)";
                HoverBlocked = false;
                return;
            }
            HoverTitle = $"{name} – abreißen";
            // 0.34: beyond the reach the warning sits right here at the mouse (orange), not in the build menu.
            HoverBlocked = NoReachLimit?.Invoke() != true && !SiteRules.InReach(b.GetFootprint(def), WorldX, WorldZ, _session.Buildings, VillageRules.LocalTeam);
            string refund = DemolishRules.RefundText(b, def);
            HoverDetail = HoverBlocked ? SiteRules.TextTooFar // 0.49
                : $"{BindingLabel("select")} zum Abreißen" + (b.Construction == null ? $" · dauert {DemolishRules.Seconds(def):0} s Arbeit" : "")
                + (refund.Length > 0 ? $" · zurück{(b.Construction == null ? " bei 100 %" : "")}: {refund}" : ""); // 0.34: tear-down takes time
            return;
        }
        DescribeUse(b); // PlayerCommand.cs
    }

    /// <summary>Stops walking to the water (no sip).</summary>
    public void StopDrinking()
    {
        if (!_drinking) return;
        _drinking = false;
        if (HasTarget) ClearTarget();
    }

    /// <summary>True if the point is water to drink from (same test as the authority).</summary>
    public bool IsWater(double x, double z) =>
        _gen != null && _gen.InBounds(x, z) && _gen.Height(x, z) < WaterLevel - GameAuthority.DrinkMinDepth;

    /// <summary>Water surface point under a screen position.</summary>
    public bool PickWater(Vector2 screen, out double x, out double z) =>
        _view.PickGround(screen, out x, out z) && IsWater(x, z);

    /// <summary>Walks to the node (if needed) and works on it until it is used up.</summary>
    public bool StartGathering(ResourceNode node)
    {
        if (node == null || _field == null) return false;
        string reason = BlockReason(node);
        if (reason != null)
        {
            Warn(reason);
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        StopPickup();
        StopDrinking();
        StopUsing();
        if (_job != null && _job.Id == node.Id) return true;
        StopGathering();
        if (HasTarget) ClearTarget(); // 0.40: not first to where an earlier click sent him
        _job = node;
        _approachTries = 0;
        return true;
    }

    /// <summary>Stops working; the node keeps what is left.</summary>
    public void StopGathering()
    {
        if (_job != null && _proxyBegun) _fx?.End(_job);
        if (_job != null && HasTarget) ClearTarget();
        _job = null;
        _working = false;
        _proxyBegun = false;
        _phase = 0f;
        _shownProgress = 0f;
    }

    /// <summary>0.39: how far a click in a cave picks up a pile (the authority allows PickupSlack more than the normal radius; a little less here for the movement latency).</summary>
    public static double CavePickupReach => Balancing.Current.PickupRadius + GameAuthority.PickupSlack * 0.7;

    /// <summary>0.39: a click in a cave on something out of reach: a short hint, no walk. Returns false.</summary>
    public bool CaveTooFar()
    {
        Warn(TextCaveCloser, false);
        return false;
    }

    /// <summary>Walks to the pile and picks it up (also one the player has just dropped). 0.39: in a cave only within reach, without a walk.</summary>
    public bool StartPickup(ItemPile pile)
    {
        if (pile == null || _session == null || _session.Piles.Get(pile.Id) != pile) return false;
        if (Swimming)
        {
            Warn(GameAuthority.TextInWater);
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        if (InCave && Distance(pile.X, pile.Z) > CavePickupReach) return CaveTooFar(); // 0.39: in a cave he never walks by a click
        StopGathering();
        StopDrinking();
        StopUsing();
        if (HasTarget) ClearTarget(); // 0.40
        _pileJob = pile;
        _pileTries = 0;
        _disarmed.Remove(pile.Id);
        return true;
    }

    public void StopPickup()
    {
        if (_pileJob == null) return;
        _pileJob = null;
        if (HasTarget) ClearTarget();
    }

    /// <summary>A pile the player just dropped: not picked up automatically until the player has stepped away from it.</summary>
    public void DisarmPickup(ItemPile pile)
    {
        if (pile != null) _disarmed.Add(pile.Id);
    }

    // ---------------------------------------------------------------- frame

    /// <summary>Runs before the movement of the frame. Returns true while the figure works (no walking).</summary>
    bool UpdateGathering(float dt, double delta, bool moveInput)
    {
        if (_session == null) return false;
        _clock += delta;
        HookActions();
        using (Profiler.Scope("hero.hover")) UpdateHover(delta); // 0.31 profiler sub-sections of "hero"
        using (Profiler.Scope("hero.pickup")) UpdatePickup(delta);
        _warnTimer -= delta;
        bool working;
        using (Profiler.Scope("hero.jobs"))
        {
            UpdateReload52(dt, moveInput); // 0.52: spanning the crossbow (PlayerCrossbow52.cs); before the jobs, which take over from it
            UpdatePileJob(moveInput);
            UpdateUseJob(moveInput);
            UpdateDrinking(moveInput);
            working = UpdateJob(dt, moveInput);
            working |= UpdateBuildWork(dt, moveInput); // 0.13: hammering on a construction site (PlayerBuilding.cs)
            working |= UpdateHeroWork(dt, moveInput); // 0.13: working at a field, mill … (PlayerHeroWork.cs)
            working |= UpdateCombat(dt, moveInput); // 0.14: attacking an enemy (PlayerCombat.cs)
            working |= UpdateWellDrink(dt, moveInput); // 0.31: drinking at a well (PlayerWellDrink.cs)
            working |= UpdateSaplingPull(dt, moveInput); // 0.34: pulling a sapling (PlayerSaplingPull.cs)
        }
        using (Profiler.Scope("hero.highlight")) SyncHighlight();
        return working;
    }

    bool UpdateJob(float dt, bool moveInput)
    {
        if (_job == null)
        {
            HideToolLater(dt);
            return false;
        }
        if (!InputEnabled || Swimming || moveInput || !_field.IsPresent(_job.Id))
        {
            StopGathering();
            return false;
        }
        var tool = _session.Inventory.GearTool(_job.Def.ToolClass) ?? _session.Inventory.BestTool(_job.Def.ToolClass); // 0.34: the gear slot (the server fills an empty one from the bag)
        if (tool == null)
        {
            Warn(BlockReason(_job));
            StopGathering();
            return false;
        }

        if (!InReach(_job, 0.05f))
        {
            _working = false;
            if (!HasTarget)
            {
                if (++_approachTries > 3)
                {
                    Warn("Kein Weg dorthin");
                    StopGathering();
                    return false;
                }
                var (ax, az) = ApproachPoint(_job);
                WalkTo(ax, az);
            }
            return false;
        }

        if (HasTarget) ClearTarget();
        if (!_working)
        {
            _working = true;
            _phase = 0f;
            _struck = false;
            if (!_proxyBegun)
            {
                // The ratio lets a partly mined rock's proxy start at its current size.
                float ratio = _job.MaxUnits > 0 ? (float)Math.Clamp(_field.UnitsLeft(_job) / _job.MaxUnits, 0.0, 1.0) : 1f;
                _fx?.Begin(_job, ratio);
                _proxyBegun = true;
            }
        }
        ShowTool(_job.Def.ToolClass);
        WorkLabel = $"{_job.Def.Name} {_job.Def.Verb}";

        float cycle = GameAuthority.StrikeCycle(_job.Def, tool) / HeroGatherFactor; // 0.16: "Abbautempo" (PlayerRunes.cs)
        _phase += dt / cycle;
        // The authority ignores strikes that come faster than its rate limit (e.g. right after a
        // restart of the work): such a hit waits until it may land.
        if (!_struck && _phase >= CharacterModel.StrikePhase && _clock - _lastStrikeSent >= StrikeSpacing * cycle)
        {
            _struck = true;
            _lastStrikeSent = _clock;
            _session.Actions?.Send(new StrikeNodeCommand(_job.Id)); // single player: the answer is already handled here
            if (_job == null) return false;
        }
        if (_phase >= 1f)
        {
            _phase -= 1f;
            _struck = false;
        }

        double left = _field.UnitsLeft(_job);
        float progress = _job.MaxUnits > 0 ? 1f - (float)(left / _job.MaxUnits) : 1f;
        _shownProgress = Mathf.Lerp(_shownProgress, progress, 1f - Mathf.Exp(-dt * 10f));
        return true;
    }

    // ---------------------------------------------------------------- events of the authority

    void OnGameEvent(GameEvent e)
    {
        if (_session == null || !IsInstanceValid(this)) return;
        switch (e)
        {
            case NodeChangedEvent n:
                OnNodeChanged(n);
                break;
            case ItemsGainedEvent g:
                OnItemsGained(g);
                break;
            case NoticeEvent { Topic: not null }: // 0.49: told by the warning column (Main.OnWarningEvent)
                break;
            case NoticeEvent n:
                // 0.49: a server text may name a key ("{key:toggle_diplomacy}"): every player reads his own binding.
                if (n.Warning) Warn(KeyText.Resolve(n.Text), force: n.Text is CombatRules.TextDefeated or CombatRules.TextDefeatedKept); // 0.14: the defeat is never swallowed by an earlier warning
                else if (!string.IsNullOrEmpty(n.Text)) Notice?.Invoke(KeyText.Resolve(n.Text), false);
                break;
            case WorkStoppedEvent w:
                if (_job != null && _job.Id == w.Node)
                {
                    Warn(w.Reason);
                    StopGathering();
                }
                break;
            case PileUpsertEvent p:
                if (p.Pile != null && p.DroppedByNetId != 0 && p.DroppedByNetId == _actions?.LocalNetId)
                    DisarmPickup(_session.Piles.Get(p.Pile.Id));
                break;
            case PileRemovedEvent r:
                _takeSent.Remove(r.PileId);
                break;
            case VitalsEvent v:
                OnVitals(v);
                break;
            case TownDrinkEvent td: // 0.31: drinking at a well (PlayerWellDrink.cs)
                OnWellDrink(td);
                break;
            case CombatHitEvent h when h.TargetNet != 0 && h.TargetNet == _actions?.LocalNetId: // 0.49 (PlayerDefend49.cs)
                OnHeroHit(h);
                break;
            case HeroDodgeEvent d: // 0.49 (PlayerDodge49.cs)
                OnDodge(d);
                break;
            case HeroRespawnEvent r: // 0.14 (PlayerCombat.cs)
                OnRespawn(r);
                break;
            case HeroDownEvent d when d.Down && d.NetId == _actions?.LocalNetId: // 0.14 (PlayerDeath.cs)
                OnHeroDown(d);
                break;
        }
    }

    // ---------------------------------------------------------------- drinking and eating

    void UpdateDrinking(bool moveInput)
    {
        if (!_drinking) return;
        if (!InputEnabled || moveInput)
        {
            StopDrinking();
            return;
        }
        double reach = Radius + Balancing.Current.DrinkReach - 0.2;
        if (Distance(_drinkX, _drinkZ) <= reach)
        {
            double x = _drinkX, z = _drinkZ;
            StopDrinking();
            LookAt(x, z);
            if (!VitalsRules.HasRoom(_session.Vitals.Water))
            {
                Warn(VitalsRules.TextNotThirsty);
                AudioManager.Play(Sfx.Denied);
                return;
            }
            DrinkCount++;
            _session.Actions?.Send(new DrinkCommand(x, z));
            return;
        }
        if (!HasTarget)
        {
            if (++_drinkTries > 3)
            {
                Warn("Kein Weg dorthin");
                StopDrinking();
                return;
            }
            WalkTo(_drinkX, _drinkZ);
        }
    }

    /// <summary>Food or water rose since the last report: we ate or drank (sound and floating text).</summary>
    void OnVitals(VitalsEvent v)
    {
        bool known = float.IsFinite(_lastFood) && float.IsFinite(_lastWater);
        float food = v.Food - _lastFood, water = v.Water - _lastWater;
        _lastFood = v.Food;
        _lastWater = v.Water;
        if (known && water > 0.5f) OnWellSip(v); // 0.38: the gesture follows the sip's tick (PlayerWellDrink.cs)
        if (!known || (food <= 0.5f && water <= 0.5f)) return;
        AudioManager.Play(food > 0.5f ? Sfx.Eat : Sfx.Drink);
        float y = Elevation + 2.1f;
        if (food > 0.5f)
        {
            _fx?.FloatingText(WorldX, WorldZ, y, $"+{Mathf.RoundToInt(food)} Sättigung", new Color(1f, 0.82f, 0.55f));
            y += 0.3f;
        }
        if (water > 0.5f) _fx?.FloatingText(WorldX, WorldZ, y, $"+{Mathf.RoundToInt(water)} Wasser", new Color(0.6f, 0.85f, 1f));
    }

    /// <summary>A node changed by any player: hit, fall and crumble effects with sounds; ends our job when it is used up.</summary>
    void OnNodeChanged(NodeChangedEvent e)
    {
        var node = _field?.Get(e.Node);
        if (node == null) return;
        bool mine = _actions != null && e.ByNetId == _actions.LocalNetId;
        bool ours = _job != null && _job.Id == e.Node;
        bool depleted = e.State != null && e.State.Status == NodeStatus.Depleted;
        if (mine && e.Fx != NodeFx.None) StrikeCount++;
        if (e.Fx != NodeFx.None && (mine || ours || Distance(node.X, node.Z) <= RemoteFxRange)) PlayNodeFx(node, e, depleted);
        if (!ours || !depleted) return;

        if (e.Fx is NodeFx.Felled or NodeFx.Depleted)
        {
            _proxyBegun = false; // the effect hands the decoration back by itself
            _shownProgress = 1f;
            _job = null;
            _working = false;
            _toolHide = 1.2f;
        }
        else
        {
            StopGathering();
        }
    }

    void PlayNodeFx(ResourceNode node, NodeChangedEvent e, bool depleted)
    {
        double left = depleted ? 0 : _field.UnitsLeft(node);
        float ratio = node.MaxUnits > 0 ? (float)Math.Clamp(left / node.MaxUnits, 0.0, 1.0) : 0f;
        float before = node.MaxUnits > 0 ? (float)Math.Clamp((left + 1.0) / node.MaxUnits, 0.0, 1.0) : 1f;
        _fx?.Strike(node, ratio, e.FromX, e.FromZ, before);
        AudioManager.PlayAt(node.IsTree ? Sfx.ChopWood : Sfx.MineRock, RenderPos(node, node.IsTree ? 1.1f : 0.4f));
        if (e.Fx is not (NodeFx.Felled or NodeFx.Depleted)) return;
        if (node.IsTree)
        {
            _fx?.Felled(node, e.FromX, e.FromZ);
            AudioManager.PlayAt(Sfx.TreeFall, RenderPos(node, 2f));
        }
        else
        {
            _fx?.Depleted(node);
            AudioManager.PlayAt(Sfx.RockCrumble, RenderPos(node, 0.3f));
        }
    }

    /// <summary>Items went into our inventory: HUD feed and a floating text at the node (gathered) or the player (picked up).</summary>
    void OnItemsGained(ItemsGainedEvent g)
    {
        if (g.Count <= 0 || string.IsNullOrEmpty(g.Item)) return;
        ItemsGained?.Invoke(g.Item, g.Count);
        string text = $"+{ItemDatabase.Amount(g.Item, g.Count)}";
        ulong frame = Engine.GetProcessFrames();
        if (g.From is { } from)
        {
            // Texts of one strike arrive together: stack them like before.
            if (frame != _gainFrame || _gainFrom != from) _gainLine = 0;
            _gainFrame = frame;
            _gainFrom = from;
            var node = _field?.Get(from);
            if (node != null)
            {
                float textY = node.Ground + (node.IsTree ? 1.7f : 0.5f + node.Scale * 0.5f);
                _fx?.FloatingText(node.X, node.Z, textY + _gainLine * 0.05f, text, new Color(1f, 0.95f, 0.78f));
            }
            _gainLine++;
            return;
        }
        _fx?.FloatingText(WorldX, WorldZ, Elevation + 2.1f, text, new Color(0.85f, 1f, 0.85f));
        if (_pickupSoundFrame != frame)
        {
            _pickupSoundFrame = frame;
            AudioManager.Play(Sfx.Pickup);
        }
    }

    // ---------------------------------------------------------------- hover

    void UpdateHover(double delta)
    {
        if (!InputEnabled)
        {
            _hover = null;
            _hoverPile = null;
            _hoverBuilding = null;
            _hoverSapling = null;
            HoverPlace = null; // 0.40
            HoverWater = false;
            HoverShip = null; // 0.40
            HoverFoe = null;
            return;
        }
        if ((_hoverTimer -= delta) > 0) return;
        _hoverTimer = 0.066;

        var vp = GetViewport();
        Vector2 screen = AimOverride ?? vp.GetMousePosition();
        bool overUi = AimOverride == null && vp.GuiGetHoveredControl() != null;
        bool valid = !overUi && vp.GetVisibleRect().HasPoint(screen);
        HoverWater = false;
        HoverShip = null; // 0.40
        _hoverSapling = null;
        HoverPlace = null; // 0.40
        HoverFoe = null;
        HoverCommand = Who.ShipsOnly ? ClickCommand.Sail : ClickCommand.Walk;
        if (InBuildMode)
        {
            // Build mode: only buildings, and only for tearing down (the ghost shows the rest).
            _hover = null;
            _hoverPile = null;
            _hoverBuilding = valid && BuildRemoveMode ? PickBuilding(screen) : null;
            if (_hoverBuilding != null) DescribeBuilding(_hoverBuilding);
            else if (valid && BuildRemoveMode) DescribeMark(_hover = PickNode(screen)); // 0.39
            return;
        }
        if (HoverShipAt(valid, screen)) return; // 0.40 (PlayerAboard.cs)
        if (valid && !InCave && _view.Units?.HoverUnit is { } foe && foe.Team != _view.Units.LocalTeam && _session.Units?.Get(foe.Id) != null) // in caves the crosshair shows it (CaveHud)
        {
            HoverFoe = foe;
            _hover = null;
            _hoverPile = null;
            _hoverBuilding = null;
            DescribeFoe(foe);
            return;
        }
        using (Profiler.Scope("hero.pick.pile")) _hoverPile = valid ? PickPile(screen) : null;
        if (valid && _hoverPile == null && WorldHover?.Invoke(screen) is { } place) // 0.40: a cave mouth, in front of the trees and rocks around it
        {
            (HoverPlace, HoverTitle, HoverDetail, HoverBlocked) = (place.Id, place.Title, place.Detail, Swimming);
            if (Who.Hero) HoverCommand = ClickCommand.Enter;
            _hoverBuilding = null;
            _hover = null;
            return;
        }
        using (Profiler.Scope("hero.pick.building")) _hoverBuilding = valid && _hoverPile == null ? PickBuilding(screen) : null;
        using (Profiler.Scope("hero.pick.node")) _hover = valid && _hoverPile == null && _hoverBuilding == null ? PickNode(screen) : null;

        if (_hoverPile != null)
        {
            DescribePile(_hoverPile);
            return;
        }
        if (_hoverBuilding != null)
        {
            DescribeBuilding(_hoverBuilding);
            return;
        }
        if (valid && RuinPick?.Invoke(screen) is { } ruin)
        {
            _hover = null;
            DescribeRuin(ruin);
            return;
        }
        if (_hover == null && valid && (_hoverSapling = PickSapling(screen)) is { } sapling) // a right click pulls it (PlayerSaplingPull.cs)
        {
            DescribeSapling(sapling);
            return;
        }
        if (_hover == null)
        {
            using (Profiler.Scope("hero.pick.water"))
                if (valid && PickWater(screen, out double wx, out double wz)) DescribeWater(wx, wz);
            return;
        }
        using var text = Profiler.Scope("hero.hover.text");

        DescribeNode(_hover);
    }

    /// <summary>
    /// Guaranteed yield of the remaining <paramref name="units"/> as "6–12 Stein" or "6–12 Holz, 2–4 Äste"
    /// (drops with a chance below 1 are left out). Empty if nothing is left.
    /// </summary>
    static string YieldText(ResourceDef def, int units)
    {
        if (def == null || units <= 0) return "";
        var sums = new List<(string Item, int Min, int Max)>();
        void Add(DropDef d, int times)
        {
            if (d == null || d.Chance < 1f || string.IsNullOrEmpty(d.Item)) return;
            int i = sums.FindIndex(s => s.Item == d.Item);
            var add = (d.Item, d.Min * times, d.Max * times);
            if (i < 0) sums.Add(add);
            else sums[i] = (d.Item, sums[i].Min + add.Item2, sums[i].Max + add.Item3);
        }
        foreach (var d in def.PerUnit) Add(d, units);
        foreach (var d in def.OnDepleted) Add(d, 1);
        return string.Join(", ", sums.Take(2).Select(s =>
            (s.Min == s.Max ? $"{s.Min}" : $"{s.Min}–{s.Max}") + " " + ItemDatabase.NameFor(s.Item, s.Max)));
    }

    /// <summary>0.39: a tree or rock under the mouse in the demolish tool: a click marks it for the workers.</summary>
    void DescribeMark(ResourceNode node)
    {
        if (node == null) return;
        bool marked = NodeMarked?.Invoke(node.Id) == true;
        HoverBlocked = false;
        HoverTitle = marked ? $"{node.Def.Name} – markiert" : $"{node.Def.Name} – markieren";
        HoverDetail = marked ? $"Wird von den Arbeitern geräumt · {BindingLabel("select")}: Markierung aufheben"
            : $"{BindingLabel("select")}: von den Arbeitern räumen lassen · ziehen: viele auf einmal";
    }

    /// <summary>Tree or rock under a screen position: a short ray segment above the ground hit is tested.</summary>
    public ResourceNode PickNode(Vector2 screen)
    {
        if (_field == null || !_view.PickGround(screen, out double gx, out double gz)) return null;
        var cam = _view.Rig.Camera;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        if (d.Y > -0.005f) return null;
        float groundY = Mathf.Max(_gen.Height(gx, gz), 0f);
        float tHit = (groundY - o.Y) / d.Y;
        float tStart = Mathf.Max(0f, tHit - 12f / -d.Y);
        var s = o + d * tStart;
        return _field.Pick(s.X + (double)_view.OriginX, s.Y, s.Z + (double)_view.OriginZ, d, tHit - tStart + 1.5f);
    }

    /// <summary>
    /// Item pile under a screen position: distance to the screen line from the bundle to the
    /// floating icon, at least 14 px or half a metre at the pile's depth.
    /// </summary>
    public ItemPile PickPile(Vector2 screen)
    {
        if (_session == null || _session.Piles.All.Count == 0) return null;
        if (!_view.PickGround(screen, out double gx, out double gz)) return null;
        var cam = _view.Rig.Camera;
        var right = cam.GlobalBasis.X;
        ItemPile best = null;
        float bestD = float.MaxValue;
        foreach (var pile in _session.Piles.Near(gx, gz, 6.0))
        {
            float ground = Mathf.Max(GroundAt(pile.X, pile.Z), WaterLevel);
            var bottom = new Vector3((float)(pile.X - _view.OriginX), ground + 0.2f, (float)(pile.Z - _view.OriginZ));
            var top = bottom + new Vector3(0f, 0.85f, 0f);
            if (cam.IsPositionBehind(bottom)) continue;
            Vector2 a = cam.UnprojectPosition(bottom), b = cam.UnprojectPosition(top);
            float radius = Mathf.Max(14f, (cam.UnprojectPosition(bottom + right * 0.5f) - a).Length());
            float d = DistanceToSegment(screen, a, b);
            if (d <= radius && d < bestD)
            {
                best = pile;
                bestD = d;
            }
        }
        return best;
    }

    static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        float t = len2 < 1e-6f ? 0f : Mathf.Clamp((p - a).Dot(ab) / len2, 0f, 1f);
        return (a + ab * t).DistanceTo(p);
    }

    // ---------------------------------------------------------------- pickup

    void UpdatePickup(double delta)
    {
        if ((_pickupTimer -= delta) > 0) return;
        _pickupTimer = 0.2;
        float radius = Balancing.Current.PickupRadius;
        var piles = _session.Piles;
        _disarmed.RemoveWhere(id => piles.Get(id) is not { } p || p.Items.Count == 0 || Distance(p.X, p.Z) > radius + 0.4);
        if (_takeSent.Count > 0)
        {
            foreach (var id in _takeSent.Where(kv => _clock - kv.Value >= TakeRepeat).Select(kv => kv.Key).ToList()) _takeSent.Remove(id);
        }
        if (Swimming) return;

        foreach (var pile in piles.Near(WorldX, WorldZ, radius))
        {
            if (_disarmed.Contains(pile.Id) || !AnyFits(pile)) continue;
            SendTake(pile);
        }
    }

    void UpdatePileJob(bool moveInput)
    {
        if (_pileJob == null) return;
        var pile = _pileJob;
        // 0.40: the pile was merged into one next to it (ItemPilesMerge.cs): walk on to that one.
        if (InputEnabled && !moveInput && !Swimming && _session.Piles.Get(pile.Id) == null && pile.Items.Count > 0
            && _session.Piles.Near(pile.X, pile.Z, PileStore.DenseMergeRadius).FirstOrDefault(p => pile.Items.All(e => p.Items.Any(o => o.Item == e.Item && o.Count >= e.Count))) is { } heir)
        {
            StopPickup();
            StartPickup(heir);
            return;
        }
        if (!InputEnabled || moveInput || Swimming || _session.Piles.Get(pile.Id) != pile)
        {
            StopPickup();
            return;
        }
        bool cave = InCave; // 0.39: from where he stands (StartPickup checked the reach)
        if (Distance(pile.X, pile.Z) <= (cave ? CavePickupReach : Balancing.Current.PickupRadius + 0.05))
        {
            StopPickup();
            var (fits, total) = WhatFits(pile);
            if (fits == 0)
            {
                Warn(GameAuthority.TextInventoryFull);
                AudioManager.Play(Sfx.Denied);
                return;
            }
            if (SendTake(pile) && fits < total) Warn("Inventar voll – Rest bleibt liegen");
            return;
        }
        if (cave)
        {
            StopPickup();
            CaveTooFar();
            return;
        }
        if (!HasTarget)
        {
            if (++_pileTries > 3)
            {
                Warn("Kein Weg dorthin");
                StopPickup();
                return;
            }
            WalkTo(pile.X, pile.Z);
        }
    }

    /// <summary>
    /// Asks the authority to move what fits from the pile into the inventory. Not sent again for
    /// the same pile within <see cref="TakeRepeat"/> s (the answer may still be on its way).
    /// Returns false if throttled.
    /// </summary>
    bool SendTake(ItemPile pile)
    {
        if (_session.Actions == null) return false;
        if (_takeSent.TryGetValue(pile.Id, out double sent) && _clock - sent < TakeRepeat) return false;
        _takeSent[pile.Id] = _clock;
        _session.Actions.Send(new TakePileCommand(pile.Id));
        return true;
    }

    /// <summary>True if at least one item of the pile fits into the (local) inventory.</summary>
    bool AnyFits(ItemPile pile)
    {
        foreach (var entry in pile.Items)
        {
            if (entry != null && entry.Count > 0 && !string.IsNullOrEmpty(entry.Item) && _session.Inventory.SpaceFor(entry.Item) > 0) return true;
        }
        return false;
    }

    /// <summary>How many items of the pile would fit into the (local) inventory, and how many it holds.</summary>
    (int Fits, int Total) WhatFits(ItemPile pile)
    {
        var copy = new Inventory(_session.Inventory.SlotCount);
        copy.LoadData(_session.Inventory.ToData());
        int fits = 0, total = 0;
        foreach (var entry in pile.Items)
        {
            if (entry == null || entry.Count <= 0 || string.IsNullOrEmpty(entry.Item)) continue;
            total += entry.Count;
            fits += entry.Count - copy.Add(entry.Item, entry.Count);
        }
        return (fits, total);
    }

    // ---------------------------------------------------------------- highlight

    void SyncHighlight()
    {
        var hl = _view.Highlight;
        if (hl == null) return;
        bool blocked = _hover != null && HoverBlocked;
        if (!SameNode(_hover, _hlHover) || blocked != _hlBlocked)
        {
            _hlHover = _hover;
            _hlBlocked = blocked;
            hl.SetHover(_hover, blocked);
        }
        if (_hoverPile != _hlHoverPile)
        {
            _hlHoverPile = _hoverPile;
            hl.SetHoverPile(_hoverPile);
        }
        if (!SameNode(_job, _hlTarget))
        {
            _hlTarget = _job;
            hl.SetTarget(_job);
        }
        if (_pileJob != _hlTargetPile)
        {
            _hlTargetPile = _pileJob;
            hl.SetTargetPile(_pileJob);
        }
        var building = _hoverBuilding ?? UseTarget;
        bool remove = building != null && InBuildMode && BuildRemoveMode;
        if (building != _hlBuilding || remove != _hlBuildingRemove)
        {
            _hlBuilding = building;
            _hlBuildingRemove = remove;
            _view.Buildings?.SetHighlight(building, remove);
        }
    }

    static bool SameNode(ResourceNode a, ResourceNode b) => a == null ? b == null : b != null && a.Id == b.Id;

    // ---------------------------------------------------------------- helpers

    /// <summary>Why this node cannot be worked on right now, or null.</summary>
    public string GatherProblem(ResourceNode node) => node == null || _session == null ? GameAuthority.TextInWater : BlockReason(node);

    string BlockReason(ResourceNode node)
    {
        if (Swimming) return GameAuthority.TextInWater;
        if (_session.Inventory.GearTool(node.Def.ToolClass) == null && _session.Inventory.BestTool(node.Def.ToolClass) == null) return GameAuthority.NeedsToolText(node.Def.ToolClass);
        return null;
    }

    public static string ToolName(string toolClass) => GameAuthority.ToolName(toolClass);

    /// <summary>Short German name of the first binding of an action, e.g. "Linksklick" or "F".</summary>
    static string BindingLabel(string action)
    {
        if (!InputMap.HasAction(action)) return "";
        foreach (var e in InputMap.ActionGetEvents(action))
        {
            switch (e)
            {
                case InputEventMouseButton mb:
                    return mb.ButtonIndex switch
                    {
                        MouseButton.Left => "Linksklick",
                        MouseButton.Right => "Rechtsklick",
                        MouseButton.Middle => "Mittelklick",
                        _ => $"Maustaste {(int)mb.ButtonIndex}",
                    };
                case InputEventKey key:
                    var code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
                    return OS.GetKeycodeString(code);
            }
        }
        return "";
    }

    static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public bool InReach(ResourceNode node, float slack = 0f) =>
        Distance(node.X, node.Z) <= Radius + node.ReachRadius + Balancing.Current.GatherReach + slack;

    (double X, double Z) ApproachPoint(ResourceNode node)
    {
        double dx = WorldX - node.X, dz = WorldZ - node.Z;
        double d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3)
        {
            dx = 1;
            d = 1;
        }
        // Retry from another side if the direct way was blocked.
        double angle = (_approachTries - 1) * 0.9;
        double ux = dx / d, uz = dz / d;
        double rx = ux * Math.Cos(angle) - uz * Math.Sin(angle), rz = ux * Math.Sin(angle) + uz * Math.Cos(angle);
        double stand = Radius + node.ReachRadius + Balancing.Current.GatherReach * 0.55;
        return (node.X + rx * stand, node.Z + rz * stand);
    }

    double Distance(double x, double z) => Math.Sqrt((WorldX - x) * (WorldX - x) + (WorldZ - z) * (WorldZ - z));

    Vector3 RenderPos(ResourceNode node, float up) =>
        new((float)(node.X - _view.OriginX), node.Ground + up, (float)(node.Z - _view.OriginZ));

    void Warn(string text, bool force = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!force && _warnTimer > 0) return;
        _warnTimer = 3.0;
        Notice?.Invoke(text, true);
    }

    void ShowTool(string toolClass)
    {
        _toolHide = 1.2f;
        if (_toolShown == toolClass) return;
        _toolShown = toolClass;
        _model.SetTool(toolClass);
    }

    void HideToolLater(float dt)
    {
        if (_toolShown == null) return;
        _toolHide -= dt;
        if (_toolHide > 0f) return;
        _toolShown = null;
        _model.SetTool(null);
    }

    /// <summary>Facing towards the node, site or workplace while working, or null.</summary>
    float? WorkFacing()
    {
        if (_working && _job != null) return FacingTo(_job.X, _job.Z);
        long at = _buildSite != 0 ? _buildSite : HasTarget ? 0 : _heroWorkId;
        if (at == 0 || _session?.Buildings.Get(at) is not { } b) return null;
        var f = b.GetFootprint();
        return FacingTo(f.CenterX, f.CenterZ);
    }
}
