using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Gathering (concept 6.8) and picking up items for the player character.
/// "interact" (left mouse by default) on a tree or rock walks there and works on it until it
/// is used up; on an item pile it walks there and picks it up. WASD or "move_to" (right mouse)
/// cancels. Every swing yields one unit at the strike of the animation; drops go into the
/// inventory, what does not fit lands in an item pile. Piles within the pickup radius are also
/// collected automatically, except one the player has just dropped.
/// </summary>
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
    readonly HashSet<ItemPile> _disarmed = new();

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

    /// <summary>Items that went into the inventory (gathering or pickup).</summary>
    public event Action<string, int> ItemsGained;
    /// <summary>Short message for the player; true = warning.</summary>
    public event Action<string, bool> Notice;

    void InitGathering(WorldView view)
    {
        _session = view.Session;
        _field = view.Resources;
        _fx = view.Effects;
    }

    // ---------------------------------------------------------------- public control

    /// <summary>"interact" at a screen position: an item pile is picked up, a tree or rock gathered.</summary>
    public bool Interact(Vector2 screen)
    {
        if (_session == null) return false;
        var pile = PickPile(screen);
        if (pile != null) return StartPickup(pile);
        var node = PickNode(screen);
        return node != null && StartGathering(node);
    }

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
        if (_job != null && _job.Id == node.Id) return true;
        StopGathering();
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

    /// <summary>Walks to the pile and picks it up (also one the player has just dropped).</summary>
    public bool StartPickup(ItemPile pile)
    {
        if (pile == null || _session == null || _session.Piles.Get(pile.Id) != pile) return false;
        if (Swimming)
        {
            Warn("Im Wasser nicht möglich");
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        StopGathering();
        _pileJob = pile;
        _pileTries = 0;
        _disarmed.Remove(pile);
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
        if (pile != null) _disarmed.Add(pile);
    }

    // ---------------------------------------------------------------- frame

    /// <summary>Runs before the movement of the frame. Returns true while the figure works (no walking).</summary>
    bool UpdateGathering(float dt, double delta, bool moveInput)
    {
        if (_session == null) return false;
        UpdateHover(delta);
        UpdatePickup(delta);
        _warnTimer -= delta;
        UpdatePileJob(moveInput);
        bool working = UpdateJob(dt, moveInput);
        SyncHighlight();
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
        var tool = _session.Inventory.BestTool(_job.Def.ToolClass);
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
                SetMoveTarget(ax, az);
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

        float cycle = Mathf.Max(0.2f, _job.Def.SecondsPerUnit / Mathf.Max(0.1f, tool.ToolPower));
        _phase += dt / cycle;
        if (!_struck && _phase >= CharacterModel.StrikePhase)
        {
            _struck = true;
            Strike(_job);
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

    void Strike(ResourceNode node)
    {
        var changes = _session.Changes;
        double before = _field.UnitsLeft(node);
        int taken = changes.Harvest(node.Id, node.MaxUnits, node.RegenPerHour, 1);
        StrikeCount++;
        bool depleted = changes.IsDepleted(node.Id);

        var drops = new List<ItemStack>();
        if (taken > 0)
        {
            int step = unchecked((int)Math.Floor(changes.Now * 8.0) * 64 + (int)before);
            var rng = ResourceRules.RngFor(changes.Seed, node.Id, step);
            for (int i = 0; i < taken; i++) ResourceRules.RollDrops(node.Def.PerUnit, rng, drops);
            if (depleted) ResourceRules.RollDrops(node.Def.OnDepleted, rng, drops);
        }

        double left = depleted ? 0 : _field.UnitsLeft(node);
        float ratio = node.MaxUnits > 0 ? (float)Math.Clamp(left / node.MaxUnits, 0.0, 1.0) : 0f;
        _fx?.Strike(node, ratio, WorldX, WorldZ);
        AudioManager.PlayAt(node.IsTree ? Sfx.ChopWood : Sfx.MineRock, RenderPos(node, node.IsTree ? 1.1f : 0.4f));
        Give(drops, node);

        if (depleted)
        {
            if (node.IsTree)
            {
                _fx?.Felled(node, WorldX, WorldZ);
                AudioManager.PlayAt(Sfx.TreeFall, RenderPos(node, 2f));
            }
            else
            {
                _fx?.Depleted(node);
                AudioManager.PlayAt(Sfx.RockCrumble, RenderPos(node, 0.3f));
            }
            _proxyBegun = false; // the effect hands the decoration back by itself
            _shownProgress = 1f;
            _job = null;
            _working = false;
            _toolHide = 1.2f;
        }
        else if (taken == 0)
        {
            StopGathering();
        }
    }

    /// <summary>Puts drops into the inventory; what does not fit goes onto a pile between node and player.</summary>
    void Give(List<ItemStack> drops, ResourceNode node)
    {
        var overflow = new List<ItemStack>();
        int line = 0;
        float textY = node.Ground + (node.IsTree ? 1.7f : 0.5f + node.Scale * 0.5f);
        foreach (var stack in drops)
        {
            int rest = _session.Inventory.Add(stack.Item, stack.Count);
            int got = stack.Count - rest;
            if (got > 0)
            {
                ItemsGained?.Invoke(stack.Item, got);
                _fx?.FloatingText(node.X, node.Z, textY + line * 0.05f, $"+{got} {ItemDatabase.NameOf(stack.Item)}", new Color(1f, 0.95f, 0.78f));
                line++;
            }
            if (rest > 0) overflow.Add(new ItemStack(stack.Item, rest));
        }
        if (overflow.Count == 0) return;

        double dx = WorldX - node.X, dz = WorldZ - node.Z;
        double d = Math.Max(1e-3, Math.Sqrt(dx * dx + dz * dz));
        double off = node.ReachRadius + 0.35;
        _session.Piles.Drop(node.X + dx / d * off, node.Z + dz / d * off, overflow);
        Warn("Inventar voll – liegt am Boden", force: false);
    }

    // ---------------------------------------------------------------- hover

    void UpdateHover(double delta)
    {
        if (!InputEnabled)
        {
            _hover = null;
            _hoverPile = null;
            return;
        }
        if ((_hoverTimer -= delta) > 0) return;
        _hoverTimer = 0.066;

        var vp = GetViewport();
        Vector2 screen = AimOverride ?? vp.GetMousePosition();
        bool overUi = AimOverride == null && vp.GuiGetHoveredControl() != null;
        bool valid = !overUi && vp.GetVisibleRect().HasPoint(screen);
        _hoverPile = valid ? PickPile(screen) : null;
        _hover = valid && _hoverPile == null ? PickNode(screen) : null;

        if (_hoverPile != null)
        {
            DescribePile(_hoverPile);
            return;
        }
        if (_hover == null) return;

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
        _disarmed.RemoveWhere(p => p.Items.Count == 0 || Distance(p.X, p.Z) > radius + 0.4);
        if (Swimming) return;

        foreach (var pile in _session.Piles.Near(WorldX, WorldZ, radius))
        {
            if (_disarmed.Contains(pile)) continue;
            TakePile(pile);
        }
    }

    void UpdatePileJob(bool moveInput)
    {
        if (_pileJob == null) return;
        var pile = _pileJob;
        if (!InputEnabled || moveInput || Swimming || _session.Piles.Get(pile.Id) != pile)
        {
            StopPickup();
            return;
        }
        if (Distance(pile.X, pile.Z) <= Balancing.Current.PickupRadius + 0.05)
        {
            StopPickup();
            int got = TakePile(pile);
            if (_session.Piles.Get(pile.Id) == pile)
            {
                Warn(got > 0 ? "Inventar voll – Rest bleibt liegen" : "Inventar voll");
                if (got == 0) AudioManager.Play(Sfx.Denied);
            }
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
            SetMoveTarget(pile.X, pile.Z);
        }
    }

    /// <summary>Moves what fits from the pile into the inventory. Returns the number of items moved.</summary>
    int TakePile(ItemPile pile)
    {
        int total = 0;
        foreach (var moved in _session.Piles.TakeInto(pile, _session.Inventory))
        {
            if (moved.IsEmpty) continue;
            total += moved.Count;
            ItemsGained?.Invoke(moved.Item, moved.Count);
            _fx?.FloatingText(WorldX, WorldZ, Elevation + 2.1f, $"+{moved.Count} {ItemDatabase.NameOf(moved.Item)}", new Color(0.85f, 1f, 0.85f));
        }
        if (total > 0) AudioManager.Play(Sfx.Pickup);
        return total;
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
    }

    static bool SameNode(ResourceNode a, ResourceNode b) => a == null ? b == null : b != null && a.Id == b.Id;

    // ---------------------------------------------------------------- helpers

    /// <summary>Why this node cannot be worked on right now, or null.</summary>
    string BlockReason(ResourceNode node)
    {
        if (Swimming) return "Im Wasser nicht möglich";
        if (_session.Inventory.BestTool(node.Def.ToolClass) == null) return $"Benötigt eine {ToolName(node.Def.ToolClass)}";
        return null;
    }

    public static string ToolName(string toolClass) => toolClass switch
    {
        "axe" => "Axt",
        "pickaxe" => "Spitzhacke",
        _ => toolClass ?? "",
    };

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
