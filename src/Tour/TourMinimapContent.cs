using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.33 (N2): what the minimap shows besides the ground – forest and rocks, foreign buildings, NPC settlements – inside the
// tour step "minimap" (TourMinimap.cs) and the MP group "minimap" (Bodo's part of MpMinimap).
public partial class Main
{
    /// <summary>
    /// Forest and rock dots are baked (cost per chunk), a felled tree vanishes from its chunk after the throttled re-bake and
    /// comes back when the node is reset; a building of another team shows in its team colour beside the own ones; the
    /// houses of the nearest NPC settlement show when the hero stands there. Restores what it changes.
    /// </summary>
    async Task TourMinimapContent(string dir, Minimap mm, double homeX, double homeZ)
    {
        var p = _world.Player;
        float mpp = mm.MetresPerPixel;

        // Forest and rocks: baked chunks with trees or rocks.
        bool baked = await WaitFor(() => mm.Nodes != null && mm.Nodes.ReadyCount > 0 && !mm.Nodes.Totals(mpp).Equals((0, 0)), 20);
        var nodes = mm.Nodes;
        var (trees, rocks) = nodes?.Totals(mpp) ?? (0, 0);
        GD.Print($"[auto] minimap: forest and rocks baked in {nodes?.ReadyCount ?? 0} chunks: {trees} trees, {rocks} rocks, {nodes?.AverageMs ?? 0:0.0} ms per chunk (background) ok={baked && trees + rocks > 0}");

        // A felled tree: gone from its chunk after the next re-bake (≤ RefreshSeconds), back when the node is reset (workers of
        // earlier steps may fell others meanwhile: fewer / more is enough).
        var tree = FindStandingTree(p.WorldX, p.WorldZ, 25, mm.Side * mpp * 0.4);
        if (tree == null && FindStandingTree(p.WorldX, p.WorldZ, 25, 600) is { } far) // none on the minimap: the hero goes to one
        {
            _world.TeleportPlayer(far.X - 30, far.Z);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            tree = FindStandingTree(p.WorldX, p.WorldZ, 25, mm.Side * mpp * 0.4);
        }
        if (tree is { } t && nodes != null)
        {
            await WaitFor(() => nodes.CountAt(t.X, t.Z, mpp).Trees >= 0, 10);
            int before = nodes.CountAt(t.X, t.Z, mpp).Trees, rebakes0 = nodes.Rebakes;
            var id = t.Id;
            _session.Actions.Send(new DebugInterestCommand("fell", t.X, t.Z));
            bool felled = await WaitFor(() => _session.Changes.IsDepleted(id), 5);
            double t0 = SimMsec() / 1000.0;
            bool gone = await WaitFor(() => nodes.CountAt(t.X, t.Z, mpp).Trees is >= 0 and var n && n < before && nodes.Rebakes > rebakes0, 8);
            double took = SimMsec() / 1000.0 - t0;
            int after = nodes.CountAt(t.X, t.Z, mpp).Trees;
            await Shot(dir, "minimap_felled");
            int rebakes1 = nodes.Rebakes;
            _session.Actions.Send(new DebugInterestCommand("reset", t.X, t.Z, Node: id));
            bool back = await WaitFor(() => nodes.CountAt(t.X, t.Z, mpp).Trees > after && nodes.Rebakes > rebakes1, 8);
            GD.Print($"[auto] minimap: tree {id} felled {felled}: chunk trees {before} -> {after} after {took:0.0} s (re-bake at most every {MinimapContentRules.RefreshSeconds:0.#} s) {gone}, reset -> {nodes.CountAt(t.X, t.Z, mpp).Trees} {back} ok={felled && gone && back}");
        }
        else GD.Print($"[auto] minimap: felling not checked, standing tree on the minimap {tree != null}, map of trees {nodes != null} ok=False");

        // A building of another team (a clan) beside the own ones: team colour, counted as foreign.
        const int otherTeam = 7;
        Building foreign = null;
        try
        {
            var def = BuildingDatabase.Get(VillageRules.House);
            var spot = def == null ? null : FreeOfBuildings(homeX - 35, homeZ - 30, 12, 90);
            if (spot is { } sp)
            {
                foreign = _session.Buildings.Add(new Building { Def = def.Id, X = (int)Math.Floor(sp.X), Z = (int)Math.Floor(sp.Z), Team = otherTeam, Owner = "minikarte-test" });
                bool drawn = await WaitFor(() =>
                {
                    mm.RedrawNow();
                    return mm.DrawnForeignTeams.Contains(otherTeam);
                }, 5);
                await Frames(2);
                await Shot(dir, "minimap_foreign");
                GD.Print($"[auto] minimap: foreign building #{foreign?.Id} of team {otherTeam} drawn {drawn} (foreign {mm.DrawnForeignBuildings}, teams [{string.Join(",", mm.DrawnForeignTeams)}]) own still {mm.DrawnBuildings} ok={drawn && mm.DrawnBuildings > 0 && !mm.DrawnForeignTeams.Contains(VillageRules.LocalTeam)}");
            }
            else GD.Print("[auto] minimap: foreign building not checked, no free ground within 90 m ok=False");
        }
        finally
        {
            if (foreign != null && _session.Buildings.Get(foreign.Id) != null) _session.Buildings.Remove(foreign.Id);
        }

        // The nearest NPC settlement: its houses in the faction's colour.
        var sites = _world.Generator?.Factions;
        var site = sites?.Sites.Where(x => _session.Factions?.Get(x.Id) is { Abandoned: false })
            .OrderBy(x => Dist(x.X, x.Z, homeX, homeZ)).FirstOrDefault();
        if (site != null)
        {
            try
            {
                _world.TeleportPlayer(site.X + site.Radius + 14, site.Z);
                _world.Rig.SnapToTarget();
                bool npc = await WaitFor(() =>
                {
                    mm.RedrawNow();
                    return mm.DrawnNpcBuildings > 0;
                }, 8);
                await Wait(1.0);
                mm.RedrawNow();
                await Frames(2);
                await Shot(dir, "minimap_npc");
                GD.Print($"[auto] minimap: NPC settlement '{site.Name}' houses drawn {mm.DrawnNpcBuildings} ok={npc}");
            }
            finally
            {
                _world.TeleportPlayer(homeX, homeZ);
                _world.Rig.SnapToTarget();
                await Wait(0.5);
            }
        }
        else GD.Print("[auto] minimap: settlement not checked, no inhabited NPC settlement in this world ok=False");
    }

