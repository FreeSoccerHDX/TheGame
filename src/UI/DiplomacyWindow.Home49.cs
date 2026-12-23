using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.49 the host's village in the clan window: who is a member, who a guest; members take guests in, guests ask for it,
// the host decides what new players are and what members may do. The server decides again (GameAuthority.HomeClan49.cs).
public partial class DiplomacyWindow
{
    string HomeMembers49(PlayerTeam home) =>
        home.Members.Count == 0 ? "noch niemand" : string.Join(", ", home.Members.Select(m => $"{NameOfPlayer(m)} ({TeamRules.RankOf(home, m)})"));

    void HomeRows49(PlayerTeam home)
    {
        bool leader = TeamRules.IsLeader(home, LocalPlayerId), member = HomeClanRules.IsMember(home, LocalPlayerId), manage = HomeClanRules.Manages(home, LocalPlayerId);
        if (!member)
        {
            Line("Du bist hier Gast: Du hilfst mit, aber abreißen, forschen und Vorräte ausgeben dürfen nur Mitglieder.", UiTheme.Warning, 14);
            bool asked = home.Requests.Contains(LocalPlayerId);
            Btn(Row(), asked ? "Anfrage gesendet" : "Um Aufnahme bitten", () => Send(new DiplomacyCommand("request", home.Id)), !asked);
            return;
        }
        Line(home.MembersMayAll ? "Mitglieder dürfen im Dorf alles, Gäste helfen nur mit."
            : "Nur der Host verwaltet das Dorf; Mitglieder und Gäste bauen und spielen mit.", UiTheme.TextDim, 14);
        foreach (string m in home.Members.Where(m => m != LocalPlayerId && !TeamRules.IsLeader(home, m)))
        {
            var r = Row();
            r.AddChild(Text($"{NameOfPlayer(m)} – {TeamRules.RankOf(home, m)}", 15, UiTheme.Text));
            Btn(r, "Zum Gast machen", () => Send(new DiplomacyCommand("kick", Target: m)), manage);
        }
        foreach (var p in PlayerList.Where(p => p.NetId != Me && TeamOfInfo(p) == home.Id && !HomeClanRules.IsMember(home, p.PlayerId) && p.NetId != NetConst.HostNetId))
        {
            var r = Row();
            bool asks = home.Requests.Contains(p.PlayerId);
            r.AddChild(Text(asks ? $"{p.Name} – Gast, möchte Mitglied werden" : $"{p.Name} – Gast", 15, asks ? UiTheme.AccentHover : UiTheme.Text));
            Btn(r, "Als Mitglied aufnehmen", () => Send(asks ? new DiplomacyCommand("accept-request", Target: p.PlayerId) : new DiplomacyCommand("invite", Player: p.NetId)), manage);
            if (asks) Btn(r, "Ablehnen", () => Send(new DiplomacyCommand("decline-request", Target: p.PlayerId)), manage);
        }
        var row = Row();
        if (!leader)
        {
            Btn(row, "Wieder Gast sein", () => ClanMoveAsk.Leave(this, _session, LocalPlayerId));
            return;
        }
        Btn(row, home.NewAreMembers ? "Neue Spieler sind: Mitglieder" : "Neue Spieler sind: Gäste",
            () => Send(new DiplomacyCommand("setting", Name: home.NewAreMembers ? "new-guests" : "new-members")));
        Btn(row, home.MembersMayAll ? "Mitglieder dürfen alles: an" : "Mitglieder dürfen alles: aus",
            () => Send(new DiplomacyCommand("setting", Name: home.MembersMayAll ? "all-off" : "all-on")));
    }
}
