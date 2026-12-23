using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.49 multiplayer group "combat49" (host "k9a", guest "k9b"): the guest's dodge roll is seen by the host and accepted by
// the server; the raid banner counts for the guest too; his defeat names the killer and marks his goods only for him.
public partial class Main
{
    bool _combat49Done;

    async Task MpCombat49(string role, IPlayerDirectory dir)
    {
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (role == "k9a") await MpCombat49Host(other);
            else await MpCombat49Guest();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] combat49: failed {e.Message} ok=False");
        }
        finally
        {
            _combat49Done = true;
        }
    }

    async Task MpCombat49Host(int guest)
    {
        var a = _authority;
        a.EnemyMode = EnemyMode.Normal;
        // 1. The guest rolls: his figure rolls here, the server takes his way.
        var remote = _world.Remotes?.Get(guest);
        var from = a.HeroPosition49(guest) ?? default;
        bool rolled = remote != null && await WaitFor(() =>
        {
            if (remote.RollsSeen == 0) from = a.HeroPosition49(guest) ?? from;
            return !InGame || remote.RollsSeen > 0;
        }, 60);
        await Wait(1.5);
        var to = a.HeroPosition49(guest) ?? default;
        double way = Dist(from.X, from.Z, to.X, to.Z);
        GD.Print(Invariant($"[mp] combat49: host: guest's roll seen {rolled}, he moved {way:0.0} m on the server ok={rolled && way > 1.2}"));
        if (!InGame) return;

        // 2. A raid on the common village: both see the count; one attacker less, then over.
        var tc = a.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == VillageRules.DefaultTeam).GetFootprint();
        _session.Actions.Send(new DebugTroopsCommand("warband", X: tc.CenterX + 90, Z: tc.CenterZ, Count: 2, Value: 1));
        await WaitFor(() => !InGame || a.RaidOf(VillageRules.DefaultTeam).Running, 10);
        await Wait(4);
        long first = a.RaidOf(VillageRules.DefaultTeam).Units.FirstOrDefault();
        if (a.Units.Get(first) is { } r) a.ClearEnemies(r.X, r.Z, 0.6);
        await Wait(4);
        string text = RaidHud.Find(_hud)?.Text ?? "";
        a.ClearRaiders();
        GD.Print($"[mp] combat49: host: raid banner '{text}' ok={text.StartsWith("Überfall: noch 2 von 3")}");
        await Wait(3);
        if (!InGame) return;

        // 3. A wolf defeats the guest (he has wood with him).
        var at = a.HeroPosition49(guest) ?? default;
        a.VitalsOf(guest)?.Set(100, 100, 2);
        a.InventoryOf49(guest)?.Add("item.wood", 5);
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, at.X + 2, at.Z, 1));
        bool down = await WaitFor(() => !InGame || a.HeroIsDown(guest), 40);
        a.ClearEnemies(at.X, at.Z, 120);
        bool pile = a.HeroPileOf(guest) != null && a.HeroPileOf(NetConst.HostNetId) == null;
        await Wait(3);
        GD.Print($"[mp] combat49: host: guest defeated {down}, his goods lie there {pile}, no marker for the host {PileMarker == null} ok={down && pile && PileMarker == null}");
        await WaitFor(() => !InGame || _session.Actions is not null && (_server?.Players.Count ?? 0) < 2, 60);
    }

    async Task MpCombat49Guest()
    {
        var p = _world.Player;
        // On open ground, so that nothing stops the roll.
        if (OpenSpot49(18) is { } spot) p.WalkTo(spot.X, spot.Z);
        await WaitFor(() => !InGame || !p.HasTarget, 25);
        await Wait(1.5);
        double x = p.WorldX, z = p.WorldZ;
        bool asked = p.RequestDodge();
        bool rolled = await WaitFor(() => !InGame || p.RollsSeen > 0, 10);
        await Wait(1.5);
        double way = Dist(p.WorldX, p.WorldZ, x, z);
        GD.Print(Invariant($"[mp] combat49: guest: roll asked {asked}, came {rolled}, {way:0.0} m (server correction would pull him back) ok={asked && rolled && way > 1.5}"));

        var seen = new HashSet<string>();
        var banner = RaidHud.Find(_hud);
        await WaitFor(() =>
        {
            if (banner?.Showing == true) seen.Add(banner.Shown.Title());
            return !InGame || seen.Count >= 2 && !banner.Showing;
        }, 60);
        GD.Print($"[mp] combat49: guest: raid banner [{string.Join(" | ", seen)}], over {!banner.Showing} ok={seen.Contains("Überfall: noch 3 von 3 Angreifern") && seen.Contains("Überfall: noch 2 von 3 Angreifern") && !banner.Showing}");

        bool down = await WaitFor(() => !InGame || p.Downed, 60);
        string hint = p.DeathHint;
        bool marked = await WaitFor(() => !InGame || PileMarker != null, 10);
        bool up = await WaitFor(() => !InGame || !p.Downed, 30);
        GD.Print($"[mp] combat49: guest: defeated {down}, '{hint.Replace("\n", " / ")}', goods marked {marked}, stands again {up} ok={down && hint.Contains("Besiegt von: Wolf") && marked && up}");
        await Wait(2);
    }
}
