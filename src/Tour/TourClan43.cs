using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.43 clans: the multiplayer group "clan43" (roles "c43a" and "c43b" on their own dedicated server, tools/mp_test.ps1).
public partial class Main
{
    bool _clan43Done;

    /// <summary>
    /// MP group "clan43": Clara (c43a) founds "Ahornbund" (start stock) and leaves: the clan rests. Founding again at once
    /// is refused (waiting time); after the wait (debug op) "Birkenbund" comes without start stock. Bruno (c43b), a
    /// stranger, cannot join or ask the resting clan; his clan window says so. Clara returns to "Ahornbund" (former
    /// member); "Birkenbund" merges into it with no goods. Bruno sees her back and stays outside.
    /// </summary>
    async Task MpClan43(string role, IPlayerDirectory dir)
    {
        const string First = "Ahornbund", Second = "Birkenbund";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is not NoticeEvent n) return;
            notices.Add(n.Text);
            GD.Print($"[mp] clan43 notice: {n.Text}");
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var teams = _session.Teams;
            PlayerTeam Named(string name) => teams.Teams.FirstOrDefault(t => t.Name == name);
            if (role == "c43a")
            {
                _session.Actions.Send(new DiplomacyCommand("found", Name: First));
                bool founded = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                int ta = VillageRules.LocalTeam;
                GD.Print($"[mp] clan43: founded the first clan team {ta} ok={founded && teams.NameOf(ta) == First && !notices.Contains(ClanRules.TextNoStartStock)}");

                _session.Actions.Send(new DiplomacyCommand("leave"));
                bool left = await WaitFor(() => !InGame || (VillageRules.LocalTeam == VillageRules.DefaultTeam && Named(First)?.AbandonedSince != null), 15);
                notices.Clear();
                _session.Actions.Send(new DiplomacyCommand("found", Name: Second));
                bool waitRefused = await WaitFor(() => !InGame || notices.Any(n => n.StartsWith("Einen neuen Clan kannst du erst")), 10);
                GD.Print($"[mp] clan43: left, clan rests, founding again at once refused left={left} refused={waitRefused} ok={left && waitRefused && VillageRules.LocalTeam == VillageRules.DefaultTeam}");

                _session.Actions.Send(new DiplomacyCommand("debug-found-wait"));
                await Wait(0.5);
                _session.Actions.Send(new DiplomacyCommand("found", Name: Second));
                bool second = await WaitFor(() => !InGame || (VillageRules.LocalTeam != VillageRules.DefaultTeam && notices.Contains(ClanRules.TextNoStartStock)), 15);
                int tb = VillageRules.LocalTeam;
                GD.Print($"[mp] clan43: second clan without start stock team {tb} ok={second && tb != ta && teams.NameOf(tb) == Second}");

                await Wait(8); // Bruno tries the resting clan meanwhile
                if (!InGame) return;
                _session.Actions.Send(new DiplomacyCommand("request", ta)); // the window's "Zurückkehren"
                bool back = await WaitFor(() => !InGame || (VillageRules.LocalTeam == ta && teams.Get(tb) == null), 15);
                GD.Print($"[mp] clan43: former member returned, second clan merged ok={back && Named(First)?.AbandonedSince == null}");
                await Wait(4); // Bruno sees her back
            }
            else
            {
                bool resting = await WaitFor(() => !InGame || Named(First) is { Members.Count: 0, AbandonedSince: not null }, 60);
                if (!InGame) return;
                int ta = Named(First)?.Id ?? 0;
                var win = DiplomacyWindow.Find(_hud);
                win?.Open();
                await Frames(3);
                string text = win?.ShownText ?? "";
                win?.Close();
                notices.Clear();
                _session.Actions.Send(new DiplomacyCommand("join", ta));
                _session.Actions.Send(new DiplomacyCommand("request", ta));
                bool refused = await WaitFor(() => !InGame || notices.Count(n => n == ClanRules.TextAbandoned) >= 2, 10);
                await Wait(1);
                GD.Print($"[mp] clan43: stranger refused by the resting clan resting={resting} window='{(text.Contains("[Verlassen – kein Beitritt]") ? "Verlassen – kein Beitritt" : "?")}' ok={resting && refused && VillageRules.LocalTeam == VillageRules.DefaultTeam && text.Contains("[Verlassen – kein Beitritt]")}");
                bool back = await WaitFor(() => !InGame || Named(First)?.Members.Count == 1, 60);
                GD.Print($"[mp] clan43: the former member is back, the stranger stays outside ok={back && VillageRules.LocalTeam == VillageRules.DefaultTeam}");
            }
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _clan43Done = true;
        }
    }
}
