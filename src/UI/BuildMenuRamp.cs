using System;
using System.Globalization;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

// 0.14 "Rampe graben" in the build menu: the card "Rampe" (tab "Wege") does not place a footprint. The first
// left click sets one end (usually the bottom), the second the other end; meanwhile a ribbon shows the ramp's
// future surface between the start and the cursor (green = allowed, red = blocked) and the status line its
// length, height and grade or why it cannot be dug (same check as the authority: GameAuthority.RampProblem).
// The second click sends a PlaceRampCommand; the confirmed site counts as placed by a click, so the hero
// walks there and builds it (Main.OnPlacedByClick). A right click drops the start point, a second one leaves.
public partial class BuildMenu
{
    bool _rampHasStart;
    double _rampSX, _rampSZ;
    TerrainEdit _rampEdit;
    string _rampProblem;
    bool _rampCursor;
    MeshInstance3D _rampNode;
    TerrainEdit _rampNodeEdit;
    bool _rampNodeOk;
    Color _rampNodeColor;
    /// <summary>0.37: above this share of the steepest grade the preview turns yellow (steep but allowed).</summary>
    const double RampSteepShare = 0.8;
    /// <summary>Series of the last ramp sent (the hero builds the confirmed site).</summary>
    int _rampSeries = -1;

    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

    /// <summary>The ramp tool is active (the ramp card is chosen).</summary>
    public bool RampSelected => Current == Mode.Place && RampRules.IsRamp(_selected);
    /// <summary>The ramp under the cursor (oriented bottom → top) or null (tests).</summary>
    public TerrainEdit RampPreview => _rampEdit;
    /// <summary>Why the previewed ramp cannot be dug (null = allowed; tests).</summary>
    public string RampProblem => _rampProblem;
    /// <summary>Ramps sent to the authority (tests).</summary>
    public int RampsSent { get; private set; }

    /// <summary>The local check of a ramp between two points: lock, figure, reach, shape, obstacles, cost. Null = allowed.</summary>
    public string RampCheck(double ax, double az, double bx, double bz) => RampCheck(MakeRamp(ax, az, bx, bz), out _);

    /// <summary>0.37: the chosen ramp type (earth or stone ramp).</summary>
    BuildingDef RampDef => RampRules.IsRamp(_selected) ? _selected : BuildingDatabase.Get(RampRules.SiteDef);

    TerrainEdit MakeRamp(double ax, double az, double bx, double bz) =>
        _world?.Generator == null ? null : RampRules.Make(ax, az, bx, bz, (x, z) => _world.Generator.Height(x, z), RampDef);

    string RampCheck(TerrainEdit e, out SpotInfo info)
    {
        info = new SpotInfo(true);
        var def = RampDef;
        if (e == null || def == null || _session == null || _world == null) return BuildRules.TextNoRoom;
        if (LockOf?.Invoke(def) is { } locked) return locked;
        var (sx, sz) = RampRules.SiteOrigin(e, def);
        if (!Reachable(Footprint.Of(def, sx, sz, 0))) return BuildRules.TextTooFar; // 0.49
        if (_lookup == null || _lookupField != _world.Resources)
        {
            _lookupField = _world.Resources;
            _lookup = _lookupField != null ? new ResourceFieldLookup(_lookupField) : null;
        }
        var gen = _world.Generator;
        string problem = GameAuthority.RampProblem(e, (x, z) => gen.Height(x, z), _lookup, _session.Changes, _session.Buildings, gen.Edits, info)
            ?? HomeClanRules.LandProblem(_session.Teams, _session.Buildings, VillageRules.LocalTeam, (e.X0 + e.X1) * 0.5, (e.Z0 + e.Z1) * 0.5); // 0.49
        if (problem != null) return problem;
        if (!BuildRules.CanAfford(def, _session.Inventory, Stock)) return $"{BuildRules.TextMissing}: {BuildRules.MissingText(def, _session.Inventory, Stock)}";
        return null;
    }

    /// <summary>Sends a ramp between two points if the local check allows it; returns null or the reason (nothing sent). Tests and the second click.</summary>
    public string PlaceRamp(double ax, double az, double bx, double bz)
    {
        if (_session?.Actions == null) return BuildRules.TextNoRoom;
        string problem = RampCheck(ax, az, bx, bz);
        if (problem != null)
        {
            AudioManager.Play(Sfx.Denied);
            ShowProblem($"Rampe: {problem}");
            return problem;
        }
        if (!_seriesOpen)
        {
            _series++;
            _seriesOpen = true;
        }
        _rampSeries = _series;
        var def = RampDef;
        _session.Actions.Send(new PlaceRampCommand(ax, az, bx, bz, def?.Id == RampRules.SiteDef ? null : def?.Id)); // 0.37: stone ramp
        RampsSent++;
        return null;
    }

    /// <summary>Sets the first end of the ramp (the first click; tests).</summary>
    public void SetRampStart(double x, double z)
    {
        _rampHasStart = true;
        _rampSX = x;
        _rampSZ = z;
        UpdateStatus();
    }

