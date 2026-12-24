using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of 0.16 hero progression (roadmap stages 38-39): single-player tour step "heroskills" and the
// multiplayer step MpHeroSkills (group "heroskills", tools/mp_test.ps1).
public partial class Main
{
    const string EquipCap = "item.hide_cap", EquipVest = "item.hide_vest";

    /// <summary>Back to a fresh hero (no experience, skills, cooldowns) with nothing worn (tests).</summary>
    async Task ResetHeroProgress()
    {
        _session.Actions.Send(new DebugHeroXpCommand(-1));
        for (int i = 0; i < EquipmentRules.SlotCount; i++) _session.Actions.Send(new UnequipCommand(i));
        await WaitFor(() => !InGame || (_session.Progress.Xp == 0 && _session.Progress.Skills.Count == 0 && _session.Progress.Equipment.All(e => e == null)), 5);
    }

    /// <summary>
    /// Tour step "heroskills": a slain wolf gives experience (HUD bar), debug experience lifts the hero to level 8 (notice,
    /// HUD), K and the tab "Skillbäume": five nodes learned by click (Baumeister up to Kampfschrei, Kämpfer up to
    /// Wirbelschlag), the server's numbers follow (Arbeitstempo, Schaden); tab "Ausrüstung": Fellkappe by button,
    /// Fellwams by right click in the inventory (Rüstung 18 in window and server); key 1 = Kampfschrei (workers near the
    /// hero work 40 % faster, cooldown in the HUD), key 2 = Wirbelschlag (both wolves next to the hero hit);
    /// "Zurücksetzen" costs 40 Nahrung and frees the points. Prints "[auto] heroskills: … ok=…".
    /// </summary>
    async Task TourHeroSkills(string dir)
    {
        var p = _world?.Player;
        var inv = _session?.Inventory;
        const int me = NetConst.HostNetId;
        var w = CharacterWindow.Find(_hud);
        var bar = HeroBar.Find(_hud);
        if (p == null || inv == null || _authority == null || w == null || bar == null || SkillDatabase.Trees.Count == 0)
        {
            GD.Print("[auto] heroskills: setup ok=False (no player, authority, window, HUD bar or skill data)");
            return;
        }
        var g = _session.Progress;
        int team = VillageRules.DefaultTeam;
        // 0.49: room for the clothing, and no runes from an earlier step (they add to the damage checked below).
        var bag = MakeBagRoom49(inv, 6);
        for (int i = 0; i < RuneRules.SlotCount; i++) _session.Actions.Send(new UnsocketRuneCommand(i));
        try
        {
            // 0) A fresh hero; a slain wolf gives 12 experience (shown in the HUD).
            await ResetHeroProgress();
            long wolf = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX + 3, p.WorldZ + 3, p.WorldX + 3, p.WorldZ + 3);
            bool killed = _authority.DebugKillEnemy(wolf, me);
            bool xp = await WaitFor(() => g.Xp == 12, 3);
            await Frames(3);
            string hud = bar.Describe();
            bool hudOk = hud.StartsWith("Stufe 1 · 12 / 100 EP");
            GD.Print($"[auto] heroskills: wolf #{wolf} slain {killed}, experience {g.Xp}, HUD '{hud}' ok={killed && xp && hudOk}");

            // 1) Debug experience: level 8, seven skill points (notice, HUD).
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(8) - g.Xp));
            bool level = await WaitFor(() => g.Level == 8 && g.Points == 7, 3);
            await Frames(3);
            hud = bar.Describe();
            await Shot(dir, "heroskills_hud");
            GD.Print($"[auto] heroskills: level {g.Level}, points {g.Points}, HUD '{hud}' ok={level && hud.StartsWith("Stufe 8") && hud.Contains("7 Skillpunkte")}");

            // 2) K, tab "Skillbäume", five nodes by click.
            PressHeroKey(); // 0.36: K is unbound, the hero is the right half of the window on E
            await Frames(4);
            var tabRect = w.ButtonRect("Tab" + CharacterWindow.TabSkills);
            if (tabRect.Size.X > 0) Click(tabRect.GetCenter());
            await Frames(4);
            bool onTab = w.IsOpen && w.Tab == CharacterWindow.TabSkills;
            string[] order = { "builder.hands", "builder.foreman", "builder.warcry", "fighter.strength", "fighter.whirl" };
            var clicked = new List<string>();
            foreach (var node in order)
            {
                await Frames(2);
                var r = w.ButtonRect("Learn_" + node);
                if (r.Size.X <= 0) break;
                Click(r.GetCenter());
                if (!await WaitFor(() => g.Has(node), 3)) break;
                clicked.Add(node);
            }
            await Frames(4);
            await Shot(dir, "heroskills_tree");
            double work = _authority.HeroWorkFactor(me);
            float dmg = _authority.HeroDamage(me, 10);
            bool learnedOk = onTab && clicked.Count == order.Length && g.Points == 0 && Math.Abs(work - 1.25) < 1e-9 && Math.Abs(dmg - 11) < 1e-4
                             && w.RowText("node:builder.warcry").Contains("[gelernt]") && w.RowText("node:gatherer.axe").Contains(" rot]") && w.RowText("node:gatherer.axe").Contains(SkillRules.TextNoPoints);
            GD.Print(Inv($"[auto] heroskills: tab {onTab}, learned by click {string.Join(",", clicked)}, points {g.Points}, Arbeitstempo x{work:0.##}, damage on 10 = {dmg:0.##}, row '{w.RowText("node:gatherer.axe")}' ok={learnedOk}"));

            // 3) Equipment: Fellkappe by the window's button, Fellwams by right click in the inventory.
            _session.Actions.Send(new DebugHeroItemsCommand(EquipCap, 1));
            _session.Actions.Send(new DebugHeroItemsCommand(EquipVest, 1));
            bool granted = await WaitFor(() => inv.Count(EquipCap) >= 1 && inv.Count(EquipVest) >= 1, 3);
            var eqRect = w.ButtonRect("Tab" + CharacterWindow.TabEquipment);
            if (eqRect.Size.X > 0) Click(eqRect.GetCenter());
            await Frames(4);
            var capRect = w.ButtonRect("Equip_" + EquipCap);
            if (capRect.Size.X > 0) Click(capRect.GetCenter());
            bool cap = await WaitFor(() => g.EquippedIn(0) == EquipCap, 3);
            w.Close();
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(inv);
            await Frames(3);
            bool rightClick = _hud.Inventory.ConsumeSlot(SlotOf(inv, EquipVest));
            bool vest = await WaitFor(() => g.EquippedIn(1) == EquipVest, 3);
            CloseWindows49();
            w.Open();
            w.ShowTab(CharacterWindow.TabEquipment);
            await Frames(4);
            await Shot(dir, "heroskills_equipment");
            double armor = _authority.HeroValue(me, HeroStats.Armor).Total;
            w.ShowTab(CharacterWindow.TabRunes);
            w.Select(HeroStats.Armor);
            await Frames(3);
            string armorRow = w.RowText(HeroStats.Armor), explain = w.ExplainText;
            bool equipOk = granted && cap && rightClick && vest && Math.Abs(armor - 18) < 1e-9 && armorRow.EndsWith(" 18") && explain.Contains("Fellkappe (Kopf)");
            await Shot(dir, "heroskills_explain");
            w.Close();
            GD.Print($"[auto] heroskills: Fellkappe by button {cap}, Fellwams by right click {vest}, armour server {armor:0}, row '{armorRow}', explanation names the cap {explain.Contains("Fellkappe (Kopf)")} ok={equipOk}");

            // 4) F3: Kampfschrei (aura 10 % + 30 % around the hero, cooldown in the HUD).
            await Frames(2);
            PressKey(Key.F3);
            bool cry = await WaitFor(() => _authority.WarCryActive(me) && bar.CooldownLeft(AbilityDef.WarCry) > 80, 3);
            await Wait(0.7);
            double aura = _authority.WorkAuraAt(team, p.WorldX + 3, p.WorldZ), far = _authority.WorkAuraAt(team, p.WorldX + 40, p.WorldZ);
            await Frames(3);
            hud = bar.Describe();
            await Shot(dir, "heroskills_warcry");
            bool cryOk = cry && Math.Abs(aura - 1.45) < 1e-9 && Math.Abs(far - 1) < 1e-9 && hud.Contains("Kampfschrei 9") && bar.ActiveLeft(AbilityDef.WarCry) > 25;
            GD.Print(Inv($"[auto] heroskills: F3 Kampfschrei active {_authority.WarCryActive(me)}, aura x{aura:0.##} at 3 m, x{far:0.##} at 40 m, HUD '{hud}' ok={cryOk}"));

            // 5) F4: Wirbelschlag hits both wolves next to the hero.
            long w1 = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX + 1.4, p.WorldZ, p.WorldX + 1.4, p.WorldZ);
            long w2 = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX - 1.2, p.WorldZ + 0.8, p.WorldX - 1.2, p.WorldZ + 0.8);
            var hits = new List<CombatHitEvent>();
            void OnEvent(GameEvent e)
            {
                if (e is CombatHitEvent h && h.ByNet == me) hits.Add(h);
            }
            _session.Actions.EventReceived += OnEvent;
            _authority.UpdatePosition(me, p.WorldX, p.WorldZ, false);
            PressKey(Key.F4);
            bool whirl = await WaitFor(() => hits.Select(h => h.Target).Distinct().Count() >= 2, 3);
            _session.Actions.EventReceived -= OnEvent;
            float expectedHit = (float)(_authority.HeroDamage(me, CombatRules.HeroWeapon(inv).Damage) * 1.5);
            bool whirlOk = whirl && hits.All(h => Math.Abs(h.Amount - expectedHit) < 1e-3) && _authority.AbilityCooldown(me, AbilityDef.Whirl) > 10;
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 30, CombatRules.Wolf);
            GD.Print(Inv($"[auto] heroskills: F4 Wirbelschlag hit {hits.Select(h => h.Target).Distinct().Count()} wolves for {(hits.Count > 0 ? hits[0].Amount : 0):0.##} (expected {expectedHit:0.##}), cooldown {_authority.AbilityCooldown(me, AbilityDef.Whirl):0.#} s ok={whirlOk}"));

            // 6) "Zurücksetzen" costs 40 Nahrung and frees all points.
            if (_authority.VillageCount(team, VillageRules.Food) < 40) _authority.Village.Add(team, VillageRules.Food, 60);
            int food = _authority.VillageCount(team, VillageRules.Food);
            w.Open();
            w.ShowTab(CharacterWindow.TabSkills);
            await Frames(4);
            var resetRect = w.ButtonRect("ResetSkills");
            if (resetRect.Size.X > 0) Click(resetRect.GetCenter());
            bool reset = await WaitFor(() => g.Skills.Count == 0 && g.Points == 7, 3);
            int paid = food - _authority.VillageCount(team, VillageRules.Food);
            await Frames(3);
            bool resetOk = reset && paid == 40 && !_authority.WarCryActive(me) && Math.Abs(_authority.HeroWorkFactor(me) - 1) < 1e-9;
            GD.Print($"[auto] heroskills: reset by button {reset}, paid {paid} Nahrung, points {g.Points} ok={resetOk}");
        }
        finally
        {
            w.Close();
            CloseWindows49();
            await ResetHeroProgress(); // later steps run with a fresh hero
            foreach (var item in new[] { EquipCap, EquipVest }) if (inv.Count(item) > 0) _session.Actions.Send(new DebugHeroItemsCommand(item, -inv.Count(item)));
            GiveBack49(inv, bag);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step (roles "a" and "walk", group "heroskills"): a refused node without points, debug experience to
    /// level 4, two nodes learned through commands (Sammler: Flinke Axt, Holzfällerkunst), a Fellkappe worn, the totals
    /// the server sent equal the client's own computation, then Wirbelschlag is refused (not learned). The progress stays
    /// (saved by the server). Prints "[mp] heroskills: … ok=…".
    /// </summary>
    async Task MpHeroSkills()
    {
        string result = "no skill data";
        bool ok = false;
        var inv = _session.Inventory;
        var g = _session.Progress;
        try
        {
            if (SkillDatabase.Trees.Count == 0) return;
            await ResetHeroProgress();
            if (!InGame) return;
            _session.Actions.Send(new LearnSkillCommand("gatherer.axe"));
            await Wait(1.0);
            bool refused = g.Skills.Count == 0;
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(4)));
            bool level = await WaitFor(() => !InGame || (g.Level == 4 && g.Points == 3), 5);
            _session.Actions.Send(new LearnSkillCommand("gatherer.axe"));
            await WaitFor(() => !InGame || g.Has("gatherer.axe"), 5);
            _session.Actions.Send(new LearnSkillCommand("gatherer.lumber"));
            bool learned = await WaitFor(() => !InGame || (g.Has("gatherer.lumber") && g.Points == 0), 5);
            if (!InGame) return;
            for (int i = 0; i < inv.SlotCount && inv.SpaceFor(EquipCap) < 1; i++)
                if (!inv[i].IsEmpty && ItemDatabase.Get(inv[i].Item)?.Category == ItemDef.CategoryResource)
                    _session.Actions.Send(new DebugHeroItemsCommand(inv[i].Item, -inv[i].Count));
            _session.Actions.Send(new DebugHeroItemsCommand(EquipCap, 1));
            await WaitFor(() => !InGame || inv.Count(EquipCap) >= 1, 5);
            _session.Actions.Send(new EquipCommand(SlotOf(inv, EquipCap)));
            bool worn = await WaitFor(() => !InGame || g.EquippedIn(0) == EquipCap, 5);
            if (!InGame) return;
            _session.Actions.Send(new UseAbilityCommand(AbilityDef.Whirl));
            await Wait(1.0);
            bool whirlRefused = g.Cooldowns.Count == 0;
            var server = (_session.Actions as ClientMirror)?.HeroTotals ?? new Dictionary<string, double>();
            var local = LocalHeroTotals();
            bool match = server.Count > 0 && local.All(kv => Math.Abs(kv.Value - server.GetValueOrDefault(kv.Key, double.NaN)) < 1e-3);
            double gather = server.GetValueOrDefault(HeroStats.GatherSpeed), armor = server.GetValueOrDefault(HeroStats.Armor);
            ok = refused && level && learned && worn && whirlRefused && match && Math.Abs(gather - 140) < 1e-6 && Math.Abs(armor - 6) < 1e-6;
            result = Inv($"netid=#{_session.Actions.LocalNetId} no points refused {refused}, level {g.Level} {level}, learned {learned}, cap worn {worn}, whirl refused {whirlRefused}, server totals = client {match} (Abbautempo {gather:0}, Rüstung {armor:0}) {ProgressText(g)}");
        }
        finally
        {
            if (InGame) GD.Print($"[mp] heroskills: {result} ok={ok}");
        }
    }
}
