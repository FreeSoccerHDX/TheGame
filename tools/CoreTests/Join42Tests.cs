using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.42 (agent E): the server's data folder (ServerDataDir), clan colours (TeamLook, DiplomacyCommand "color").</summary>
public static class Join42Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;

    public static void Register(Action<string, Action> add)
    {
        add("0.42 server data folder: --data-dir wins, the exported game uses Server/ beside the program, the source run the user folder; logs rotate", DataFolder);
        add("0.42 clan colours: a new clan gets a free colour, 'color' changes it (managers only), a colour in use is refused, saved and mirrored", ClanColours);
    }

    static void DataFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), "gw42_datadir_" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(Path.GetFullPath(Path.Combine(root, "x")), ServerDataDir.Resolve(Path.Combine(root, "x"), true, root), "the switch wins");
            Assert.Equal(Path.Combine(root, ServerDataDir.FolderName), ServerDataDir.Resolve(null, true, root), "exported: Server beside the program");
            Assert.Equal(null, ServerDataDir.Resolve(null, false, root), "source run: user folder");
            Assert.Equal(null, ServerDataDir.Resolve("  ", false, root), "an empty switch counts as none");
            string logs = ServerDataDir.Logs(root);
            Directory.CreateDirectory(logs);
            string log = Path.Combine(logs, "server.log");
            for (int i = 0; i < ServerDataDir.LogsKept + 3; i++)
            {
                File.WriteAllText(log, $"run {i}");
                Assert.Equal(log, ServerDataDir.RotateLog(logs), "the new log is server.log");
                Assert.False(File.Exists(log), "the old server.log was renamed");
            }
            int kept = Directory.GetFiles(logs, "server-*.log").Length;
            Assert.True(kept >= 1 && kept <= ServerDataDir.LogsKept, $"old logs kept: {kept}");
            File.WriteAllText(Path.Combine(root, "server.json"), "{}");
            Assert.True(ServerDataDir.OldData(root).Any(f => f.EndsWith("server.json")), "old server data is found for the hint");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void ClanColours()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
        a.AddPlayer(P1, new Inventory(24), 10, 10);
        a.AddPlayer(P2, new Inventory(24), 120, 120);
        a.AddPlayer(P3, new Inventory(24), 400, 120);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SetPlayerId(P3, "p3");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);

        Assert.Equal(0, TeamLook.PaletteIndex(VillageRules.DefaultTeam, a.Teams), "team 1 keeps the first colour");
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int north = a.TeamOf(P2);
        int first = TeamLook.PaletteIndex(north, a.Teams);
        Assert.True(first != 0, $"a new clan gets a colour nobody wears ({first})");
        Assert.True(s.LastNoticeTo(P2)?.Contains("Clanhaus steht") == true && s.LastNoticeTo(P2).Contains("Siedlergemeinschaft"), $"the founder is told where the clan house stands: {s.LastNoticeTo(P2)}");
        a.Handle(P3, new DiplomacyCommand("found", Name: "Suedmark"));
        int south = a.TeamOf(P3);
        Assert.True(TeamLook.PaletteIndex(south, a.Teams) != first && TeamLook.PaletteIndex(south, a.Teams) != 0, "the second clan gets another free colour");

        a.Handle(P2, new DiplomacyCommand("color", Name: "6"));
        Assert.Equal(6, TeamLook.PaletteIndex(north, a.Teams), "the leader changes the colour");
        a.Handle(P3, new DiplomacyCommand("color", Name: "6"));
        Assert.True(TeamLook.PaletteIndex(south, a.Teams) != 6 && s.LastNoticeTo(P3)?.Contains("trägt schon") == true, $"a colour in use is refused: {s.LastNoticeTo(P3)}");
        a.Handle(P3, new DiplomacyCommand("color", Name: "0"));
        Assert.True(TeamLook.PaletteIndex(south, a.Teams) != 0, "the shared village's colour is taken");
        a.Handle(P3, new DiplomacyCommand("color", Name: "99"));
        Assert.True(TeamLook.Valid(TeamLook.PaletteIndex(south, a.Teams)), "a colour outside the palette is ignored");
        a.Handle(P1, new DiplomacyCommand("color", Name: "7"));
        Assert.Equal(0, TeamLook.PaletteIndex(VillageRules.DefaultTeam, a.Teams), "a player without a clan changes no colour");

        // A member without the right to manage: refused.
        var team = a.Teams.Get(north);
        team.MembersMayAll = false;
        a.Handle(P2, new DiplomacyCommand("invite", Player: P1));
        a.Handle(P1, new DiplomacyCommand("join", north));
        Assert.Equal(north, a.TeamOf(P1), "P1 joined");
        a.Handle(P1, new DiplomacyCommand("color", Name: "7"));
        Assert.Equal(6, TeamLook.PaletteIndex(north, a.Teams), "a member without 'Verwalten' cannot change the colour");

        // Saved in the clone (teams.json, TeamsEvent mirror).
        var copy = new TeamStore();
        copy.ReplaceAll(a.Teams.ToData());
        Assert.Equal(6, TeamLook.PaletteIndex(north, copy), "the mirror has the colour");
        Assert.Equal(TeamLook.ColorNames.Length, NetConst.ColorCount, "a German name per palette colour");
    }
}
