using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of 0.16 attributes and runes (roadmap stages 35-36): single-player tour step "runes"
// and the multiplayer step MpRunes (group "runes", tools/mp_test.ps1).
public partial class Main
{
    const string RuneStrength = "item.rune_strength", RuneHaste = "item.rune_haste", RuneLife = "item.rune_life";

    /// <summary>Index of the first inventory slot holding <paramref name="item"/>, or -1.</summary>
    static int SlotOf(Inventory inv, string item) => inv == null ? -1 : Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item, -1);

    /// <summary>
    /// Tour step "runes": the debug grant gives runes; a right click in the inventory sets one into the first slot;
    /// K opens the character window, its "Einsetzen" button sets a second Rune der Stärke (diminishing: +15 % and
    /// +7,5 %), the explanation names both and the window shows the same totals as the authority; a Rune der Eile
    /// makes the hero walk faster (the server's movement factor follows); a hit on a wolf does the rune damage;
    /// "Herausnehmen" puts a rune back; a bandit slain with a forced drop chance leaves a rune that the hero picks up.
    /// Prints "[auto] runes: … ok=…".
    /// </summary>
    async Task TourRunes(string dir)
    {
        var p = _world?.Player;
        var inv = _session?.Inventory;
        const int me = NetConst.HostNetId;
        var w = CharacterWindow.Find(_hud);
        if (p == null || inv == null || _authority == null || w == null || RuneDatabase.Get(RuneStrength) == null)
        {
            GD.Print("[auto] runes: setup ok=False (no player, authority, window or rune data)");
            return;
        }
        var runes = _session.Runes;
        double dropScale = _authority.RuneDropScale;
        // 0.49: room for the runes and for everything the slain bandit drops: one free slot filled up with his other loot, then
        // the rune stayed on the ground and no slot could be emptied any more (the next step ran with the runes, too).
        var bag = MakeBagRoom49(inv, 8);
        try
        {
            // 0) Empty slots, three runes from the debug grant.
            for (int i = 0; i < RuneRules.SlotCount; i++) _session.Actions.Send(new UnsocketRuneCommand(i));
            foreach (var r in RuneDatabase.All) inv.Remove(r.Item, inv.Count(r.Item));
            _session.Actions.Send(new DebugRuneCommand(RuneStrength));
            _session.Actions.Send(new DebugRuneCommand(RuneStrength));
            _session.Actions.Send(new DebugRuneCommand(RuneHaste));
            await Frames(2);
            bool granted = inv.Count(RuneStrength) == 2 && inv.Count(RuneHaste) == 1 && runes.Filled == 0;
            GD.Print($"[auto] runes: debug grant {inv.Count(RuneStrength)}x Stärke, {inv.Count(RuneHaste)}x Eile, slots empty {runes.Filled == 0} ok={granted}");

            // 1) Right click in the inventory: the first free slot.
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(inv);
            await Frames(3);
            bool rightClick = _hud.Inventory.ConsumeSlot(SlotOf(inv, RuneStrength));
            await Frames(2);
            bool first = rightClick && runes[0] == RuneStrength && inv.Count(RuneStrength) == 1;
            await Shot(dir, "runes_inventory");
            CloseWindows49();
            GD.Print($"[auto] runes: right click in the inventory sets {runes[0] ?? "-"} into slot 1 ok={first}");

            // 2) K opens the character window; "Einsetzen" sets the second Rune der Stärke (diminishing).
            PressHeroKey(); // 0.36: K is unbound, the hero is the right half of the window on E
            await Frames(4);
            bool opened = w.IsOpen;
            var rect = w.ButtonRect("Socket_" + RuneStrength);
            if (rect.Size.X > 0) Click(rect.GetCenter());
            await Frames(4);
            float weapon = CombatRules.HeroWeapon(inv).Damage;
            double expected = weapon * (1 + (15 + 7.5) / 100.0);
            w.Select(HeroStats.Damage);
            await Frames(2);
            string row = w.RowText(HeroStats.Damage), explain = w.ExplainText;
            var local = LocalHeroTotals();
            var server = _authority.HeroTotals(me);
            bool same = local.Count > 0 && local.All(kv => Math.Abs(kv.Value - server.GetValueOrDefault(kv.Key, double.NaN)) < 1e-6);
            bool twoOk = opened && runes[1] == RuneStrength && Math.Abs(server[HeroStats.Damage] - expected) < 1e-3
                && explain.Contains("abnehmend 50") && explain.Contains("Rune der Stärke (Platz 1)") && row.Contains(AttributeFormat.Number(expected, 1));
            await Shot(dir, "runes_character");
            GD.Print(Inv($"[auto] runes: window open {opened}, second Stärke by button, damage {server[HeroStats.Damage]:0.###} (weapon {weapon:0.##}, expected {expected:0.###}), row '{row}', explanation '{explain.Replace('\n', '|')}', window = server {same} ok={twoOk && same}"));

            // 3) Rune der Eile in slot 3: the hero walks faster, the server allows it.
            _session.Actions.Send(new SocketRuneCommand(SlotOf(inv, RuneHaste), 2));
            await Frames(2);
            p.RefreshHeroStatsNow();
            double move = p.HeroMoveFactor, serverMove = _authority.HeroFactor(me, HeroStats.MoveSpeed);
            w.Select(HeroStats.MoveSpeed);
            await Frames(2);
            await Shot(dir, "runes_move");
            bool moveOk = runes[2] == RuneHaste && Math.Abs(move - 1.08) < 1e-4 && Math.Abs(serverMove - 1.08) < 1e-9 && w.ExplainText.Contains("Rune der Eile");
            GD.Print(Inv($"[auto] runes: Eile in slot 3, hero speed factor {move:0.###}, server {serverMove:0.###} ok={moveOk}"));
            w.Close();
            await Frames(2);

            // 4) A hit on a wolf does the rune damage; a bandit with a forced drop leaves a rune to pick up.
            var hits = new List<CombatHitEvent>();
            void OnEvent(GameEvent e)
            {
                if (e is CombatHitEvent h && h.ByNet == me) hits.Add(h);
            }
            _session.Actions.EventReceived += OnEvent;
            long wolf = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX + 0.9, p.WorldZ, p.WorldX + 0.9, p.WorldZ);
            var wu = _session.Units.Get(wolf);
            if (wu != null)
            {
                _authority.UpdatePosition(me, wu.X - 0.8, wu.Z, false);
                _session.Actions.Send(new HitEnemyCommand(wolf));
            }
            await Frames(2);
            _session.Actions.EventReceived -= OnEvent;
            float hitAmount = hits.FirstOrDefault()?.Amount ?? -1;
            float expectedHit = (float)_authority.HeroValue(me, HeroStats.Damage, weapon).Total;
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 30, CombatRules.Wolf);
            bool hitOk = Math.Abs(hitAmount - expectedHit) < 1e-3 && hitAmount > weapon;
            GD.Print(Inv($"[auto] runes: hit on wolf #{wolf} for {hitAmount:0.###} (weapon {weapon:0.##}, with runes {expectedHit:0.###}) ok={hitOk}"));

            _authority.RuneDropScale = 1000;
            long bandit = _authority.SpawnEnemy(CombatRules.Bandit, p.WorldX + 1.2, p.WorldZ + 0.6, p.WorldX + 30, p.WorldZ + 30);
            var bu = _session.Units.Get(bandit);
            double bx = bu?.X ?? 0, bz = bu?.Z ?? 0;
            bool killed = _authority.DebugKillEnemy(bandit, me);
            _authority.RuneDropScale = dropScale;
            var pile = _session.Piles.All.Where(pl => Dist(pl.X, pl.Z, bx, bz) < 1.5 && pl.Items.Any(s => RuneRules.IsRune(s.Item))).FirstOrDefault();
            string dropped = pile?.Items.First(s => RuneRules.IsRune(s.Item)).Item;
            int had = dropped == null ? 0 : inv.Count(dropped);
            if (pile != null) p.StartPickup(pile);
            bool picked = pile != null && await WaitFor(() => dropped != null && inv.Count(dropped) > had, 15);
            GD.Print($"[auto] runes: bandit #{bandit} killed {killed}, dropped {dropped ?? "-"}, picked up {picked} (free bag slots {Enumerable.Range(0, inv.SlotCount).Count(i => inv[i].IsEmpty)}, hero {(pile == null ? -1 : Dist(p.WorldX, p.WorldZ, pile.X, pile.Z)):0.0} m from the pile) ok={killed && dropped != null && picked}");

            // 5) "Herausnehmen" puts a rune back into the inventory.
            w.Open();
            await Frames(4);
            int haste0 = inv.Count(RuneHaste);
            var out2 = w.ButtonRect("Unsocket2");
            if (out2.Size.X > 0) Click(out2.GetCenter());
            await Frames(4);
            bool outOk = runes[2] == null && inv.Count(RuneHaste) == haste0 + 1;
            await Shot(dir, "runes_removed");
            GD.Print($"[auto] runes: 'Herausnehmen' slot 3 -> inventory {outOk}, slots {string.Join(",", runes.Slots.Select(s => s ?? "-"))} ok={outOk}");
        }
        finally
        {
            _authority.RuneDropScale = dropScale;
            w.Close();
            CloseWindows49();
            for (int i = 0; i < RuneRules.SlotCount; i++) _session.Actions.Send(new UnsocketRuneCommand(i)); // later steps run without runes
            foreach (var r in RuneDatabase.All) inv.Remove(r.Item, inv.Count(r.Item));
            GiveBack49(inv, bag);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step (roles "a" and "walk", group "runes"): debug grant of runes, a refused socket of a non-rune,
    /// two Runen der Stärke and a Rune des Lebens socketed through commands, the window's totals equal the totals the
    /// server sent, the Rune des Lebens is taken out again; two Runen der Stärke stay (saved by the server, damage only).
    /// Prints "[mp] runes: … ok=…".
    /// </summary>
    async Task MpRunes()
    {
        string result = "no rune data";
        bool ok = false;
        var inv = _session.Inventory;
        var runes = _session.Runes;
        try
        {
            if (RuneDatabase.Get(RuneStrength) == null) return;
            for (int i = 0; i < RuneRules.SlotCount; i++) _session.Actions.Send(new UnsocketRuneCommand(i));
            await WaitFor(() => !InGame || runes.Filled == 0, 5);
            // Room for the runes: a resource stack goes (debug), only if the inventory is that full.
            for (int i = 0; i < inv.SlotCount && inv.SpaceFor(RuneLife) < 2; i++)
                if (!inv[i].IsEmpty && ItemDatabase.Get(inv[i].Item)?.Category == ItemDef.CategoryResource)
                    _session.Actions.Send(new DebugHeroItemsCommand(inv[i].Item, -inv[i].Count));
            int s0 = inv.Count(RuneStrength), l0 = inv.Count(RuneLife);
            _session.Actions.Send(new DebugRuneCommand(RuneStrength));
            _session.Actions.Send(new DebugRuneCommand(RuneStrength));
            _session.Actions.Send(new DebugRuneCommand(RuneLife));
            bool granted = await WaitFor(() => !InGame || (inv.Count(RuneStrength) >= s0 + 2 && inv.Count(RuneLife) >= l0 + 1), 8);
            if (!InGame) return;
            // A non-rune (or an empty slot) is refused by the server.
            int other = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => !RuneRules.IsRune(inv[i].Item), 0);
            _session.Actions.Send(new SocketRuneCommand(other, 0));
            await Wait(1.0);
            bool refused = runes.Filled == 0;
            _session.Actions.Send(new SocketRuneCommand(SlotOf(inv, RuneStrength), 0));
            await WaitFor(() => !InGame || runes[0] == RuneStrength, 5);
            _session.Actions.Send(new SocketRuneCommand(SlotOf(inv, RuneStrength), 1));
            await WaitFor(() => !InGame || runes[1] == RuneStrength, 5);
            _session.Actions.Send(new SocketRuneCommand(SlotOf(inv, RuneLife), 2));
            bool three = await WaitFor(() => !InGame || runes.Filled == 3, 5);
            if (!InGame) return;
            await Wait(0.5);
            var server = (_session.Actions as ClientMirror)?.HeroTotals ?? new Dictionary<string, double>();
            var local = LocalHeroTotals();
            bool match = server.Count > 0 && local.All(kv => Math.Abs(kv.Value - server.GetValueOrDefault(kv.Key, double.NaN)) < 1e-3);
            double health = server.GetValueOrDefault(HeroStats.Health);
            var w = CharacterWindow.Find(_hud);
            w?.Open();
            await Frames(3);
            string row = w?.RowText(HeroStats.Health) ?? "";
            w?.Close();
            _session.Actions.Send(new UnsocketRuneCommand(2));
            bool removed = await WaitFor(() => !InGame || (runes[2] == null && inv.Count(RuneLife) >= l0 + 1), 5);
            if (!InGame) return;
            await Wait(0.5);
            double dmg = (_session.Actions as ClientMirror)?.HeroTotals?.GetValueOrDefault(HeroStats.Damage) ?? 0;
            double expectedDmg = CombatRules.HeroWeapon(inv).Damage * 1.225;
            ok = granted && refused && three && match && Math.Abs(health - 125) < 1e-6 && row.Contains("125") && removed
                && Math.Abs(dmg - HeroStats.Evaluate(HeroStats.Damage, _session.Tech.Of(VillageRules.DefaultTeam), runes.Slots, CombatRules.HeroWeapon(inv).Damage).Total) < 1e-3;
            result = Inv($"netid=#{_session.Actions.LocalNetId} granted {granted}, non-rune refused {refused}, three socketed {three}, server totals = window {match} (Leben {health:0}, row '{row}'), Leben out {removed}, damage {dmg:0.###} (2x Stärke on {CombatRules.HeroWeapon(inv).Damage:0.##}: about {expectedDmg:0.###} before research) slots={string.Join(",", runes.Slots.Select(s => s ?? "-"))}");
        }
        finally
        {
            if (InGame) GD.Print($"[mp] runes: {result} ok={ok}");
        }
    }
}
