using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.47 AI villages, relations (package E): the tour step "ai47rel" and the multiplayer group "ai47rel" (roles "a47r1", "a47r2"
// and "a47r3" on their own dedicated server, tools/mp_test.ps1).
public partial class Main
{
    bool _ai47RelDone;

    /// <summary>
    /// Tour step "ai47rel": an AI village next to the hero; the clan window shows its relation, its offers and gifts; a gift
    /// raises the relation, a trade moves goods from the village's real stockpile, an alliance is accepted at a good relation,
    /// and bandits at the own town centre bring the ally's soldiers. At the end the village goes again.
    /// </summary>
    async Task TourAiRelations47(string dir)
    {
        var p = _world.Player;
        if (p == null) return;
        const int me = VillageRules.DefaultTeam;
        var clan = _authority.DebugAbandonedClan47("Birkenbund", p.WorldX + 80, p.WorldZ + 10)
                   ?? _authority.DebugAbandonedClan47("Birkenbund", p.WorldX - 80, p.WorldZ - 10);
        if (clan == null)
        {
            GD.Print("[auto] ai47rel: clan window shows relation and offers ok=False (no room for a town centre)");
            return;
        }
        int team = clan.Id;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        try
        {
            bool taken = await WaitFor(() => clan.Ai != null, 20);
            _authority.VillageDeposit(team, "item.planks", 60);
            _authority.VillageDeposit(me, "item.wood", 120);
            _authority.VillageDeposit(me, "item.stone", 120);
            _authority.VillageAi.RelationsNow(team);
            await Wait(0.3);

            // 1) the clan window: relation, offers, gifts
            var win = DiplomacyWindow.Find(_hud);
            win?.Open();
            await Frames(3);
            string text = win?.ShownText ?? "";
            win?.Close();
            bool shown = taken && text.Contains("Beziehung 0 (neutral)") && text.Contains("Handel:") && text.Contains("→") && text.Contains("Geschenk:");
            GD.Print($"[auto] ai47rel: clan window shows relation and offers '{text.Split('\n').FirstOrDefault(l => l.Contains("Beziehung")) ?? "-"}' ok={shown}");

            // 2) a gift raises the relation
            _session.Actions.Send(new DiplomacyCommand("ai-gift", team, 20, "item.wood"));
            bool gift = await WaitFor(() => _session.Teams.Get(team)?.Ai?.RelationTo(me) >= 4, 5);
            GD.Print($"[auto] ai47rel: a gift raises the relation to {_session.Teams.Get(team)?.Ai?.RelationTo(me)} ok={gift}");

            // 3) trade at the village
            var tc = _authority.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);
            var f = tc.GetFootprint(BuildingDatabase.Get(tc.Def));
            _world.TeleportPlayer(f.CenterX, f.Z1 + 6); // next to the village
            await Wait(0.5);
            var offer = VillageAi.OffersFor(_session.Teams, team, me).FirstOrDefault(o => o.Get == "item.planks");
            int planks = _session.Village.Count(me, "item.planks"), aiPlanks = _authority.VillageCount(team, "item.planks");
            if (offer != null) _session.Actions.Send(new DiplomacyCommand("ai-trade", team, Name: $"{offer.Give}>{offer.Get}"));
            bool traded = offer != null && await WaitFor(() => _session.Village.Count(me, "item.planks") >= planks + offer.GetCount, 5);
            GD.Print($"[auto] ai47rel: trade at the village {offer?.GiveCount}× {offer?.Give} for {offer?.GetCount} planks (village {aiPlanks} -> {_authority.VillageCount(team, "item.planks")}) ok={traded && _authority.VillageCount(team, "item.planks") == aiPlanks - offer.GetCount}");

            // 4) alliance at a good relation
            _authority.VillageAi.SetRelation(team, me, 50);
            _session.Actions.Send(new DiplomacyCommand("alliance", team));
            bool allied = await WaitFor(() => _session.Teams.Stance(me, team) == DiplomacyStance.Alliance, 5);
            GD.Print($"[auto] ai47rel: the village accepts an alliance at 50 ok={allied}");

            // 5) bandits at the own town centre: the ally sends soldiers
            _authority.DebugAiTroops47(team, 4, f.CenterX, f.Z1 + 10);
            var own = _authority.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == me);
            bool helped = false;
            if (own != null)
            {
                var of = own.GetFootprint(BuildingDatabase.Get(own.Def));
                _session.Actions.Send(new DebugSpawnEnemyCommand("bandit", of.CenterX + 6, of.Z1 + 12, 2));
                await Wait(0.5);
                _authority.VillageAi.ThinkNow(team);
                helped = await WaitFor(() => clan.Ai?.Dip?.Helps >= 1 && clan.Ai.Dip.SquadKind == "help", 5);
                _session.Actions.Send(new DebugSpawnEnemyCommand(null, of.CenterX, of.CenterZ, -60));
            }
            GD.Print($"[auto] ai47rel: bandits at the town centre bring the ally's soldiers ({clan.Ai?.Dip?.Squad.Count} Krieger, Alarm {clan.Ai?.Alarm}) ok={helped}");
        }
        finally
        {
            _world.TeleportPlayer(homeX, homeZ);
            _authority.DebugRemoveAiVillage47(team);
            _authority.Teams.Data.Relations.RemoveAll(r => r.A == team || r.B == team);
            await Wait(0.3);
            GD.Print($"[auto] ai47rel: cleaned up ok={_session.Teams.Get(team) == null}");
        }
    }

    /// <summary>
    /// MP group "ai47rel": Clara (a47r1) founds "Lindenbund" and leaves; the AI takes it over. Clara founds a new clan, allied with the
    /// village (debug relation 50, alliance accepted by the AI); Bruno (a47r2) founds "Ulmenbund" and declares war (relation -40).
    /// Bandits at Clara's town centre: the village sends soldiers to help her (mirrored squad). Then the village announces an
    /// attack on Bruno (debug: 5 s warning, no grace) and its soldiers march on his town centre.
    /// </summary>
    async Task MpAiRelations47(string role, IPlayerDirectory dir)
    {
        const string Name = "Lindenbund";
        double homeX = double.NaN, homeZ = double.NaN;
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var teams = _session.Teams;
            PlayerTeam Named() => teams.Teams.FirstOrDefault(t => t.Name == Name);
            AiDiplomacy47 Dip() => Named()?.Ai?.Dip;
            var hero = _world.Player;
            homeX = hero.WorldX;
            homeZ = hero.WorldZ;
            if (role == "a47r1")
            {
                await MpJump47(Dry47(homeX + 110, homeZ)); // room for the village's town centre (the spawn is crowded)
                _session.Actions.Send(new DiplomacyCommand("found", Name: Name));
                bool founded = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                int ai = VillageRules.LocalTeam;
                _session.Actions.Send(new DebugGrantCommand("item.wood", 300));
                _session.Actions.Send(new DebugGrantCommand("item.stone", 100));
                await Wait(0.5);
                _session.Actions.Send(new DiplomacyCommand("leave"));
                await WaitFor(() => !InGame || (VillageRules.LocalTeam == VillageRules.DefaultTeam && Named()?.AbandonedSince != null), 15);
                _session.Actions.Send(new DiplomacyCommand("debug-ai-expire", ai));
                bool taken = await WaitFor(() => !InGame || Named()?.Ai != null, 20);
                // a new clan of her own (its town centre stands next to her, so she sees it)
                _session.Actions.Send(new DiplomacyCommand("debug-found-wait"));
                await MpJump47(Dry47(homeX - 110, homeZ + 60));
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Ahornbund"));
                bool again = await WaitFor(() => !InGame || (VillageRules.LocalTeam != VillageRules.DefaultTeam && VillageRules.LocalTeam != ai), 15);
                int me = VillageRules.LocalTeam;
                _session.Actions.Send(new DiplomacyCommand("debug-ai-relation", ai, 50));
                _session.Actions.Send(new DiplomacyCommand("debug-ai-troops", ai, 6));
                await Wait(0.5);
                _session.Actions.Send(new DiplomacyCommand("alliance", ai));
                bool allied = await WaitFor(() => !InGame || teams.Stance(me, ai) == DiplomacyStance.Alliance, 15);
                GD.Print($"[mp] ai47rel: Clara's clan became an AI village and accepted the alliance of her new clan at relation {Named()?.Ai?.RelationTo(me)} ok={founded && taken && again && allied}");
                // Bruno declares war first (he waits for the AI)
                bool war = await WaitFor(() => !InGame || teams.Teams.Any(t => t.Ai == null && t.Members.Count > 0 && teams.Stance(t.Id, ai) == DiplomacyStance.War), 60);
                var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == me && b.Construction == null).OrderBy(b => b.Id).FirstOrDefault();
                bool helped = false;
                if (tc != null)
                {
                    var f = tc.GetFootprint(BuildingDatabase.Get(tc.Def));
                    _session.Actions.Send(new DebugSpawnEnemyCommand("bandit", f.CenterX + 6, f.Z1 + 12, 2));
                    await Wait(1);
                    _session.Actions.Send(new DiplomacyCommand("debug-ai-think", ai));
                    helped = await WaitFor(() => !InGame || (Dip()?.SquadKind == "help" && Dip().SquadTarget == me && Dip().Squad.Count > 0), 15);
                    GD.Print($"[mp] ai47rel: bandits at Clara's town centre: the allied village sends {Dip()?.Squad.Count} soldiers ok={war && helped}");
                    _session.Actions.Send(new DebugSpawnEnemyCommand(null, f.CenterX, f.CenterZ, -60));
                    await Wait(1);
                    _session.Actions.Send(new DiplomacyCommand("debug-ai-think", ai));
                    bool home = await WaitFor(() => !InGame || Dip()?.Squad.Count == 0, 15);
                    GD.Print($"[mp] ai47rel: the helpers go home when Clara is safe ok={home}");
                }
                else GD.Print("[mp] ai47rel: bandits at Clara's town centre: the allied village sends soldiers ok=False (no town centre)");
                await WaitFor(() => !InGame || Dip()?.SquadKind == "attack", 60); // Bruno looks
                await Wait(3);
            }
            else
            {
                await MpJump47(Dry47(homeX, homeZ - 140));
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Ulmenbund"));
                bool founded = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                int mine = VillageRules.LocalTeam;
                bool taken = await WaitFor(() => !InGame || Named()?.Ai != null, 90);
                if (!InGame) return;
                int ai = Named()?.Id ?? 0;
                await WaitFor(() => !InGame || teams.Teams.Any(t => t.Ai == null && t.Id != mine && teams.Stance(t.Id, ai) == DiplomacyStance.Alliance), 40); // Clara first
                _session.Actions.Send(new DiplomacyCommand("war", ai));
                bool war = await WaitFor(() => !InGame || (teams.Stance(mine, ai) == DiplomacyStance.War && Named()?.Ai?.RelationTo(mine) <= -40), 10);
                GD.Print($"[mp] ai47rel: Bruno declares war, the relation falls to {Named()?.Ai?.RelationTo(mine)} ok={founded && taken && war}");
                bool helpDone = await WaitFor(() => !InGame || (Dip()?.Helps >= 1 && Dip().Squad.Count == 0), 90);
                _session.Actions.Send(new DiplomacyCommand("debug-ai-attack", ai, 5));
                bool warned = await WaitFor(() => !InGame || (Dip()?.AttackTarget == mine && Dip().AttackAt > 0), 10);
                int size = Dip()?.AttackSize ?? 0;
                var av = Named()?.Ai;
                GD.Print($"[mp] ai47rel: the village announces an attack on Bruno with {size} soldiers (help done {helpDone}, {av?.Troops} soldiers, alarm {av?.Alarm}) ok={helpDone && warned && size >= 1}");
                bool march = await WaitFor(() => !InGame || (Dip()?.SquadKind == "attack" && Dip().SquadTarget == mine && Dip().Squad.Count == size), 20);
                bool walking = march && Dip().Squad.Select(id => _session.Units.Get(id)).Any(u => u != null && u.Team == ai);
                GD.Print($"[mp] ai47rel: after the warning the soldiers march on Bruno's town centre ({Dip()?.Squad.Count}) ok={march && walking}");
            }
        }
        finally
        {
            await MpTeleportBack46(homeX, homeZ);
            _ai47RelDone = true;
        }
    }

    /// <summary>The nearest point to (x, z) with dry land 24 m around it (rings of 30 m, eight directions); the spawn may be at sea.</summary>
    (double X, double Z) Dry47(double x, double z)
    {
        var gen = _world.Generator;
        if (gen == null) return (x, z);
        for (int r = 0; r <= 300; r += 30)
        for (int k = 0; k < (r == 0 ? 1 : 8); k++)
        {
            double a = k * Math.PI / 4, tx = x + Math.Cos(a) * r, tz = z + Math.Sin(a) * r;
            if (!gen.InBounds(tx - 40, tz - 40) || !gen.InBounds(tx + 40, tz + 40)) continue;
            bool dry = true;
            for (int dz = -24; dz <= 24 && dry; dz += 4)
            for (int dx = -24; dx <= 24 && dry; dx += 4)
                dry = gen.Height(tx + dx, tz + dz) > GameAuthority.WaterLevel + BuildRules.LandMargin;
            if (dry) return (tx, tz);
        }
        return (x, z);
    }

    async Task MpJump47((double X, double Z) to)
    {
        var p = _world.Player;
        _session.Actions.Send(new DebugInterestCommand("teleport", to.X, to.Z));
        await WaitFor(() => !InGame || Math.Abs(p.WorldX - to.X) + Math.Abs(p.WorldZ - to.Z) < 4, 10);
        await Wait(1.5); // terrain and nodes of the new place
    }
}
