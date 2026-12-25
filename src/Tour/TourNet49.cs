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

// 0.49 (package L) multiplayer: tour step "net49" (host dialog, server list, player list, clan window, players at the
// door, chat channels, connection messages; everything on 127.0.0.1) and the MP test "rights49" (host "r9a", guest "r9b",
// second machine of the same player "r9c").
public partial class Main
{
    bool _rights49Done;

    /// <summary>Three made-up players for the pictures of player list and clan window.</summary>
    sealed class Players49 : IPlayerDirectory
    {
        public readonly List<PlayerInfo> List = new();
        public int LocalNetId => NetConst.HostNetId;
        public IReadOnlyList<PlayerInfo> Players => List;
        public int PingMs(int netId) => netId == NetConst.HostNetId ? 0 : 20 + netId;
        public event Action Changed;
        public void Raise() => Changed?.Invoke();
    }

    async Task TourNet49(string dir)
    {
        if (_state != State.Playing || _net != NetMode.Offline || _save == null)
        {
            GD.Print("[auto] net49: setup ok=False (no single-player game)");
            return;
        }
        var s = GameSettings.Current;
        var window = GetWindow();
        var (size0, scale0, port0, servers0, last0, public0) = (window.Size, s.UiScale, s.HostPort, s.Servers.ToList(), s.LastServer, s.HostPublicAddress);
        int lan0 = _mp.LanPort;
        const int port = 31190, lanPort = 31191;
        var small = (new Vector2I(1280, 720), 0, "1280x720");
        var big = (new Vector2I(1600, 900), 0, "1600x900");
        void Say(string what, bool ok) => GD.Print($"[auto] net49: {what} ok={ok}");
        bool Inside(Control c) => c.IsVisibleInTree() && GetViewport().GetVisibleRect().Encloses(c.GetGlobalRect());
        async Task Both(string name)
        {
            foreach (var l in new[] { small, big })
            {
                await SetLayout38(l);
                await Frames(3);
                await Shot(dir, $"net49_{name}_{l.Item3}");
            }
        }
        try
        {
            // ---- 1) host dialog, still closed
            s.HostPort = port;
            _hostDialog.LocalAddresses = () => new List<string> { "192.168.178.20" };
            Pause();
            OpenHostDialog();
            await SetLayout38(small);
            bool closedOk = _hostDialog.Visible && !_hostDialog.Running && Inside(_hostDialog.OpenButton) && _hostDialog.ShownText.Contains($"192.168.178.20:{port}") && _hostDialog.ShownText.Contains($"UDP-Port {port}");
            Say($"host dialog before opening: address, port, steps [{closedOk}]", closedOk);
            await Both("host_zu");
            var c = CurrentChoices();
            (c.Password, c.Slots, c.Access, c.PublicAddress, c.NewMembers, c.Reopen) = ("geheim", 6, ServerAccess.Ask, "203.0.113.7", false, true);
            _hostDialog.Fill(c, false);
            var copy = _hostDialog.FindChildren("CopyPublic", "Button", true, false).OfType<Button>().Single();
            copy.EmitSignal(BaseButton.SignalName.Pressed);
            Say($"copied {_hostDialog.LastCopied}", _hostDialog.LastCopied == $"203.0.113.7:{port}");
            _hostDialog.OpenButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            var cfg = _authority.Chat.Admin?.Config;
            bool opened = _server != null && _server.Port == port && _server.MaxPlayers == 6 && cfg?.Password == "geheim" && cfg.Access == ServerAccess.Ask && _save.Config.OpenForPlayers
                && _session.Teams.Home is { NewAreMembers: false } home && TeamRules.IsLeader(home, s.MyId);
            Say($"opened with password, 6 slots, questions, guests; the host leads his village", opened && _hostDialog.Running);
            await Both("host_offen");
            _hostDialog.DoneButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            Say("back in the pause menu", _pause.Visible && !_hostDialog.Visible);
            await Both("pause");
            Resume();

            // ---- 2) server list: this world asked over the network, a dead address, the call into the network
            s.Servers.Clear();
            s.Servers.Add(new SavedServer { Name = "Annas Tal", Address = $"127.0.0.1:{port}" });
            s.Servers.Add(new SavedServer { Name = "Alter Server", Address = "127.0.0.1:31199", LastWorld = "Bergdorf", LastVersion = "0.48.0", LastPlayers = 3, LastJoinedUtc = DateTime.UtcNow.AddDays(-9) });
            var lan = new LanResponder();
            AddChild(lan);
            bool answering = lan.Start(port, "127.0.0.1", lanPort);
            _mp.LanPort = lanPort;
            _menu.Visible = true;
            _menu.ShowMultiplayer();
            bool online = await WaitFor(() => _mp.RowNote(0).StartsWith("online", StringComparison.Ordinal), 15);
            bool dead = await WaitFor(() => _mp.RowNote(1) == "nicht erreichbar", 15);
            Say($"server list '{_mp.RowNote(0)}', details '{_mp.StateText}', other '{_mp.RowNote(1)}'", online && dead && _mp.RowNote(0).Contains("1 von 6"));
            await Both("liste");
            s.Servers.RemoveAt(0);
            _mp.Visible = false;
            _mp.Open();
            bool found = await WaitFor(() => _mp.LanText.Contains($"127.0.0.1:{port}"), 15);
            Say($"found in the network: {_mp.LanText}", answering && found);
            await Both("liste_netz");
            _mp.Visible = false;
            _menu.ShowTop();
            _menu.Visible = false;
            lan.QueueFree();

            // ---- 3) player list, clan window and door with made-up players
            var fake = new Players49();
            string gust = new('b', 32), mia = new('c', 32);
            fake.List.Add(new PlayerInfo(NetConst.HostNetId, s.PlayerId, "Hanna", 0));
            fake.List.Add(new PlayerInfo(12, gust, "Gustl", 1));
            fake.List.Add(new PlayerInfo(13, mia, "Mia", 2));
            var teamHome = _session.Teams.Home;
            teamHome.Members.Add(mia);
            teamHome.Requests.Add(gust);
            _hud.Players.Bind(fake);
            Input.ActionPress("show_players");
            await Frames(3);
            _hud.Players.Refresh();
            await Frames(3);
            bool list = _hud.Players.CountText == "3 / 6" && _hud.Players.ButtonsOf(12)?.Contains("Sperren") == true && _hud.Players.ButtonsOf(1)?.Contains("Sperren") != true;
            Say($"player list {_hud.Players.CountText}, buttons [{_hud.Players.ButtonsOf(12)}]", list);
            await Both("spieler");
            Input.ActionRelease("show_players");
            _hud.Players.PressBan(12);
            await Frames(3);
            var ask = _hud.FindChildren("Confirm", "Control", true, false).OfType<ConfirmPanel>().FirstOrDefault(x => x.IsOpen);
            Say("the ban says what it can do", ask?.Text.Contains("--ip") == true);
            await Both("sperren");
            ask?.Cancel();
            var clan = DiplomacyWindow.Ensure(_hud, _session);
            var players0 = clan.Players;
            clan.Players = () => fake.List;
            clan.Open();
            await Frames(4);
            Say("clan window: members, guest who asks, new players", clan.ShownText.Contains("Gustl – Gast, möchte Mitglied werden") && clan.ShownText.Contains("Mia"));
            await Both("clan");
            // 0.51: both ways into another clan ask first: an invitation while others stay, "Zurückkehren" as the last member.
            var data = _session.Teams.Data;
            var resting = new PlayerTeam { Id = 78, Name = "Südbund", FormerMembers = { s.PlayerId } };
            var alone = new PlayerTeam { Id = 77, Name = "Nordbund", Founder = s.PlayerId, Members = { s.PlayerId } };
            data.Teams.Add(resting);
            async Task<string> Question(string picture)
            {
                bool open = await WaitFor(() => ConfirmPanel.Find(_hud) is { IsOpen: true }, 5);
                await Both(picture);
                string text = open ? ConfirmPanel.Find(_hud).Text : "";
                if (open) ConfirmPanel.Find(_hud).Cancel();
                await Frames(3);
                return text;
            }
            ClanMoveAsk.Join(clan, _session, s.PlayerId, resting, new DiplomacyCommand("join", 78));
            string invited = await Question("clanfrage_einladung");
            data.Teams.Add(alone);
            _session.Teams.Reindex();
            clan.Close();
            clan.Open();
            await Frames(4);
            var back = clan.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => !b.IsQueuedForDeletion() && b.Text == "Zurückkehren");
            back?.EmitSignal(BaseButton.SignalName.Pressed);
            string returned = back == null ? "no button" : await Question("clanfrage_zurueck");
            data.Teams.Remove(alone);
            data.Teams.Remove(resting);
            _session.Teams.Reindex();
            Say($"clan questions '{invited.Replace("\n", " / ")}' and '{returned.Replace("\n", " / ")}'", invited.Contains("Du nimmst nur mit") && returned.Contains("Du bist das letzte Mitglied"));
            clan.Close();
            clan.Players = players0;
            teamHome.Requests.Clear();
            teamHome.Members.Remove(mia);
            _chat.TestEvent(new JoinRequestsEvent(new List<JoinRequestInfo> { new(77, "Frieda") }));
            await Wait(0.4);
            string prompt = ClanPrompt.Find(_hud)?.ShownText ?? "";
            Say($"player at the door '{prompt.Replace("\n", " / ")}'", prompt.Contains("Frieda möchte in deine Welt"));
            await Shot(dir, "net49_tuer");
            _chat.TestEvent(new JoinRequestsEvent(new List<JoinRequestInfo>()));
            _hud.Players.Bind(_server);

            // ---- 4) chat: channels, the whole history
            for (int i = 1; i <= 40; i++) _chat.Add(i % 2 == 0 ? "Gustl" : "Mia", $"Zeile {i}: Bei der Mühle fehlt noch Holz.", i % 7 == 0 ? ChatKind.Clan : i % 9 == 0 ? ChatKind.Whisper : ChatKind.Player);
            _chat.Open();
            await Frames(5);
            var (lines, content, view, at) = _chat.ScrollState;
            bool scrolls = lines >= 40 && content > view + 200 && at >= content - view - 8;
            _chat.ToggleChannel();
            await Frames(3);
            Say($"chat {lines} lines, {content:0} px in {view:0}, at {at}, channel clan {_chat.ClanChannel}", scrolls && _chat.ClanChannel);
            await Both("chat");
            _chat.ScrollForTest(0);
            await Frames(3);
            _chat.Add("Mia", "Neue Zeile, während jemand oben liest.", ChatKind.Player);
            await Frames(5);
            Say($"scrolled up the view stays ({_chat.ScrollState.At})", _chat.ScrollState.At < 60);
            await Shot(dir, "net49_chat_oben");
            _chat.ToggleChannel();
            _chat.Close();

            // ---- 5) connection messages
            _silenceTest = 5.2;
            await Frames(4);
            var banner = ConnectionBanner.Find(_hud);
            var clashes = HudClashes49(HudParts49());
            Say($"'{banner?.Text}' {string.Join("; ", clashes)}", banner?.Text.Contains("Noch 7 s") == true && clashes.Count == 0);
            await Both("stille");
            _silenceTest = null;
            await Frames(2);
            Say("the banner goes away", ConnectionBanner.Find(_hud).Text.Length == 0);
            bool now = false;
            _overlay.ShowRetry("Verbindung verloren", "Der Server antwortet nicht mehr.", () => now = true);
            _overlay.SetRetryInfo("Neuer Versuch in 5 s · Versuch 2 von 9");
            await Frames(3);
            await Both("neuversuch");
            _overlay.PressExtra();
            Say($"'{_overlay.ShownTitle}' with 'Jetzt verbinden'", now && _overlay.ShownTitle == "Verbindung verloren");
            _overlay.Close();
            var fit = JoinFit.Check("0.49.0", 35, 7, "a", "0.50.0", 36, 7, "a");
            ShowJoinError(fit.Text, fit.Kind, RejectReason.Version);
            await Frames(3);
            Say($"'{_overlay.ShownTitle}': {_overlay.ShownText}", _overlay.ShownTitle == "Dein Spiel ist älter");
            await Both("aelter");
            _overlay.Close();

            // ---- 6) closing: alone again
            Pause();
            OpenHostDialog();
            _hostDialog.StopButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            bool closed = _server == null && _net == NetMode.Offline && _session.Teams.Home == null && !_save.Config.OpenForPlayers && _authority.CanControl(NetConst.HostNetId, VillageRules.DefaultTeam, ClanRight.Manage);
            Say("closed for other players, the village is his alone", closed);
            Resume();
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] net49 failed: {e}");
            GD.Print("[auto] net49: exception ok=False");
        }
        finally
        {
            _silenceTest = null;
            Input.ActionRelease("show_players");
            _menu.Visible = false;
            _overlay.Close();
            _mp.Visible = false;
            _hostDialog.Close();
            _hostDialog.LocalAddresses = () => LocalAddresses(_server?.BindAddress ?? _args.Get("bind"));
            if (_server != null) CloseToNetwork();
            if (_state == State.Paused) Resume();
            _mp.LanPort = lan0;
            s.Servers.Clear();
            s.Servers.AddRange(servers0);
            (s.LastServer, s.HostPort, s.HostPublicAddress, s.UiScale) = (last0, port0, public0, scale0);
            s.Save();
            window.Size = size0;
            UiScale.Refresh();
            var admin = ServerAdmin.Load(ServerConfigPath());
            admin.Change(x => (x.Password, x.MaxPlayers, x.Access, x.NewPlayers) = ("", NetConst.MaxPlayers, ServerAccess.Open, ""));
            await Wait(0.3);
        }
    }

    // ---------------------------------------------------------------- MP test

    /// <summary>
    /// r9a hosts with "Neue Spieler sind: Gäste" and "Nur nach meiner Bestätigung". r9b waits at the door, may not tear down
    /// as a guest, becomes a member and may; clan chat, whisper; founds a clan and gives it up for the village after a
    /// question with numbers; sees the banner while the host stands still; the world is closed and opens at another
    /// port: the same hero; a restart reconnects him by itself. r9c is the same player on another machine: the server says
    /// that it knows the name, "/identity" gives him his hero.
    /// </summary>
    async Task MpRights49(string role)
    {
        void Say(string what, bool ok) => GD.Print($"[mp] rights49: {what} ok={ok}");
        const int team = VillageRules.DefaultTeam;
        try
        {
            if (role == "r9a") await RightsHost49(Say, team);
            else if (role == "r9b") await RightsGuest49(Say, team);
            else await RightsOther49(Say);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] rights49: {role} failed {e.GetType().Name} {MpWhy(e)} ok=False");
        }
        finally
        {
            _rights49Done = true;
        }
    }

    PlayerInfo Guest49() => _server?.Players.FirstOrDefault(p => p.NetId != NetConst.HostNetId);

    async Task<bool> Door49() =>
        await WaitFor(() => ClanPrompt.Find(_hud)?.ShownText.Contains("Gustl möchte in deine Welt") == true, 120) && ClanPrompt.Find(_hud).PressForTest("Hereinlassen");

    async Task RightsHost49(Action<string, bool> say, int team)
    {
        var a = _authority;
        a.EnemyMode = EnemyMode.Off;
        var p = _world.Player;
        bool let = await Door49();
        bool inside = await WaitFor(() => Guest49() != null, 60);
        say($"host lets the player in {let}, in the world {inside}", let && inside);
        string gustl = Guest49()?.PlayerId;
        var g = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX + 12, p.WorldZ, 6, 160, noUnits: true) ?? throw new InvalidOperationException("no free ground");
        var b = _session.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = (int)Math.Floor(g.X), Z = (int)Math.Floor(g.Z), Owner = "test", Team = team });
        _server.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        bool asked = await WaitFor(() => ClanPrompt.Find(_hud)?.ShownText.Contains("Gustl möchte Mitglied im Dorf werden") == true, 60);
        bool stood = _session.Buildings.Get(b.Id) is { Demolish: null };
        bool took = asked && ClanPrompt.Find(_hud).PressForTest("Aufnehmen");
        bool down = await WaitFor(() => _session.Buildings.Get(b.Id) is null or { Demolish: not null }, 60);
        bool told = await WaitFor(() => _chat.HistoryText.Contains("Gustl reißt ab"), 10);
        say($"host: guest changed nothing {stood}, taken in {took}, the member tears down {down}, chat says so {told}", stood && took && down && told);
        bool clanLine = await WaitFor(() => _chat.HistoryText.Contains("nur fürs Dorf") && _chat.HistoryText.Contains("nur für dich"), 30);
        say($"host reads clan chat and whisper", clanLine);

        // The guest founds a clan of his own; the host invites him back.
        bool founded = await WaitFor(() => Guest49() is { } q && a.TeamOf(q.NetId) > team, 60);
        if (founded) _session.Actions.Send(new DiplomacyCommand("invite", Player: Guest49().NetId));
        bool back = await WaitFor(() => Guest49() is { } q && a.TeamOf(q.NetId) == team, 60);
        say($"host: own clan {founded}, back in the village {back}", founded && back);

        await WaitFor(() => _chat.HistoryText.Contains("bereit 1"), 60);
        System.Threading.Thread.Sleep(4500); // the host's machine stands still
        await WaitFor(() => _chat.HistoryText.Contains("bereit 2"), 60);
        int port = _server.Port;
        CloseToNetwork();
        await Wait(1);
        bool other = OpenToNetwork(port + 1, "127.0.0.1");
        bool again = await WaitFor(() => Guest49() != null, 90);
        say($"host at another port {other}: the same player without a question {Guest49()?.PlayerId == gustl}", other && again && Guest49()?.PlayerId == gustl && a.CanControl(Guest49().NetId, team, ClanRight.Manage));
        await WaitFor(() => _chat.HistoryText.Contains("bereit 3"), 60);
        _server.Shutdown("Der Host startet neu.", ByeKinds.Restart);
        StopNetwork();
        _net = NetMode.Offline;
        await Wait(5);
        OpenToNetwork(port + 1, "127.0.0.1");
        bool alone = await WaitFor(() => Guest49()?.PlayerId == gustl, 90);
        say($"host after the restart: he came back by himself {alone}", alone);
        await WaitFor(() => Guest49() == null, 60);

        // The other machine.
        let = await Door49();
        await WaitFor(() => Guest49() != null, 60);
        string id = Guest49()?.PlayerId;
        await WaitFor(() => _chat.HistoryText.Contains("bereit 4"), 60);
        _session.Actions.Send(new ChatCommand($"/identity #{Guest49()?.NetId} Gustl"));
        bool his = await WaitFor(() => Guest49()?.PlayerId == gustl, 90);
        say($"host: another machine is another player {id != gustl}, after /identity the earlier one {his} ({_chat.LastLineText})", let && id != null && id != gustl && his);
        await WaitFor(() => Guest49() == null, 60);
    }

    async Task RightsGuest49(Action<string, bool> say, int team)
    {
        void Line(string text, bool clan = false) => _session.Actions.Send(new ChatCommand(text, clan));
        string me = GameSettings.Current.MyId;
        await Wait(1);
        await WaitFor(() => _session.Buildings.All.Any(b => b.Def == VillageRules.Storehouse && b.Owner == "test"), 60);
        var house = _session.Buildings.All.First(b => b.Def == VillageRules.Storehouse && b.Owner == "test");
        string notice = "";
        _session.Actions.EventReceived += e => { if (e is NoticeEvent n) notice = n.Text; };
        bool guest = HomeClanRules.IsGuest(_session.Teams, me, team);
        _session.Actions.Send(new RemoveBuildingsCommand(new List<long> { house.Id }));
        await WaitFor(() => notice.Length > 0, 10);
        say($"guest may not tear down: '{notice}'", guest && notice == HomeClanRules.TextGuest && _session.Buildings.Get(house.Id) is { Demolish: null });
        _session.Actions.Send(new DiplomacyCommand("request", team));
        bool member = await WaitFor(() => !HomeClanRules.IsGuest(_session.Teams, me, team), 60);
        _session.Actions.Send(new RemoveBuildingsCommand(new List<long> { house.Id }));
        bool down = await WaitFor(() => _session.Buildings.Get(house.Id) is null or { Demolish: not null }, 20);
        say($"guest is a member {member} and tears down {down}", member && down);
        Line("nur fürs Dorf", clan: true);
        Line("/w Hanna nur für dich");
        await Wait(1);

        _session.Actions.Send(new DiplomacyCommand("found", Name: "Nordbund"));
        bool founded = await WaitFor(() => _session.Teams.TeamOfPlayer(me) > team, 20);
        var prompt = ClanPrompt.Find(_hud);
        bool invited = await WaitFor(() => prompt.ShownText.Contains("Annehmen, hier bleiben"), 40);
        prompt.PressForTest("Annehmen, hier bleiben");
        ConfirmPanel ask = null;
        await WaitFor(() => (ask = GetTree().Root.FindChildren("Confirm", "Control", true, false).OfType<ConfirmPanel>().FirstOrDefault(x => x.IsOpen)) != null, 20);
        string text = ask?.Text ?? "";
        bool still = _session.Teams.TeamOfPlayer(me) > team;
        ask?.Yes.EmitSignal(BaseButton.SignalName.Pressed);
        bool back = await WaitFor(() => _session.Teams.TeamOfPlayer(me) == team, 20);
        say($"guest: clan {founded}, invited {invited}, asked first {still} '{text.Replace("\n", " / ")}', moved {back}", founded && invited && still && text.Contains("1 Gebäude") && back);

        string banner = "";
        Line("bereit 1");
        await WaitFor(() => (ConnectionBanner.Find(_hud)?.Text ?? "") is { Length: > 0 } t && (banner = t).Length > 0, 20);
        bool gone = await WaitFor(() => ConnectionBanner.Find(_hud) is { Visible: false }, 20);
        say($"guest: silence '{banner}', over {gone}", banner.StartsWith("Verbindung gestört", StringComparison.Ordinal) && gone && InGame);

        Line("bereit 2");
        await WaitFor(() => _overlay.IsOpen && !InGame, 40);
        say($"guest: '{_overlay.ShownTitle}', no tries {!Retrying}", _overlay.ShownTitle == "Die Welt wurde geschlossen" && !Retrying);
        _overlay.Close();
        await Wait(3);
        Join(_lastJoin with { Port = _lastJoin.Port + 1 });
        bool moved = await WaitFor(() => InGame, 60);
        await Wait(1);
        say($"guest at the new address: in {moved}, known as the same {_client?.NameKnown == false}, member {!HomeClanRules.IsGuest(_session?.Teams, me, team)}", moved && _client?.NameKnown == false && !HomeClanRules.IsGuest(_session?.Teams, me, team));
        Line("bereit 3");
        bool lost = await WaitFor(() => Retrying, 40);
        string title = _overlay.ShownTitle;
        bool returned = await WaitFor(() => InGame && !Retrying, 90);
        say($"guest: '{title}' {lost}, back by itself {returned}", lost && title == "Der Server startet neu" && returned);
        await Wait(3);
    }

    async Task RightsOther49(Action<string, bool> say)
    {
        string first = _client.Players.First(p => p.NetId == _client.LocalNetId).PlayerId;
        say($"other machine: '{_overlay.ShownTitle}'", _client.NameKnown && _overlay.ShownText.Contains("/identity Gustl"));
        _overlay.Close();
        await Wait(1);
        _session.Actions.Send(new ChatCommand("bereit 4"));
        bool lost = await WaitFor(() => Retrying, 60);
        string title = _overlay.ShownTitle;
        bool back = await WaitFor(() => InGame && !Retrying && _client != null, 90);
        await Wait(1);
        string now = _client?.Players.FirstOrDefault(p => p.NetId == _client.LocalNetId)?.PlayerId;
        say($"other machine: '{title}' {lost}, back {back} as the earlier hero {now != first}, no more hint {_client?.NameKnown == false}", lost && back && now != first && _client?.NameKnown == false);
        await Wait(3);
    }
}
