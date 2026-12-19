using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Placing and removing buildings (roadmap stage 20): footprint checks, cost and refund.
public sealed partial class GameAuthority
{
    readonly Dictionary<int, string> _buildOwnerIds = new();

    /// <summary>
    /// Stable PlayerId of a connected player (PlayerInfo.PlayerId), recorded as the Owner of the
    /// buildings they place. Without it the owner is "net:&lt;netId&gt;".
    /// </summary>
    public void SetPlayerId(int netId, string playerId)
    {
        if (string.IsNullOrEmpty(playerId)) _buildOwnerIds.Remove(netId);
        else _buildOwnerIds[netId] = playerId;
        PlayerIdSetDiplomacy(netId); // 0.30: clan tag of a (re)joining member (GameAuthority.Diplomacy.cs)
    }

    /// <summary>PlaceBuildingCommand / RemoveBuildingCommand; false = not a building command.</summary>
    bool HandleBuilding(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PlaceBuildingCommand c:
                PlaceBuilding(netId, p, c);
                return true;
            case RemoveBuildingCommand c:
                RemoveBuilding(netId, p, c.Id, c.Cancel, c.Timed ?? TimedDemolish); // 0.34: timed tear-down (GameAuthority.Demolish.cs)
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Why a building of <paramref name="def"/> cannot stand at origin cell (x, z) with this rotation
    /// (ground, slope, other buildings, resource nodes, player figures), or null if the spot is free.
    /// Reach and cost are checked separately. Shared by the authority and the client's build preview
    /// (which passes its mirrored state); <paramref name="players"/> may be null.
    /// </summary>
    public static string PlacementProblem(BuildingDef def, int x, int z, int rotation,
        Func<double, double, float> groundAt, INodeLookup nodes, WorldChanges changes, BuildingStore buildings,
        IEnumerable<(double X, double Z)> players = null, int level = 0)
    {
        if (def == null || !BuildAngle.Valid(def, rotation)) return BuildRules.TextNoRoom; // 0.36: gates also at 45°
        var f = Footprint.Of(def, x, z, rotation);
        // Levels (stage 11): range, allowed levels, platform support, stairs landing; buildings on
        // platforms skip the ground, node and player checks, overlap counts per level.
        string levelProblem = LevelRules.Problem(def, x, z, rotation, level, buildings, groundAt); // 0.37: stone stairs check the ground at the top
        if (levelProblem != null) return levelProblem;
        bool elevated = LevelRules.Elevated(def, level);

        if (groundAt != null && !elevated)
        {
            foreach (var (cx, cz) in f.Cells())
            {
                if (!(groundAt(cx + 0.5, cz + 0.5) > WaterLevel + BuildRules.LandMargin) && !PowerRules.NeedsWater(def) && !PierRules.IsPier(def))
                    return Gnomeworks.World.WorldGenerator.IsIce(groundAt(cx + 0.5, cz + 0.5)) ? BiomeRules.TextIce : BuildRules.TextWater;
            }
            if (PierRules.IsPier(def) && PierRules.GroundProblem(f, groundAt) is { } pierProblem) return pierProblem; // 0.40
            string waterProblem = PowerRules.WaterProblem(def, f, groundAt); // water wheel (stage 24)
            if (waterProblem != null) return waterProblem;
            string foodProblem = FoodRules.PlacementProblem(def, f, groundAt, WaterLevel); // 0.12: fisher's hut at the water
            if (foodProblem != null) return foodProblem;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int gz = f.Z0; gz <= f.Z1; gz++)
            for (int gx = f.X0; gx <= f.X1; gx++)
            {
                float h = groundAt(gx, gz);
                if (!float.IsFinite(h)) return BuildRules.TextNoRoom;
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
            }
            if (hi - lo > DefenseRules.MaxSlope(def) && !PowerRules.NeedsWater(def) && !WayRules.IsFreeStairs(def) && !PierRules.IsPier(def)) return BuildRules.TextTooSteep; // 0.14: walls steeper; 0.37: stone stairs follow the slope
        }

        if (buildings != null)
        {
            // 0.40: only buildings near enough to matter (their entrance, a mine's rock fill); in the order of their ids, so the
            // reason named first stays the same. Looking at every building cost the preview of a wall line 26 ms a frame.
            var close = buildings.Near(f.CenterX, f.CenterZ, Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5 + PlacementMargin);
            close.Sort(static (a, b) => a.Id.CompareTo(b.Id));
            foreach (var b in close)
            {
                var bdef = BuildingDatabase.Get(b.Def);
                if (b.GetFootprint(bdef).Overlaps(f) && LevelRules.Conflicts(def, level, bdef, b.Level) && !DefenseRules.Replaces(def, bdef)) return BuildRules.TextNoRoom; // 0.14: a gate replaces wall segments
                if (!DefenseRules.Replaces(def, bdef) && EntranceRules.Problem(def, f, rotation, level, b, bdef) is { } entrance) return entrance; // 0.15: entrances stay free (Entrances.cs)
                if (!elevated && level == 0 && MineBodyRules.BlocksPlacement(b, bdef, def, f, rotation, groundAt)) return BuildRules.TextNoRoom; // 0.38: the rock behind a mine is solid (MineBody.cs)
            }
            if (!elevated && DoorRules.Problem(def, f, rotation, level, buildings, groundAt) is { } door) return door; // no door shut in, a tower keeps a free side (DoorRules.cs)
        }

        if (nodes != null && !elevated)
        {
            double half = Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5;
            foreach (var (id, facts) in nodes.Near(f.CenterX, f.CenterZ, half + BuildRules.Clearance))
            {
                if (facts.Def == null || (changes != null && changes.IsDepleted(id))) continue;
                if (f.DistanceTo(facts.X, facts.Z) < facts.ReachRadius + BuildRules.Clearance) return BuildRules.TextNoRoom;
            }
        }

        string mineProblem = elevated ? null : MinePlacementProblem(def, f, rotation, groundAt); // 0.13; 0.36: a mine with its back against a rock wall (GameAuthority.Mine.cs)
        if (mineProblem != null) return mineProblem;

        return PlayerProblem(def, f, level, players);
    }

