using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Automated check of the 0.49 audio: volume curve, pieces with silence, fanfare, bundled loops, pause, boats, drones, steps, voices.
public partial class Main
{
    /// <summary>
    /// Single-player tour step "audio49" (nobody hears anything: levels are read from the buses): old settings keep their loudness and
    /// the start values make the music audible; a piece ends, silence follows, another piece starts, at night a night piece; a new age
    /// plays the fanfare and a research its own sound, the music steps back; seven ovens and boilers are two emitters, not seven, and
    /// fade over to a nearer building; in a pause nothing works on; a sailing boat, a drone and the hero's steps are heard; forty
    /// sounds at once stay within the voices and the limiter. Prints "[auto] audio49: … ok=…".
    /// </summary>
    async Task TourAudio49(string dir)
    {
        var a = AudioManager.Instance;
        var p = _world?.Player;
        if (a == null || p == null || _authority == null)
        {
            GD.Print("[auto] audio49: setup ok=False (no audio manager, player or authority)");
            return;
        }
        var s = GameSettings.Current;
        float[] volumes0 = { s.MasterVolume, s.MusicVolume, s.AmbienceVolume, s.SfxVolume, s.UiVolume };
        var rig = _world.Rig;
        var tech = _authority.Tech;
        const int team = VillageRules.DefaultTeam;
        string age0 = tech.Team(team).Age;
        var techs0 = tech.Team(team).Researched.ToList();
        var mode0 = _authority.EnemyMode;
        double px = p.WorldX, pz = p.WorldZ;
        int speed0 = GameSpeedNow;
        float zoom0 = rig.Distance;
        Boat boat = null;
        var heard = new List<string>();
        void OnSound(string id, bool at) => heard.Add(id);
        AudioManager.Started += OnSound;
        // The highest level of a bus over some frames (dB).
        async Task<float> Peak(string bus, double seconds)
        {
            int i = AudioServer.GetBusIndex(bus);
            float top = -200f;
            ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
            while (Time.GetTicksMsec() < end)
            {
                await Frames(1);
                top = Mathf.Max(top, Mathf.Max(AudioServer.GetBusPeakVolumeLeftDb(i, 0), AudioServer.GetBusPeakVolumeRightDb(i, 0)));
            }
            return top;
        }
        try
        {
            // 1) Settings of 0.48: untouched start values become the new ones, a chosen one stays as loud.
            string old = Path.Combine(Path.GetDirectoryName(GameSettings.FilePath) ?? ".", "audio49_old_settings.json");
            File.WriteAllText(old, "{ \"masterVolume\": 0.6, \"musicVolume\": 0.1, \"ambienceVolume\": 0.6, \"sfxVolume\": 0.5, \"uiVolume\": 1 }");
            var o = GameSettings.ReadFile(old, out _);
            File.Delete(old);
            (s.MasterVolume, s.MusicVolume, s.AmbienceVolume, s.SfxVolume, s.UiVolume) = (o.MasterVolume, o.MusicVolume, o.AmbienceVolume, o.SfxVolume, o.UiVolume);
            s.Apply();
            float musicDb = AudioServer.GetBusVolumeDb(AudioServer.GetBusIndex(AudioManager.BusMusic)), sfxDb = AudioServer.GetBusVolumeDb(AudioServer.GetBusIndex(AudioManager.BusSfx));
            GD.Print(Inv($"[auto] audio49: settings of 0.48: music {o.MusicVolume:0.00} = {musicDb:0.0} dB (was -20), effects 0.50 -> {o.SfxVolume:0.00} = {sfxDb:0.0} dB (was -6.0) ok={o.MusicVolume == GameSettings.DefaultMusicVolume && Mathf.Abs(musicDb + 12f) < 0.1f && Mathf.Abs(sfxDb + 6f) < 0.2f}"));
            (s.MasterVolume, s.MusicVolume, s.AmbienceVolume, s.SfxVolume, s.UiVolume) = (1f, 1f, 1f, 1f, 1f); // measured before the sliders
            s.Apply();

            // 2) Pieces and silence.
            _authority.EnemyMode = EnemyMode.Off;
            _authority.ClearEnemies();
            SetTourTime(12.0);
            await WaitFor(() => a.Mood == MusicMood.Calm && a.MoodWeight(MusicMood.Calm) >= 1f, 25);
            await Wait(0.5);
            a.SkipPause();
            bool first = await WaitFor(() => a.Piece != null, 5);
            string piece1 = a.Piece;
            float loud = -200f;
            if (first)
            {
                a.SeekPieceEnd((float)a.PieceLeft * 0.5f);
                loud = await Peak(AudioManager.BusMusic, 3);
                a.SeekPieceEnd(1.2f);
            }
            bool ended = await WaitFor(() => a.Piece == null, 8);
            double pause = a.PauseLeft;
            await Wait(0.5);
            float silence = await Peak(AudioManager.BusMusic, 0.7);
            a.SkipPause();
            bool second = await WaitFor(() => a.Piece != null, 5);
            string piece2 = a.Piece;
            GD.Print(Inv($"[auto] audio49: piece {piece1} (peak {loud:0.0} dB) ends {ended}, {pause:0} s silence ({silence:0} dB), then {piece2} ok={first && ended && second && loud is > -30f and < 0f && pause is > 25 and <= 90 && silence < -60f && piece2 != piece1}"));
            SetTourTime(23.5);
            await Wait(0.6);
            a.SeekPieceEnd(0.5f);
            await WaitFor(() => a.Piece == null, 8);
            a.SkipPause();
            await WaitFor(() => a.Piece != null, 5);
            GD.Print($"[auto] audio49: at night {a.Piece} ({a.Scene}) ok={a.Scene == MusicScene.Night && MusicPlan.Pieces(MusicScene.Night).Contains(a.Piece)}");
            SetTourTime(12.0);

            // 3) A research and a new age.
            var next = TechDatabase.All.First(t => !tech.Team(team).Researched.Contains(t.Id) && !TechRules.IsAge(t.Id));
            heard.Clear();
            tech.Team(team).Researched.Add(next.Id);
            tech.Raise(team);
            await Frames(3);
            bool research = heard.Count(h => h == Sfx.ResearchDone) == 1 && !heard.Contains(Sfx.CraftDone) && a.FlatBus(Sfx.ResearchDone) == AudioManager.BusUi;
            heard.Clear();
            string ageNow = TechRules.CurrentAge(tech.Team(team))?.Id, ageNext = TechDatabase.Ages.FirstOrDefault(x => x.Index == TechDatabase.AgeIndex(ageNow) + 1)?.Id ?? ageNow;
            tech.Team(team).Age = ageNext;
            tech.Team(team).Researched.Add(ageNext);
            tech.Raise(team);
            float fanfare = await Peak(AudioManager.BusUi, 1.8);
            bool age = heard.Count(h => h == Sfx.AgeFanfare) == 1 && !heard.Contains(Sfx.ResearchDone) && !heard.Contains(Sfx.CraftDone);
            float duck = a.DuckDb;
            bool back = await WaitFor(() => a.DuckDb >= 0f, 8);
            GD.Print(Inv($"[auto] audio49: research has its sound {research}, age {ageNext} the fanfare {age} (peak {fanfare:0.0} dB), music steps back {duck:0} dB and returns {back} ok={research && age && fanfare is > -20f and < 0f && duck < -8f && back}"));

            // 4) Seven kinds of fire and steam: two emitters, together at most +6 dB; a nearer building takes over smoothly.
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.5);
            double fx = _world.FocusWorldX, fz = _world.FocusWorldZ;
            string[] hot = { PowerRules.SteamEngine, PowerRules.PowerPlant, SmeltRules.Smelter, SmeltRules.Kiln, CraftRules45.Brickworks, IndustryRules46.BlastFurnace, IndustryRules46.Factory };
            Building Fake(int id, string def, double dx, double dz) => new() { Id = id, Def = def, X = (int)(fx + dx), Z = (int)(fz + dz), Food = new FoodState { Working = true }, Power = 1f, Drilling = true };
            var town = hot.Select((def, i) => Fake(-10 - i, def, 14 + 3 * i, 6)).ToList();
            a.LoopTestBuildings = town;
            await Wait(1.4);
            int emitters = a.LoopsPlaying;
            float gainSteam = a.LoopGainDb(AudioRules.LoopKind.Steam), gainFire = a.LoopGainDb(AudioRules.LoopKind.Fire);
            float sum = 10f * Mathf.Log(Mathf.Pow(10f, gainSteam / 10f) + Mathf.Pow(10f, gainFire / 10f)) / Mathf.Log(10f);
            GD.Print(Inv($"[auto] audio49: seven working buildings: {emitters} emitters, steam {a.LoopCount(AudioRules.LoopKind.Steam)} ({gainSteam:0.0} dB), fire {a.LoopCount(AudioRules.LoopKind.Fire)} ({gainFire:0.0} dB), together {sum:0.0} dB ok={emitters == 2 && a.LoopCount(AudioRules.LoopKind.Fire) == 4 && sum < 6.05f}"));
            var fire0 = a.LoopEmitter(AudioRules.LoopKind.Fire);
            var at0 = fire0.GlobalPosition;
            town.Add(Fake(-30, SmeltRules.Smelter, -5, 0));
            bool both = await WaitFor(() => a.LoopEmitter(AudioRules.LoopKind.Fire) != fire0 && fire0.Playing && a.LoopEmitter(AudioRules.LoopKind.Fire).Playing, 2);
            bool stays = fire0.GlobalPosition.DistanceTo(at0) < 0.1f;
            bool over = await WaitFor(() => !fire0.Playing, 3);
            GD.Print($"[auto] audio49: a nearer smelter: both players sound {both}, the old one stays in place {stays} and fades out {over} ok={both && stays && over}");
            town.Clear();
            town.AddRange(new[] { Fake(-40, WeaponRules.Smith, 6, 0), Fake(-41, ToolMakingRules.Toolmaker, 0, 8), Fake(-42, DrillRules.Drill, -8, 2) });
            await Wait(1.4);
            bool smiths = a.LoopEmitter(AudioRules.LoopKind.Hammer).Playing && a.LoopCount(AudioRules.LoopKind.Hammer) == 2 && a.LoopEmitter(AudioRules.LoopKind.Drill).Playing && a.LoopsPlaying == 2;

            // 5) The game stands still: nothing works on.
            bool stopped = SetGameSpeed(0);
            ulong t0 = Time.GetTicksMsec();
            bool quiet = await WaitReal49(() => a.LoopsPlaying == 0, 3);
            ulong took = Time.GetTicksMsec() - t0;
            bool lower = await WaitReal49(() => a.DuckDb <= -5.9f, 3);
            SetGameSpeed(1);
            bool again = await WaitFor(() => a.LoopsPlaying == 2 && a.DuckDb >= 0f, 6);
            GD.Print($"[auto] audio49: smithies and drill sound {smiths}; pause ({stopped}): silent {quiet} after {took} ms, music lower {lower}, goes on afterwards {again} ok={smiths && stopped && quiet && lower && again}");
            a.LoopTestBuildings = Array.Empty<Building>();

            // 6) A boat on its way, a drone in the air.
            boat = new Boat { Id = 990049, Kind = BoatRules.Small, Team = team, X = fx + 6, Z = fz + 4 };
            var view = _world.Boats;
            bool plash = false;
            _session.Boats.Add(boat);
            for (int i = 0; i < 240 && !plash; i++)
            {
                boat.Speed = 2f;
                await Frames(1);
                plash = a.LoopEmitter(AudioRules.LoopKind.Boat).Playing;
            }
            float offBoat = view?.Get(boat.Id) is { } sb ? a.LoopEmitter(AudioRules.LoopKind.Boat).GlobalPosition.DistanceTo(sb.Node.GlobalPosition) : 99f;
            _session.Boats.Remove(boat.Id);
            boat = null;
            bool ashore = await WaitFor(() => !a.LoopEmitter(AudioRules.LoopKind.Boat).Playing, 4);
            _authority.EnemyMode = EnemyMode.Peaceful;
            _authority.Handle(NetConst.HostNetId, new DebugSpawnEnemyCommand(WarbandRules.BanditDrone, p.WorldX + 9, p.WorldZ + 5, 1));
            bool hum = await WaitFor(() => a.LoopEmitter(AudioRules.LoopKind.Drone).Playing, 6);
            _authority.ClearEnemies();
            bool gone = await WaitFor(() => !a.LoopEmitter(AudioRules.LoopKind.Drone).Playing, 6);
            _authority.EnemyMode = EnemyMode.Off;
            GD.Print(Inv($"[auto] audio49: boat plashes {plash} ({offBoat:0.0} m from it), silent without it {ashore}; drone hums {hum}, silent afterwards {gone} ok={plash && offBoat < 1f && ashore && hum && gone}"));

            // 7) Steps of the hero: near only, by the ground.
            var steps = _world.GetNodeOrNull<HeroSteps49>("HeroSteps");
            async Task<int> Walk(double metres)
            {
                int n0 = steps.Steps;
                double x = p.WorldX, z = p.WorldZ;
                for (double w = 0; w < metres; w += 0.06)
                {
                    p.Teleport(x + (w < metres / 2 ? w : metres - w), z);
                    await Frames(1);
                }
                return steps.Steps - n0;
            }
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.3);
            int near = steps == null ? 0 : await Walk(8);
            string want = AudioRules.StepSound(_world.Generator.BiomeName(p.WorldX, p.WorldZ), _world.Ways?.PathFactor(p.WorldX, p.WorldZ) > 1f);
            rig.ZoomTo(85f, 50f);
            rig.SnapToTarget();
            await Wait(0.3);
            int far = steps == null ? 0 : await Walk(8);
            GD.Print($"[auto] audio49: 8 m on foot: {near} steps near ('{steps?.LastSound}', ground {want}), {far} from far away ok={near is >= 4 and <= 8 && far == 0 && steps.LastSound?.StartsWith("step_") == true}");

