using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

// 0.37 tab "Wege und Ebenen" in the build menu (src/Game/Ways.cs):
// - a help text under the cards for the chosen tool of the tab (what it does, how to use it);
// - height numbers in the world: the ramp's bottom and top heights and its rise at the ends of the ribbon, the bottom
//   and top of stairs at their ends, the target height of a levelled area;
// - the levelling tool ("Planieren"): two clicks for two corners, R switches flatten / raise / lower, a see-through
//   plate at the target height (green = allowed, red = blocked with the reason) and a LevelGroundCommand.
public partial class BuildMenu
{
    Label _wayHelp;
    readonly List<Label3D> _wayLabels = new();

    /// <summary>The help text shown under the cards (empty while hidden; tests).</summary>
    public string WayHelpText => _wayHelp is { Visible: true } ? _wayHelp.Text : "";
    /// <summary>Height labels shown in the world (tests).</summary>
    public IReadOnlyList<string> WayLabelTexts
    {
        get
        {
            var list = new List<string>();
            foreach (var l in _wayLabels)
                if (IsInstanceValid(l) && l.Visible) list.Add(l.Text);
            return list;
        }
    }

    void UpdateWayHelp()
    {
        string help = Current == Mode.Place ? WayRules.HelpOf(_selected) : null;
        if (_wayHelp == null)
        {
            if (help == null || _ageHint?.GetParent() is not { } col) return;
            _wayHelp = CraftingStyle.Text("", 13, UiTheme.TextDim);
            _wayHelp.Name = "WayHelp";
            _wayHelp.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _wayHelp.CustomMinimumSize = new Vector2(200, 0);
            _wayHelp.AddThemeColorOverride("font_color", new Color(0.86f, 0.9f, 0.8f));
            col.AddChild(_wayHelp);
        }
        _wayHelp.Visible = help != null;
        if (help != null && _wayHelp.Text != help) _wayHelp.Text = help;
    }

    // ---------------------------------------------------------------- height labels

    /// <summary>Shows the labels (world position, text, colour); the rest of the pool is hidden.</summary>
    void ShowWayLabels(params (double X, double Z, float Y, string Text, Color Color)[] labels)
    {
        if (_world == null || !IsInstanceValid(_world))
        {
            HideWayLabels();
            return;
        }
        _wayLabels.RemoveAll(l => !IsInstanceValid(l)); // 0.40: freed with the world they were in (no labels after loading another one)
        for (int i = 0; i < labels.Length; i++)
        {
            while (_wayLabels.Count <= i)
            {
                var l = new Label3D
                {
                    Name = "WayHeight",
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    NoDepthTest = true,
                    FixedSize = true,
                    PixelSize = 0.0006f,
                    FontSize = 32,
                    OutlineSize = 10,
                    OutlineModulate = new Color(0, 0, 0, 0.85f),
                    RenderPriority = 3,
                    OutlineRenderPriority = 2,
                };
                _world.AddChild(l);
                _wayLabels.Add(l);
            }
            var label = _wayLabels[i];
            if (!IsInstanceValid(label)) continue;
            if (label.GetParent() != _world)
            {
                label.GetParent()?.RemoveChild(label);
                _world.AddChild(label);
            }
            var (x, z, y, text, color) = labels[i];
            label.Text = text;
            label.Modulate = color;
            label.Position = new Vector3((float)(x - _world.OriginX), y + 1.2f, (float)(z - _world.OriginZ));
            label.Visible = true;
        }
        for (int i = labels.Length; i < _wayLabels.Count; i++)
            if (IsInstanceValid(_wayLabels[i])) _wayLabels[i].Visible = false;
    }

    void HideWayLabels()
    {
        foreach (var l in _wayLabels)
            if (IsInstanceValid(l)) l.Visible = false;
    }

    static string Metres(float h) => h.ToString("0.0", German) + " m";

