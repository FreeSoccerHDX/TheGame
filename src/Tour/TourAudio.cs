using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Automated check of the situation audio (roadmap stage 49 part 2, AudioManager.Situation.cs).
public partial class Main
{
    /// <summary>
    /// Single-player tour step "audio": the buses Master/Music/Ambience/SFX/UI exist and the five option sliders
    /// change them (screenshot "audio_optionen"); clicks play on "UI"; positional work sounds play near the
    /// listener and far ones are culled; two working mills near the focus share one emitter (+3 dB), a far steam
    /// engine is silent; the ambience picks birds by day, crickets at night and fewer birds in the rain; the
    /// music goes calm -> danger (a wolf next to the hero) -> cave (cave flag) -> calm. Prints "[auto] audio: … ok=…".
    /// </summary>
    async Task TourAudio(string dir)
    {
        var a = AudioManager.Instance;
        var p = _world?.Player;
        if (a == null || p == null || _authority == null || _options == null)
        {
            GD.Print("[auto] audio: setup ok=False (no audio manager, player, authority or options)");
            return;
        }
        var me = NetConst.HostNetId;
        var mode0 = _authority.EnemyMode;
        var rig = _world.Rig;
        var s = GameSettings.Current;
        float[] volumes0 = { s.MasterVolume, s.MusicVolume, s.AmbienceVolume, s.SfxVolume, s.UiVolume };
        try
        {
            // 1) Buses and sliders.
            string[] buses = { AudioManager.BusMaster, AudioManager.BusMusic, AudioManager.BusAmbience, AudioManager.BusSfx, AudioManager.BusUi };
            bool exist = buses.All(b => AudioServer.GetBusIndex(b) >= 0);
            int ui = AudioServer.GetBusIndex(AudioManager.BusUi);
            bool uiSend = ui >= 0 && AudioServer.GetBusSend(ui) == AudioManager.BusMaster;
            _options.Open();
            _options.ShowSection(UI.OptionsMenu.SectionAudio);
            await Wait(0.3);
            var moved = new List<string>();
            bool slidersOk = true;
            for (int i = 0; i < buses.Length; i++)
            {
                float want = 0.2f + 0.1f * i;
                _options.VolumeSlider(i).Value = want * 100f;
                float got = AudioManager.GetBusVolume(buses[i]);
                moved.Add(Inv($"{buses[i]} {got:0.00}"));
                slidersOk &= Mathf.Abs(got - want) < 0.02f;
            }
            await Shot(dir, "audio_optionen");
            for (int i = 0; i < buses.Length; i++) _options.VolumeSlider(i).Value = Mathf.Round(volumes0[i] * 100f);
            _options.Close();
            bool restored = Mathf.Abs(AudioManager.GetBusVolume(AudioManager.BusUi) - volumes0[4]) < 0.02f;
            GD.Print($"[auto] audio: buses {string.Join("/", buses)} exist {exist}, UI -> Master {uiSend}, sliders {string.Join(", ", moved)}, restored {restored} ok={exist && uiSend && slidersOk && restored}");

            AudioManager.Play(Sfx.UiClick);
            await Frames(2);
            string clickBus = a.FlatBus(Sfx.UiClick);
            GD.Print($"[auto] audio: click plays on bus '{clickBus}' ok={clickBus == AudioManager.BusUi}");

            // 2) Positional sounds: near ones play at their spot, far ones are culled; the listener follows the camera.
            rig.ZoomTo(18f, 50f);
            rig.SnapToTarget();
            await Wait(0.5);
            var focus = rig.ToGlobal(rig.Focus);
            int before = a.Playing(Sfx.ChopWood, true);
            bool played = WorkSounds.TryPlay(Sfx.ChopWood, 0x7A00_0000_0001L, focus + new Vector3(3f, 0.4f, 0f));
            await Frames(2);
            int near = a.Playing(Sfx.ChopWood, true);
            var at = a.SpatialAt(Sfx.ChopWood);
            int far0 = a.Playing(Sfx.MineRock, true);
            AudioManager.PlayAt(Sfx.MineRock, focus + new Vector3(AudioManager.SpatialCullDistance + 60f, 0f, 0f));
            await Frames(2);
            int far1 = a.Playing(Sfx.MineRock, true);
            var lis = a.Listener;
            float height = lis.GlobalPosition.Y - focus.Y;
            float wantHeight = AudioManager.ListenerHeight(rig.Distance);
            float dist = at.HasValue ? at.Value.DistanceTo(lis.GlobalPosition) : -1f;
            bool posOk = played && near > before && at.HasValue && far1 == far0 && lis.IsCurrent() && Mathf.Abs(height - wantHeight) < 1f;
            GD.Print(Inv($"[auto] audio: positional chop playing {near} (was {before}) at {dist:0.0} m from the listener (height {height:0.0} m, want {wantHeight:0.0}), far sound culled {far1 == far0} ok={posOk}"));

            // 3) Building loops: two working mills near the focus share one emitter; an idle sawmill and a far steam engine are silent.
            double fx = _world.FocusWorldX, fz = _world.FocusWorldZ;
            var fake = new List<Building>
            {
                new() { Id = -1, Def = FoodRules.Mill, X = (int)fx + 8, Z = (int)fz, Food = new FoodState { Working = true } },
                new() { Id = -2, Def = FoodRules.Mill, X = (int)fx + 20, Z = (int)fz + 6, Food = new FoodState { Working = true } },
                new() { Id = -3, Def = SawmillRules.Sawmill, X = (int)fx - 10, Z = (int)fz, Food = new FoodState { Working = false } },
                new() { Id = -4, Def = PowerRules.SteamEngine, X = (int)fx + 140, Z = (int)fz, Power = 1f },
            };
            a.LoopTestBuildings = fake;
            await Wait(1.0);
            var mill = a.LoopEmitter(AudioRules.LoopKind.Mill);
            float millX = mill.GlobalPosition.X + (float)_world.OriginX;
            bool loopsOk = mill.Playing && a.LoopCount(AudioRules.LoopKind.Mill) == 2 && Mathf.Abs(a.LoopGainDb(AudioRules.LoopKind.Mill) - 3f) < 0.01f && Mathf.Abs(millX - (float)fake[0].GetFootprint().CenterX) < 0.5f
                && !a.LoopEmitter(AudioRules.LoopKind.Sawmill).Playing && !a.LoopEmitter(AudioRules.LoopKind.Steam).Playing;
            GD.Print(Inv($"[auto] audio: building loops mill emitter playing {mill.Playing} for {a.LoopCount(AudioRules.LoopKind.Mill)} mills (+{a.LoopGainDb(AudioRules.LoopKind.Mill):0.0} dB) at x {millX:0}, idle sawmill {a.LoopEmitter(AudioRules.LoopKind.Sawmill).Playing}, far steam engine {a.LoopEmitter(AudioRules.LoopKind.Steam).Playing} ok={loopsOk}"));
            a.LoopTestBuildings = Array.Empty<Building>();
            bool loopsOff = await WaitFor(() => !a.LoopEmitter(AudioRules.LoopKind.Mill).Playing, 3);
            a.LoopTestBuildings = null;
            GD.Print($"[auto] audio: loops stop when the mills stop ok={loopsOff}");

            // 4) Ambience layers: day, night, rain.
            string biome = _world.Generator?.BiomeName(p.WorldX, p.WorldZ) ?? "-";
            SetTourTime(12.0);
            await Wait(1.5);
            var day = a.AmbienceTarget;
            bool birdsOn = a.Layer(0).Playing;
            SetTourTime(23.5);
            await Wait(1.5);
            var night = a.AmbienceTarget;
            bool cricketsOn = a.Layer(1).Playing;
            SetTourTime(12.0, WeatherKind.Rain);
            await Wait(1.5);
            var rain = a.AmbienceTarget;
            bool rainSound = _dayNight?.GetNodeOrNull<AudioStreamPlayer>("RainSound")?.Playing == true;
            bool ambOk = day.Birds > day.Crickets && night.Crickets > night.Birds && birdsOn && cricketsOn && rain.Birds < day.Birds && rain.Wind > day.Wind && rainSound;
            GD.Print(Inv($"[auto] audio: ambience in '{biome}' day birds {day.Birds:0.00} crickets {day.Crickets:0.00} (playing {birdsOn}), night birds {night.Birds:0.00} crickets {night.Crickets:0.00} (playing {cricketsOn}), rain birds {rain.Birds:0.00} wind {rain.Wind:0.00} (day {day.Wind:0.00}), rain loop {rainSound} ok={ambOk}"));
            SetTourTime(10.0);

            // 5) Music states: calm -> danger (wolf next to the hero) -> cave -> calm.
            _authority.EnemyMode = EnemyMode.Peaceful; // the bandit does not fight; 0.49: a roaming wolf alone is no danger
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 80);
            bool calm0 = await WaitFor(() => a.Mood == MusicMood.Calm, AudioRules.DangerHold + 3);
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Bandit, p.WorldX + 6, p.WorldZ + 3, 1));
            bool danger = await WaitFor(() => a.Mood == MusicMood.Danger, 5);
            await Wait(1.6);
            bool fadeDanger = a.MoodPlayer(MusicMood.Danger)?.Playing == true && a.MoodWeight(MusicMood.Danger) > a.MoodWeight(MusicMood.Calm);
            GD.Print(Inv($"[auto] audio: music calm {calm0} -> danger {danger} (wolf near the hero), crossfade danger {a.MoodWeight(MusicMood.Danger):0.00} calm {a.MoodWeight(MusicMood.Calm):0.00} ok={calm0 && danger && fadeDanger}"));

            a.TestInCave = true;
            bool cave = await WaitFor(() => a.Mood == MusicMood.Cave, 3);
            await Wait(1.0);
            bool cavePlaying = a.MoodPlayer(MusicMood.Cave)?.Playing == true && a.AmbienceTarget.Cave > 0.9f && a.AmbienceTarget.Birds == 0f;
            bool rule = AudioRules.SelectMusic(MusicMood.Calm, true, double.PositiveInfinity, 99) == MusicMood.Cave;
            GD.Print(Inv($"[auto] audio: music cave {cave} (hero flagged in a cave), cave music playing {a.MoodPlayer(MusicMood.Cave)?.Playing}, cave layer {a.AmbienceTarget.Cave:0.00}, selector {rule} ok={cave && cavePlaying && rule}"));

            a.TestInCave = null;
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 120);
            bool calm = await WaitFor(() => a.Mood == MusicMood.Calm, AudioRules.DangerHold + 4);
            bool caveOff = await WaitFor(() => a.MoodPlayer(MusicMood.Cave)?.Playing != true, 4);
            GD.Print($"[auto] audio: music back to calm {calm}, cave music stopped {caveOff} ok={calm && caveOff}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] audio: failed {e.Message} ok=False");
        }
        finally
        {
            a.LoopTestBuildings = null;
            a.TestInCave = null;
            _authority.EnemyMode = mode0;
            SetTourTime(10.0);
            s.MasterVolume = volumes0[0];
            s.MusicVolume = volumes0[1];
            s.AmbienceVolume = volumes0[2];
            s.SfxVolume = volumes0[3];
            s.UiVolume = volumes0[4];
            s.Apply();
            var v = _authority.VitalsOf(me);
            if (v != null) v.Set(v.Food, v.Water, 100);
        }
        GD.Print("[auto] audio: done");
    }
}
