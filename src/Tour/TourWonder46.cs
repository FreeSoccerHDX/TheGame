using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.46 the wonder "Weltenuhr" (Wonder46.cs, GameAuthority.Wonder46.cs): tour step "wonder46" and the multiplayer group
// "wonder46" (host "w6a", guest with a clan of their own "w6b", "w6c" joins when the wonder is finished).
public partial class Main
{
    bool _wonder46Done;

    /// <summary>Brings the materials of the running section to the site and does the work.</summary>
    static bool FinishSection46(GameAuthority a, Building b)
    {
        b.UpgradeMissing = b.UpgradeWait = null;
        return a.AddUpgradeWork(b, 1e6);
    }

    /// <summary>
    /// Tour step "wonder46" (after workers, village): the site, then all five sections through the button of the window, each
    /// with its model, scaffold and window; celebration and closing window at the end, the hero still walks behind it; the
    /// statistics open again from the window; beaten down it loses one section. Prints "[auto] wonder46: … ok=…".
    /// </summary>
    async Task TourWonder46(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var view = _world?.Buildings;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (view == null || _authority == null || tc == null)
        {
            GD.Print("[auto] wonder46: setup ok=False");
            return;
        }
        var rig = _world.Rig;
        var tech = _authority.Tech;
        string age0 = tech.Team(team).Age;
        var techs0 = tech.Team(team).Researched.ToList();
        double px = _world.Player.WorldX, pz = _world.Player.WorldZ;
        var placed = new List<long>();
        var def = BuildingDatabase.Get(WonderRules.Wonder);
        var jobs0 = new Dictionary<string, int>(_authority.Village.JobsOf(team) ?? JobRules.DefaultPriorities);
        async Task Look(double x, double z, float zoom, float pitch, float yaw = 0f)
        {
            _world.TeleportPlayer(x, z);
            rig.RotateTo(yaw);
            rig.ZoomTo(zoom, pitch);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
        }
        string Flat(string s) => (s ?? "").Replace("\n", " | ");
        try
        {
            _authority.ClearEnemies();
            tech.Team(team).Age = "age.gnometech";
            tech.Team(team).Researched.Add("tech.wonder");
            tech.Raise(team);
            // Nobody but the test works at it.
            _authority.SetJobPriorities(team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
            var tf = tc.GetFootprint();
            foreach (var c in def.Cost) _authority.Village.Add(team, c.Item, c.Amount); // more than the small store takes: the placement check asks for the price
            if ((OpenGround(def, tf.CenterX + 30, tf.CenterZ - 30, 7, 200, noUnits: true) ?? OpenGround(def, tf.CenterX + 30, tf.CenterZ - 30, 2, 300, noUnits: true)) is not { } g)
            {
                GD.Print("[auto] wonder46: free ground ok=False");
                return;
            }
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            // The hero stands behind it, so the whole height is in the picture.
            Task View(float yaw = 0f) => Look(gx + (yaw == 0f ? 0 : 7), gz - (yaw == 0f ? 8 : -7), 40f, 24f, yaw);
            async Task CloseAll()
            {
                _hud.Storage.Close();
                _hud.Inventory.Close();
                WonderWindow.Find(_hud)?.Close();
                await View();
            }
            async Task<bool> OpenIt(Building w)
            {
                await Look(gx, gz + 6, 30f, 34f);
                UseBuildingNow(w);
                bool up = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == w.Id && WonderSection.Last?.IsVisibleInTree() == true, 8);
                await Wait(0.8); // it slides in
                return up && _hud.Storage.IsOpen;
            }
            await View();
            await Wait(7); // the banner of the new age goes
            int before = _session.Buildings.All.Count(b => b.Def == def.Id);
            _session.Actions.Send(new PlaceBuildingCommand(def.Id, gx - 4, gz - 4, 2));
            bool site = await WaitFor(() => _session.Buildings.All.Count(x => x.Def == def.Id) == before + 1, 5);
            var b = _session.Buildings.All.LastOrDefault(x => x.Def == def.Id);
            if (!site || b == null)
            {
                GD.Print($"[auto] wonder46: site ok=False ({_hud.Build.CheckPlacement(def, gx - 4, gz - 4, 0, true, 0)})");
                return;
            }
            placed.Add(b.Id);
            string second = PortalPreviewProblem(def, Footprint.Of(def, gx + 30, gz, 0));
            _authority.AddBuildWork(b.Id, WonderRules.Seconds(def, 1) * 0.5);
            await Wait(0.6);
            await Shot(dir, "wonder46_site");
            GD.Print($"[auto] wonder46: site {b.Construction != null}, second refused '{second}' ok={b.Construction != null && second?.Contains("nur eine") == true}");
            _authority.AddBuildWork(b.Id, 1e6);
            await Wait(0.8);
            await Shot(dir, "wonder46_section1");

            int Tier() => view.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model") is { } m && m.HasMeta("wonderTier") ? (int)m.GetMeta("wonderTier") : -1;
            bool open = await OpenIt(b);
            var win = WonderSection.Last;
            bool poor = open && win is { Visible: true } && win.StartButton.Visible && win.StartButton.Disabled && win.DetailText.Length > 0;
            await Shot(dir, "wonder46_window_missing");
            bool all = true;
            for (int n = 2; n <= WonderRules.Count(def); n++)
            {
                foreach (var c in WonderRules.Cost(def, n)) _authority.Village.Add(team, c.Item, Math.Max(0, c.Amount - _authority.VillageCount(team, c.Item)));
                bool ready = await OpenIt(b) && await WaitFor(() => WonderSection.Last is { } s && s.IsVisibleInTree() && s.StartButton.Visible && !s.StartButton.Disabled, 5);
                if (ready) Click(WonderSection.Last.StartButton.GetGlobalRect().GetCenter());
                bool started = await WaitFor(() => b.Upgrade != null, 5);
                await Wait(0.5);
                bool scaffold = UpgradeDecor.ScaffoldShown(view.NodeOf(b.Id));
                string text = WonderSection.Last?.SectionsText ?? "", costs = WonderSection.Last?.CostsText ?? "";
                if (n == 3) await Shot(dir, "wonder46_window_material");
                b.UpgradeMissing = b.UpgradeWait = null;
                _authority.AddUpgradeWork(b, WonderRules.Seconds(def, n) * 0.4);
                await WaitFor(() => WonderSection.Last?.SectionsText.Contains("im Bau, ") == true, 5);
                string half = WonderSection.Last?.SectionsText ?? "";
                if (n == 4) await Shot(dir, "wonder46_window_building");
                await CloseAll();
                if (n == 4) await Shot(dir, "wonder46_scaffold");
                bool done = FinishSection46(_authority, b);
                await Wait(0.8);
                bool model = Tier() == n - 1;
                bool ok = ready && started && scaffold && text.Contains("Material kommt") && costs.Contains("Fehlt") && half.Contains("im Bau, ") && done && model;
                all &= ok;
                GD.Print($"[auto] wonder46: section {n}: button {ready} started {started} scaffold {scaffold} '{Flat(half)}' done {done} model {model} ok={ok}");
                if (n == 5) break;
                await Wait(UiFadeSeconds46);
                await Shot(dir, $"wonder46_section{n}");
            }

            // Finished: celebration and closing window; the hero walks on behind it.
            var record = WonderWindow.Find(_hud);
            bool shown = await WaitFor(() => (record = WonderWindow.Find(_hud))?.IsOpen == true, 5);
            var party = view.NodeOf(b.Id)?.GetNodeOrNull<WonderCelebration>("Celebration");
            await Wait(2.5);
            await Shot(dir, "wonder46_finished");
            int bursts = party != null && IsInstanceValid(party) ? party.Bursts : 0;
            double x0 = _world.Player.WorldX, z0 = _world.Player.WorldZ;
            Input.ActionPress("move_back");
            await Wait(0.8);
            Input.ActionRelease("move_back");
            double walked = Math.Sqrt(Math.Pow(_world.Player.WorldX - x0, 2) + Math.Pow(_world.Player.WorldZ - z0, 2));
            string rows = record?.RowsText ?? "";
            record?.Close();
            await Look(gx, gz - 12, 50f, 20f);
            await Shot(dir, "wonder46_celebration");
            double bonus = _authority.Modifier(team, "production.speed") - _session.Tech.Modifier(team, "production.speed");
            bool finished = shown && bursts > 0 && walked > 0.5 && rows.Contains("Tag ") && rows.Contains("Bevölkerung") && bonus >= 5;
            GD.Print($"[auto] wonder46: finished: window {shown} bursts {bursts} walked {walked:0.0} rows '{Flat(rows)}' bonus {bonus} ok={finished}");

            // The party ends; the statistics open again from the window of the building.
            await Wait(WonderCelebration.Seconds);
            bool over = view.NodeOf(b.Id)?.GetNodeOrNull("Celebration") == null;
            await View();
            await Shot(dir, "wonder46_section5");
            await View(145f);
            await Shot(dir, "wonder46_section5_back");
            bool button = await OpenIt(b) && await WaitFor(() => WonderSection.Last is { } s && s.IsVisibleInTree() && s.RecordButton.Visible && !s.StartButton.Visible, 5);
            await Wait(0.5);
            await Shot(dir, "wonder46_window_done");
            if (button) Click(WonderSection.Last.RecordButton.GetGlobalRect().GetCenter());
            bool again = await WaitFor(() => record?.IsOpen == true, 5);
            await Wait(0.4);
            await Shot(dir, "wonder46_statistics");
            await CloseAll();
            GD.Print($"[auto] wonder46: again: party over {over} button {button} window {again} ok={over && button && again}");

            // Beaten down: one section less, it stands, the record stays, no second loss.
            _authority.HurtBuilding(b, 1e6f, 0);
            _authority.HurtBuilding(b, 1e6f, 0);
            await Wait(0.8);
            bool lost = _session.Buildings.Get(b.Id) == b && WonderRules.Done(b) == 4 && Tier() == 3 && b.Wonder?.Record != null && !WonderRules.Works(b);
            await Shot(dir, "wonder46_beaten");
            bool blocked = !PlayerCharacter.HasWindow(b, def); // a wrecked building only takes repairs
            b.Damage = 0;
            blocked &= await OpenIt(b) && WonderSection.Last is { } w2 && w2.StartButton.Visible && w2.SectionsText.Contains("5. Leuchtender Kern: offen");
            await Shot(dir, "wonder46_beaten_window");
            await CloseAll();
            GD.Print($"[auto] wonder46: beaten: one section lost {lost}, repair, then the section again {blocked} ok={lost && blocked}");
            bool sum = all && poor && finished && over && button && again && lost && blocked;
            GD.Print($"[auto] wonder46: all sections {all}, missing material shown {poor} ok={sum}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] wonder46: failed {e} ok=False");
        }
        finally
        {
            WonderWindow.Find(_hud)?.Close();
            _hud.Storage.Close();
            _hud.Inventory.Close();
            foreach (long id in placed) _session.Buildings.Remove(id);
            _authority.SetJobPriorities(team, jobs0);
            tech.Team(team).Age = age0;
            tech.Team(team).Researched.Clear();
            foreach (string t in techs0) tech.Team(team).Researched.Add(t);
            tech.Raise(team);
            rig.RotateTo(0f);
            _world.TeleportPlayer(px, pz);
        }
    }

