using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.44 (agent D): tour steps of the warning column ("warn44") and the number key rule ("digits44").
public partial class Main
{
    /// <summary>
    /// Single-player tour step "warn44" (works alone after workers,village): an own building hit and destroyed, a raid
    /// announced and a worker waiting at a full store each show a notice at the top centre (0.54) and a line in the history (repeated blows
    /// merge) – 0.49: the raid only its banner, and the full store's line leaves once it is solved; the history opens (all
    /// read) and stays at 30 lines; a click on a notice or a line pans the camera to its place.
    /// Prints "[auto] warn44: … ok=…".
    /// </summary>
    async Task TourWarn44(string dir)
    {
        var column = Warnings;
        var notices = _hud == null ? null : HudNotices.Ensure(_hud);
        var p = _world?.Player;
        var home = _session?.Buildings.All.Where(b => b.Team == VillageRules.LocalTeam).OrderBy(b => Dist(b.X, b.Z, p?.WorldX ?? 0, p?.WorldZ ?? 0)).FirstOrDefault();
        // 0.49: an own worker on a long walk: an idle one gets his own reason ("Keine Arbeit") anew every step, over the one set here.
        long walker = home == null || p == null || _authority == null ? 0 : _authority.SpawnWorker(VillageRules.LocalTeam, p.WorldX + 1.5, p.WorldZ + 1.5);
        var worker = _session?.Units.Get(walker);
        if (column == null || p == null || home == null || worker == null)
        {
            GD.Print($"[auto] warn44: setup column {column != null}, building {home != null}, worker {worker != null} ok=False");
            return;
        }
        var stock = await CalmWorkers44();
        _authority.Handle(NetConst.HostNetId, new UnitOrderCommand(new System.Collections.Generic.List<long> { walker }, UnitOrder.Move, p.WorldX + 60, p.WorldZ));
        column.Reset();
        try
        {
            string name = BuildingDatabase.Get(home.Def)?.Name ?? "Gebäude";
            // 1) A blow on an own building: one line; more blows right after merge into it.
            OnWarningEvent(new BuildingHitEvent(home.Id, 0, 1f, false, home.X, home.Z));
            OnWarningEvent(new BuildingHitEvent(home.Id, 0, 1f, false, home.X, home.Z));
            await Frames(3);
            bool hit = column.Visible && column.Log.Entries.Count == 1 && notices.Texts.FirstOrDefault()?.Contains(WarningRules.TextAttacked(name)) == true
                       && column.HeaderText.Contains("1 neu");
            GD.Print($"[auto] warn44: building hit shows '{notices.Texts.FirstOrDefault()}' chip '{column.HeaderText}', repeated blow merged {column.Log.Entries.Count == 1} ok={hit}");

            // 2) Destroyed building and a worker at a full store come on top, newest first; the raid has its banner, no line.
            _authority.Sink.Broadcast(new RaidWarningEvent(60, home.X + 80, home.Z, "Osten", "kleine Bande"));
            await Frames(3);
            bool banner = RaidHud.Find(_hud)?.Showing == true && column.Log.Entries.All(e => e.Kind != WarningRules.KindRaid);
            OnWarningEvent(new BuildingHitEvent(home.Id, 0, 1f, true, home.X, home.Z));
            bool waited = await WaitFor(() =>
            {
                worker.WaitReason = WaitReasons.StoreFull; // the authority clears a reason nobody renews: set it each frame
                return column.Log.Entries.FirstOrDefault()?.Kind == WarningRules.KindStoreFull;
            }, 4);
            await Frames(3);
            var kinds = column.Log.Entries.Select(e => e.Kind).ToList();
            bool order = waited && kinds.SequenceEqual(new[] { WarningRules.KindStoreFull, WarningRules.KindDestroyed, WarningRules.KindAttack });
            bool collapsed = column.RowTexts.Count == 0 && column.ChipRect.Size.X > 0 && column.HeaderText.Contains("3 neu")
                             && notices.Texts.Count <= HudNotices.MaxRows && notices.Texts.Any(t => t.Contains(WarningRules.TextStoreFull));
            await Shot(dir, "warn44_column");
            GD.Print($"[auto] warn44: order [{string.Join(", ", kinds)}], only the chip '{column.HeaderText}' and {notices.Texts.Count} notices {collapsed}, worker state seen {waited}, raid only as banner {banner} ok={order && collapsed && banner}");

            // The store is emptied: its line goes by itself. The raid is over: read in the history.
            worker.WaitReason = null;
            _authority.Sink.Broadcast(new RaidWarningEvent(0, home.X + 80, home.Z, "Osten", "kleine Bande"));
            long s0 = TestTick;
            bool solved = await WaitFor(() => { StoreRoom44(stock); return column.Log.Entries.All(e => e.Kind != WarningRules.KindStoreFull); }, WarningRules.SolvedAfter + 4);
            var raid = column.Log.Entries.FirstOrDefault(e => e.Kind == WarningRules.KindRaid);
            bool noted = raid is { Read: true } && RaidHud.Find(_hud)?.Showing == false && column.Log.Unread == 2;
            GD.Print($"[auto] warn44: full store solved, line gone {solved} after {TestTick - s0} ticks; raid over, in the history as read {noted} ok={solved && noted}");

            // 3) History: opening shows all and marks them read; at most 30 lines.
            column.Toggle();
            await Frames(3);
            bool allRead = column.Log.Unread == 0;
            bool all = column.Expanded && column.RowTexts.Count == 3 && allRead && !column.HeaderText.Contains("neu");
            for (int i = 0; i < 40; i++) column.Log.Add("test", $"Testwarnung {i}", TestClock);
            await Frames(3);
            bool capped = column.Log.Entries.Count == WarningLog.MaxEntries && column.RowTexts.Count == WarningLog.MaxEntries
                          && column.RowTexts[0].Contains("Testwarnung 39") && column.PanelRect.End.Y <= GetViewport().GetVisibleRect().End.Y + 0.5f;
            await Shot(dir, "warn44_history");
            GD.Print($"[auto] warn44: history open {column.Expanded} all read {allRead}, capped at {column.Log.Entries.Count}, on screen {column.PanelRect.End.Y <= GetViewport().GetVisibleRect().End.Y + 0.5f} ok={all && capped}");
            // 0.52.1: whatever the number and length of the lines, the list keeps its size (the scroll bar made it jump each frame).
            int restless = 0;
            for (int lines = 4; lines <= 16; lines++)
            {
                column.Log.Clear();
                for (int i = 0; i < lines; i++) column.Log.Add("test", $"Warnung {i}: {string.Concat(Enumerable.Repeat("Lager ist voll ", 1 + (i + lines) % 4))}", TestClock);
                await Frames(6);
                var calm = column.PanelRect;
                bool still = true;
                for (int f = 0; f < 6; f++)
                {
                    await Frames(1);
                    still &= column.PanelRect.Size.IsEqualApprox(calm.Size);
                }
                if (!still) restless++;
            }
            GD.Print($"[auto] warn44: list keeps its size with 4 to 16 long lines, restless {restless} ok={restless == 0}");
            column.Toggle();

            // 4) A click on the notice pans the camera there; 0.54: the notices leave by themselves.
            column.Reset();
            double tx = p.WorldX + 45, tz = p.WorldZ - 30;
            OnWarningEvent(new NoticeEvent("Test", true, WarningRules.KindAttack, tx, tz));
            await Frames(3);
            var rect = notices.RowRect(0);
            _world.Rig.ReturnToHero();
            if (rect.Size.X > 0) Click(rect.GetCenter());
            await Frames(3);
            bool jumped = Dist(LastWarningJump.X, LastWarningJump.Z, tx, tz) < 0.5 && _world.Rig.LookingAway;
            await WaitFor(() => Dist(_world.FocusWorldX, _world.FocusWorldZ, tx, tz) < 6, 3);
            bool there = Dist(_world.FocusWorldX, _world.FocusWorldZ, tx, tz) < 6;
            bool read = column.Log.Entries.FirstOrDefault()?.Read == true;
            await Shot(dir, "warn44_jump");
            GD.Print(Inv($"[auto] warn44: click on the notice jumps {jumped}, camera at {_world.FocusWorldX:0},{_world.FocusWorldZ:0} (target {tx:0},{tz:0}) {there}, read {read} ok={jumped && there && read}"));
            MoveMouse(new Vector2(500, 400)); // under the pointer they stay
            for (int i = 0; i < 5; i++) column.Log.Add("test", $"Testwarnung {i}", TestClock);
            column.Log.Add(WarningRules.KindAttack, "Testangriff", TestClock);
            await Frames(3);
            column.Log.Add(WarningRules.KindAttack, "Testangriff", TestClock);
            await Frames(3);
            var told = notices.Texts;
            bool most = told.Count == HudNotices.MaxRows && told.Count(t => t.Contains("Testangriff")) == 1 && told.Any(t => t.Contains("×2"));
            await Shot(dir, "warn44_notices");
            bool gone = await WaitFor(() => notices.Texts.Count == 0, (float)HudNotices.ShownSeconds + 3);
            GD.Print($"[auto] warn44: notices [{string.Join(" | ", told)}], gone by themselves {gone} ok={most && gone}");
        }
        finally
        {
            worker.WaitReason = null;
            if (_authority.Units.Get(walker) != null) _authority.RemoveUnit(walker);
            foreach (var (item, count) in stock) _authority.Village.Add(VillageRules.LocalTeam, item, count);
            _world.Rig.ReturnToHero();
            column.Reset();
        }
    }

