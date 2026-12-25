using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49 before a clan is given up: accepting an invitation as the last member hands the whole village over, leaving takes
/// nothing along; 0.51: neither does accepting one while others stay behind. The server counts what stands there (a client only knows its surroundings, ClanCountEvent), then the
/// question names it. One question at a time; used by the clan window and the invitation box.
/// </summary>
public static class ClanMoveAsk
{
    static IGameActions _actions;
    static Action<ClanCountEvent> _then;

    static void Count(IGameActions actions, Action<ClanCountEvent> then)
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        (_actions, _then) = (actions, then);
        actions.EventReceived += OnEvent;
        actions.Send(new DiplomacyCommand("count"));
    }

    static void OnEvent(GameEvent e)
    {
        if (e is not ClanCountEvent c) return;
        var then = _then;
        _actions.EventReceived -= OnEvent;
        (_actions, _then) = (null, null);
        then?.Invoke(c);
    }

    /// <summary>Accepts an invitation or returns to a resting clan (asks first when the hero gives up a clan for it).</summary>
    public static void Join(Node from, WorldSession session, string me, PlayerTeam target, DiplomacyCommand join)
    {
        var teams = session?.Teams;
        if (teams == null || session.Actions is not { } actions) return;
        var own = teams.ClanOf(teams.TeamOfPlayer(me));
        var move = ClanMoves.Of(own, teams.Home, me, target);
        if (move == ClanMove.Free)
        {
            actions.Send(join);
            return;
        }
        if (move == ClanMove.LeavesOthers)
        {
            Count(actions, c => ConfirmPanel.Ask(from, $"Von „{own.Name}“ zu „{teams.NameOf(target.Id)}“ wechseln?", ClanMoves.LeavesText(c, own, me),
                "Clan wechseln", () => actions.Send(join)));
            return;
        }
        Count(actions, c => ConfirmPanel.Ask(from, $"Mit „{own.Name}“ zu „{teams.NameOf(target.Id)}“ wechseln?",
            $"Du bist das letzte Mitglied von „{own.Name}“: {ClanCount.Moves(c, teams.NameOf(target.Id))}\nDie Forschung von „{own.Name}“ geht dabei verloren, und den Clan gibt es danach nicht mehr.",
            "Clan aufgeben", () => actions.Send(join)));
    }

    public static void Leave(Node from, WorldSession session, string me)
    {
        var teams = session?.Teams;
        if (teams == null || session.Actions is not { } actions || teams.ClanOf(teams.TeamOfPlayer(me)) is not { } own) return;
        if (own == teams.Home)
        {
            ConfirmPanel.Ask(from, "Wieder Gast sein?", "Als Gast hilfst du weiter mit, darfst im Dorf aber nichts mehr abreißen, erforschen oder ausgeben.", "Gast werden", () => actions.Send(new DiplomacyCommand("leave")));
            return;
        }
        bool last = own.Members.Count == 1;
        Count(actions, c => ConfirmPanel.Ask(from, $"Den Clan „{own.Name}“ verlassen?",
            $"{ClanCount.Stays(c)} Du nimmst nur mit, was dein Held bei sich trägt."
            + (last ? "\nDu bist das letzte Mitglied: Der Clan ruht danach, und nur frühere Mitglieder können zurück." : ""),
            "Clan verlassen", () => actions.Send(new DiplomacyCommand("leave"))));
    }
}
