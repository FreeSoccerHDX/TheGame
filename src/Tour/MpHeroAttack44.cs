using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static System.FormattableString;

namespace Gnomeworks;

// 0.44 multiplayer group "heroattack44" (host "h4a", guest "h4b"): soldiers ordered against a foreign hero
// (TroopCommand "attack_hero", GameAuthority.HeroAttack44.cs) - refused without a war, struck at war.
public partial class Main
{
    bool _heroAttack44Done;

    /// <summary>
    /// MP group "heroattack44": the guest founds "Heldenjagd". The host's two Krieger 20 m from the guest's hero are
    /// ordered against him: refused while the clans are not at war; after the host declares war they walk there and the
    /// hero takes damage (the guest sees his health drop). Prints "[mp] heroattack44: … ok=…".
    /// </summary>
    async Task MpHeroAttack44(string role, IPlayerDirectory dir)
    {
        bool host = role == "h4a";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (host) await MpHeroAttack44Host(dir, other, notices);
            else await MpHeroAttack44Guest();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] heroattack44: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _heroAttack44Done = true;
        }
    }

    async Task MpHeroAttack44Host(IPlayerDirectory dir, int guest, List<string> notices)
    {
        var a = _authority;
        int team = VillageRules.DefaultTeam;
        bool clan = await WaitFor(() => !InGame || a.TeamOf(guest) != team, 60);
        int t2 = a.TeamOf(guest);
        a.PvpEnabled = true;
        double gx = 0, gz = 0;
        bool seen = await WaitFor(() => !InGame || _world.Remotes?.TryGetPosition(guest, out gx, out gz) == true, 20);
        var soldiers = new[] { a.SpawnSoldier(team, MilitaryRules.Warrior, gx + 20, gz), a.SpawnSoldier(team, MilitaryRules.Warrior, gx + 20, gz + 1.5) }
            .Where(u => u != null).ToList();
        var ids = soldiers.Select(u => u.Id).ToList();

        // 1. No war yet: the order is refused with the reason.
        int n0 = notices.Count;
        _session.Actions.Send(new TroopCommand(ids, HeroAttackRules.Op, Value: guest));
        bool refused = await WaitFor(() => !InGame || notices.Skip(n0).Contains(HeroAttackRules.TextNoWar), 10);
        refused &= soldiers.All(u => a.HeroOrderOf(u.Id) == 0);
        GD.Print(Invariant($"[mp] heroattack44: host: guest clan {clan} (team {t2}), {soldiers.Count} Krieger, no war: refused {refused} ok={clan && seen && soldiers.Count == 2 && refused}"));
        if (!InGame) return;

        // 2. At war: the order is taken, the Krieger walk there and strike the hero.
        _session.Actions.Send(new DiplomacyCommand("war", t2));
        bool war = await WaitFor(() => !InGame || a.StanceOf(team, t2) == DiplomacyStance.War, 10);
        var vitals = a.VitalsOf(guest);
        float full = vitals?.Health ?? 0f;
        int orders = a.HeroAttackOrders;
        _session.Actions.Send(new TroopCommand(ids, HeroAttackRules.Op, Value: guest));
        bool taken = await WaitFor(() => !InGame || a.HeroAttackOrders > orders && soldiers.All(u => a.HeroOrderOf(u.Id) == guest), 10);
        bool hit = vitals != null && await WaitFor(() => !InGame || vitals.Health < full, 45);
        _session.Actions.Send(new TroopCommand(ids, "stop"));
        GD.Print(Invariant($"[mp] heroattack44: host: war {war}, order taken {taken}, hero hit {hit} ({vitals?.Health ?? 0:0.0} of {full:0.0}) ok={war && taken && hit}"));
        await WaitFor(() => !InGame || dir.Players.Count < 2, 60); // the guest checks his health, then leaves
    }

    async Task MpHeroAttack44Guest()
    {
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Heldenjagd"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 20);
        float full = _session.Vitals.Health;
        bool hurt = await WaitFor(() => !InGame || _session.Vitals.Health < full, 120);
        GD.Print(Invariant($"[mp] heroattack44: guest: own clan {own}, health {_session.Vitals.Health:0.0} of {full:0.0} ok={own && hurt}"));
    }
}