    /// <summary>0.40: buildings within this distance (m) of a footprint can block it: two mines' rock fill (MaxFill and shoulders) or an entrance cell between them.</summary>
    const double PlacementMargin = 2 * (MineBodyRules.MaxFill + MineBodyRules.Shoulder) + 2;

    /// <summary>The last part of <see cref="PlacementProblem"/>: a figure stands in the way (0.40: on its own, because the preview remembers the rest; PlacementCache).</summary>
    public static string PlayerProblem(BuildingDef def, Footprint f, int level, IEnumerable<(double X, double Z)> players)
    {
        if (players == null || LevelRules.Elevated(def, level) || LevelRules.IsPlatform(def) || WayRules.IsStrip(def)) return null; // 0.37: a path (0.40: or pier) may go under a figure
        foreach (var (px, pz) in players)
            if (f.DistanceTo(px, pz) < PlayerRadius) return BuildRules.TextNoRoom;
        return null;
    }

    void PlaceBuilding(int netId, Player p, PlaceBuildingCommand c)
    {
        var def = BuildingDatabase.Resolve(c.Def); // 0.40: a retired type (building.wall_walk) gives its replacement
        if (def == null || !BuildAngle.Valid(def, c.Rotation)) return; // 0.36: gates also at 45°
        string locked = BuildingLocked(TeamOf(netId), def); // 0.12: age and tech requirements (GameAuthority.Tech.cs)
        if (locked != null)
        {
            BuildRejected(netId, locked);
            return;
        }
        if (CastleRules.LimitProblem(def, TeamOf(netId), Buildings.All) is { } limit) // 0.45: one Burg per clan
        {
            BuildRejected(netId, limit);
            return;
        }
        var f = Footprint.Of(def, c.X, c.Z, c.Rotation);
        bool remote = NoReachLimit(TeamOf(netId)); // 0.34 "Gedankenlenkung": anywhere, also while swimming (GameAuthority.ResearchPerks.cs)
        if (p.Swimming && !remote)
        {
            BuildRejected(netId, BuildRules.TextWater);
            return;
        }
        if (!remote && !BuildRules.InReach(f, p.X, p.Z, ReachSlack))
        {
            BuildRejected(netId, BuildRules.TextTooFar);
            return;
        }
        var positions = new List<(double, double)>();
        foreach (var other in _players.Values) positions.Add((other.X, other.Z));
        string problem = PlacementProblem(def, c.X, c.Z, c.Rotation, GroundAt, Nodes, Changes, Buildings, positions, c.Level)
            ?? ShoreBuildingProblem(def, f, c.Rotation) // 0.40: the harbour faces deep water (GameAuthority.Harbour.cs)
            ?? DrillPlacementProblem(def, f, TeamOf(netId)) // 0.46: deposits the clan knows (GameAuthority.Drill46.cs)
            ?? FisherPlacementProblem(def, f, c.Rotation); // 0.40: boats need navigable water (GameAuthority.Fishing.cs)
        if (problem != null)
        {
            BuildRejected(netId, problem);
            return;
        }
        int team = TeamOf(netId);
        int turn = DefenseRules.IsTower(def) && c.Level == 0 && DoorRules.TowerSide(def, f, c.Rotation, team, Buildings, GroundAt) is >= 0 and var side ? side : c.Rotation;
        if (ReplacesForeign(def, f, team)) // 0.31: never over another team's walls (GameAuthority.Defense.cs)
        {
            BuildRejected(netId, BuildRules.TextNoRoom);
            return;
        }
        var stock = Village?.Of(team); // 0.11: costs come from the village stockpile first, then the inventory
        if (!BuildRules.CanAfford(def, p.Inventory, stock))
        {
            BuildRejected(netId, $"{BuildRules.TextMissing}: {BuildRules.MissingText(def, p.Inventory, stock)}");
            return;
        }

        TellPaid(netId, PayBuildCost(team, def, p.Inventory));
        ReplaceWalls(def, f, team); // 0.14: a gate goes over wall segments (GameAuthority.Defense.cs)
        var building = new Building
        {
            Def = def.Id,
            X = c.X,
            Z = c.Z,
            Rotation = turn,
            Level = c.Level,
            Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}",
            Team = team,
            Construction = SiteFor(def) ? 0f : null, // 0.11: a construction site until AddBuildWork finishes it
        };
        if (def.StorageSlots > 0)
        {
            building.Storage = new List<SlotData>();
            for (int i = 0; i < def.StorageSlots; i++) building.Storage.Add(new SlotData { Slot = i, Item = "", Count = 0 });
        }
        FixMineVein(building, def); // 0.36: a mine keeps the vein it was placed on (GameAuthority.Mine.cs)
        Buildings.Add(building);
        TurnTowersAt(building);
        StepUnitsOutOf(building); // fix 0.37: workers standing where the site goes step aside (GameAuthority.Village.cs)
        Sink?.Broadcast(new BuildingUpsertEvent(building.Clone(), netId));
        Events?.Publish(new BuildingPlaced(netId, building.Id, building.Def));
        SyncInventory(netId, p);
        WonderPlaced(building, def); // 0.46
        if (building.Construction != null) OnSitePlaced(building); // 0.13: nearby idle workers start at once (GameAuthority.BuildingOrder.cs)
    }

    void RemoveBuilding(int netId, Player p, long id, bool cancel = false, bool timed = false)
    {
        var building = Buildings.Get(id);
        if (building == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0)); // the sender's mirror is out of date
            return;
        }
        var def = BuildingDatabase.Get(building.Def);
        var f = building.GetFootprint(def);
        if (cancel)
        {
            CancelDemolish(netId, building); // 0.34 (GameAuthority.Demolish.cs)
            return;
        }
        if (!NoReachLimit(TeamOf(netId)) && !BuildRules.InReach(f, p.X, p.Z, ReachSlack)) // 0.34: "Gedankenlenkung"
        {
            BuildRejected(netId, BuildRules.TextTooFar);
            return;
        }
        if (timed && building.Construction == null)
        {
            StartDemolish(netId, building); // 0.34: a finished building is torn down over time; refund at 100 %
            return;
        }
        FinishRemoval(netId, p, building, def, f);
    }

    /// <summary>Removes the building and refunds it (0.34: at once for sites, at 100 % of a tear-down); p = who gets the refund (null = a pile). 0.40: returns the pile the store takes (null = none).</summary>
    ItemPile FinishRemoval(int netId, Player p, Building building, BuildingDef def, Footprint f)
    {
        long id = building.Id;
        _demolishBy.Remove(id);
        _demolishWork.Remove(id); // 0.40
        Buildings.Remove(id);
        Sink?.Broadcast(new BuildingRemovedEvent(id, netId));
        Events?.Publish(new BuildingRemoved(netId, id, building.Def));

        var gained = new List<ItemStack>();
        var rest = new List<ItemStack>();
        bool refundOverflow = false;
        bool toVillage = RefundToVillage(building, def); // 0.11: a site refunds into the stockpile
        foreach (var cost in toVillage ? new List<BuildCost>() : BuildPriceRules.Refund(building, def) /* 0.39: what was paid */)
        {
            if (p == null) // 0.40: no hero did it: the material lies there for the workers
            {
                rest.Add(new ItemStack(cost.Item, cost.Amount));
                continue;
            }
            int left = p.Inventory.Add(cost.Item, cost.Amount);
            if (cost.Amount - left > 0) gained.Add(new ItemStack(cost.Item, cost.Amount - left));
            if (left > 0)
            {
                rest.Add(new ItemStack(cost.Item, left));
                refundOverflow = true;
            }
        }
        foreach (var s in building.Storage ?? new List<SlotData>())
        {
            if (s != null && !string.IsNullOrEmpty(s.Item) && s.Count > 0) rest.Add(new ItemStack(s.Item, s.Count));
        }
        rest.AddRange(StationContents(building)); // crafting station: held ingredients and output (0.10)
        if (gained.Count > 0 && p != null)
        {
            SyncInventory(netId, p);
            foreach (var g in gained) Sink?.Send(netId, new ItemsGainedEvent(g.Item, g.Count, null));
        }
        if (rest.Count == 0) return null;
        if (refundOverflow) Sink?.Send(netId, new NoticeEvent(TextInventoryFullDropped, true));
        return DropGoods(f.CenterX, f.CenterZ, rest); // 0.40 (GameAuthority.DemolishGoods.cs)
    }

    void BuildRejected(int netId, string text) => Sink?.Send(netId, new NoticeEvent(text, true));
}