    /// <summary>The ramp's ends: height there, and the rise with the grade in the middle.</summary>
    void ShowRampLabels(TerrainEdit e)
    {
        if (e == null)
        {
            HideWayLabels();
            return;
        }
        var white = new Color(1f, 1f, 1f);
        if (!_rampHasStart || e.Length < 0.5)
        {
            ShowWayLabels((e.X0, e.Z0, e.H0, Metres(e.H0), white));
            return;
        }
        var mid = _rampProblem != null ? RampView.InvalidColor : e.Grade > RampRules.MaxGradeOf(e) * RampSteepShare ? RampView.SteepColor : RampView.ValidColor;
        ShowWayLabels(
            (e.X0, e.Z0, e.H0, "unten " + Metres(e.H0), white),
            (e.X1, e.Z1, e.H1, "oben " + Metres(e.H1), white),
            ((e.X0 + e.X1) * 0.5, (e.Z0 + e.Z1) * 0.5, (e.H0 + e.H1) * 0.5f,
                string.Format(German, "+{0:0.0} m · {1:0} %", e.H1 - e.H0, e.Grade * 100), mid));
    }

    // ---------------------------------------------------------------- stairs

    /// <summary>Bottom, top and rise of the previewed stairs (null when no stairs are chosen; tests).</summary>
    public (float Bottom, float Top, StairsRules.LandingKind Kind)? StairsPreview { get; private set; }

    /// <summary>After the ghost of stairs was placed: their ends in numbers (status line and labels).</summary>
    void UpdateStairsInfo(int x, int z)
    {
        StairsPreview = null;
        if (!LevelRules.IsConnector(_selected) || _level != 0 || _world?.Generator is not { } gen || _session == null)
        {
            HideWayLabels();
            return;
        }
        var probe = new Building { Def = _selected.Id, X = x, Z = z, Rotation = _rotation, Level = 0 };
        Func<double, double, float> ground = (gx, gz) => gen.Height(gx, gz);
        float bottom = StairsRules.BottomOf(probe, _selected, ground);
        var landing = StairsRules.LandingOf(_session.Buildings, probe, _selected, ground, bottom, finishedOnly: false);
        StairsPreview = (bottom, landing.Top, landing.Kind);
        var f = probe.GetFootprint(_selected);
        var (fx, fz) = LevelRules.Front(_rotation);
        double bx = f.CenterX - fx * f.W * 0.5, bz = f.CenterZ - fz * f.D * 0.5, tx = f.CenterX + fx * f.W * 0.5, tz = f.CenterZ + fz * f.D * 0.5;
        var white = new Color(1f, 1f, 1f);
        if (landing.Kind == StairsRules.LandingKind.None)
        {
            ShowWayLabels((bx, bz, bottom, "unten " + Metres(bottom), white), (tx, tz, bottom, "oben: keine Kante", RampView.InvalidColor));
            return;
        }
        double run = StairsRules.Run(f, _rotation);
        float rise = landing.Top - bottom;
        var col = _problem != null ? RampView.InvalidColor : rise / run > 1.0 ? RampView.SteepColor : RampView.ValidColor;
        ShowWayLabels((bx, bz, bottom, "unten " + Metres(bottom), white), (tx, tz, landing.Top, "oben " + Metres(landing.Top), white),
            (f.CenterX, f.CenterZ, (bottom + landing.Top) * 0.5f, string.Format(German, "+{0:0.0} m · {1:0} %", rise, rise / run * 100), col));
    }

    /// <summary>Status line addition for stairs ("unten … → oben …").</summary>
    string StairsStatus()
    {
        if (StairsPreview is not { } s) return "";
        string where = s.Kind switch
        {
            StairsRules.LandingKind.Platform => "Plattform",
            StairsRules.LandingKind.Walkway => "Mauer",
            StairsRules.LandingKind.Ground => "Kante",
            _ => "",
        };
        return s.Kind == StairsRules.LandingKind.None ? "" : string.Format(German, " · unten {0:0.0} m → oben {1:0.0} m ({2}, +{3:0.0} m)", s.Bottom, s.Top, where, s.Top - s.Bottom);
    }

    // ---------------------------------------------------------------- levelling ("Planieren")

    bool _levelHasStart;
    double _levelSX, _levelSZ, _levelCX, _levelCZ;
    LevelToolRules.Mode _levelMode;
    TerrainEdit _levelEdit;
    string _levelProblem;
    bool _levelCursor;
    MeshInstance3D _levelNode;
    int _levelSeries = -1;