    /// <summary>
    /// 0.49: no own worker waits at a full store or hungers, so the only lines in the column are the ones a step makes: takes
    /// goods out of full stores (returned: to put back), gives food, and waits until the scan of the wait reasons found none.
    /// </summary>
    async Task<System.Collections.Generic.List<(string Item, int Count)>> CalmWorkers44()
    {
        int team = VillageRules.LocalTeam;
        var taken = new System.Collections.Generic.List<(string, int)>();
        if (_authority.VillageCount(team, VillageRules.Food) < 100) _authority.Village.Add(team, VillageRules.Food, 100);
        // A worker resting at a full store looks at it again only when his rest is over (JobRules: up to RestMaxSeconds).
        if (!await WaitFor(() => { StoreRoom44(taken); return _warnReasons.Count == 0; }, JobRules.RestMaxSeconds + 5))
            GD.Print($"[auto] warn44: workers still wait: {string.Join(", ", _warnReasons.Select(r => _session.Units.Get(r.Key) is { } u ? $"#{u.Id} '{u.WaitReason}' {u.Order} {u.Activity} resting {u.Resting}, carries {u.CarryCount} {u.Carry} (room {(u.Carry == null ? 0 : _authority.StorageFree(team, u.Carry))})" : $"#{r.Key} gone"))}");
        return taken;
    }

    /// <summary>Takes goods out of every store kind with less than 100 free (the workers go on filling it while a step runs).</summary>
    void StoreRoom44(System.Collections.Generic.List<(string, int)> taken)
    {
        int team = VillageRules.LocalTeam;
        foreach (var (item, count) in _authority.Village.Of(team).ToList())
        {
            int free = _authority.StorageFree(team, item);
            if (free >= 100 || (item == VillageRules.Food && count < 300)) continue;
            int took = _authority.Village.Take(team, item, 200 - free);
            if (took > 0) taken.Add((item, took));
        }
    }

    /// <summary>
    /// Single-player tour step "digits44" (works alone after workers,village): outside with the build menu closed 1–9 are
    /// troop groups, with it open they pick its tabs, in a cave (first person) the hotbar slots; the small line says so
    /// each time. Prints "[auto] digits44: … ok=…".
    /// </summary>
    async Task TourDigits44(string dir)
    {
        var p = _world?.Player;
        var hint = DigitKeyHint.Find(_hud);
        var menu = _hud?.Build;
        if (p == null || hint == null || menu == null)
        {
            GD.Print("[auto] digits44: setup ok=False");
            return;
        }
        if (menu.IsOpen) menu.Close();
        await Frames(3);
        // 1) Outside, no menu: troop groups; 0.49: no line without selected soldiers (step "start49" shows it with them).
        _world.Units?.Select(null);
        await Frames(3);
        bool troops = DigitKeyHint.Mode == DigitKeyMode.TroopGroups && hint.Text.Length == 0;
        await Shot(dir, "digits44_troops");
        GD.Print($"[auto] digits44: outside '{hint.Text}' mode {DigitKeyHint.Mode} ok={troops}");

        // 2) Build menu open: its tabs.
        PressKey(Key.B);
        await WaitFor(() => menu.IsOpen, 2);
        await Frames(3);
        var tabs = menu.DigitCategories;
        bool modeBuild = DigitKeyHint.Mode == DigitKeyMode.BuildCategories && hint.Text.Contains("Baumenü");
        int keys0 = hint.CategoryKeys;
        PressKey(Key.Key2);
        await Frames(2);
        bool second = tabs.Count >= 2 && menu.Category == tabs[1];
        // 0.49: now the digits choose this tab's cards; 0 goes back to the tabs.
        bool cards = menu.PickingCards && hint.Text.Contains("0:");
        PressKey(Key.Key0);
        await Frames(2);
        cards &= !menu.PickingCards;
        PressKey(Key.Key1);
        await Frames(2);
        bool first = tabs.Count >= 1 && menu.Category == tabs[0];
        await Shot(dir, "digits44_build");
        GD.Print($"[auto] digits44: build menu '{hint.Text}' tabs [{string.Join(", ", tabs)}], key 2 -> second tab {second}, then cards and 0 = back {cards}, key 1 -> first {first}, keys {hint.CategoryKeys - keys0} ok={modeBuild && second && cards && first && hint.CategoryKeys - keys0 == 3}");
        PressKey(Key.B);
        await WaitFor(() => !menu.IsOpen, 2);

        // 3) In a cave (first person): the weapon and tool slots.
        var site = NearestMouth(out double homeX, out double homeZ);
        var bar = _hud.GetNodeOrNull<GearHotbar>("GearHotbar");
        if (site == null || _caveFirstPerson == null || bar == null)
        {
            GD.Print("[auto] digits44: cave setup ok=False");
            return;
        }
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Off;
        double sx = p.WorldX, sz = p.WorldZ;
        try
        {
            _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            await Wait(0.5);
            _session.Actions.Send(new CaveCommand(site.Id, CaveAction.Enter));
            bool inside = await WaitFor(() => _caveView.HeroCave == site.Id && _caveFirstPerson.Active && bar.Shown, 6);
            await Frames(3);
            bar.Select(0);
            PressKey(Key.Key3);
            await Frames(2);
            bool weapons = inside && DigitKeyHint.Mode == DigitKeyMode.Weapons && hint.Text.Contains("Waffe") && bar.Selected == 2;
            await Shot(dir, "digits44_cave");
            GD.Print($"[auto] digits44: cave {inside} '{hint.Text}', key 3 -> slot {bar.Selected + 1} ok={weapons}");
        }
        finally
        {
            _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
            await WaitFor(() => !HeroUnderground && !_caveFirstPerson.Active, 5);
            _world.TeleportPlayer(sx, sz);
            _authority.EnemyMode = mode0;
            await Frames(3);
        }
    }
}
