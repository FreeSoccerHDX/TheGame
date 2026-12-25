using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.47 AI villages (package D): the tour step "ai47" and the multiplayer group "ai47" (roles "a47a" and "a47b" on their own
// dedicated server, tools/mp_test.ps1).
public partial class Main
{
    bool _ai47Done;

    /// <summary>
    /// Tour step "ai47": "Neue Welt" has the row "KI-Dörfer" (Leicht/Mittel/Schwer, default Mittel; the choice goes into the
    /// request). A clan abandoned long ago (debug) next to the hero becomes an AI village at the next check; its decisions place
    /// buildings through the authority's commands (owner = the AI actor); the clan window shows "KI-Dorf (…) · Zeitalter … ·
    /// Stärke …" and what it does. At the end the village goes again.
    /// </summary>
    async Task TourAiVillage47(string dir)
    {
        // 0) "Neue Welt": the option "KI-Dörfer"
        var dialog = new NewWorldDialog();
        var opt = dialog.FindChild("AiVillages", true, false) as OptionButton;
        string first = opt != null && opt.ItemCount > 0 ? opt.GetItemText(opt.Selected) : "";
        NewWorldRequest req = null;
        dialog.CreateRequested += r => req = r;
        dialog.Fill("KI-Test", "1", 0, needs: false);
        opt?.Select(AiVillageRules.Hard);
        dialog.Submit();
        int choices = opt?.ItemCount ?? 0;
        dialog.Free();
        bool ok0 = choices == 3 && first == "Mittel" && req?.AiVillages == AiVillageRules.Hard;
        GD.Print($"[auto] ai47: new world option KI-Dörfer '{first}', {choices} choices, request {req?.AiVillages.ToString() ?? "-"} ok={ok0}");

        // 1) an abandoned clan next to the hero becomes an AI village and builds with the real commands
        var p = _world.Player;
        if (p == null) return;
        var clan = _authority.DebugAbandonedClan47("Tannenbund", p.WorldX + 60, p.WorldZ + 10);
        if (clan == null)
        {
            GD.Print("[auto] ai47: AI village takes over and builds ok=False (no room for a town centre)");
            return;
        }
        int team = clan.Id;
        try
        {
            bool taken = await WaitFor(() => clan.Ai != null, 20);
            for (int i = 0; i < 4 && taken; i++)
            {
                _authority.VillageAi.ThinkNow(team);
                await Wait(0.5);
            }
            var own = _session.Buildings.All.Where(b => b.Team == team && b.Owner == AiVillageRules.ActorKey(team)).Select(b => b.Def).ToList();
            GD.Print($"[auto] ai47: AI village takes over and builds: {AiVillageRules.Summary(clan.Ai)} – {AiVillageRules.Details(clan.Ai)}; placed {string.Join(", ", own)} ok={taken && own.Count >= 1 && clan.Ai.Actions >= 1}");

            // 2) the clan window shows it
            var win = DiplomacyWindow.Find(_hud);
            win?.Open();
            await Frames(3);
            string text = win?.ShownText ?? "";
            win?.Close();
            bool shown = text.Contains("Tannenbund") && text.Contains("KI-Dorf (") && text.Contains("Stärke") && text.Contains("Arbeiter");
            GD.Print($"[auto] ai47: clan window shows the AI village '{text.Split('\n').FirstOrDefault(l => l.Contains("KI-Dorf")) ?? "-"}' ok={shown}");
        }
        finally
        {
            _authority.DebugRemoveAiVillage47(team);
            await Wait(0.3);
            GD.Print($"[auto] ai47: cleaned up ok={_session.Teams.Get(team) == null && !_session.Buildings.All.Any(b => b.Team == team)}");
        }
    }

    /// <summary>
    /// MP group "ai47": Clara (a47a) founds "Eschenbund" and leaves; the rest is ended (debug op) and the AI takes the clan over;
    /// a few decisions later it has placed buildings. Bruno (a47b) sees "KI-Dorf" with age and strength in his clan window and
    /// the village's new buildings.
    /// </summary>
    async Task MpAiVillage47(string role, IPlayerDirectory dir)
    {
        const string Name = "Eschenbund";
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var teams = _session.Teams;
            PlayerTeam Named() => teams.Teams.FirstOrDefault(t => t.Name == Name);
            bool AiBuilt(int team) => _session.Buildings.All.Any(b => b.Team == team && b.Owner == AiVillageRules.ActorKey(team));
            if (role == "a47a")
            {
                _session.Actions.Send(new DiplomacyCommand("found", Name: Name));
                bool founded = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                int ta = VillageRules.LocalTeam;
                _session.Actions.Send(new DebugGrantCommand("item.wood", 300)); // she leaves goods behind (a fresh clan has only food and water)
                _session.Actions.Send(new DebugGrantCommand("item.stone", 100));
                await Wait(0.5);
                _session.Actions.Send(new DiplomacyCommand("leave"));
                bool left = await WaitFor(() => !InGame || (VillageRules.LocalTeam == VillageRules.DefaultTeam && Named()?.AbandonedSince != null), 15);
                _session.Actions.Send(new DiplomacyCommand("debug-ai-expire", ta)); // the rest (ClanRestDays) is over now
                bool taken = await WaitFor(() => !InGame || Named()?.Ai != null, 20);
                GD.Print($"[mp] ai47: clan left, after the rest the AI took over founded={founded} left={left} ok={founded && left && taken && Named()?.Ai?.Difficulty == AiVillageRules.Normal}");
                for (int i = 0; i < 4 && InGame && !AiBuilt(ta); i++)
                {
                    _session.Actions.Send(new DiplomacyCommand("debug-ai-think", ta));
                    await Wait(1);
                }
                bool built = await WaitFor(() => !InGame || AiBuilt(ta), 10);
                GD.Print($"[mp] ai47: the AI village builds: {AiVillageRules.Summary(Named()?.Ai)} – {AiVillageRules.Details(Named()?.Ai)} ok={built && AiBuilt(ta)}");
                await Wait(6); // Bruno looks
            }
            else
            {
                bool taken = await WaitFor(() => !InGame || Named()?.Ai != null, 90);
                if (!InGame) return;
                int ta = Named()?.Id ?? 0;
                var win = DiplomacyWindow.Find(_hud);
                win?.Open();
                await Frames(3);
                string text = win?.ShownText ?? "";
                win?.Close();
                string line = text.Split('\n').FirstOrDefault(l => l.Contains(Name)) ?? "-";
                GD.Print($"[mp] ai47: second player sees the AI village '{line}' ok={taken && line.Contains("KI-Dorf (Mittel)") && line.Contains("Stärke") && !text.Contains("Beitritt anfragen")}");
                bool built = await WaitFor(() => !InGame || AiBuilt(ta), 30);
                GD.Print($"[mp] ai47: second player sees the AI build ok={built && AiBuilt(ta)}");
            }
        }
        finally
        {
            _ai47Done = true;
        }
    }
}