    /// <summary>The levelling tool is active (tests).</summary>
    public bool LevelSelected => Current == Mode.Place && WayRules.IsLevelSite(_selected);
    public bool LevelHasStart => _levelHasStart;
    public LevelToolRules.Mode LevelMode => _levelMode;
    /// <summary>The previewed area (pad at the target height) or null (tests).</summary>
    public TerrainEdit LevelPreview => _levelEdit;
    public string LevelProblem => _levelProblem;
    /// <summary>Levelling orders sent (tests).</summary>
    public int LevelsSent { get; private set; }

    /// <summary>Switches flatten / raise / lower (R; tests).</summary>
    public void NextLevelMode()
    {
        _levelMode = LevelToolRules.Next(_levelMode);
        AudioManager.Play(Sfx.UiClick);
        UpdateStatus();
    }

    public void SetLevelMode(LevelToolRules.Mode mode)
    {
        _levelMode = mode;
        UpdateStatus();
    }

    TerrainEdit MakeLevel(double ax, double az, double bx, double bz) =>
        _world?.Generator == null ? null : LevelToolRules.Make(ax, az, bx, bz, _levelMode, (x, z) => _world.Generator.Height(x, z));

    /// <summary>The local check of levelling the area between two points (lock, reach, shape, obstacles, cost); null = allowed.</summary>
    public string LevelCheck(double ax, double az, double bx, double bz) => LevelCheck(MakeLevel(ax, az, bx, bz));

    string LevelCheck(TerrainEdit e)
    {
        var def = BuildingDatabase.Get(WayRules.LevelSite);
        if (e == null || def == null || _session == null || _world == null) return BuildRules.TextNoRoom;
        if (LockOf?.Invoke(def) is { } locked) return locked;
        var p = _world.Player;
        if (p != null)
        {
            if (p.Swimming) return BuildRules.TextWater;
            double cx = (e.X0 + e.X1) * 0.5, cz = (e.Z0 + e.Z1) * 0.5;
            if (Math.Sqrt((cx - p.WorldX) * (cx - p.WorldX) + (cz - p.WorldZ) * (cz - p.WorldZ)) > RampRules.Reach) return RampRules.TextTooFar;
        }
        if (_lookup == null || _lookupField != _world.Resources)
        {
            _lookupField = _world.Resources;
            _lookup = _lookupField != null ? new ResourceFieldLookup(_lookupField) : null;
        }
        var gen = _world.Generator;
        string problem = GameAuthority.LevelProblem(e, (x, z) => gen.Height(x, z), _lookup, _session.Changes, _session.Buildings, gen.Edits);
        if (problem != null) return problem;
        if (!BuildRules.CanAfford(def, _session.Inventory, Stock)) return $"{BuildRules.TextMissing}: {BuildRules.MissingText(def, _session.Inventory, Stock)}";
        return null;
    }

    /// <summary>Sends the levelling of the area between two points if the local check allows it; null or the reason (tests, second click).</summary>
    public string PlaceLevel(double ax, double az, double bx, double bz)
    {
        if (_session?.Actions == null) return BuildRules.TextNoRoom;
        string problem = LevelCheck(ax, az, bx, bz);
        if (problem != null)
        {
            AudioManager.Play(Sfx.Denied);
            ShowProblem($"Planieren: {problem}");
            return problem;
        }
        if (!_seriesOpen)
        {
            _series++;
            _seriesOpen = true;
        }
        _levelSeries = _series;
        _session.Actions.Send(new LevelGroundCommand(ax, az, bx, bz, (int)_levelMode));
        LevelsSent++;
        return null;
    }

    public void SetLevelStart(double x, double z)
    {
        _levelHasStart = true;
        _levelSX = x;
        _levelSZ = z;
        UpdateStatus();
    }

    void UpdateLevelPreview(Vector2 screen)
    {
        double wx = 0, wz = 0;
        _levelCursor = !IsPointerOver && _world.PickGround(screen, out wx, out wz);
        if (!_levelCursor)
        {
            _levelEdit = null;
            _levelProblem = null;
            ShowLevelNode(null, true);
            HideWayLabels();
            return;
        }
        _levelCX = wx;
        _levelCZ = wz;
        _levelEdit = _levelHasStart ? MakeLevel(_levelSX, _levelSZ, wx, wz) : MakeLevel(wx, wz, wx, wz);
        _levelProblem = _levelHasStart ? LevelCheck(_levelEdit) : null;
        ShowLevelNode(_levelEdit, _levelProblem == null);
        ShowLevelLabels(_levelEdit);
    }

