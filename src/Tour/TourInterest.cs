using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox;

// 0.20 network interest management (NetInterest.cs, GameAuthority.Interest.cs): multiplayer step "interest".
public partial class Main
{
    /// <summary>
    /// Multiplayer step "interest" (a guest of a dedicated server, DebugInterestCommand): the server drops a pile and
    /// fells a tree ~3 km away, outside the guest's interest area - the guest must not get them. The hero jumps there
    /// (the area follows the hero like when walking): pile and felled tree appear with the area. Back home the far
    /// area is forgotten (pile gone from the mirror); meanwhile the server takes that pile, drops another one and lets
    /// the tree stand again. On the second visit the mirror must show exactly that. Prints "[mp] interest: …" lines,
    /// ends where it started and removes its test pile.
    /// </summary>
    async Task MpInterest()
    {
        var a = _session.Actions;
        var mirror = a as ClientMirror;
        var p = _world.Player;
        var gen = _world.Generator;
        double hx = p.WorldX, hz = p.WorldZ;
        if (mirror?.InterestArea == null)
        {
            GD.Print("[mp] interest: far ok=False (no interest area: not a guest of a 0.20 server)");
            return;
        }
        // A far spot on dry land, well outside the area (and beyond its leave radius from home).
        (double X, double Z)? far = null;
        for (double d = 2800; d <= 4000 && far == null; d += 300)
            for (int i = 0; i < 16 && far == null; i++)
            {
                double ang = i * Math.Tau / 16, x = hx + Math.Cos(ang) * d, z = hz + Math.Sin(ang) * d;
                bool dry = gen.InBounds(x, z) && gen.Height(x, z) > 1.5f && gen.Height(x + 3, z) > 1.5f && gen.Height(x + 6, z + 3) > 1.5f;
                if (dry && NetInterest.Distance(NetInterest.RegionOf(x, z), hx, hz) > NetInterest.LeaveRadius + 200) far = (x, z);
            }
        if (far is not { } f)
        {
            GD.Print("[mp] interest: far ok=False (no dry far spot)");
            return;
        }
        var farRegion = NetInterest.RegionOf(f.X, f.Z);
        ResourceId? node = null;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n && n.Text.StartsWith(GameAuthority.TestNodeNotice) && ResourceId.TryParse(n.Text[GameAuthority.TestNodeNotice.Length..], out var id)) node = id;
        }
        a.EventReceived += OnEvent;
        try
        {
            // 1. Far changes are not sent.
            int updates0 = mirror.InterestUpdates;
            a.Send(new DebugInterestCommand("pile", f.X, f.Z, Count: 7));
            a.Send(new DebugInterestCommand("fell", f.X, f.Z));
            bool told = await WaitFor(() => !InGame || node != null, 8);
            if (!InGame) return;
            await Wait(1.5);
            bool pileSeen = _session.Piles.Near(f.X, f.Z, 3).Any();
            bool nodeSeen = node is { } n0 && _session.Changes.TryGet(n0, out _);
            bool inArea = mirror.InterestArea.Contains(farRegion);
            GD.Print(Inv($"[mp] interest: far at ({f.X:0}, {f.Z:0}) region {farRegion} node={node} pile={pileSeen} nodeKnown={nodeSeen} inArea={inArea} area={mirror.InterestArea.Count} ok={told && !pileSeen && !nodeSeen && !inArea}"));
            if (node is not { } tree) return;

            // 2. Going there brings the area: the pile and the felled tree, as the server has them.
            a.Send(new DebugInterestCommand("teleport", f.X + 2, f.Z + 2));
            bool there = await WaitFor(() => !InGame || (mirror.InterestArea.Contains(farRegion) && _session.Piles.Near(f.X, f.Z, 3).Any() && _session.Changes.IsDepleted(tree)), 10);
            if (!InGame) return;
            var pile = _session.Piles.Near(f.X, f.Z, 3).FirstOrDefault();
            string items = pile == null ? "-" : string.Join(",", pile.Items.Select(s => $"{s.Item}x{s.Count}"));
            GD.Print(Inv($"[mp] interest: there hero=({p.WorldX:0}, {p.WorldZ:0}) pile={items} felled={_session.Changes.IsDepleted(tree)} updates={mirror.InterestUpdates - updates0} ok={there && items == "item.stonex7"}"));
            long firstPile = pile?.Id ?? 0;

            // 3. Back home: the far area is forgotten (piles), node states stay.
            a.Send(new DebugInterestCommand("teleport", hx, hz));
            bool home = await WaitFor(() => !InGame || (!mirror.InterestArea.Contains(farRegion) && !_session.Piles.Near(f.X, f.Z, 3).Any()), 10);
            if (!InGame) return;
            GD.Print(Inv($"[mp] interest: home hero=({p.WorldX:0}, {p.WorldZ:0}) farPile={_session.Piles.Near(f.X, f.Z, 3).Any()} felledKept={_session.Changes.IsDepleted(tree)} ok={home}"));

            // 4. While away: the pile is taken, a new one appears 10 m on, the tree stands again. Nothing of it is sent.
            int piles0 = _session.Piles.All.Count;
            a.Send(new DebugInterestCommand("take", f.X, f.Z));
            a.Send(new DebugInterestCommand("pile", f.X + 10, f.Z, Count: 4));
            a.Send(new DebugInterestCommand("reset", f.X, f.Z, Node: tree));
            await Wait(1.5);
            if (!InGame) return;
            bool quiet = _session.Changes.IsDepleted(tree) && !_session.Piles.Near(f.X + 10, f.Z, 3).Any();
            GD.Print(Inv($"[mp] interest: away changes not sent={quiet} piles={piles0}->{_session.Piles.All.Count}"));

            // 5. Coming back refreshes the area: old pile gone, new pile there, tree standing.
            a.Send(new DebugInterestCommand("teleport", f.X + 2, f.Z + 2));
            bool again = await WaitFor(() => !InGame || (mirror.InterestArea.Contains(farRegion) && _session.Piles.Near(f.X + 10, f.Z, 3).Any()), 10);
            if (!InGame) return;
            await Wait(0.5);
            bool oldGone = _session.Piles.Get(firstPile) == null && !_session.Piles.Near(f.X, f.Z, 3).Any();
            var second = _session.Piles.Near(f.X + 10, f.Z, 3).FirstOrDefault();
            string items2 = second == null ? "-" : string.Join(",", second.Items.Select(s => $"{s.Item}x{s.Count}"));
            bool standing = !_session.Changes.IsDepleted(tree) && !_session.Changes.TryGet(tree, out _);
            GD.Print(Inv($"[mp] interest: again oldPileGone={oldGone} newPile={items2} treeStanding={standing} ok={again && quiet && oldGone && items2 == "item.stonex4" && standing}"));

            // Clean up: the test pile goes, the hero returns.
            a.Send(new DebugInterestCommand("take", f.X + 10, f.Z));
            a.Send(new DebugInterestCommand("teleport", hx, hz));
            await WaitFor(() => !InGame || Math.Abs(p.WorldX - hx) + Math.Abs(p.WorldZ - hz) < 3, 8);
            await Wait(1.0);
            GD.Print(Inv($"[mp] interest: done hero=({p.WorldX:0}, {p.WorldZ:0}) area={mirror.InterestArea.Count}"));
        }
        finally
        {
            a.EventReceived -= OnEvent;
        }
    }
}