    /// <summary>
    /// MP group "minimap", Bodo (team 1) next to Mira (clan "Kartenbund"): his minimap shows her clan's town centre as a
    /// foreign building (all buildings reach every client), the forest and rocks of his area are baked, and a tree he fells
    /// (server debug op, NodeChangedEvent to his game) leaves his minimap after the throttled re-bake; reset afterwards.
    /// </summary>
    async Task MpMinimapContent(Minimap mm, PlayerCharacter p)
    {
        if (mm == null || p == null) return;
        bool foreign = await WaitFor(() =>
        {
            mm.RedrawNow();
            return !InGame || mm.DrawnForeignTeams.Any(t => t != VillageRules.LocalTeam);
        }, 10);
        var clanTc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) != VillageRules.LocalTeam);
        GD.Print(Inv($"[mp] mm: foreign buildings on the minimap {mm.DrawnForeignBuildings} teams [{string.Join(",", mm.DrawnForeignTeams)}] (own team {VillageRules.LocalTeam}, clan town centre #{clanTc?.Id ?? 0} known) own {mm.DrawnBuildings} ok={foreign && clanTc != null}"));

        float mpp = mm.MetresPerPixel;
        bool baked = await WaitFor(() => !InGame || (mm.Nodes != null && !mm.Nodes.Totals(mpp).Equals((0, 0))), 20);
        var nodes = mm.Nodes;
        var tree = FindStandingTree(p.WorldX, p.WorldZ, 15, mm.Side * mpp * 0.4);
        if (!InGame || nodes == null || tree is not { } t)
        {
            GD.Print($"[mp] mm: forest and rocks baked {baked}, felling not checked, standing tree near Bodo {tree != null}, in game {InGame} ok=False");
            return;
        }
        await WaitFor(() => !InGame || nodes.CountAt(t.X, t.Z, mpp).Trees >= 0, 10);
        int before = nodes.CountAt(t.X, t.Z, mpp).Trees, rebakes0 = nodes.Rebakes;
        _session.Actions.Send(new DebugInterestCommand("fell", t.X, t.Z));
        bool felled = await WaitFor(() => !InGame || _session.Changes.IsDepleted(t.Id), 10);
        bool gone = await WaitFor(() => !InGame || (nodes.CountAt(t.X, t.Z, mpp).Trees is >= 0 and var n && n < before && nodes.Rebakes > rebakes0), 10);
        int after = nodes.CountAt(t.X, t.Z, mpp).Trees;
        _session.Actions.Send(new DebugInterestCommand("reset", t.X, t.Z, Node: t.Id));
        bool back = await WaitFor(() => !InGame || nodes.CountAt(t.X, t.Z, mpp).Trees > after, 10);
        var (trees, rocks) = nodes.Totals(mpp);
        GD.Print($"[mp] mm: forest and rocks baked {baked} ({trees} trees, {rocks} rocks), tree {t.Id} felled on the server {felled}: Bodo's chunk {before} -> {after} {gone}, reset back {back} ok={baked && felled && gone && back}");
    }

    /// <summary>A spot with no building within <paramref name="clear"/> metres, on a ring search around (x, z) (a test building, not placed by the rules).</summary>
    (double X, double Z)? FreeOfBuildings(double x, double z, double clear, double maxR)
    {
        for (double r = 0; r <= maxR; r += 6)
        {
            int n = r == 0 ? 1 : Math.Max(6, (int)(2 * Math.PI * r / 6));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n, px = x + r * Math.Cos(a), pz = z + r * Math.Sin(a);
                if (_world.Generator is { } g && g.Height(px, pz) < 1f) continue; // not in the water
                if (_session.Buildings.All.All(b => b.GetFootprint().DistanceTo(px, pz) > clear)) return (px, pz);
            }
        }
        return null;
    }

    /// <summary>A generator tree that still stands (untouched node) at <paramref name="minR"/>..<paramref name="maxR"/> m from (x, z), nearest first.</summary>
    (ResourceId Id, double X, double Z)? FindStandingTree(double x, double z, double minR, double maxR)
    {
        var gen = _world?.Generator;
        if (gen == null) return null;
        (ResourceId, double, double)? best = null;
        double bestD = double.MaxValue;
        long g0x = (long)Math.Floor((x - maxR) / DecorRules.TreeGrid), g1x = (long)Math.Floor((x + maxR) / DecorRules.TreeGrid);
        long g0z = (long)Math.Floor((z - maxR) / DecorRules.TreeGrid), g1z = (long)Math.Floor((z + maxR) / DecorRules.TreeGrid);
        for (long gz = g0z; gz <= g1z; gz++)
            for (long gx = g0x; gx <= g1x; gx++)
            {
                var id = new ResourceId(ResourceKind.Tree, gx, gz);
                if (_session.Changes.TryGet(id, out _) || !DecorRules.TryTree(gen, gx, gz, out var t)) continue;
                double d = Dist(t.X, t.Z, x, z);
                if (d < minR || d > maxR || d >= bestD) continue;
                bestD = d;
                best = (id, t.X, t.Z);
            }
        return best;
    }
}
