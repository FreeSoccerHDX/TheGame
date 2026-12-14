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
/// "interact" (left mouse by default) on a tree or rock walks there and works on it until it
/// is used up; on an item pile it walks there and picks it up. WASD or "move_to" (right mouse)
/// cancels. Every swing yields one unit at the strike of the animation; drops go into the
/// inventory, what does not fit lands in an item pile. Piles within the pickup radius are also
/// collected automatically, except one the player has just dropped. "interact" on water walks
/// to the shore (or swims) until the point is within drinking reach and takes a sip
/// (roadmap stage 19). "interact" on a building walks next to it and raises
/// <see cref="BuildingUsed"/> (stage 20; Main opens the chest or the station's crafting window).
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
    public bool IsWorking => _working || _pullHold != null; // 0.34: the hold on a sapling shows the work bar too (PlayerSaplingPull.cs)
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
    /// <summary>0.40: the label of the "interact" key for hover texts of other parts.</summary>
    public static string InteractLabel => BindingLabel("interact");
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
    /// <summary>The player walked up to a clicked building and uses it (Main opens storage or crafting). Stage 20.</summary>
    public event Action<Building> BuildingUsed;
    internal void RaiseBuildingUsed(Building building)
    {
        BuildingUseCount++;
        // 0.36: Shift + click on a damaged building repairs it instead of using it (Main.VillageBuildingUsed).
        RepairClick = _repairUseId != 0 && building != null && _repairUseId == building.Id && DefenseRules.NeedsRepair(building);
        _repairUseId = 0;
        BuildingUsed?.Invoke(building);
        RepairClick = false;
    }

    long _repairUseId;
    /// <summary>0.36: true while BuildingUsed runs for a Shift-click on a damaged building: the hero repairs it.</summary>
    public bool RepairClick { get; private set; }

    /// <summary>0.36: walks to a damaged building and repairs it (Shift + click; tests). False = nothing to repair.</summary>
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
    /// <summary>0.34: set by Main; true = the building was used from afar (no walk). Null = always walk.</summary>
    public Func<Building, bool> RemoteUse { get; set; }
    /// <summary>0.40: set by Main; left click on a building in the free camera while the hero is not selected, true = handled.</summary>
    public Func<Building, bool> FreeCameraUse { get; set; }
    /// <summary>0.34 "Gedankenlenkung": true = no build reach (tear-down hover is never blocked by distance).</summary>
    public Func<bool> NoReachLimit { get; set; }

    /// <summary>"interact" at a screen position: an item pile is picked up, a building used, a tree or rock gathered, water drunk.</summary>
    public bool Interact(Vector2 screen)
    {
        if (_session == null) return false;
        var pile = PickPile(screen);
        if (pile != null) return StartPickup(pile);
        var building = PickBuilding(screen);
        if (building != null && Input.IsKeyPressed(Key.Shift) && DefenseRules.NeedsRepair(building)) return StartRepair(building); // 0.36: Shift + click repairs
        if (building != null && !DefenseRules.Wrecked(building) && RemoteUse?.Invoke(building) == true) return true; // 0.34 "Gedankenlenkung": a far building opens its research or upgrade at once
        if (building == null && RuinPick?.Invoke(screen) is { } ruin)
        {
            RuinUse?.Invoke(ruin);
            return true;
        }
        if (building != null) return CanUse(building) && StartUsing(building); // 0.13: nothing to use: no walk
        var node = PickNode(screen);
        if (node != null) return StartGathering(node);
        return PickWater(screen, out double wx, out double wz) && StartDrinking(wx, wz);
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
            double dx = f.CenterX - WorldX, dz = f.CenterZ - WorldZ;
            if (dx * dx + dz * dz > 1e-4) Facing = Mathf.Atan2((float)-dx, (float)-dz);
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
            double fx = f.CenterX - WorldX, fz = f.CenterZ - WorldZ;
            if (fx * fx + fz * fz > 1e-4) Facing = Mathf.Atan2((float)-fx, (float)-fz);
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

    /// <summary>0.13: a click on the building does something (a site to build, a window to open).</summary>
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
                HoverDetail = $"{BindingLabel("interact")}: Abriss abbrechen (nichts geht verloren)";
                HoverBlocked = false;
                return;
            }
            if (DemolishWaits?.Invoke(b.Id) == true) // 0.39: the hero is on his way
            {
                HoverTitle = $"{name} – der Held reißt es gleich ab";
                HoverDetail = $"{BindingLabel("interact")}: doch nicht abreißen";
                HoverBlocked = false;
                return;
            }
            HoverTitle = $"{name} – abreißen";
            // 0.34: beyond the reach the warning sits right here at the mouse (orange), not in the build menu.
            HoverBlocked = NoReachLimit?.Invoke() != true && !BuildRules.InReach(b.GetFootprint(def), WorldX, WorldZ);
            string refund = def == null ? "" : string.Join(", ", BuildPriceRules.Refund(b, def).Select(c => $"{c.Amount} {ItemDatabase.NameOf(c.Item)}"));
            HoverDetail = HoverBlocked ? $"{ControlRules.TextFarWalk} und reißt es ab" // 0.39
                : $"{BindingLabel("interact")} zum Abreißen" + (b.Construction == null ? $" · dauert {DemolishRules.Seconds(def):0} s Arbeit" : "")
                + (refund.Length > 0 ? $" · zurück{(b.Construction == null ? " bei 100 %" : "")}: {refund}" : ""); // 0.34: tear-down takes time
            return;
        }
        if (DemolishRules.Running(b)) // 0.34: torn down: the hero helps
        {
            HoverBlocked = Swimming;
            HoverTitle = $"{name} – {DemolishRules.TextBar} {(int)(DemolishRules.Progress(b, def) * 100)} %";
            HoverDetail = Swimming ? GameAuthority.TextInWater
                : _buildSite == b.Id ? "Du reißt hier mit ab · Arbeiter mit „Bauen“ helfen"
                : $"{BindingLabel("interact")} zum Mithelfen beim Abriss";
            return;
        }
        HoverBlocked = Swimming;
        if (b.Construction != null) // 0.11: construction site (0.13: own hint while the hero builds it)
        {
            HoverTitle = $"Baustelle: {name} – {(int)(VillageRules.Progress(b, def) * 100)} %";
            HoverDetail = Swimming ? GameAuthority.TextInWater
                : _buildSite == b.Id ? "Du baust hier mit · Arbeiter helfen, wenn „Bauen“ an ist"
                : $"{BindingLabel("interact")} zum Mitbauen";
        }
        else if (b.Upgrade != null && !DefenseRules.HeroRepairs(b)) // 0.15: an upgrade runs: the hero builds on it
        {
            HoverTitle = $"{name} – {UpgradeLines.StepText(b)} – {(int)(UpgradeRules.Progress(b, def) * 100)} %";
            HoverDetail = Swimming ? GameAuthority.TextInWater
                : _buildSite == b.Id ? "Du baust hier mit · Arbeiter helfen, wenn „Bauen“ an ist"
                : $"{BindingLabel("interact")} zum Mitbauen";
        }
        else if (DefenseRules.Wrecked(b)) // 0.36: below 20 % the building does not work: a click repairs it
        {
            HoverTitle = $"{name} – {DefenseRules.TextWrecked} ({(int)(DefenseRules.Fraction(b) * 100)} %)";
            HoverDetail = Swimming ? GameAuthority.TextInWater
                : _buildSite == b.Id ? "Du reparierst · Arbeiter helfen, wenn „Bauen“ an ist"
                : $"{BindingLabel("interact")} zum {DefenseRules.TextRepair} · unter 20 % arbeitet es nicht";
        }
        else if (DefenseRules.IsTower(def)) // 0.31: a watchtower opens its window (crew, repair, upgrade)
        {
            HoverTitle = $"{name} – {(int)DefenseRules.Health(b)} / {(int)DefenseRules.MaxHealth(b)}";
            HoverDetail = _buildSite == b.Id ? "Du reparierst · Arbeiter helfen, wenn „Bauen“ an ist"
                : $"{BindingLabel("interact")}: Fenster öffnen (Besatzung, Reparatur, Ausbau) · Schützen oben: {b.Garrison}";
        }
        else if (DefenseRules.HeroRepairs(b)) // 0.14: damaged: the hero repairs it
        {
            HoverTitle = $"{name} – {(int)DefenseRules.Health(b)} / {(int)DefenseRules.MaxHealth(b)}";
            HoverDetail = Swimming ? GameAuthority.TextInWater
                : _buildSite == b.Id ? "Du reparierst · Arbeiter helfen, wenn „Bauen“ an ist"
                : $"{BindingLabel("interact")} zum {DefenseRules.TextRepair}";
        }
        else if (VillageRules.IsWell(def) && !Swimming) // 0.31: a left click drinks at the well (PlayerWellDrink.cs)
        {
            bool thirsty = _session?.NeedsEnabled != false && VitalsRules.HasRoom(_session?.Vitals?.Water ?? PlayerVitals.Max);
            HoverTitle = thirsty ? $"{name} – trinken" : $"{name} – öffnen";
            HoverDetail = _wellDrinkId == b.Id ? "Du trinkst hier"
                : thirsty ? $"{BindingLabel("interact")}: hingehen und trinken (kostenlos) · {BuildingRoleRules.VillageLabel}"
                : $"{BindingLabel("interact")}: Fenster öffnen (Arbeiter schöpfen Wasser ins Lager) · {BuildingRoleRules.VillageLabel}";
        }
        else if (HeroWorkRules.CanWork(def) && !Swimming) // 0.13: the hero works there himself (PlayerHeroWork.cs)
        {
            HoverTitle = $"{name} – {BuildingUseRules.Verb(def)}";
            HoverDetail = _heroWorkId == b.Id
                ? $"Du arbeitest hier mit ({HeroWorkRules.ActivityText(def.Id)}) · {BindingLabel("interact")}: Fenster öffnen"
                : $"{BindingLabel("interact")}: Fenster öffnen (Vorrat, Arbeiter{(HeroWorkRules.HeroMayWork(def) ? ", mitarbeiten" : "")}) · {BuildingRoleRules.VillageLabel}"; // 0.15; 0.34: the hero works only on the field
            if (b.Def == FoodRules.Field && _session != null) // 0.13 field care: growth and "wird gepflegt"
                HoverDetail += $" · {FieldCareRules.StatusText(b, _session.Changes.Now, _session.Units?.All)}";
        }
        else if (UseVerb(def) is { } verb) // 0.13: only actions that exist (BuildingUseRules)
        {
            HoverTitle = $"{name} – {verb}";
            HoverDetail = Swimming ? GameAuthority.TextInWater : $"{BindingLabel("interact")} zum {BuildingUseRules.Noun(def)}";
        }
        else
        {
            HoverTitle = name;
            HoverBlocked = false;
            HoverDetail = def?.Description is { Length: > 0 } d && d.Length <= 90 ? d : "";
        }
        string power = PowerInfo.Text(b, PowerView.Store?.All); // stage 24
        if (power.Length > 0) HoverDetail += (HoverDetail.Length > 0 ? " · " : "") + power;
        // 0.36: a damaged building that does something else on a click: the repair stays reachable.
        if (b.Construction == null && DefenseRules.NeedsRepair(b) && !DefenseRules.HeroRepairs(b) && _buildSite != b.Id && !Swimming)
            HoverDetail += (HoverDetail.Length > 0 ? "\n" : "") + $"Umschalt + {BindingLabel("interact")}: {DefenseRules.TextRepair} ({(int)(DefenseRules.Fraction(b) * 100)} %)";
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
            case NoticeEvent n:
                if (n.Warning) Warn(n.Text, force: n.Text == CombatRules.TextDefeated); // 0.14: the defeat is never swallowed by an earlier warning
                else if (!string.IsNullOrEmpty(n.Text)) Notice?.Invoke(n.Text, false);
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
            double dx = x - WorldX, dz = z - WorldZ;
            if (dx * dx + dz * dz > 1e-4) Facing = Mathf.Atan2((float)-dx, (float)-dz);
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
        string text = $"+{g.Count} {ItemDatabase.NameOf(g.Item)}";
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
        using (Profiler.Scope("hero.pick.pile")) _hoverPile = valid ? PickPile(screen) : null;
        if (valid && _hoverPile == null && WorldHover?.Invoke(screen) is { } place) // 0.40: a cave mouth, in front of the trees and rocks around it
        {
            (HoverPlace, HoverTitle, HoverDetail, HoverBlocked) = (place.Id, place.Title, place.Detail, Swimming);
            _hoverBuilding = null;
            _hover = null;
            return;
        }
        using (Profiler.Scope("hero.pick.building")) _hoverBuilding = valid && _hoverPile == null ? PickBuilding(screen) : null;
        using (Profiler.Scope("hero.pick.node")) _hover = valid && _hoverPile == null && _hoverBuilding == null ? PickNode(screen) : null;

        if (_hoverPile != null)
        {
            DescribePile(_hoverPile);
            if ((_hoverSapling = PickSapling(screen)) != null) HoverDetail += $" · {BindingLabel("interact")} 1 s halten: Setzling herausziehen"; // 0.34: a bag lying at a sapling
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
            (HoverTitle, HoverDetail) = ($"Ruine: {BuildingDatabase.Get(ruin.Of.Def)?.Name}", $"{BindingLabel("interact")}: {RuinRules.TextRebuild} oder {RuinRules.TextClear.ToLowerInvariant()}");
            return;
        }
        if (_hover == null && valid && (_hoverSapling = PickSapling(screen)) is { } sapling) // 0.34: hold to pull it (PlayerSaplingPull.cs)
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

        var node = _hover;
        string noun = Capitalize(node.Def.Verb);
        // Units = strikes left (each strike harvests one unit); the yield is the sum of the
        // per-unit drops plus the bonus when the node is used up.
        int units = (int)Math.Floor(_field.UnitsLeft(node));
        string yield = YieldText(node.Def, units);
        string amount = $"{units}/{node.MaxUnits} Schläge" + (yield.Length > 0 ? $" · ergibt {yield}" : "");
        string reason = BlockReason(node);
        HoverTitle = node.Def.Name;
        HoverBlocked = reason != null;
        HoverDetail = reason != null ? $"{reason} · {amount}" : $"{BindingLabel("interact")} zum {noun} · {amount}";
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
            (s.Min == s.Max ? $"{s.Min}" : $"{s.Min}–{s.Max}") + " " + ItemDatabase.NameOf(s.Item)));
    }

    /// <summary>0.39: a tree or rock under the mouse in the demolish tool: a click marks it for the workers.</summary>
    void DescribeMark(ResourceNode node)
    {
        if (node == null) return;
        bool marked = NodeMarked?.Invoke(node.Id) == true;
        HoverBlocked = false;
        HoverTitle = marked ? $"{node.Def.Name} – markiert" : $"{node.Def.Name} – markieren";
        HoverDetail = marked ? $"Wird von den Arbeitern geräumt · {BindingLabel("interact")}: Markierung aufheben"
            : $"{BindingLabel("interact")}: von den Arbeitern räumen lassen · ziehen: viele auf einmal";
    }

    void DescribeWater(double x, double z)
    {
        HoverWater = true;
        HoverWaterPoint = (x, z);
        HoverTitle = "Wasser";
        bool thirsty = VitalsRules.HasRoom(_session.Vitals.Water);
        HoverBlocked = !thirsty;
        HoverDetail = thirsty
            ? $"{BindingLabel("interact")} zum Trinken · +{Mathf.RoundToInt(Balancing.Current.DrinkAmount)} Wasser"
            : VitalsRules.TextNotThirsty;
    }

    void DescribePile(ItemPile pile)
    {
        var parts = new List<string>();
        bool fits = false;
        foreach (var entry in pile.Items)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Item) || entry.Count <= 0) continue;
            parts.Add($"{entry.Count} × {ItemDatabase.NameOf(entry.Item)}");
            if (_session.Inventory.SpaceFor(entry.Item) > 0) fits = true;
        }
        HoverTitle = parts.Count == 0 ? "Gegenstände" : string.Join(", ", parts.Take(3)) + (parts.Count > 3 ? " …" : "");
        HoverBlocked = !fits;
        HoverDetail = fits ? $"{BindingLabel("interact")} zum Aufheben" : "Inventar voll";
        if (fits && InCave && Distance(pile.X, pile.Z) > CavePickupReach) // 0.39
        {
            HoverBlocked = true;
            HoverDetail = TextCaveCloser;
        }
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

    /// <summary>Facing towards the node while working, or null.</summary>
    float? WorkFacing()
    {
        if (!_working || _job == null) return null;
        double dx = _job.X - WorldX, dz = _job.Z - WorldZ;
        if (dx * dx + dz * dz < 1e-4) return null;
        return Mathf.Atan2((float)-dx, (float)-dz);
    }
}