            // 8) Forty sounds at once: voices, a quiet one takes none, the limiter holds.
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await WaitReal49(() => a.Playing(null, true) == 0, 8);
            var focus = rig.ToGlobal(rig.Focus);
            string[] big = { Sfx.CannonShot, Sfx.CannonHit, Sfx.TeslaZap, Sfx.WallBreak, Sfx.TreeFall, Sfx.TrollSlamHit, Sfx.PortalArrive, Sfx.TrollDeath };
            for (int i = 0; i < 40; i++) AudioManager.PlayAt(big[i % big.Length], focus + new Vector3(i % 5 - 2f, 0.5f, i % 3 - 1f));
            int voices = a.Playing(null, true);
            for (int i = 0; i < 6; i++) AudioManager.PlayAt(Sfx.StepGrass, focus);
            bool most = big.All(id => a.Playing(id, true) <= AudioMix.Of(id).Max);
            float sfx = await Peak(AudioManager.BusSfx, 0.8), master = await Peak(AudioManager.BusMaster, 0.4);
            GD.Print(Inv($"[auto] audio49: forty big sounds: {voices} voices, none above its number {most}, effects peak {sfx:0.0} dB, all together {master:0.0} dB ok={voices is > 8 and <= 16 && most && sfx is > -25f and <= 0f && master <= 0f}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] audio49: failed {e.Message} ok=False");
        }
        finally
        {
            AudioManager.Started -= OnSound;
            a.LoopTestBuildings = null;
            if (boat != null) _session.Boats.Remove(boat.Id);
            SetGameSpeed(Math.Max(1, speed0));
            tech.Team(team).Age = age0;
            tech.Team(team).Researched.Clear();
            foreach (string t in techs0) tech.Team(team).Researched.Add(t);
            tech.Raise(team);
            _authority.ClearEnemies();
            _authority.EnemyMode = mode0;
            _world.TeleportPlayer(px, pz);
            rig.ZoomTo(zoom0, 50f);
            SetTourTime(10.0);
            (s.MasterVolume, s.MusicVolume, s.AmbienceVolume, s.SfxVolume, s.UiVolume) = (volumes0[0], volumes0[1], volumes0[2], volumes0[3], volumes0[4]);
            s.Apply();
            s.Save();
        }
        GD.Print("[auto] audio49: done");
    }

    /// <summary>Waits in real time: while the game stands still no simulation ticks pass.</summary>
    async Task<bool> WaitReal49(Func<bool> condition, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (!condition())
        {
            if (Time.GetTicksMsec() > end) return false;
            await Frames(1);
        }
        return true;
    }
}
