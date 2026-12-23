using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.Core;

// 0.49 running sounds of working buildings, sailing boats and flying drones. One bundled emitter per sound (AudioRules.LoopKind),
// not per kind of building: seven ovens are one fire that is a bit louder. All of them together stay within
// AudioRules.LoopLimitDb. The emitter sits at the nearest source and fades over when another one is clearly nearer. While the
// game stands still they are silent.
public partial class AudioManager
{
    const float LoopFadeSeconds = 0.6f, LoopPauseSeconds = 0.3f, LoopMoveSeconds = 0.5f;
    /// <summary>Boats and drones are heard this near to the focus (m).</summary>
    const double MoverRange = 45.0;

    /// <summary>One sound with two players: the second one takes over at the new place.</summary>
    sealed class LoopEmitterState
    {
        public string Id;
        public readonly AudioStreamPlayer3D[] Players = new AudioStreamPlayer3D[2];
        public int Now;
        public float Cross = 1f, Weight, Target, GainDb, GainTo;
        public int Count;
        public long Key;
        // the scan: nearest source and the one it is at
        public double Best, Held;
        public long BestKey;
        public Vector3 BestPos, HeldPos;
        public AudioStreamPlayer3D Player => Players[Now];
    }

    LoopEmitterState[] _loops;
    readonly int[] _loopCounts = new int[AudioRules.LoopSounds.Length];
    readonly float[] _loopGains = new float[AudioRules.LoopSounds.Length];
    readonly List<(long Key, Vector3 At)> _movers = new();
    bool _paused;

    /// <summary>Tests: buildings to scan for loops instead of the session's (null = the session's).</summary>
    internal IEnumerable<Building> LoopTestBuildings { get; set; }
    internal AudioStreamPlayer3D LoopEmitter(AudioRules.LoopKind k) => _loops[(int)k].Player;
    internal int LoopCount(AudioRules.LoopKind k) => _loops[(int)k].Count;
    internal float LoopGainDb(AudioRules.LoopKind k) => _loops[(int)k].GainTo;
    /// <summary>Tests: players of all loops that sound now.</summary>
    internal int LoopsPlaying
    {
        get
        {
            int n = 0;
            foreach (var l in _loops)
                foreach (var p in l.Players) n += p.Playing ? 1 : 0;
            return n;
        }
    }

    void BuildLoops()
    {
        _loops = new LoopEmitterState[AudioRules.LoopSounds.Length];
        for (int i = 0; i < _loops.Length; i++)
        {
            var l = _loops[i] = new LoopEmitterState { Id = AudioRules.LoopSounds[i] };
            for (int k = 0; k < 2; k++)
            {
                l.Players[k] = new AudioStreamPlayer3D { Name = $"{l.Id}_{k}", VolumeDb = -80f };
                SetUpSpatial(l.Players[k]);
                AddChild(l.Players[k]);
            }
        }
    }

    void RefreshLoopStreams()
    {
        foreach (var l in _loops)
            foreach (var p in l.Players) SetLoopStream(p, l.Id);
    }

    void StopLoops()
    {
        if (_loops == null) return;
        foreach (var l in _loops)
            foreach (var p in l.Players) p.Stop();
    }

    void SilenceLoops()
    {
        foreach (var l in _loops) l.Target = 0f;
    }

    void Seen(AudioRules.LoopKind kind, long key, double d2, Vector3 at)
    {
        var l = _loops[(int)kind];
        l.Count++;
        if (d2 < l.Best) (l.Best, l.BestKey, l.BestPos) = (d2, key, at);
        if (key == l.Key) (l.Held, l.HeldPos) = (d2, at);
    }