    void ShowLevelLabels(TerrainEdit e)
    {
        if (e == null || _world?.Generator is not { } gen)
        {
            HideWayLabels();
            return;
        }
        var (lo, hi) = LevelToolRules.Span(e, (x, z) => gen.Height(x, z));
        var col = _levelProblem != null ? RampView.InvalidColor : Math.Max(e.H0 - lo, hi - e.H0) > LevelToolRules.MaxChange * 0.8f ? RampView.SteepColor : RampView.ValidColor;
        ShowWayLabels(((e.X0 + e.X1) * 0.5, (e.Z0 + e.Z1) * 0.5, e.H0,
            string.Format(German, "Ziel {0:0.0} m · Boden {1:0.0}–{2:0.0} m", e.H0, lo, hi), col));
    }

    void LevelClick(bool repeat)
    {
        UpdateLevelPreview(PointerOverride ?? GetViewport().GetMousePosition());
        if (!_levelCursor || _levelEdit == null)
        {
            AudioManager.Play(Sfx.Denied);
            return;
        }
        if (!_levelHasStart)
        {
            SetLevelStart(_levelCX, _levelCZ);
            AudioManager.Play(Sfx.UiClick);
            return;
        }
        if (PlaceLevel(_levelSX, _levelSZ, _levelCX, _levelCZ) != null) return;
        ClearLevel();
        if (!repeat) SetMode(Mode.None);
    }

    bool CancelLevelStart()
    {
        if (!_levelHasStart) return false;
        _levelHasStart = false;
        UpdateStatus();
        return true;
    }

    void ClearLevel()
    {
        _levelHasStart = false;
        _levelEdit = null;
        _levelProblem = null;
        ShowLevelNode(null, true);
    }

    void ShowLevelNode(TerrainEdit e, bool ok)
    {
        if (e == null || _world == null || !IsInstanceValid(_world))
        {
            if (_levelNode != null && IsInstanceValid(_levelNode)) _levelNode.Visible = false;
            return;
        }
        if (_levelNode == null || !IsInstanceValid(_levelNode) || _levelNode.GetParent() != _world)
        {
            _levelNode = new MeshInstance3D { Name = "LevelPreview", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _world.AddChild(_levelNode);
        }
        _levelNode.Mesh = RampView.Plate(e, ok ? RampView.ValidColor : RampView.InvalidColor);
        _levelNode.Position = new Vector3((float)(e.X0 - _world.OriginX), 0f, (float)(e.Z0 - _world.OriginZ));
        _levelNode.Visible = true;
    }

    string LevelStatus(out bool warn)
    {
        warn = false;
        string name = $"{_selected?.Name ?? "Planieren"} ({LevelToolRules.ModeNames[(int)_levelMode]}, {KeyLabel("build_rotate")}: wechseln)";
        if (!_levelHasStart) return $"{name} · Linksklick: erste Ecke · Rechtsklick: fertig";
        if (_levelEdit == null || !_levelCursor) return $"{name} · Linksklick: zweite Ecke · Rechtsklick: zurück";
        if (_levelProblem != null)
        {
            warn = true;
            return $"{name}: {_levelProblem}";
        }
        var e = _levelEdit;
        return string.Format(German, "{0} · {1:0} × {2:0} m auf {3:0.0} m · Linksklick: planieren · Rechtsklick: zurück", name, e.X1 - e.X0, e.Z1 - e.Z0, e.H0);
    }

    /// <summary>The authority confirmed a levelling of the local player: its site counts as placed by a click (the hero works on it).</summary>
    void OnLevelEvent(TerrainEditEvent te)
    {
        if (te.Removed || te.Edit == null || te.Edit.Done || !PadRules.IsPad(te.Edit) || te.ByNetId != _actions?.LocalNetId || te.ByNetId == 0) return;
        var site = _session?.Buildings.Get(te.Edit.Site);
        if (site == null || _levelSeries < 0) return;
        PlacedByClick?.Invoke(site, _levelSeries);
    }
}
