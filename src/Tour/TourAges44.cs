using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.44 package A: the lasting threat line of the town centre window. Tour step "ages44", multiplayer step "ages44"
// (tools/mp_test.ps1, Anna on the dedicated server).
public partial class Main
{
    /// <summary>The own finished town centre nearest to the hero (null = none).</summary>
    Building NearestOwnTownCentre() => _session?.Buildings.All
        .Where(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.LocalTeam)
        .OrderBy(b => _world?.Player == null ? 0 : b.GetFootprint().DistanceTo(_world.Player.WorldX, _world.Player.WorldZ)).FirstOrDefault();

    /// <summary>The threat line on every tab of the open town centre window ("" when one tab misses it).</summary>
    async Task<string> ThreatOnAllTabs(VillageWindow w)
    {
        string first = null;
        foreach (string tab in new[] { VillageWindow.TabVillage, VillageWindow.TabWork, VillageWindow.TabStock })
        {
            w.ShowTab(tab);
            await Frames(3);
            string t = w.ThreatText;
            if (t.Length == 0 || (first != null && t != first)) return "";
            first = t;
        }
        w.ShowTab(VillageWindow.TabVillage);
        return first ?? "";
    }

    /// <summary>
    /// Tour step "ages44": the town centre window shows "Bedrohung: …" under its title on every tab, the line the authority
    /// works out for the clan; it follows a change at once (Friedlich and back). Prints "[auto] ages44: … ok=…".
    /// </summary>
    async Task TourAges44(string dir)
    {
        var tc = NearestOwnTownCentre();
        var watch = ThreatWatch44.Find(_hud);
        if (tc == null || watch == null || _authority == null)
        {
            GD.Print($"[auto] ages44: setup (town centre {tc != null}, threat watch {watch != null}) ok=False");
            return;
        }
        int team = VillageRules.TeamOf(tc);
        var mode0 = _authority.EnemyMode;
        try
        {
            var tf = tc.GetFootprint();
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await WaitFor(() => VillageWindow.Find(_hud) is { IsOpen: true }, 5);
            var w = VillageWindow.Find(_hud);
            await WaitFor(() => watch.Received > 0 && w?.ThreatText.Length > 0, 15);
            // 0.49: the line is sent every few seconds; after a step that changed the clan's strength (the soldiers of "military"
            // are gone) the window first shows the old one. It must follow the server.
            await WaitFor(() => w?.ThreatText == _authority.ThreatStatusText(team), 10);
            string line = w == null ? "" : await ThreatOnAllTabs(w);
            string server = _authority.ThreatStatusText(team);
            bool shown = line.StartsWith("Bedrohung: ") && line == server;
            await Shot(dir, "ages44_threat");
            GD.Print($"[auto] ages44: town centre window '{line}' on every tab, server '{server}' ok={shown}");

            _authority.EnemyMode = mode0 == EnemyMode.Peaceful ? EnemyMode.Normal : EnemyMode.Peaceful;
            string other = _authority.ThreatStatusText(team);
            bool follows = await WaitFor(() => w?.ThreatText == other, 10);
            _authority.EnemyMode = mode0;
            bool back = await WaitFor(() => w?.ThreatText == _authority.ThreatStatusText(team), 10);
            GD.Print($"[auto] ages44: follows a change '{other}' {follows}, back {back} ok={follows && back && other != line}");
        }
        finally
        {
            _authority.EnemyMode = mode0;
            // 0.44 fix (T4 cavegate42): the town centre opens the inventory beside its window; left open, it held the mouse
            // in first person for the later cave steps.
            VillageWindow.Find(_hud)?.Close();
            CloseWindows49();
        }
    }

    /// <summary>
    /// Multiplayer step "ages44" (client "a"): the town centre window shows the threat line the dedicated server sent
    /// (ThreatEvent; the client cannot work it out itself). Prints "[mp] ages44: … ok=…".
    /// </summary>
    async Task MpAges44()
    {
        var tc = NearestOwnTownCentre();
        var watch = ThreatWatch44.Find(_hud);
        if (tc == null || watch == null)
        {
            GD.Print($"[mp] ages44: setup (town centre {tc != null}, threat watch {watch != null}) ok=False");
            return;
        }
        _world.Player.WalkToAndOpen(tc);
        await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
        var w = VillageWindow.Find(_hud);
        await WaitFor(() => !InGame || (watch.Received > 0 && w?.ThreatText.Length > 0), 30);
        string line = w is { IsOpen: true } ? await ThreatOnAllTabs(w) : "";
        bool ok = InGame && watch.Received > 0 && line.StartsWith("Bedrohung: ") && line == watch.Text;
        GD.Print($"[mp] ages44: town centre window '{line}' from {watch.Received} server events ok={ok}");
        w?.Close();
        CloseWindows49(); // opened beside the town centre window
    }
}