    /// <summary>4 times a second: what sounds near the focus, and where.</summary>
    void ReadLoops(WorldView world, WorldSession session)
    {
        foreach (var l in _loops) (l.Count, l.Best, l.Held) = (0, double.MaxValue, double.MaxValue);
        double fx = world.FocusWorldX, fz = world.FocusWorldZ;
        foreach (var b in LoopTestBuildings ?? session.Buildings.All)
        {
            if (AudioRules.LoopOf(b) is not { } kind) continue;
            var f = b.GetFootprint();
            double dx = f.CenterX - fx, dz = f.CenterZ - fz, d2 = dx * dx + dz * dz;
            if (d2 > AudioRules.LoopRange * AudioRules.LoopRange) continue;
            float ground = world.Generator != null ? Mathf.Max(world.Generator.Height(f.CenterX, f.CenterZ), -0.5f) : 0f;
            Seen(kind, b.Id, d2, new Vector3((float)(f.CenterX - world.OriginX), ground + 1.5f, (float)(f.CenterZ - world.OriginZ)));
        }
        Movers(world, AudioRules.LoopKind.Boat);
        Movers(world, AudioRules.LoopKind.Drone);
        for (int i = 0; i < _loops.Length; i++) _loopCounts[i] = _loops[i].Count;
        AudioRules.LoopGains(_loopCounts, _loopGains);
        for (int i = 0; i < _loops.Length; i++)
        {
            var l = _loops[i];
            l.Target = l.Count > 0 && !_paused ? 1f : 0f;
            if (l.Count == 0) continue;
            l.GainTo = _loopGains[i];
            if (l.Weight <= 1e-3f || l.Key == 0) // silent: starts where the nearest one is
            {
                (l.Key, l.Cross, l.GainDb) = (l.BestKey, 1f, l.GainTo);
                l.Player.Position = l.BestPos;
            }
            else if (l.Held < double.MaxValue && !AudioRules.MovesOn(Math.Sqrt(l.Held), Math.Sqrt(l.Best))) l.Player.Position = l.HeldPos;
            else if (l.Cross >= 1f) // the other player goes on at the new place, in step with the first
            {
                var from = l.Player;
                l.Now = 1 - l.Now;
                (l.Key, l.Cross) = (l.BestKey, 0f);
                l.Player.Position = l.BestPos;
                if (l.Player.Stream != null) l.Player.Play(from.Playing ? from.GetPlaybackPosition() : 0f);
            }
        }
    }

    void Movers(WorldView world, AudioRules.LoopKind kind)
    {
        _movers.Clear();
        if (kind == AudioRules.LoopKind.Boat) world.Boats?.Sailing(_movers);
        else
        {
            DroneView46.Current?.Flying(_movers);
            world.Units?.FlyingUnits(_movers);
        }
        var focus = world.Rig.Focus;
        foreach (var (key, at) in _movers)
        {
            double dx = at.X - focus.X, dz = at.Z - focus.Z, d2 = dx * dx + dz * dz;
            if (d2 <= MoverRange * MoverRange) Seen(kind, key, d2, at);
        }
    }

    /// <summary>Every frame: moving sources, weights, levels; starts and stops the players.</summary>
    void UpdateLoops(WorldView world, float delta)
    {
        if (world != null && !_paused)
        {
            FollowMover(world, AudioRules.LoopKind.Boat);
            FollowMover(world, AudioRules.LoopKind.Drone);
        }
        foreach (var l in _loops)
        {
            if (_paused) l.Target = 0f;
            l.Weight = Mathf.MoveToward(l.Weight, l.Target, delta / (_paused ? LoopPauseSeconds : LoopFadeSeconds));
            l.Cross = Mathf.MoveToward(l.Cross, 1f, delta / LoopMoveSeconds);
            l.GainDb = Mathf.MoveToward(l.GainDb, l.GainTo, delta * 12f);
            for (int k = 0; k < 2; k++)
            {
                var p = l.Players[k];
                // The same sound in step on both: linear shares keep the level.
                float share = k == l.Now ? l.Cross : 1f - l.Cross, gain = l.Weight * l.Weight * share;
                bool play = gain > 1e-4f && p.Stream != null;
                p.VolumeDb = play ? AudioMix.Of(l.Id).Db + l.GainDb + Mathf.LinearToDb(gain) : -80f;
                if (play && !p.Playing) p.Play();
                else if (!play && p.Playing && !(k == l.Now && l.Weight > 0f)) p.Stop();
            }
        }
    }

    void FollowMover(WorldView world, AudioRules.LoopKind kind)
    {
        var l = _loops[(int)kind];
        if (l.Weight <= 0f || l.Key == 0) return;
        _movers.Clear();
        if (kind == AudioRules.LoopKind.Boat) world.Boats?.Sailing(_movers);
        else
        {
            DroneView46.Current?.Flying(_movers);
            world.Units?.FlyingUnits(_movers);
        }
        foreach (var (key, at) in _movers)
            if (key == l.Key)
            {
                l.Player.Position = at;
                return;
            }
    }
}
