using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.45 the hero as leader (GameAuthority.HeroLeader45.cs, HeroBar.cs, HeroLeaderView.cs): tour step "leader45" and the
// multiplayer group "leader45" (host "l5a", guest "l5b").
public partial class Main
{
    bool _leader45Done;

    /// <summary>
    /// Tour step "leader45" (after workers, village): (1) three Krieger beside the hero: the ring and the order buttons show,
    /// the keys clash with nothing, the aura makes them stronger. (2) Sammeln! by key: Krieger 20 m away come and follow the
    /// hero. (3) Angriff! by key: they attack a bandit, "Angriff! … s" over the hero, the button counts. (4) Halten! by click.
    /// Prints "[auto] leader45: … ok=…".
    /// </summary>
    async Task TourLeader45(string dir)
    {
        var p = _world?.Player;
        var bar = HeroBar.Find(_hud);
        var view = HeroLeaderView.Find(_world);
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || bar == null || view == null || _authority == null || tc == null)
        {
            GD.Print("[auto] leader45: setup ok=False (no player, bar, view, authority or town centre)");
            return;
        }
        var mode0 = _authority.EnemyMode;
        double px = p.WorldX, pz = p.WorldZ;
        int me = _session.Actions.LocalNetId;
        _authority.EnemyMode = EnemyMode.Normal;
        try
        {
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            _world.Units.Select(Array.Empty<long>());
            var f = tc.GetFootprint();
            if (OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), f.CenterX + 24, f.CenterZ - 24, 16, 170, noUnits: true) is not { } g)
            {
                GD.Print("[auto] leader45: free ground ok=False");
                return;
            }
            _world.TeleportPlayer(g.X, g.Z);
            _world.Rig.ZoomTo(26f, 55f);
            _world.Rig.SnapToTarget();
            _session.Actions.Send(new DebugHeroXpCommand(-1)); // fresh cooldowns
            await Wait(1);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // 1) Ring, buttons, keys, aura.
            bool before = view.RingShown(me);
            var troops = new List<Unit>();
            for (int i = 0; i < 3; i++) troops.Add(_authority.SpawnSoldier(team, MilitaryRules.Warrior, g.X - 1.5 + i * 1.5, g.Z + 3));
            bool ring = await WaitFor(() => view.RingShown(me), 5);
            Rect2 Button(string order) => bar.ButtonRect(LeaderRules.ProgressKey(order));
            bool buttons = await WaitFor(() => LeaderRules.Data.Orders.All(o => Button(o.Id).Size.X > 0), 5);
            var screen = GetViewport().GetVisibleRect();
            buttons &= LeaderRules.Data.Orders.All(o => screen.Encloses(Button(o.Id)));
            var keys = LeaderRules.Data.Orders.Select(o => InputSetup.DefaultBindings(LeaderRules.ActionOf(o.Id))).ToList();
            bool free = keys.All(k => k.Count == 1 && InputSetup.Actions.Count(a => a.Defaults.Contains(k[0])) == 1);
            double aura = _authority.LeaderDamage(troops[0]);
            await Shot(dir, "leader45_aura");
            GD.Print(Invariant($"[auto] leader45: ring before {before}, with Krieger {ring}, buttons {buttons}, keys {string.Join("/", keys.SelectMany(k => k))} free {free}, aura damage x{aura:0.00} ok={!before && ring && buttons && free && aura > 1}"));

            // 2) Sammeln! by key: they come and follow.
            foreach (var u in troops) (u.X, u.Z, u.AnchorX, u.AnchorZ) = (u.X + 11, u.Z + 4, u.X + 11, u.Z + 4);
            double Far(Unit u) => Math.Sqrt((u.X - p.WorldX) * (u.X - p.WorldX) + (u.Z - p.WorldZ) * (u.Z - p.WorldZ));
            double far0 = troops.Min(Far);
            PressKey(BoundKey(LeaderOrder.Rally));
            bool told = await WaitFor(() => troops.All(u => _authority.LeaderOrderOf(u) == LeaderOrder.Rally), 5);
            bool came = await WaitFor(() => troops.All(u => Far(u) < 7), 12);
            _world.TeleportPlayer(g.X - 12, g.Z);
            await Wait(0.3);
            bool left = troops.All(u => Far(u) > 7);
            bool followed = await WaitFor(() => troops.All(u => Far(u) < 7), 12);
            GD.Print(Invariant($"[auto] leader45: Sammeln: told {told}, from {far0:0.0} m came {came}, hero moved on {left}, followed {followed} ok={told && far0 > 9 && came && left && followed}"));

            // 3) Angriff! by key: they attack, label and countdown.
            long foe = _authority.SpawnEnemy(CombatRules.Bandit, p.WorldX + 15, p.WorldZ, p.WorldX + 15, p.WorldZ);
            PressKey(BoundKey(LeaderOrder.Charge));
            bool attack = await WaitFor(() => troops.Any(u => u.Order == UnitOrder.Attack && u.Target == foe), 5);
            double strong = troops.Max(_authority.LeaderDamage);
            await Frames(3);
            string label = view.LabelOf(me);
            string key = LeaderRules.ProgressKey(LeaderOrder.Charge);
            bool counts = bar.ActiveLeft(key) > 0 && bar.CooldownLeft(key) > bar.ActiveLeft(key);
            await Shot(dir, "leader45_charge");
            bool slain = await WaitFor(() => _authority.Units.Get(foe) == null, 25);
            GD.Print(Invariant($"[auto] leader45: Angriff: attacks {attack}, damage x{strong:0.00}, label '{label}', button counts {counts}, bandit slain {slain} ok={attack && strong > aura && label.StartsWith("Angriff! ") && counts && slain}"));

            // 4) Halten! by click.
            Click(Button(LeaderOrder.Hold).GetCenter());
            bool hold = await WaitFor(() => troops.All(u => _authority.LeaderOrderOf(u) == LeaderOrder.Hold && u.Order == UnitOrder.Idle), 5);
            double taken = _authority.LeaderTaken(troops[0]);
            await Frames(3);
            string label2 = view.LabelOf(me);
            GD.Print(Invariant($"[auto] leader45: Halten by click {hold}, damage taken x{taken:0.00}, label '{label2}' ok={hold && taken < 1 && label2.StartsWith("Halten! ")}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] leader45: failed {e.Message} ok=False");
        }
        finally
        {
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            _authority.EnemyMode = mode0;
            _world.TeleportPlayer(px, pz);
            await Wait(0.5);
        }
    }

    /// <summary>The key an order is bound to now.</summary>
    static Key BoundKey(string order) =>
        InputMap.ActionGetEvents(LeaderRules.ActionOf(order)).OfType<InputEventKey>().Select(k => k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode).FirstOrDefault();

    /// <summary>
    /// MP group "leader45": in the same clan the guest hears and sees the host's order (ring and label over his hero). Then the
    /// guest founds "Andere": beside the host's hero the host's Krieger has the aura and obeys, the other clan's Krieger gets
    /// nothing and the guest hears nothing more; the guest's own order reaches his own Krieger.
    /// </summary>
    async Task MpLeader45(string role, IPlayerDirectory dir)
    {
        try
        {
            // 0.49: the host's first order was over before the guest had loaded his world (r46a, 20261223_002033).
            if (!await MpMeet49("leader45", dir)) return;
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (role == "l5a") await MpLeader45Host(dir, other);
            else await MpLeader45Guest(other);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] leader45: failed {e.Message} ok=False");
        }
        finally
        {
            _leader45Done = true;
        }
    }

    async Task MpLeader45Host(IPlayerDirectory dir, int guest)
    {
        var a = _authority;
        var p = _world.Player;
        int me = dir.LocalNetId, team = a.TeamOf(me);
        a.ClearEnemies();

        // 1. Same clan: the order goes out to both.
        bool same = a.TeamOf(guest) == team;
        var own = a.SpawnSoldier(team, MilitaryRules.Warrior, p.WorldX + 3, p.WorldZ + 2);
        await Wait(1);
        _session.Actions.Send(new HeroOrderCommand(LeaderOrder.Rally));
        bool told = await WaitFor(() => !InGame || a.LeaderOrderOf(own) == LeaderOrder.Rally, 10);
        GD.Print($"[mp] leader45: host: same clan {same}, Krieger obeys {told} ok={same && told}");

        // 2. Two clans: away from the guest's hero, one Krieger of each clan beside the host's.
        bool clan = await WaitFor(() => !InGame || a.TeamOf(guest) != team, 60);
        if (!InGame) return;
        int theirs = a.TeamOf(guest);
        var spot = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX + 90, p.WorldZ, 8, 150, noUnits: true);
        if (spot is { } s) _world.TeleportPlayer(s.X, s.Z);
        await Wait(1);
        own = a.SpawnSoldier(team, MilitaryRules.Warrior, p.WorldX + 3, p.WorldZ);
        var foreign = a.SpawnSoldier(theirs, MilitaryRules.Warrior, p.WorldX - 3, p.WorldZ);
        await Wait(1);
        double mine = a.LeaderDamage(own), his = a.LeaderDamage(foreign);
        _session.Actions.Send(new HeroOrderCommand(LeaderOrder.Hold));
        bool obeys = await WaitFor(() => !InGame || a.LeaderOrderOf(own) == LeaderOrder.Hold, 10);
        bool deaf = a.LeaderOrderOf(foreign) == null && a.LeaderTaken(foreign) == 1;
        GD.Print(Invariant($"[mp] leader45: host: guest clan {clan}, ground {spot != null}, aura own x{mine:0.00} foreign x{his:0.00}, own obeys {obeys}, foreign gets nothing {deaf} ok={clan && spot != null && mine > 1 && his == 1 && obeys && deaf}"));

        // 3. The guest's own order on his own Krieger.
        double gx = 0, gz = 0;
        bool seen = await WaitFor(() => !InGame || _world.Remotes?.TryGetPosition(guest, out gx, out gz) == true, 20);
        var guests = a.SpawnSoldier(theirs, MilitaryRules.Warrior, gx + 3, gz + 2);
        bool led = await WaitFor(() => !InGame || a.LeaderOrderOf(guests) == LeaderOrder.Charge, 40);
        GD.Print(Invariant($"[mp] leader45: host: guest seen {seen}, his Krieger under his order {led}, not the host's {a.LeaderOrderOf(own) != LeaderOrder.Charge} ok={seen && led && a.LeaderOrderOf(own) != LeaderOrder.Charge}"));
        await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
    }

    async Task MpLeader45Guest(int host)
    {
        var view = HeroLeaderView.Find(_world);
        string label = "";
        bool heard = view != null && await WaitFor(() => !InGame || (label = view.LabelOf(host)).Length > 0, 60);
        bool ring = view?.RingShown(host) == true;
        GD.Print($"[mp] leader45: guest: clan mate's order heard {heard}, over his hero '{label}', ring {ring} ok={heard && ring && label.StartsWith("Sammeln! ")}");

        _session.Actions.Send(new DiplomacyCommand("found", Name: "Andere"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 30);
        int n0 = view?.OrdersHeard ?? 0;
        // The own Krieger appears beside the hero (the host spawns it after his own checks): call the attack.
        bool soldier = await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Team == VillageRules.LocalTeam && MilitaryRules.IsSoldier(u)
            && Math.Abs(u.X - _world.Player.WorldX) < 10 && Math.Abs(u.Z - _world.Player.WorldZ) < 10), 60);
        int foreignHeard = (view?.OrdersHeard ?? 0) - n0;
        bool hostRing = view?.RingShown(host) == true;
        await Wait(1);
        _session.Actions.Send(new HeroOrderCommand(LeaderOrder.Charge));
        bool mine = await WaitFor(() => !InGame || view?.LabelOf(_session.Actions.LocalNetId).StartsWith("Angriff! ") == true, 15);
        bool bar = await WaitFor(() => !InGame || HeroBar.Find(_hud)?.CooldownLeft(LeaderRules.ProgressKey(LeaderOrder.Charge)) > 0, 10);
        GD.Print($"[mp] leader45: guest: own clan {own}, host's orders heard {foreignHeard}, host's ring {hostRing}, own Krieger {soldier}, own order {mine}, cooldown {bar} ok={own && foreignHeard == 0 && !hostRing && soldier && mine && bar}");
        await Wait(2);
    }
}
