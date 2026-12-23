using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// 0.47 AI villages, relations (package E): under an AI village in "Andere Clans" its relation to the own clan, an announced
/// attack or help on the way, its trade offers (only at the village, from its real stockpile, priced by the relation) and
/// gifts of wood or stone (DiplomacyCommand "ai-trade" / "ai-gift"; GameAuthority.AiRelations47.cs).
/// </summary>
public partial class DiplomacyWindow
{
    const int GiftCount47 = 20;

    void AiRows47(int t, PlayerTeam team, int mine)
    {
        var v = team.Ai;
        int rel = v.RelationTo(mine);
        var stance = _teams.Stance(mine, t);
        var war = AiRelationRules.War(v.Difficulty);
        Line($"{AiRelationRules.RelationText(rel)} – Bündnis ab {AiRelationRules.AcceptAlliance}, Krieg ab {war.WarAt}", RelationColor47(rel), 14);
        if (v.Dip is { AttackAt: > 0 } d && d.AttackTarget == mine) Line($"Angriff angekündigt: {d.AttackSize} Krieger", UiTheme.Danger, 15);
        if (v.Dip is { Squad.Count: > 0 } s && s.SquadTarget == mine)
            Line(s.SquadKind == "help" ? Plural.Text(s.Squad.Count, "{0} Krieger des Dorfs hilft dir", "{0} Krieger des Dorfs helfen dir") : Plural.Text(s.Squad.Count, "{0} Krieger des Dorfs greift an", "{0} Krieger des Dorfs greifen an"), s.SquadKind == "help" ? UiTheme.Positive : UiTheme.Danger, 15);

        var stock = _session?.Village?.Of(mine);
        int Have(string item) => stock == null ? 0 : VillageRules.CountIn(stock, item);
        string problem = AiRelationRules.TradeProblem(rel, stance);
        var offers = GameAuthority.AiOffersFor47(_teams, t, mine);
        var trade = Row();
        trade.AddChild(Text("Handel:", 15, UiTheme.Text));
        if (offers.Count == 0) trade.AddChild(Text("das Dorf hat nichts übrig", 14, UiTheme.TextDim));
        bool near = NearVillage47(t);
        foreach (var o in offers)
            Btn(trade, $"{ItemDatabase.Amount(o.Give, o.GiveCount)} → {ItemDatabase.Amount(o.Get, o.GetCount)}",
                () => Send(new DiplomacyCommand("ai-trade", t, Name: $"{o.Give}>{o.Get}")), problem == null && near && Have(o.Give) >= o.GiveCount);
        if (problem != null) Line(problem, UiTheme.Warning, 14);
        else if (offers.Count > 0 && !near) Line($"{AiRelationRules.TextTooFar} (bis {AiRelationRules.TradeReach:0} m)", UiTheme.TextDim, 14);

        var gift = Row();
        gift.AddChild(Text("Geschenk:", 15, UiTheme.Text));
        foreach (string item in AiRelationRules.Currency)
            Btn(gift, $"{ItemDatabase.Amount(item, GiftCount47)} (+{AiRelationRules.GiftGain(item, GiftCount47):0})",
                () => Send(new DiplomacyCommand("ai-gift", t, GiftCount47, item)), Have(item) >= GiftCount47);
    }

    /// <summary>The local hero stands within trading reach of the village's town centre.</summary>
    bool NearVillage47(int team)
    {
        if (HeroPosition?.Invoke() is not { } p || _session?.Buildings == null) return false;
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
        if (tc == null) return false;
        var f = tc.GetFootprint(BuildingDatabase.Get(tc.Def));
        double dx = p.X - f.CenterX, dz = p.Z - f.CenterZ;
        return dx * dx + dz * dz <= AiRelationRules.TradeReach * AiRelationRules.TradeReach;
    }

    static Color RelationColor47(int r) => r >= AiRelationRules.AcceptAlliance ? UiTheme.Positive : r <= AiRelationRules.TradeMin ? UiTheme.Danger : UiTheme.TextDim;
}