    /// <summary>Time for notices of the last section to make room in the picture.</summary>
    const double UiFadeSeconds46 = 0.6;

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// MP group "wonder46": the guest founds "Nachbarn". The host builds the wonder through all sections; the guest hears of
    /// the beginning and the end but of no section, sees the model grow and the celebration, and gets no closing window. A
    /// third player who joins the host's clan afterwards sees the finished wonder, no celebration, and can open the statistics.
    /// </summary>
    async Task MpWonder46(string role, IPlayerDirectory dir)
    {
        var heard = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) heard.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(3);
            if (role == "w6a") await MpWonder46Host(dir);
            else if (role == "w6b") await MpWonder46Guest(dir, heard);
            else await MpWonder46Late();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] wonder46: failed {e.Message} ok=False");
        }
        finally
        {
            _wonder46Done = true;
            if (_session?.Actions != null) _session.Actions.EventReceived -= OnEvent;
        }
    }

    async Task MpWonder46Host(IPlayerDirectory dir)
    {
        var a = _authority;
        int me = dir.LocalNetId, guest = dir.Players.First(pl => pl.NetId != me).NetId, team = a.TeamOf(me);
        a.ClearEnemies();
        bool clan = await WaitFor(() => !InGame || a.TeamOf(guest) != team, 60);
        if (!InGame) return;
        var def = BuildingDatabase.Get(WonderRules.Wonder);
        var p = _world.Player;
        foreach (var c in def.Cost) a.Village.Add(team, c.Item, c.Amount); // the placement check asks for the price
        a.Tech.Team(team).Age = "age.gnometech";
        a.Tech.Team(team).Researched.Add("tech.wonder");
        a.Tech.Raise(team);
        await Wait(1);
        if ((OpenGround(def, p.WorldX, p.WorldZ, 7, 200, noUnits: true) ?? OpenGround(def, p.WorldX, p.WorldZ, 2, 300, noUnits: true)) is not { } s)
        {
            GD.Print("[mp] wonder46: host: free ground ok=False");
            return;
        }
        a.SetJobPriorities(team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        _world.TeleportPlayer(s.X, s.Z + 8);
        await Wait(8); // the guest follows
        a.Handle(me, new PlaceBuildingCommand(def.Id, (int)Math.Floor(s.X) - 4, (int)Math.Floor(s.Z) - 4, 0));
        var b = _session.Buildings.All.FirstOrDefault(x => x.Def == def.Id);
        if (b == null)
        {
            GD.Print($"[mp] wonder46: host: site ok=False ({_hud.Build.CheckPlacement(def, (int)Math.Floor(s.X) - 4, (int)Math.Floor(s.Z) - 4, 0, true, 0)})");
            return;
        }
        await Wait(3);
        a.AddBuildWork(b.Id, 1e6);
        await Wait(3);
        bool all = true;
        for (int n = 2; n <= WonderRules.Count(def); n++)
        {
            foreach (var c in WonderRules.Cost(def, n)) a.Village.Add(team, c.Item, c.Amount);
            a.Handle(me, new UpgradeBuildingCommand(b.Id));
            await Wait(1.5);
            all &= b.Upgrade != null && FinishSection46(a, b);
            await Wait(2.5);
        }
        bool window = await WaitFor(() => !InGame || WonderWindow.Find(_hud)?.IsOpen == true, 10);
        GD.Print($"[mp] wonder46: host: guest clan {clan}, sections {all}, finished {WonderRules.Complete(b)}, closing window {window} ok={clan && all && WonderRules.Complete(b) && window}");
        // Stay for the third player.
        await WaitFor(() => !InGame || dir.Players.Any(pl => pl.NetId != me && pl.NetId != guest), 90);
        await WaitFor(() => !InGame || dir.Players.Count <= 1, 90);
    }

    async Task MpWonder46Guest(IPlayerDirectory dir, List<string> heard)
    {
        int host = dir.Players.First(pl => pl.NetId != dir.LocalNetId).NetId;
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Nachbarn"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 30);
        await Wait(6);
        double hx = 0, hz = 0;
        if (_world.Remotes?.TryGetPosition(host, out hx, out hz) == true) _world.TeleportPlayer(hx + 2, hz + 2);
        Building W() => _session.Buildings.All.FirstOrDefault(b => b.Def == WonderRules.Wonder);
        bool site = await WaitFor(() => !InGame || W() != null, 60);
        int seen = 0;
        bool finished = await WaitFor(() =>
        {
            if (W() is { } b && _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model") is { } m && m.HasMeta("wonderTier")) seen |= 1 << (int)m.GetMeta("wonderTier");
            return !InGame || W()?.Wonder?.Record != null && (seen & 16) != 0;
        }, 60);
        bool party = await WaitFor(() => !InGame || W() is { } b && _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull("Celebration") != null, 10);
        await Wait(1);
        bool quiet = WonderWindow.Find(_hud)?.IsOpen != true;
        bool begun = heard.Any(t => t.Contains("beginnt den Bau eines Wunders")), done = heard.Any(t => t.Contains("hat ein Wunder vollendet")), sections = heard.Any(t => t.Contains("Abschnitt"));
        bool models = seen == 31;
        GD.Print($"[mp] wonder46: guest: own clan {own}, site {site}, models {seen}, finished {finished}, celebration {party}, no window {quiet}, heard begin {begun} end {done} sections {sections} " +
                 $"ok={own && site && models && finished && party && quiet && begun && done && !sections}");
    }

    async Task MpWonder46Late()
    {
        Building W() => _session.Buildings.All.FirstOrDefault(b => b.Def == WonderRules.Wonder);
        bool there = await WaitFor(() => !InGame || W()?.Wonder?.Record != null, 60);
        if (W() is not { } b)
        {
            GD.Print("[mp] wonder46: late: wonder ok=False");
            return;
        }
        var f = b.GetFootprint();
        _world.TeleportPlayer(f.CenterX, f.Z1 + 4);
        bool model = await WaitFor(() => !InGame || _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model") is { } m && m.HasMeta("wonderTier") && (int)m.GetMeta("wonderTier") == 4, 20);
        await Wait(2);
        bool quiet = WonderWindow.Find(_hud)?.IsOpen != true && _world.Buildings.NodeOf(b.Id)?.GetNodeOrNull("Celebration") == null;
        UseBuildingNow(b);
        bool button = await WaitFor(() => !InGame || WonderSection.Last is { } s && s.IsVisibleInTree() && s.RecordButton.Visible, 10);
        if (button) WonderSection.Last.RecordButton.EmitSignal(BaseButton.SignalName.Pressed);
        bool window = await WaitFor(() => !InGame || WonderWindow.Find(_hud)?.IsOpen == true, 5);
        GD.Print($"[mp] wonder46: late: same clan {VillageRules.LocalTeam == VillageRules.TeamOf(b)}, wonder {there}, model {model}, no celebration {quiet}, statistics {button} {window} " +
                 $"ok={VillageRules.LocalTeam == VillageRules.TeamOf(b) && there && model && quiet && button && window}");
    }
}
