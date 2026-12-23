using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.49 multiplayer group "balance49" (host "k49a", guest "k49b" in the same village): the guest starts a research and the
// advance, both run at once for both; the raid of the wonder is announced to both; finishing it rewards both profiles.
public partial class Main
{
    bool _balance49Done;

    async Task MpBalance49(string role, IPlayerDirectory dir)
    {
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            if (role == "k49a") await MpBalance49Host(dir);
            else await MpBalance49Guest();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] balance49: failed {e.Message} ok=False");
        }
        finally
        {
            _balance49Done = true;
        }
    }

    static bool SideBySide49(TechTeamData t) =>
        t?.Queue.Count == 2 && t.Queue.All(j => TechRules.IsRunning(j, t)) && t.Queue.Any(j => j.Id == "age.village") && t.Queue.Any(j => j.Id == "tech.stone_tools");

    async Task MpBalance49Host(IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam;
        var a = _authority;
        var t = a.Tech.Team(team);
        foreach (var (item, n) in new[] { (VillageRules.Food, 400), ("item.wood", 200), ("item.stone", 200) }) a.Village.Add(team, item, n);
        t.Age = null;
        t.Researched.Add("tech.baskets");
        a.Tech.Raise(team);
        a.Sink?.Broadcast(new TechEvent(t.Clone()));
        bool both = await WaitFor(() => !InGame || SideBySide49(t), 60);
        double p0 = t.Queue.Sum(j => j.Progress);
        await Wait(3);
        bool grow = t.Queue.Count == 2 && t.Queue.All(j => j.Progress > 1);
        GD.Print(Invariant($"[mp] balance49: host: the guest's research and advance side by side {both}, both grow {grow} ({p0:0.0} s before) ok={both && grow}"));
        await Wait(3); // the guest looks at them
        t.Queue.Clear();
        if (!InGame) return;

        // The wonder: one raid at half of the section, seen by both; finished, both profiles have the reward.
        a.EnemyMode = EnemyMode.Normal;
        a.ClearRaiders();
        var def = BuildingDatabase.Get(WonderRules.Wonder);
        var p = _world.Player;
        t.Age = "age.gnometech"; // the placement check asks for the age, the research and the price
        t.Researched.Add("tech.wonder");
        a.Tech.Raise(team);
        a.Sink?.Broadcast(new TechEvent(t.Clone()));
        foreach (var c in def.Cost) a.Village.Add(team, c.Item, c.Amount);
        await Wait(1);
        if ((OpenGround(def, p.WorldX, p.WorldZ, 7, 200, noUnits: true) ?? OpenGround(def, p.WorldX, p.WorldZ, 2, 300, noUnits: true)) is not { } g)
        {
            GD.Print("[mp] balance49: host: raid: no ground ok=False");
            return;
        }
        var b = _session.Buildings.Add(new Building { Def = def.Id, X = (int)Math.Floor(g.X) - 4, Z = (int)Math.Floor(g.Z) - 4, Owner = "tour", Team = team, Tier = 3 });
        a.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        foreach (var c in WonderRules.Cost(def, 5)) a.Village.Add(team, c.Item, c.Amount);
        a.Handle(dir.LocalNetId, new UpgradeBuildingCommand(b.Id));
        b.UpgradeMissing = b.UpgradeWait = null;
        a.AddUpgradeWork(b, WonderRules.Seconds(def, 5) * 0.6);
        bool raid = await WaitFor(() => !InGame || a.RaidOf(team) is { Announced: true, Source: WonderRules.RaidSource } && RaidHud.Find(_hud)?.Showing == true, 20);
        GD.Print($"[mp] balance49: host: raid of the last section announced {raid} '{RaidHud.Find(_hud)?.Text}' ok={raid}");
        await Wait(5);
        if (!InGame) return;
        a.ClearRaiders();
        a.AddUpgradeWork(b, 1e6);
        bool reward = await WaitFor(() => !InGame || GameSettings.Current.WonderFinished, 10);
        GD.Print($"[mp] balance49: host: finished, reward {reward} ok={reward && WonderRules.Complete(b)}");
        await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
    }

    async Task MpBalance49Guest()
    {
        const int team = VillageRules.DefaultTeam;
        await WaitFor(() => !InGame || _session.Tech.Of(team)?.Has("tech.baskets") == true && _session.Village.Count(team, VillageRules.Food) >= 400, 40);
        _session.Actions.Send(new ResearchCommand("tech.stone_tools"));
        _session.Actions.Send(new ResearchCommand("age.village"));
        bool both = await WaitFor(() => !InGame || SideBySide49(_session.Tech.Of(team)), 30);
        GD.Print($"[mp] balance49: guest: research and advance run at once {both} ok={both}");
        bool raid = await WaitFor(() => !InGame || RaidHud.Find(_hud)?.Showing == true, 60);
        GD.Print($"[mp] balance49: guest: raid banner '{RaidHud.Find(_hud)?.Text}' ok={raid}");
        bool reward = await WaitFor(() => !InGame || GameSettings.Current.WonderFinished, 40);
        GD.Print($"[mp] balance49: guest: the wonder is finished, reward {reward}, window {WonderWindow.Find(_hud)?.IsOpen} ok={reward}");
        await Wait(2);
    }
}
