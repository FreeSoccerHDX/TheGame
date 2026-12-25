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

// 0.40 fisher with boats (agent F): tour step and multiplayer group "fisher40".
public partial class Main
{
    /// <summary>
    /// Tour step "fisher40": build preview at the coast (yield text, jetty) and inland (refused), hut placed with the menu,
    /// jetty and moored boat, a worker walks over the jetty, rows out, fishes, comes back and unloads; building window (also
    /// 1280x720 at 125 %), two boats after upgrades, "Rausholen" at sea, demolition with a boat out. Cleans up.
    /// </summary>
    async Task TourFishing40(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Village == null || _world.Fishers == null)
        {
            GD.Print("[auto] fisher40: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var rig = _world.Rig;
        var menu = _hud.Build;
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var workers = new List<long>();
        long hutId = 0;
        Building Hut() => _session.Buildings.Get(hutId);
        Unit First() => workers.Count > 0 ? _session.Units.Get(workers[0]) : null;
        Boat BoatOf(long unit) => _session.Boats.All.FirstOrDefault(b => b.Worker == unit);
        void Look(double x, double z, float yaw, float pitch, float dist)
        {
            rig.SetFreeMode(true);
            rig.SetView(new Vector3((float)(x - _world.OriginX), 0, (float)(z - _world.OriginZ)), yaw, pitch, dist);
        }
        try
        {
            menu.Close();
            rig.SetFreeMode(false);
            _authority.ClearEnemies();
            var def = BuildingDatabase.Get(FoodRules.Fisher);
            if (ShoreCell(def, ShoreNeeds.Fisher, p.WorldX, p.WorldZ) is not { } shore)
            {
                GD.Print("[auto] fisher40: no shore ok=False");
                return;
            }
            _authority.VillageDeposit(team, "item.wood", 120);
            _authority.VillageDeposit(team, "item.planks", 20);
            var f = Footprint.Of(def, shore.X, shore.Z, shore.Rotation);

            // 1) Inland the preview refuses, at the coast it says what the water yields and shows the jetty.
            var (fx, fz) = LevelRules.Front(shore.Rotation);
            _world.TeleportPlayer(f.CenterX - fx * 3.5 - fz * 2, f.CenterZ - fz * 3.5 + fx * 2);
            rig.RotateTo(Mathf.Atan2(-fx, -fz) + 0.5f);
            rig.ZoomTo(34f, 20f);
            rig.SnapToTarget();
            await Wait(1.2);
            string inland = menu.CheckPlacement(def, (int)homeX, (int)homeZ, 0, true, 0);
            menu.Open();
            menu.Select(def.Id);
            menu.SetRotation(shore.Rotation);
            menu.PointerOverride = CellScreen(def, shore.X, shore.Z, shore.Rotation);
            await Wait(0.5);
            string hint = menu.CursorHintText;
            bool jettyGhost = _world.Fishers.PreviewShown;
            await Shot(dir, "fisher40_vorschau");
            GD.Print($"[auto] fisher40: preview inland '{inland}', coast '{hint}', jetty {jettyGhost} ok={inland != null && hint.StartsWith("Fischgrund: ") && hint.EndsWith("m tief") && jettyGhost}");

            // 2) Place it and finish the site: jetty and boat.
            menu.PlaceAt(shore.X, shore.Z);
            await Frames(3);
            menu.PointerOverride = null;
            menu.Close();
            var hut = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == shore.X && b.Z == shore.Z);
            if (hut == null)
            {
                GD.Print("[auto] fisher40: hut not placed ok=False");
                return;
            }
            hutId = hut.Id;
            if (hut.Construction != null) _authority.AddBuildWork(hut.Id, 1000);
            bool moored = await WaitFor(() => _session.Boats.OfHome(hutId).Any(b => b.Kind == BoatRules.Fishing) && _world.Fishers.Count > 0, 5);
            var site = _world.Fishers.SiteOf(hut);
            var authoritySite = _authority.FishingSiteOf(hut);
            bool same = site != null && authoritySite != null && Math.Abs(site.HeadX - authoritySite.HeadX) < 0.01 && Math.Abs(site.HeadZ - authoritySite.HeadZ) < 0.01 && site.Spots.Count == authoritySite.Spots.Count;
            float yaw = Mathf.Atan2((float)-site.DirX, (float)-site.DirZ);
            Look(site.FootX + site.DirX * 2, site.FootZ + site.DirZ * 2, yaw + 1.1f, 24f, 15f);
            await Wait(0.8);
            await Shot(dir, "fisher40_steg");
            GD.Print($"[auto] fisher40: jetty {site.Length:0.0} m with boat {moored}, same place as on the authority {same}, {site.Spots.Count} spots ok={moored && same && site.Length <= FishingRules.LongestJetty}");

            // 3) A worker takes the place, walks over the jetty, rows out and fishes.
            // All jobs off: in the long tour idle workers of earlier steps would take the place first; ours get an order.
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            void Employ(double side)
            {
                long id = _authority.SpawnWorker(team, f.CenterX - fx * 3 + side, f.CenterZ - fz * 3);
                workers.Add(id);
                _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, f.CenterX, f.CenterZ, Target: hutId));
            }
            Employ(0);
            float lift = 0;
            bool boarding = await WaitFor(() => BoatOf(workers[0])?.Task == FishingTask.Boarding && OnDeck(), 60);
            bool OnDeck()
            {
                if (First() is not { } u || _world.Units.RenderCenter(u.Id) is not { } c) return false;
                double along = (u.X - site.FootX) * site.DirX + (u.Z - site.FootZ) * site.DirZ;
                if (along < site.Length * 0.5) return false;
                lift = c.Y;
                return true;
            }
            await Shot(dir, "fisher40_aufsteg");
            GD.Print($"[auto] fisher40: walks over the jetty {boarding}, figure {lift:0.00} m above the water ok={boarding && lift > 0.6f}");
            bool out_ = await WaitFor(() => BoatOf(workers[0]) is { Task: FishingTask.Out, Speed: > 2 } b && Math.Abs(b.X - site.LaunchX) + Math.Abs(b.Z - site.LaunchZ) > 6, 40);
            if (BoatOf(workers[0]) is { } ob) Look(ob.X, ob.Z, yaw + 2.4f, 18f, 13f);
            await Wait(0.4);
            await Shot(dir, "fisher40_raus");
            bool hidden = First()?.Activity == UnitActivity.Inside && _world.Units.RenderCenter(workers[0]) == null && BoatOf(workers[0])?.Rowers == 1;
            bool fishing = await WaitFor(() => BoatOf(workers[0])?.Task == FishingTask.Fishing, 60);
            var fb = BoatOf(workers[0]);
            if (fb != null) Look(fb.X, fb.Z, fb.Heading + 2.2f, 16f, 8f);
            await Wait(4);
            bool rod = fb != null && _world.Boats.RodOut(fb.Id);
            await Shot(dir, "fisher40_angeln");
            await Wait(FishingRules.FishSeconds - 5);
            await Shot(dir, "fisher40_fang");
            GD.Print($"[auto] fisher40: out {out_}, worker hidden and drawn in the boat {hidden}, fishing {fishing} with the rod {rod} ok={out_ && hidden && fishing && rod}");

