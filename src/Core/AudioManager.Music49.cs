using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

// 0.49 the calm music: one piece after the other with silence between them (rules: Game/MusicPlan49.cs). Danger and cave music
// stay loops and fade over it (AudioManager.Situation.cs). The music steps back while the game stands still and for the fanfare
// of a new age.
public partial class AudioManager
{
    const string MusicFolder = "res://assets/audio/music/";
    /// <summary>Last seconds of a piece that has no end of its own (the explore loop, a mod's file).</summary>
    const float PieceFadeSeconds = 4f;
    const float PausedDuckDb = -6f, FanfareDuckDb = -10f, FanfareSeconds = 4f;

    readonly List<string> _heard = new();
    string _piece;
    float _pieceFade = 1f, _duckDb, _fanfareLeft;
    double _pauseLeft;
    MusicScene _scene = MusicScene.Menu;

    /// <summary>The calm piece that plays now, or null in a pause.</summary>
    public string Piece => _piece;
    /// <summary>Seconds of silence left before the next piece (0 while one plays).</summary>
    public double PauseLeft => _piece != null ? 0 : _pauseLeft;
    public MusicScene Scene => _scene;
    /// <summary>How far the music steps back now (dB; tests).</summary>
    internal float DuckDb => _duckDb;
    /// <summary>Tests: seconds left of the piece that plays.</summary>
    internal double PieceLeft => _piece == null || _music.Stream == null ? 0 : _music.Stream.GetLength() - _music.GetPlaybackPosition();

    /// <summary>Tests: ends the silence now.</summary>
    internal void SkipPause() => _pauseLeft = 0;
    /// <summary>Tests: goes to the last <paramref name="seconds"/> of the piece.</summary>
    internal void SeekPieceEnd(float seconds)
    {
        if (_piece != null) _music.Seek((float)Mathf.Max(0, _music.Stream.GetLength() - seconds));
    }

    void StartPiece(string piece)
    {
        ulong t0 = Time.GetTicksUsec();
        _heard.Add(piece);
        if (_heard.Count > 8) _heard.RemoveAt(0);
        _music.Stream = LoadPiece(MusicFolder + MusicPlan.File(piece));
        if (_music.Stream == null)
        {
            EndPiece("missing");
            return;
        }
        _piece = piece;
        _pieceFade = 1f;
        _music.Play();
        GD.Print(System.FormattableString.Invariant($"[audio] music {piece} ({_music.Stream.GetLength():0} s, {_scene}, loaded in {(Time.GetTicksUsec() - t0) / 1000.0:0} ms)"));
    }

    void EndPiece(string why)
    {
        _music.Stop();
        _music.Stream = null;
        _piece = null;
        _pauseLeft = why == "danger" ? MusicPlan.PauseAfterDanger : MusicPlan.Pause(_scene, _rng.NextDouble());
    }

    /// <summary>A piece of music that plays once, from a pack or the game; the next one follows after a pause, so nothing loops.</summary>
    static AudioStream LoadPiece(string path)
    {
        using var options = WavOptions();
        var s = ModAssets.GameSound(path);
        if (s == null && path.EndsWith(".ogg", System.StringComparison.Ordinal))
            s = FileAccess.FileExists(path) ? AudioStreamOggVorbis.LoadFromFile(path) : ResourceLoader.Exists(path) ? ResourceLoader.Load<AudioStream>(path) : null;
        else s ??= LoadWav(path, options);
        if (s is AudioStreamOggVorbis ogg) ogg.Loop = false;
        if (s is AudioStreamWav wav) wav.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        if (s == null) GD.PushWarning($"[audio] cannot load {path}");
        return s;
    }

    /// <summary>Every frame: end of a piece, silence, the next one; ducking.</summary>
    void UpdateMusic(float delta, bool paused)
    {
        _fanfareLeft = Mathf.Max(0f, _fanfareLeft - delta);
        float duck = _fanfareLeft > 0f ? FanfareDuckDb : paused ? PausedDuckDb : 0f;
        _duckDb = Mathf.MoveToward(_duckDb, duck, delta * (duck < _duckDb ? 30f : 8f));
        if (!_musicWanted) return;
        if (_piece != null)
        {
            if (_moodState != MusicMood.Calm && _mood[0] <= 1e-3f) EndPiece("danger"); // faded out: not on in the middle afterwards
            else if (!_music.Playing) EndPiece("end");
            else
            {
                double left = PieceLeft;
                _pieceFade = _piece == MusicPlan.Explore ? Mathf.Clamp((float)left / PieceFadeSeconds, 0f, 1f) : 1f;
            }
            return;
        }
        if (_moodState != MusicMood.Calm) return;
        _pauseLeft -= delta;
        if (_pauseLeft <= 0) StartPiece(MusicPlan.Next(_scene, _heard, _rng.NextDouble()));
    }

    /// <summary>Level (dB) of the calm player besides the crossfade of the music states.</summary>
    float PieceDb() => MusicPlan.Db(_piece ?? MusicPlan.Explore) + (_pieceFade > 1e-3f ? Mathf.LinearToDb(_pieceFade) : -80f);
}
