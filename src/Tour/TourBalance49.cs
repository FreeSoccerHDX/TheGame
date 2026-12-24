using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 (package K, economy and balance): tour step "balance49" (alone after workers,village).
public partial class Main
{
    /// <summary>
    /// The advance beside a research in the window, the greenhouse with and without power, the raid of a wonder's section with
    /// its banner, the locked and the open costume, and the new world with "Erbe der Weltenuhr". Prints "[auto] balance49: … ok=…".
    /// </summary>
    Task TourBalance49(string dir) => CraftStep45("balance49", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        var mine = _session.Tech.Team(team);
        string age0 = mine.Age;
        var techs0 = mine.Researched.ToList();
        var mode0 = _authority.EnemyMode;
        bool finished0 = GameSettings.Current.WonderFinished;
        string skin0 = GameSettings.Current.Skin;
        async Task SetAge(string id)
        {
            mine.Age = id;
            _session.Tech.Raise(team);
            await Frames(3);
            if (_hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { } banner) banner.Dismiss();
        }
        try
        {
            SetTourTime(11, WeatherKind.Clear);
            await Advance49(dir, mine, SetAge);
            await Greenhouse49(dir, SetAge, placed, spawned);
            await WonderRaid49(dir, SetAge, placed);
            await Reward49(dir);
        }
        finally
        {
            _authority.ClearRaiders();
            _authority.EnemyMode = mode0;
            GameSettings.Current.WonderFinished = finished0;
            GameSettings.Current.Skin = skin0;
            GameSettings.Current.Save();
            _world.Player.HeroModel.SetSkin(HeroSkin.Parse(skin0));
            mine.Queue.Clear();
            mine.Researched.Clear();
            foreach (string t in techs0) mine.Researched.Add(t);
            await SetAge(age0);
        }
    });

    async Task Advance49(string dir, TechTeamData mine, Func<string, Task> setAge)
    {
        const int team = VillageRules.DefaultTeam;
        mine.Queue.Clear();
        foreach (string t in new[] { "tech.stone_tools", "tech.wheelbarrow" }) mine.Researched.Remove(t);
        mine.Researched.Add("tech.baskets");
        await setAge(null);
        Stock45((SawmillRules.Wood, 150), ("item.stone", 150));
        _authority.Village.Add(team, VillageRules.Food, 400);
        _session.Actions.Send(new ResearchCommand("tech.stone_tools"));
        _session.Actions.Send(new ResearchCommand("age.village"));
        bool both = await WaitFor(() => mine.Queue.Count == 2 && mine.Queue.All(j => TechRules.IsRunning(j, mine) && j.Progress > 1), 15);
        var w = ResearchWindow.Ensure(_hud, _session);
        w.Open();
        await Wait(0.6);
        await Shot(dir, "balance49_advance");
        w.Close();
        GD.Print($"[auto] balance49: advance and research side by side ({string.Join(", ", mine.Queue.Select(j => Inv($"{j.Id} {j.Progress:0}")))}) ok={both}");
        mine.Queue.Clear();
    }

    async Task Greenhouse49(string dir, Func<string, Task> setAge, List<Building> placed, List<long> spawned)
    {
        const int team = VillageRules.DefaultTeam;
        await setAge("age.gnometech");
        _session.Tech.Team(team).Researched.Add(GreenhouseRules.Tech);
        var b = await BuildHere45(GreenhouseRules.Id, -22, 16, placed);
        if (b == null)
        {
            GD.Print("[auto] balance49: greenhouse not placed ok=False");
            return;
        }
        long id = b.Id;
        Building B() => _session.Buildings.Get(id);
        await CloseUp45(B(), dir, "balance49_greenhouse_rest", 14f);
        _authority.InsertInto(B(), FoodRules.Grain, 12);
        _authority.SetJobPriorities(team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 4, ["build"] = 0, ["transport"] = 0, ["craft"] = 1 }); // craft: the stoker
        SpawnAt45(B(), 3, spawned);
        bool there = await WaitFor(() => WorkerOf45(id) != null, 60);
        double t0 = _authority.Changes.Now;
        await WaitFor(() => _authority.Changes.Now > t0 + 10, 30);
        bool still = B().Food?.Working != true && PowerNeedRules.Stopped(B(), BuildingDatabase.Get(GreenhouseRules.Id)) && World.PowerView.SignsShown(id);
        Building Put(string def, int x, int z)
        {
            var n = new Building { Def = def, X = x, Z = z, Owner = "tour", Team = team };
            if (BuildingDatabase.Get(def).StorageSlots > 0) n.Storage = new List<SlotData>();
            n = _session.Buildings.Add(n);
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(n.Clone(), 0));
            placed.Add(n);
            return n;
        }
        var f = B().GetFootprint();
        var engine = Put("building.steam_engine", (int)f.X0 - 8, (int)f.Z0);
        Put(PowerRules.Pole, (int)f.X0 - 2, (int)f.Z0 + 1);
        _authority.InsertInto(engine, SmeltRules.Coal, 20);
        engine.BurnItem = SmeltRules.Coal; // lit already: the stoker's work is checked by the step "industry46"
        engine.BurnLeft = 600;
        SpawnAt45(engine, 1, spawned);
        bool works = await WaitFor(() => B().Food?.Working == true, 120);
        bool apples = await WaitFor(() => FoodStored46(B(), FoodRules.Apple) >= GreenhouseRules.ApplesPerBatch, 200);
        await CloseUp45(B(), dir, "balance49_greenhouse_working", 14f);
        B().Tier = 2;
        _session.Buildings.Upsert(B().Clone());
        await Frames(3);
        await CloseUp45(B(), dir, "balance49_greenhouse_level3", 14f);
        bool open = await OpenNear45(id);
        await Wait(0.4);
        await Shot(dir, "balance49_greenhouse_window");
        _hud.Storage.Close();
        GD.Print($"[auto] balance49: greenhouse: gardener {there}, stands still without power {still}, works with it {works}, apples {apples}, window {open} ok={there && still && works && apples && open}");
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        foreach (long u in spawned) _authority.RemoveUnit(u);
        spawned.Clear();
        foreach (var x in placed.ToList())
            if (_session.Buildings.Get(x.Id) is { } live) _hud.Build.RemoveBuilding(live);
        placed.Clear();
        await Frames(3);
        await Wiki45(dir, "balance49_wiki", GreenhouseRules.Id, "Gewächshaus");
    }

    async Task WonderRaid49(string dir, Func<string, Task> setAge, List<Building> placed)
    {
        const int team = VillageRules.DefaultTeam;
        _authority.EnemyMode = EnemyMode.Normal;
        _authority.ClearRaiders();
        var def = BuildingDatabase.Get(WonderRules.Wonder);
        var p = _world.Player;
        // The placement check asks for the age, the research and the price.
        await setAge("age.gnometech");
        _session.Tech.Team(team).Researched.Add("tech.wonder");
        _session.Tech.Raise(team);
        foreach (var c in def.Cost) _authority.Village.Add(team, c.Item, c.Amount);
        if ((OpenGround(def, p.WorldX, p.WorldZ, 7, 200, noUnits: true) ?? OpenGround(def, p.WorldX, p.WorldZ, 2, 300, noUnits: true)) is not { } g)
        {
            GD.Print("[auto] balance49: no ground for the wonder ok=False");
            return;
        }
        var b = _session.Buildings.Add(new Building { Def = def.Id, X = (int)Math.Floor(g.X) - 4, Z = (int)Math.Floor(g.Z) - 4, Owner = "tour", Team = team });
        placed.Add(b);
        _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        foreach (var c in WonderRules.Cost(def, 2)) _authority.Village.Add(team, c.Item, c.Amount);
        _authority.Handle(NetConst.HostNetId, new UpgradeBuildingCommand(b.Id));
        b.UpgradeMissing = b.UpgradeWait = null;
        _authority.AddUpgradeWork(b, WonderRules.Seconds(def, 2) * 0.4);
        _world.TeleportPlayer(g.X, g.Z - 6); // near enough that the window stays open
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        UseBuildingNow(b);
        bool hint = await WaitFor(() => WonderSection.Last is { } s && s.IsVisibleInTree() && s.DetailText.Contains(WonderRules.TextRaidHint), 8);
        await Wait(0.6);
        hint &= _hud.Storage.IsOpen;
        await Shot(dir, "balance49_wonder_hint");
        _hud.Storage.Close();
        bool quiet = !_authority.RaidOf(team).Announced;
        _authority.AddUpgradeWork(b, WonderRules.Seconds(def, 2) * 0.2);
        bool called = await WaitFor(() => _authority.RaidOf(team) is { Announced: true, Source: WonderRules.RaidSource } && RaidHud.Find(_hud)?.Showing == true, 15);
        double ahead = _authority.RaidOf(team).ArrivesAt - _authority.Changes.Now;
        // Whole ticks: seen in the tick of the announcement, (now + 180) - now is now and then 180.0000000000001.
        bool inTime = TicksOf(ahead) > TicksOf(WonderRules.RaidWarnSeconds - 20) && TicksOf(ahead) <= TicksOf(WonderRules.RaidWarnSeconds);
        await Wait(0.5);
        await Shot(dir, "balance49_wonder_raid");
        GD.Print(Inv($"[auto] balance49: wonder: hint {hint}, quiet before half {quiet}, raid announced {called} {ahead:0.00} s ahead '{RaidHud.Find(_hud)?.Text}' ok={hint && quiet && called && inTime}"));
        _authority.ClearRaiders();
        // Its end: the profile gets the reward, the closing window names it.
        GameSettings.Current.WonderFinished = false;
        b.Tier = WonderRules.Count(def) - 2;
        b.Wonder ??= new WonderState();
        (b.Wonder.RaidCalled, b.Wonder.RaidCame) = (5, 5);
        _authority.AddUpgradeWork(b, 1e6);
        bool window = await WaitFor(() => WonderWindow.Find(_hud)?.IsOpen == true, 8);
        await Wait(0.6);
        await Shot(dir, "balance49_wonder_done");
        bool unlocked = GameSettings.Current.WonderFinished;
        WonderWindow.Find(_hud)?.Close();
        GD.Print($"[auto] balance49: wonder finished: window {window}, reward for the profile {unlocked}, bonus {_authority.Modifier(team, TechRules.KeyBuild)} ok={window && unlocked}");
    }

    async Task Reward49(string dir)
    {
        var skins = GetTree().Root.FindChildren("SkinEditor", "Control", true, false).OfType<SkinEditor>().Single();
        void Press(string text) => _pause.FindChildren("*", "Button", true, false).OfType<Button>().Single(x => x.Text == text).EmitSignal(BaseButton.SignalName.Pressed);
        int last = HeroSkin.Costumes.Count - 1;
        GameSettings.Current.Skin = null;
        GameSettings.Current.WonderFinished = false;
        Pause();
        await SetLayout38(Layouts38[1]);
        Press("Held gestalten");
        await Wait(2);
        var scroll = skins.FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>().First(s => s.IsVisibleInTree());
        scroll.ScrollVertical = 10000;
        await Wait(0.3);
        bool locked = skins.CostumeLocked(last);
        await Shot(dir, "balance49_costume_locked");
        skins.Cancel();
        GameSettings.Current.WonderFinished = true;
        Press("Held gestalten");
        await Wait(0.3);
        skins.PressCostume(last);
        scroll.ScrollVertical = 10000;
        await Wait(0.5);
        bool worn = !skins.CostumeLocked(last) && skins.Skin.Equals(HeroSkin.Costumes[last].Skin);
        await Shot(dir, "balance49_costume");
        skins.Discard();
        skins.Cancel();
        skins.Discard();
        Resume();
        await SetLayout38(Layouts38[0]);
        GD.Print($"[auto] balance49: costume locked {locked}, open after a wonder {worn} ok={locked && worn}");

        NewWorldRequest Ask(bool open)
        {
            GameSettings.Current.WonderFinished = open;
            var dialog = new NewWorldDialog();
            NewWorldRequest got = null;
            dialog.CreateRequested += r => got = r;
            dialog.Fill("Erbe", "1", 0, needs: false);
            dialog.WonderLegacy49 = true;
            dialog.Submit();
            dialog.Free();
            return got;
        }
        bool shut = Ask(false) is { WonderLegacy: false }, legacy = Ask(true) is { WonderLegacy: true };
        GD.Print($"[auto] balance49: new world: closed without a wonder {shut}, big start stock with one {legacy} ok={shut && legacy}");
    }
}