            // 4) The window meanwhile; small screen with larger text too.
            _hud.Storage.Open(hutId);
            await Wait(0.6);
            string status = _hud.Storage.Workplace?.StatusText ?? "", staff = _hud.Storage.Workplace?.WorkersText ?? "";
            await Shot(dir, "fisher40_fenster");
            window.Size = new Vector2I(1280, 720);
            GameSettings.Current.UiScale = 3; // 125 %
            UiScale.Refresh();
            await Wait(0.6);
            await Shot(dir, "fisher40_fenster_720");
            var rect = _hud.Storage.Workplace?.GetGlobalRect() ?? default;
            var screen = GetViewport().GetVisibleRect();
            bool fits = rect.Size.Y > 20 && rect.Position.Y >= 0 && rect.End.X <= screen.Size.X + 1;
            GameSettings.Current.UiScale = scale0;
            UiScale.Refresh();
            window.Size = size0;
            _hud.Storage.Close();
            GD.Print($"[auto] fisher40: window '{status.Replace("\n", " | ")}' '{staff}' fits {fits} ok={status.Contains("Boote draußen: 1 von 1") && status.Contains("Fischgrund: ") && staff.Contains("auf dem Wasser") && fits}");

            // 5) Back with the catch, unloaded at the hut.
            bool back = await WaitFor(() => BoatOf(workers[0])?.Task == FishingTask.Back, 40);
            bool loaded = BoatOf(workers[0])?.Load != null;
            Look(site.HeadX, site.HeadZ, yaw + 0.8f, 26f, 15f);
            bool landing = await WaitFor(() => BoatOf(workers[0])?.Task == FishingTask.Landing, 60);
            await Wait(0.8);
            await Shot(dir, "fisher40_zurueck");
            bool stored = await WaitFor(() => GameAuthority.StoredCount(Hut(), FoodRules.Fish) > 0, 40);
            GD.Print($"[auto] fisher40: rows home {back} with fish {loaded}, lands {landing}, {GameAuthority.StoredCount(Hut(), FoodRules.Fish)} fish in the hut ok={back && loaded && landing && stored}");

