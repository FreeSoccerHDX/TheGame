using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 audio: every sound file is measured against the mix table, loops are bundled by sound, volume curve, order of the music.</summary>
public static class Audio49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("audio49: every sound of the game is in the mix table and has a file, and the other way round", TableComplete);
        add("audio49: measured loudness of every file plus its level fits the target of its group (±3 dB)", Loudness);
        add("audio49: variants of a sound are equally loud; one-shots start and end silent, nothing clips, loops have no jump", Files);
        add("audio49: weapons and steps have several variants", Variants);
        add("audio49: ovens, smithies and drills sound by what they are, only while they work", LoopKinds);
        add("audio49: all loops together are at most 6 dB louder than one", LoopLimit);
        add("audio49: volume curve; sliders of older settings stay as loud, old start values become the new ones", Sliders);
        add("audio49: music by day, night and age, never one of the last two pieces, 30 to 90 s of silence", Music);
        add("audio49: steps sound by the ground", Steps);
    }

    static string AudioFolder => Path.Combine(Path.GetDirectoryName(Program.DataFolder), "assets", "audio");
    /// <summary>Weather sounds have players of their own (DayNightCycle).</summary>
    static readonly HashSet<string> Weather = new() { "rain_loop", "thunder" };

    static string IdOf(string file) => Regex.Replace(Path.GetFileNameWithoutExtension(file), @"_\d$", "");

    static void TableComplete()
    {
        var files = Directory.GetFiles(Path.Combine(AudioFolder, "sfx"), "*.wav").Select(IdOf).ToHashSet();
        string missing = string.Join(", ", files.Where(f => !Weather.Contains(f) && !AudioMix.Table.ContainsKey(f)));
        Assert.Equal("", missing, "files without a level");
        Assert.Equal("", string.Join(", ", AudioMix.Table.Keys.Where(k => !files.Contains(k))), "levels without a file");
        string code = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Program.DataFolder), "src", "Core", "AudioManager.cs"));
        var ids = Regex.Matches(code, "public const string \\w+ = \"([a-z_]+)\";").Select(m => m.Groups[1].Value).ToList();
        Assert.True(ids.Count > 60, "ids found in Sfx: " + ids.Count);
        Assert.Equal("", string.Join(", ", ids.Where(i => !AudioMix.Table.ContainsKey(i))), "ids without a level");
        foreach (string s in AudioRules.LoopSounds) Assert.Equal(AudioMix.Loop, AudioMix.Of(s).Group, s);
        foreach (MusicScene scene in Enum.GetValues<MusicScene>())
            foreach (string p in MusicPlan.Pieces(scene)) Assert.True(File.Exists(Path.Combine(AudioFolder, "music", MusicPlan.File(p))), "music file of " + p);
    }

    static void Loudness()
    {
        var bad = new List<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(AudioFolder, "sfx"), "*.wav"))
        {
            string id = IdOf(file);
            if (Weather.Contains(id)) continue;
            var e = AudioMix.Of(id);
            float level = LoudnessOf(Wav.Read(file)) + e.Db, target = AudioMix.Targets[e.Group];
            if (Math.Abs(level - target) > AudioMix.Tolerance) bad.Add(FormattableString.Invariant($"{Path.GetFileName(file)} {level:0.0} ({e.Group} {target:0})"));
        }
        Assert.Equal("", string.Join(", ", bad), "outside its group");
        Assert.True(AudioMix.Targets[AudioMix.Signal] - AudioMix.Targets[AudioMix.Click] <= 16, "signals and clicks not more than 16 dB apart (before: 30)");
    }

    static void Files()
    {
        var sets = new Dictionary<string, List<float>>();
        foreach (string file in Directory.GetFiles(AudioFolder, "*.wav", SearchOption.AllDirectories))
        {
            var w = Wav.Read(file);
            string name = Path.GetFileName(file);
            Assert.True(w.Samples.Count(s => Math.Abs(s) >= 0.99997f) <= 1, name + " clips");
            if (w.LoopEnd > w.LoopBegin)
            {
                float seam = Math.Abs(w.Samples[w.LoopEnd - 1] - w.Samples[w.LoopBegin]);
                var steps = new List<float>();
                for (int i = w.LoopBegin + 1; i < w.LoopEnd; i += 7) steps.Add(Math.Abs(w.Samples[i] - w.Samples[i - 1]));
                steps.Sort();
                Assert.True(seam <= steps[(int)(steps.Count * 0.9995)] + 0.002f, $"{name}: jump of {seam} at the seam");
                continue;
            }
            Assert.True(Math.Abs(w.Samples[0]) < 0.002f && Math.Abs(w.Samples[^1]) < 0.002f, name + " starts or ends with a click");
            (sets.TryGetValue(IdOf(file), out var l) ? l : sets[IdOf(file)] = new()).Add(LoudnessOf(w));
        }
        foreach (var (id, l) in sets) Assert.True(l.Max() - l.Min() <= 1.5f, FormattableString.Invariant($"{id}: variants from {l.Min():0.0} to {l.Max():0.0} dB"));
    }

    static void Variants()
    {
        int Count(string id) => Directory.GetFiles(Path.Combine(AudioFolder, "sfx"), id + "_?.wav").Length;
        foreach (string id in new[] { "cannon_shot", "cannon_hit", "drone_shot", "tesla_zap", "arrow_shot", "arrow_hit", "combat_swing" }) Assert.Equal(3, Count(id), id);
        Assert.Equal(4, Count("step_grass"), "steps on grass");
        Assert.Equal(4, Count("step_sand"), "steps on sand");
    }

    static Building Works(string def) => new() { Id = 1, Def = def, Food = new FoodState { Working = true }, Power = 1f };

    static void LoopKinds()
    {
        foreach (string def in new[] { SmeltRules.Smelter, SmeltRules.Kiln, CraftRules45.Brickworks, IndustryRules46.BlastFurnace }) Assert.Equal(AudioRules.LoopKind.Fire, AudioRules.LoopOf(Works(def)), def);
        foreach (string def in new[] { Net.PowerRules.SteamEngine, Net.PowerRules.PowerPlant, IndustryRules46.Factory }) Assert.Equal(AudioRules.LoopKind.Steam, AudioRules.LoopOf(Works(def)), def);
        foreach (string def in new[] { WeaponRules.Smith, ToolMakingRules.Toolmaker, WeaponRules.Bench }) Assert.Equal(AudioRules.LoopKind.Hammer, AudioRules.LoopOf(Works(def)), def);
        Assert.Equal(AudioRules.LoopKind.Drill, AudioRules.LoopOf(new Building { Def = DrillRules.Drill, Drilling = true }), "drill");
        Assert.True(AudioRules.LoopOf(new Building { Def = DrillRules.Drill }) == null, "a drill without workers is silent");
        Assert.True(AudioRules.LoopOf(new Building { Def = WeaponRules.Smith, Food = new FoodState() }) == null, "an idle smith is silent");
        Assert.True(AudioRules.LoopOf(new Building { Def = Net.PowerRules.SteamEngine, Power = 0f }) == null, "a cold boiler is silent");
        Assert.True(AudioRules.LoopOf(Works(VillageRules.House)) == null, "a house has no loop");
        Assert.True(!AudioRules.MovesOn(20, 15) && AudioRules.MovesOn(20, 13), "moves on only to a clearly nearer one");
    }

    static void LoopLimit()
    {
        static double Sum(int[] counts)
        {
            var g = new float[counts.Length];
            AudioRules.LoopGains(counts, g);
            double p = 0;
            for (int i = 0; i < g.Length; i++) p += counts[i] > 0 ? Math.Pow(10, g[i] / 10) : 0;
            return p > 0 ? 10 * Math.Log10(p) : double.NegativeInfinity;
        }
        Assert.Near(0, Sum(new[] { 0, 0, 1, 0 }), 1e-3, "one");
        Assert.Near(3, Sum(new[] { 0, 0, 1, 1 }), 0.02, "two different ones");
        Assert.Near(6, Sum(new[] { 0, 0, 0, 7 }), 1e-3, "seven ovens");
        Assert.Near(6, Sum(new[] { 5, 4, 9, 7, 3, 2, 1, 6 }), 1e-3, "a whole late town");
        Assert.True(double.IsNegativeInfinity(Sum(new int[8])), "none");
    }

    static void Sliders()
    {
        Assert.Near(-12.04, 20 * Math.Log10(AudioRules.SliderGain(0.5f)), 0.01, "half way");
        Assert.Near(0.37, AudioRules.SliderOf(AudioRules.SliderGain(0.37f)), 1e-4, "and back");
        Assert.True(AudioRules.SliderGain(0f) == 0f && AudioRules.SliderGain(1f) == 1f && AudioRules.SliderGain(2f) == 1f, "ends");
        Assert.Near(0.5, AudioRules.FromLinear(0.1f, 0.1f, 0.5f), 1e-6, "never touched: new start value");
        float moved = AudioRules.FromLinear(0.4f, 0.1f, 0.5f);
        Assert.Near(20 * Math.Log10(0.4), 20 * Math.Log10(AudioRules.SliderGain(moved)), 0.15, "chosen: as loud as before");
        Assert.Equal(0f, AudioRules.FromLinear(0f, 0.1f, 0.5f), "muted stays muted");
    }

    static void Music()
    {
        Assert.Equal(MusicScene.Menu, MusicPlan.Scene(false, 1, true), "menu");
        Assert.Equal(MusicScene.Night, MusicPlan.Scene(true, 0.9, true), "night");
        Assert.Equal(MusicScene.Late, MusicPlan.Scene(true, 0.1, true), "late age by day");
        Assert.Equal(MusicScene.Day, MusicPlan.Scene(true, 0.1, false), "day");
        Assert.True(TechDatabase.AgeIndex(MusicPlan.LateAge) > 0, "the late age exists");
        var rng = new Random(49);
        foreach (MusicScene scene in Enum.GetValues<MusicScene>())
        {
            var heard = new List<string>();
            for (int i = 0; i < 60; i++) heard.Add(MusicPlan.Next(scene, heard, i % 9 == 0 ? 1.0 : rng.NextDouble()));
            for (int i = 2; i < heard.Count; i++) Assert.True(heard[i] != heard[i - 1] && heard[i] != heard[i - 2], $"{scene}: {heard[i]} again too soon");
            Assert.Equal(MusicPlan.Pieces(scene).Count, heard.Distinct().Count(), $"{scene}: every piece comes");
            Assert.True(MusicPlan.Pieces(scene).Count >= 3, $"{scene}: at least three pieces");
        }
        Assert.Equal(30.0, MusicPlan.Pause(MusicScene.Day, 0), "shortest silence");
        Assert.Equal(90.0, MusicPlan.Pause(MusicScene.Night, 1), "longest silence");
    }

    static void Steps()
    {
        Assert.Equal("step_grass", AudioRules.StepSound("Wald", false), "forest");
        Assert.Equal("step_sand", AudioRules.StepSound("Schneeland", false), "snow");
        Assert.Equal("step_rock", AudioRules.StepSound("Wald", true), "a path in the forest");
        Assert.Equal("step_rock", AudioRules.StepSound("Gebirge", false), "rock");
    }

    // ---------------------------------------------------------------- measuring (as tools/generate_audio.py, loudness)

    sealed record Wav(float[] Samples, int Rate, int LoopBegin, int LoopEnd)
    {
        /// <summary>16-bit PCM, first channel.</summary>
        public static Wav Read(string path)
        {
            var b = File.ReadAllBytes(path);
            int channels = 1, rate = 44100, begin = 0, end = 0;
            float[] x = null;
            for (int pos = 12; pos + 8 <= b.Length;)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                int size = BitConverter.ToInt32(b, pos + 4), at = pos + 8;
                if (id == "fmt ") (channels, rate) = (BitConverter.ToUInt16(b, at + 2), BitConverter.ToInt32(b, at + 4));
                else if (id == "smpl") (begin, end) = (BitConverter.ToInt32(b, at + 44), BitConverter.ToInt32(b, at + 48));
                else if (id == "data")
                {
                    x = new float[size / 2 / channels];
                    for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(b, at + 2 * i * channels) / 32767f;
                }
                pos = at + size + (size & 1);
            }
            return new Wav(x, rate, begin, end);
        }
    }

    /// <summary>Loudest 125 ms, A-weighted, dBFS.</summary>
    static float LoudnessOf(Wav w)
    {
        int window = w.Rate / 8, n = 1;
        while (n < 2 * (w.Samples.Length + window)) n <<= 1;
        var a = new Complex[n];
        for (int i = 0; i < w.Samples.Length; i++) a[i] = w.Samples[i];
        Fft(a, false);
        for (int i = 0; i < n; i++)
        {
            double f = (double)Math.Min(i, n - i) * w.Rate / n, f2 = f * f;
            a[i] *= 1.2589 * 12194.0 * 12194.0 * f2 * f2 / ((f2 + 424.36) * Math.Sqrt((f2 + 11599.29) * (f2 + 544496.41)) * (f2 + 148693636.0));
        }
        Fft(a, true);
        double sum = 0, best = 1e-12;
        int len = w.Samples.Length + window;
        for (int i = 0; i < len; i++)
        {
            sum += a[i].Real * a[i].Real;
            if (i >= window) sum -= a[i - window].Real * a[i - window].Real;
            best = Math.Max(best, sum);
        }
        return (float)(10 * Math.Log10(best / window));
    }

    static void Fft(Complex[] a, bool back)
    {
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        var roots = new Complex[n / 2];
        for (int i = 0; i < roots.Length; i++) roots[i] = Complex.FromPolarCoordinates(1, (back ? 2 : -2) * Math.PI * i / n);
        for (int len = 2; len <= n; len <<= 1)
            for (int i = 0; i < n; i += len)
                for (int k = 0, step = n / len; k < len / 2; k++)
                {
                    var u = a[i + k];
                    var v = a[i + k + len / 2] * roots[k * step];
                    a[i + k] = u + v;
                    a[i + k + len / 2] = u - v;
                }
        if (back)
            for (int i = 0; i < n; i++) a[i] /= n;
    }
}