    /// <summary>Every frame in ramp mode: the ribbon between the start (or the cursor alone) and the cursor.</summary>
    void UpdateRampPreview(Vector2 screen)
    {
        double wx = 0, wz = 0;
        _rampCursor = !IsPointerOver && _world.PickGround(screen, out wx, out wz);
        if (!_rampCursor)
        {
            _rampEdit = null;
            _rampProblem = null;
            _spot = null;
            ShowRampNode(null, true);
            HideWayLabels(); // 0.37
            return;
        }
        if (!_rampHasStart)
        {
            _rampEdit = MakeRamp(wx, wz, wx, wz);
            _rampProblem = null;
            _spot = null;
            ShowRampNode(_rampEdit, true);
            ShowRampLabels(_rampEdit); // 0.37
            return;
        }
        _rampEdit = MakeRamp(_rampSX, _rampSZ, wx, wz);
        _rampProblem = RampCheck(_rampEdit, out _spot);
        ShowRampNode(_rampEdit, _rampProblem == null);
        ShowRampLabels(_rampEdit); // 0.37: heights at both ends and the rise (BuildMenuWays.cs)
    }

    /// <summary>A left click in ramp mode: first the start point, then the ramp is sent (Shift: the tool stays chosen).</summary>
    void RampClick(bool repeat)
    {
        UpdateRampPreview(PointerOverride ?? GetViewport().GetMousePosition());
        if (!_rampCursor || _rampEdit == null)
        {
            AudioManager.Play(Sfx.Denied);
            return;
        }
        if (!_rampHasStart)
        {
            SetRampStart(_rampEdit.X0, _rampEdit.Z0);
            AudioManager.Play(Sfx.UiClick);
            return;
        }
        var e = _rampEdit;
        if (PlaceRamp(e.X0, e.Z0, e.X1, e.Z1) != null) return;
        ClearRamp();
        if (!repeat) SetMode(Mode.None);
    }

    /// <summary>Right click in ramp mode: drops the start point (true) or does nothing (false: leave the mode).</summary>
    bool CancelRampStart()
    {
        if (!_rampHasStart) return false;
        _rampHasStart = false;
        UpdateStatus();
        return true;
    }

    void ClearRamp()
    {
        _rampHasStart = false;
        _rampEdit = null;
        _rampProblem = null;
        ShowRampNode(null, true);
        HideWayLabels(); // 0.37
    }

    void ShowRampNode(TerrainEdit e, bool ok)
    {
        if (e == null || _world == null || !IsInstanceValid(_world))
        {
            if (_rampNode != null && IsInstanceValid(_rampNode)) _rampNode.Visible = false;
            return;
        }
        if (_rampNode == null || !IsInstanceValid(_rampNode) || _rampNode.GetParent() != _world)
        {
            _rampNode = new MeshInstance3D { Name = "RampPreview", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _world.AddChild(_rampNode);
            _rampNodeEdit = null;
        }
        var color = !ok ? RampView.InvalidColor : e.Grade > RampRules.MaxGradeOf(e) * RampSteepShare ? RampView.SteepColor : RampView.ValidColor; // 0.37: yellow when steep
        bool same = _rampNodeEdit != null && ok == _rampNodeOk && _rampNodeColor == color && Math.Abs(_rampNodeEdit.X0 - e.X0) < 0.05 && Math.Abs(_rampNodeEdit.Z0 - e.Z0) < 0.05
                    && Math.Abs(_rampNodeEdit.X1 - e.X1) < 0.05 && Math.Abs(_rampNodeEdit.Z1 - e.Z1) < 0.05;
        if (!same)
        {
            _rampNode.Mesh = RampView.Ribbon(e, color);
            _rampNodeEdit = e;
            _rampNodeOk = ok;
            _rampNodeColor = color;
        }
        _rampNode.Position = new Vector3((float)(e.X0 - _world.OriginX), 0f, (float)(e.Z0 - _world.OriginZ));
        _rampNode.Visible = true;
    }

    /// <summary>Status line text in ramp mode.</summary>
    string RampStatus(out bool warn)
    {
        warn = false;
        string name = _selected?.Name ?? "Rampe";
        if (!_rampHasStart) return $"{name} · Linksklick: Fuß der Rampe (unten) setzen · Rechtsklick: fertig";
        if (_rampEdit == null || !_rampCursor) return $"{name} · Linksklick: oberes Ende setzen · Rechtsklick: zurück";
        if (_rampProblem != null)
        {
            warn = true;
            return $"{name}: {_rampProblem}";
        }
        var e = _rampEdit;
        // 0.37: the heights at both ends too (also shown at the ends in the world).
        return string.Format(German, "{0} · unten {4:0.0} m → oben {5:0.0} m · {1:0} m lang, {2:0.0} m hoch, Steigung {3:0} % (höchstens {6:0} %) · Linksklick: graben · Rechtsklick: zurück",
            name, e.Length, e.H1 - e.H0, e.Grade * 100, e.H0, e.H1, RampRules.MaxGradeOf(e) * 100);
    }

    /// <summary>The authority confirmed a ramp of the local player: its site counts as placed by a click (the hero builds it).</summary>
    void OnRampEvent(TerrainEditEvent te)
    {
        if (te.Removed || te.Edit == null || te.Edit.Done || PadRules.IsPad(te.Edit) || te.ByNetId != _actions?.LocalNetId || te.ByNetId == 0) return; // 0.37: levelling: OnLevelEvent
        var site = _session?.Buildings.Get(te.Edit.Site);
        if (site == null || _rampSeries < 0) return;
        PlacedByClick?.Invoke(site, _rampSeries);
    }
}