            // 6) Level 3: more workers, more boats.
            Hut().Tier = 2;
            UpgradeRules.GrowStorage(Hut(), def);
            int slots = UpgradeRules.WorkerSlots(Hut(), def);
            for (int i = 1; i < slots; i++) Employ(i);
            bool all = await WaitFor(() => _authority.BoatsOut(hutId) == slots && _session.Boats.OfHome(hutId).All(b => b.Task is FishingTask.Out or FishingTask.Fishing), 120);
            Look(site.HeadX + site.DirX * 18, site.HeadZ + site.DirZ * 18, yaw, 38f, 58f);
            await Wait(0.8);
            await Shot(dir, "fisher40_stufe3");
            GD.Print($"[auto] fisher40: level 3: {_authority.BoatsOut(hutId)} of {slots} boats out ok={all}");

            // 7) "Rausholen" at sea: he rows home and is free then.
            long taken = workers.FirstOrDefault(id => BoatOf(id)?.Task is FishingTask.Out or FishingTask.Fishing);
            _session.Actions.Send(new KickOutCommand(hutId, taken));
            await Wait(0.5);
            bool still = _session.Units.Get(taken)?.Activity == UnitActivity.Inside && BoatOf(taken)?.Task == FishingTask.Back;
            bool free = await WaitFor(() => _session.Units.Get(taken) is { } k && !_authority.AtSea(k) && k.Activity != UnitActivity.Inside && _world.Generator.Height(k.X, k.Z) > 0, 80);
            GD.Print($"[auto] fisher40: fetched out at sea: rows home first {still}, ashore {free} ok={taken != 0 && still && free}");

