using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of research and ages (0.12, roadmap stage 37): single-player tour step and
// multiplayer test step (tools/mp_test.ps1).
public partial class Main
{
    const string TechSchool = "building.school", TechBaskets = "tech.baskets", TechStoneTools = "tech.stone_tools", AgeVillage = "age.village";

    /// <summary>
    /// Single-player tour step (--shots), runs after the village step: the world starts in "Siedlung" (resource
    /// bar), the school is greyed in the build menu ("ab Dorf", 0.44) and the authority refuses it ("Benötigt: Zeitalter Dorf");
    /// T does nothing any more (0.13), the "Forschung" button of the town centre window opens the research window, "Erforschen" (real clicks) queues Tragekörbe (cost from the stockpile,
    /// screenshot "research"), a second tech is queued and cancelled (refund), Tragekörbe finishes (+5 carry),
    /// "Aufsteigen" advances to Dorf (announcement, bar, screenshot "age_up") and the school becomes
    /// available and is placed. Prints "[auto] research: …".
    /// </summary>
    async Task TourTech(string dir)
    {
        var p = _world?.Player;
        var tech = _session?.Tech;
        var store = _session?.Village;
        var schoolDef = BuildingDatabase.Get(TechSchool);
        if (p == null || tech == null || store == null || schoolDef == null || TechDatabase.Get(TechBaskets) == null || _authority == null)
        {
            GD.Print("[auto] research: setup ok=False (no player, research data or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        var menu = _hud.Build;
        try
        {
            // 1) First age, locked school in the build menu, the authority refuses it.
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
            if (tc != null)
            {
                var f = tc.GetFootprint();
                _world.TeleportPlayer(f.CenterX + 3, f.Z0 + f.D + 4);
            }
            await Wait(0.5);
            bool first = TechRules.CurrentAge(tech.Of(team))?.Id == "age.settlement" && _hud.Resources.AgeText == "Siedlung";
            menu.Open();
            menu.ShowCategory(VillageRules.Category);
            await Frames(3);
            string cardLock = menu.CardLock(TechSchool);
            string localCheck = menu.CheckPlacement(schoolDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ), 0);
            await Shot(dir, "research_locked");
            menu.Close();
            notices.Clear();
            _session.Actions.Send(new PlaceBuildingCommand(TechSchool, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ), 0));
            await Frames(2);
            bool refused = notices.Contains("Benötigt: Zeitalter Dorf") && !_session.Buildings.All.Any(b => b.Def == TechSchool);
            GD.Print($"[auto] research: age '{_hud.Resources.AgeText}', school card '{cardLock}', local check '{localCheck}', authority refused {refused} ok={first && cardLock == BuildMenuGroups.NextAgeText("Dorf") && localCheck == "Benötigt: Zeitalter Dorf" && refused}");

            // 2) Stockpile for Tragekörbe, Steinwerkzeuge and Dorf; T does nothing any more (0.13), the
            //    "Forschung" button of the town centre window opens the research window (real click).
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 100);
            _authority.VillageDeposit(team, "item.planks", 60); // 0.13: school and mill need planks
            _authority.VillageDeposit(team, "item.apple", 40); // 480 Nahrung
            PressKey(Key.T);
            await Frames(4);
            var w = ResearchWindow.Find(_hud);
            bool noKey = w != null && !w.IsOpen && !InputMap.HasAction("toggle_research");
            bool viaButton = false;
            if (tc != null)
            {
                var tf = tc.GetFootprint();
                _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
                await Frames(2);
                UseBuildingNow(tc);
                await Frames(3);
                var vw = VillageWindow.Find(_hud);
                if (vw != null && vw.IsOpen)
                {
                    Click(vw.ResearchRect.GetCenter());
                    await Frames(4);
                    viaButton = !vw.IsOpen && w != null && w.IsOpen;
                }
            }
            bool opened = noKey && viaButton;
            int food0 = store.Count(team, VillageRules.Food), wood0 = store.Count(team, "item.wood");
            if (w != null)
            {
                w.ShowEntry(TechBaskets);
                await Frames(2);
                Click(w.ButtonRect(TechBaskets).GetCenter());
            }
            await Frames(4);
            var basketCost = TechDatabase.Get(TechBaskets).Cost;
            bool queued = tech.Of(team).Queue.Any(j => j.Id == TechBaskets)
                && store.Count(team, VillageRules.Food) == food0 - basketCost.Where(c => c.Item == VillageRules.Food).Sum(c => c.Amount)
                && store.Count(team, "item.wood") == wood0 - basketCost.Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            // A second tech waits in the queue and is cancelled: its cost comes back.
            int food1 = store.Count(team, VillageRules.Food);
            if (w != null) Click(w.ButtonRect(TechStoneTools).GetCenter());
            await Frames(4);
            bool second = tech.Of(team).Queue.Any(j => j.Id == TechStoneTools) && store.Count(team, VillageRules.Food) < food1;
            await Wait(2.0);
            await Shot(dir, "research");
            if (w != null)
            {
                // Like a player, move onto "Abbrechen" first: the card tooltip that opened during the wait (mouse still
                // on the old "Erforschen" spot) lies over the button and would take a click pushed without motion (0.35).
                MoveMouse(w.ButtonRect(TechStoneTools).GetCenter());
                await Frames(2);
                Click(w.ButtonRect(TechStoneTools).GetCenter()); // now "Abbrechen"
            }
            await Frames(4);
            bool cancelled = !tech.Of(team).Queue.Any(j => j.Id == TechStoneTools) && store.Count(team, VillageRules.Food) == food1;
            // The mouse wheel over the window scrolls the window only, over the world it zooms (user report 0.12).
            {
                var vp = GetViewport();
                var rig = _world.Rig;
                void Wheel(Vector2 at, MouseButton b)
                {
                    vp.PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
                    vp.PushInput(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = at, GlobalPosition = at });
                    vp.PushInput(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = at, GlobalPosition = at });
                }
                var inside = w != null ? w.PanelRect.GetCenter() : Vector2.Zero;
                float d0 = rig.TargetDistance;
                for (int i = 0; i < 3; i++) { Wheel(inside, MouseButton.WheelDown); await Frames(1); }
                bool keptOver = Mathf.IsEqualApprox(rig.TargetDistance, d0);
                var size = vp.GetVisibleRect().Size;
                var outside = new Vector2(size.X * 0.03f, size.Y * 0.5f);
                Wheel(outside, MouseButton.WheelUp);
                await Frames(2);
                bool zoomedOutside = rig.TargetDistance < d0 - 0.01f;
                rig.ZoomTo(d0, rig.Pitch);
                GD.Print($"[auto] research: wheel over the window keeps zoom {keptOver} ({d0:0.0} -> {rig.TargetDistance:0.0}), beside it zooms {zoomedOutside} ok={keptOver && zoomedOutside}");
            }
            GD.Print($"[auto] research: T ignored {noKey}, window open by the town centre button {viaButton}, Tragekörbe queued {queued}, second queued {second}, cancelled with refund {cancelled} ok={opened && queued && second && cancelled}");

            // 3) Tragekörbe finishes: +5 carry for the workers.
            bool done = await WaitFor(() => tech.Of(team).Has(TechBaskets), TechDatabase.Get(TechBaskets).Seconds + 8);
            await Frames(3);
            double carry = _authority.Modifier(team, TechRules.KeyCarry);
            GD.Print($"[auto] research: {TechBaskets} done {done}, worker.carry {carry}, carry capacity {_authority.WorkerCarryCapacity(team)} ok={done && carry == 5}");

            // 4) Advance to Dorf with a real click on "Aufsteigen".
            if (w != null && !w.IsOpen) w.Open();
            await Frames(3);
            string ageButton = "";
            if (w != null)
            {
                w.ShowEntry(AgeVillage); // 0.31: the age card is on its own tab "II · Dorf"
                await Frames(2);
                ageButton = w.ButtonText(AgeVillage);
                Click(w.ButtonRect(AgeVillage).GetCenter());
            }
            await Frames(4);
            bool advancing = tech.Of(team).Queue.Any(j => j.Id == AgeVillage);
            bool reached = await WaitFor(() => tech.Of(team).Age == AgeVillage, TechDatabase.GetAge(AgeVillage).Seconds + 10);
            await Wait(0.6);
            var banner = _hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement");
            // 0.49: the research window is open: the announcement waits for it instead of covering it.
            bool waits = w?.IsOpen == true && banner is { Waiting: true };
            if (w?.IsOpen == true) PressKey(Key.Escape);
            await Frames(4);
            bool closed = w == null || !w.IsOpen;
            bool announced = waits && banner.Visible && banner.Text.Contains("Dorf");
            await Shot(dir, "age_up");
            GD.Print($"[auto] research: button '{ageButton}', advancing {advancing}, reached Dorf {reached}, waited for the window {waits}, announcement '{banner?.Text}', bar '{_hud.Resources.AgeText}' ok={ageButton == "Aufsteigen" && advancing && reached && announced && _hud.Resources.AgeText == "Dorf"}");

            // 5) The school is available now and can be placed.
            menu.Open();
            menu.ShowCategory(VillageRules.Category);
            await Frames(3);
            string unlocked = menu.CardLock(TechSchool);
            menu.Select(TechSchool);
            await Frames(2);
            var spot = FreeCell(schoolDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) - 2)
                       ?? FreeCell(schoolDef, (int)Math.Floor(p.WorldX) - 5, (int)Math.Floor(p.WorldZ));
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            await Frames(3);
            menu.Close();
            var school = _session.Buildings.All.FirstOrDefault(b => b.Def == TechSchool);
            GD.Print($"[auto] research: escape closes {closed}, school card lock '{unlocked ?? "-"}', placed #{school?.Id} '{problem}' ok={closed && unlocked == null && school != null}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            ResearchWindow.Find(_hud)?.Close();
            menu.Close();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    string _mpTechText;

    /// <summary>Logs the research state at join and whenever age, researched techs or queue change (tools/mp_test.ps1).</summary>
    void MpWatchTech()
    {
        _mpTechText = TechText(_session.Tech);
        GD.Print($"[mp] tech= {_mpTechText}");
        _session.Tech.Changed += _ =>
        {
            string text = TechText(_session.Tech);
            if (text == _mpTechText) return; // progress only
            _mpTechText = text;
            GD.Print($"[mp] tech~ {text}");
        };
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"), after the village step: gets exactly the cost of
    /// Tragekörbe and the Dorf advance into the stockpile (debug command, so the stockpile ends as it was),
    /// walks to the town centre and opens the research window with its "Forschung" button (0.13: the only way in),
    /// researches Tragekörbe and advances to Dorf through the research window; the school must then be
    /// unlocked in the build menu. Prints "[mp] tech: … ok=…" and "[mp] tech-final …".
    /// </summary>
    async Task MpTech()
    {
        ulong start = SimMsec();
        var tech = _session.Tech;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        string result = "no research data";
        bool ok = false;
        try
        {
            if (TechDatabase.Get(TechBaskets) == null || TechDatabase.GetAge(AgeVillage) == null) return;
            var need = new Dictionary<string, int>();
            foreach (var c in TechDatabase.Get(TechBaskets).Cost.Concat(TechDatabase.GetAge(AgeVillage).Cost))
                need[c.Item] = need.GetValueOrDefault(c.Item) + c.Amount;
            var expect = need.ToDictionary(kv => kv.Key, kv => store.Count(team, kv.Key) + kv.Value);
            foreach (var (key, n) in need) _session.Actions.Send(new DebugGrantCommand(key, n));
            bool granted = await WaitFor(() => !InGame || expect.All(kv => store.Count(team, kv.Key) >= kv.Value), 8);
            if (!InGame) return;
            var w = ResearchWindow.Find(_hud);
            if (w == null)
            {
                result = "no research window";
                return;
            }
            var p = _world.Player;
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            if (tc == null)
            {
                result = "no town centre";
                return;
            }
            p.WalkToAndOpen(tc);
            await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
            if (!InGame) return;
            bool viaButton = VillageWindow.Find(_hud)?.PressResearch() == true;
            await Frames(3);
            if (!viaButton || !w.IsOpen)
            {
                result = "the town centre's research button did not open the research window";
                return;
            }
            bool pressed = w.Press(TechBaskets);
            bool researched = await WaitFor(() => !InGame || tech.Of(team).Has(TechBaskets), TechDatabase.Get(TechBaskets).Seconds + 20);
            if (!InGame) return;
            await Frames(3);
            bool pressedAge = w.Press(AgeVillage);
            bool reached = await WaitFor(() => !InGame || tech.Of(team).Age == AgeVillage, TechDatabase.GetAge(AgeVillage).Seconds + 25);
            if (!InGame) return;
            await Frames(3);
            w.Close();
            string schoolLock = LocalBuildingLock(BuildingDatabase.Get(TechSchool));
            bool restored = await WaitFor(() => !InGame || expect.All(kv => store.Count(team, kv.Key) == kv.Value - need[kv.Key]), 5);
            ok = granted && pressed && researched && pressedAge && reached && schoolLock == null; // restored: info only (workers may deliver meanwhile)
            result = Inv($"granted {granted}, opened by the town centre button, researched {TechBaskets} {researched}, reached {AgeVillage} {reached}, school {(schoolLock == null ? "open" : schoolLock)}, stockpile restored {restored}, in {(SimMsec() - start) / 1000.0:0.0} s");
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] tech: {result} ok={ok}");
                GD.Print($"[mp] tech-final {TechText(_session.Tech)}");
            }
        }
    }
}