            // 8) Demolished with boats out: everybody ashore, boats and jetty gone.
            await WaitFor(() => _authority.BoatsOut(hutId) >= 1 && _session.Boats.OfHome(hutId).Any(b => b.Task == FishingTask.Fishing), 120);
            _authority.Buildings.Remove(hutId);
            bool ashore = await WaitFor(() => workers.All(id => _session.Units.Get(id) is { } w && !_authority.AtSea(w) && w.Activity != UnitActivity.Inside && _world.Generator.Height(w.X, w.Z) > 0), 120);
            bool gone = await WaitFor(() => !_session.Boats.OfHome(hutId).Any() && _world.Fishers.SiteOf(Hut()) == null, 5);
            await Wait(0.6);
            GD.Print($"[auto] fisher40: demolished with boats out: workers ashore {ashore}, boats gone {gone} ok={ashore && gone}");
        }
        finally
        {
            GameSettings.Current.UiScale = scale0;
            UiScale.Refresh();
            if (window.Size != size0) window.Size = size0;
            menu.PointerOverride = null;
            menu.Close();
            _hud.Storage.Close();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            if (hutId != 0 && Hut() != null) _authority.Buildings.Remove(hutId);
            foreach (var b in _session.Boats.OfHome(hutId).ToList()) _authority.RemoveBoat(b.Id);
            foreach (long id in workers) _authority.Units.Remove(id);
            rig.SetFreeMode(false);
            _world.TeleportPlayer(homeX, homeZ);
            await Wait(0.3);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly HashSet<long> _mpFisherSeen = new();

    /// <summary>Every client logs a fisher's boat once when it sees it with its line out (0.40).</summary>
    void MpWatchFisher40()
    {
        void OnBoat(Boat b)
        {
            if (b?.Kind != BoatRules.Fishing || b.Task != FishingTask.Fishing || !_mpFisherSeen.Add(b.Id)) return;
            GD.Print($"[mp] fisher~ boat #{b.Id} home {b.Home} worker {b.Worker} rowers {b.Rowers}");
        }
        foreach (var b in _session.Boats.All) OnBoat(b);
        _session.Boats.Added += OnBoat;
        _session.Boats.Changed += OnBoat;
    }

    /// <summary>
    /// Multiplayer step "fisher40" (role "a"): inland the server refuses the hut; at the coast (teleport) she gets a hut with
    /// a jetty, her worker rows out, fishes and brings the fish; she fetches him out at sea and he comes home. Others of the
    /// team see the boat (MpWatchFisher40). Prints "[mp] fisher40: … ok=…".
    /// </summary>
    async Task MpFishing40()
    {
        var a = _session.Actions;
        var p = _world.Player;
        double hx = p.WorldX, hz = p.WorldZ;
        try
        {
            var def = BuildingDatabase.Get(FoodRules.Fisher);
            string refused = null;
            void OnEvent(GameEvent e)
            {
                if (e is NoticeEvent { Warning: true } n) refused ??= n.Text;
            }
            a.EventReceived += OnEvent;
            a.Send(new DebugGrantCommand("item.wood", 60));
            var inland = Spot38(BuildingDatabase.Get(ForestryRules.WoodcutterHut), // free ground, only the water is missing
                (int)Math.Floor(hx) + 4, (int)Math.Floor(hz) + 4);
            if (inland is { } ic)
            {
                // 0.45 fix (r45b, shard M5): among the buildings of earlier steps the free ground can be beyond her reach.
                a.Send(new DebugInterestCommand("teleport", ic.X + 1, ic.Z - 3));
                await Wait(3);
                if (!InGame) return;
                refused = null;
                a.Send(new PlaceBuildingCommand(def.Id, ic.X, ic.Z, 0));
            }
            bool no = await WaitFor(() => !InGame || refused != null, 5);
            a.EventReceived -= OnEvent;
            if (!InGame) return;
            GD.Print($"[mp] fisher40: refused inland '{refused}' ok={no && refused?.Contains("Wasser") == true}");
            if (ShoreCell(def, ShoreNeeds.Fisher, hx, hz) is not { } shore)
            {
                GD.Print("[mp] fisher40: trip no shore ok=False");
                return;
            }
            var f = Footprint.Of(def, shore.X, shore.Z, shore.Rotation);
            var (fx, fz) = LevelRules.Front(shore.Rotation);
            foreach (var job in new[] { "transport", "build", "wood", "stone" }) a.Send(new JobPriorityCommand(job, 0));
            a.Send(new JobPriorityCommand("food", JobRules.MaxPriority));
            a.Send(new DebugInterestCommand("teleport", f.CenterX - fx * 4, f.CenterZ - fz * 4));
            await Wait(3);
            if (!InGame) return;
            a.Send(new PlaceBuildingCommand(def.Id, shore.X, shore.Z, shore.Rotation));
            Building B() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == shore.X && b.Z == shore.Z);
            refused = null;
            a.EventReceived += OnEvent;
            await WaitFor(() => !InGame || B() != null, 8);
            var taken = new List<(int X, int Z)>();
            for (int i = 0; i < 3 && InGame && B() == null; i++) // 0.46: someone stood in the way or the teleport came late: ask again
            {
                GD.Print($"[mp] fisher40: hut not placed yet '{refused}'");
                await Wait(3);
                if (!InGame) return;
                if (B() != null) break;
                if (SiteRules.IsObstacle(refused)) // 0.52: a rock lies there, the next free piece of shore
                {
                    taken.Add((shore.X, shore.Z));
                    if (ShoreCell(def, ShoreNeeds.Fisher, hx, hz, refusedAt: taken) is { } next) shore = next;
                    f = Footprint.Of(def, shore.X, shore.Z, shore.Rotation);
                    (fx, fz) = LevelRules.Front(shore.Rotation);
                    a.Send(new DebugInterestCommand("teleport", f.CenterX - fx * 4, f.CenterZ - fz * 4));
                    await Wait(3);
                }
                refused = null;
                a.Send(new PlaceBuildingCommand(def.Id, shore.X, shore.Z, shore.Rotation));
                await WaitFor(() => !InGame || B() != null, 8);
            }
            a.EventReceived -= OnEvent;
            if (!InGame) return;
            if (B() is not { } hut)
            {
                GD.Print($"[mp] fisher40: trip hut missing '{refused}' ok=False");
                return;
            }
            // Her workers finish the site, then one of them works there.
            a.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
            a.Send(new DebugSpawnWorkersCommand(2, f.CenterX - fx * 4, f.CenterZ - fz * 4));
            bool built = await WaitFor(() => !InGame || B() is { Construction: null }, 90);
            if (!InGame) return;
            long id = hut.Id;
            Boat Fishing() => _session.Boats.OfHome(id).FirstOrDefault(b => b.Task == FishingTask.Fishing);
            bool jetty = await WaitFor(() => !InGame || _session.Boats.OfHome(id).Any() && _world.Fishers.Count > 0, 10);
            bool fishing = await WaitFor(() => !InGame || Fishing() is { Rowers: 1 } && _session.Units.Get(Fishing().Worker)?.Activity == UnitActivity.Inside, 120);
            await Wait(1);
            bool rod = Fishing() is { } fb && _world.Boats.RodOut(fb.Id);
            bool stored = await WaitFor(() => !InGame || GameAuthority.StoredCount(B(), FoodRules.Fish) > 0, 120);
            if (!InGame) return;
            GD.Print($"[mp] fisher40: trip hut #{id} built {built}, boat at the jetty {jetty}, fishing {fishing} with the rod {rod}, {GameAuthority.StoredCount(B(), FoodRules.Fish)} fish stored ok={built && jetty && fishing && rod && stored}");
            // 0.44: "Rausholen" first, the food work off only after it. Before, "food 0" came first: it set the fisher (a
            // worker of the job board) idle at once, so the server refused the kick in every run ("nicht (mehr) in diesem
            // Gebäude") and the step only saw the way home of a worker whose job ended. A kick that still comes too late
            // (he just stepped ashore between two trips) is sent again on his next trip.
            long man = 0;
            string kick = null;
            void OnKick(GameEvent e)
            {
                if (e is NoticeEvent n && (n.Text == FishingRules.TextRowsBack || n.Text == OccupantRules.TextOut || n.Text == OccupantRules.TextNotInside)) kick ??= n.Text;
            }
            int tries = 0;
            a.EventReceived += OnKick;
            try
            {
                while (tries < 3 && kick != FishingRules.TextRowsBack)
                {
                    tries++;
                    kick = null;
                    await WaitFor(() => !InGame || Fishing() is { Rowers: 1 } fb && _session.Units.Get(fb.Worker)?.Activity == UnitActivity.Inside, 120);
                    if (!InGame) return;
                    man = Fishing()?.Worker ?? 0;
                    if (man == 0) break;
                    a.Send(new KickOutCommand(id, man));
                    await WaitFor(() => !InGame || kick != null, 5);
                    if (!InGame) return;
                }
            }
            finally
            {
                a.EventReceived -= OnKick;
            }
            a.Send(new JobPriorityCommand("food", 0));
            bool kicked = kick == FishingRules.TextRowsBack;
            bool back = await WaitFor(() => !InGame || _session.Boats.All.Any(b => b.Worker == man && b.Task == FishingTask.Back), 8);
            // On land: above the water by the server's ground (GameAuthority.GroundAt).
            bool Ashore(Unit u) => u.Activity != UnitActivity.Inside && !_session.Boats.All.Any(b => b.Worker == man) && _world.Generator.Height(u.X, u.Z) > GameAuthority.WaterLevel;
            bool ashore = await WaitFor(() => !InGame || _session.Units.Get(man) is { } u && Ashore(u), 90);
            if (!InGame) return;
            string state = _session.Units.Get(man) is { } k
                ? Invariant($"{k.Activity} at ({k.X:0.0}, {k.Z:0.0}) ground {_world.Generator.Height(k.X, k.Z):0.00}, boat {_session.Boats.All.FirstOrDefault(b => b.Worker == man)?.Task.ToString() ?? "none"}")
                : "unknown";
            GD.Print($"[mp] fisher40: fetched out at sea worker {man}: kicked {kicked} ('{kick}', try {tries}), rows back {back}, ashore {ashore} ({state}) ok={man != 0 && kicked && back && ashore}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] fisher40: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            if (InGame)
            {
                a.Send(new JobPriorityCommand("build", 0));
                a.Send(new DebugInterestCommand("teleport", hx, hz));
                await Wait(2);
            }
        }
    }
}
