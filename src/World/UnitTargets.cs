using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.13: what the selected workers do. For every selected worker (at most <see cref="MaxTargetLines"/>) a thin
/// dashed line runs from it to its target – the tree or rock, the site, the workplace, the pile, the store it
/// carries to, the goal of a walk – with a ring on the target, and a small label above the target says what it
/// is ("Baum fällen", "Stein abbauen", "Feld bestellen", "Bauen", "Tragen zum Lager", "Arbeitet in Mühle",
/// "In der Mine"; units on the same target share one label with a count; idle ones get "untätig" above their
/// head). Local UI only, from the synced unit state (order, target, node, goal, carrying, activity): targets are
/// worked out four times a second, the lines follow the units every frame (one ImmediateMesh).
/// <para>0.33 (playtest: "the soldiers' labels overlap when they stand together"): units without a target point
/// (soldiers "bewacht" / "kämpft" / "Patrouille", idle workers) standing within <see cref="LabelClusterRadius"/> m of
/// each other share one label ("6× bewacht") over the group; every frame labels that would overlap on screen are
/// stacked upwards (<see cref="PlaceLabels"/>), and labels fade out with the distance to the camera.</para>
/// </summary>
public partial class UnitView
{
    /// <summary>Most selected units with a target line.</summary>
    public const int MaxTargetLines = 50;
    /// <summary>Most activity labels at a time.</summary>
    public const int MaxTargetLabels = 16;

    sealed class TargetInfo
    {
        public bool HasPoint;
        public Vector3 Point;
        public string Text;
        public Color Color;
        public float Ring;
    }

    MeshInstance3D _targetLines;
    ImmediateMesh _targetMesh;
    readonly List<Label3D> _targetLabels = new();
    readonly List<Vector3> _labelAnchors = new();
    /// <summary>0.33: units without a target point within this distance (m) share one label.</summary>
    public const float LabelClusterRadius = 4f;
    /// <summary>0.33: labels fade out between these distances to the camera (m).</summary>
    public const float LabelFadeFrom = 55f, LabelFadeTo = 85f;
    /// <summary>0.33: screen rectangles of the labels placed in the last frame (tests) and how many pairs overlap.</summary>
    public List<Rect2> TargetLabelRects { get; } = new();
    public int TargetLabelOverlaps { get; private set; }

    sealed class LabelGroup
    {
        public Vector3 At, Sum;
        public int Count;
        public string Text;
        public bool Point;
    }
    readonly Dictionary<long, TargetInfo> _targets = new();
    double _targetRefresh;

    /// <summary>Lines drawn in the last frame (tests).</summary>
    public int TargetLinesShown { get; private set; }
    /// <summary>Texts of the labels shown in the last refresh (tests).</summary>
    public List<string> TargetLabelTexts { get; } = new();

    /// <summary>The activity text of a unit as the target overlay shows it (tests).</summary>
    public string TargetText(long id) => _targets.TryGetValue(id, out var t) ? t.Text : null;

    static readonly Color ColWood = new(0.55f, 0.95f, 0.45f), ColStone = new(0.75f, 0.8f, 0.9f), ColBuild = new(1f, 0.75f, 0.3f),
        ColWork = new(1f, 0.92f, 0.45f), ColCarry = new(0.5f, 0.8f, 1f), ColMove = new(0.95f, 0.95f, 0.95f), ColIdle = new(1f, 0.55f, 0.45f);

    void ProcessTargets(double delta)
    {
        if (_targetLines == null)
        {
            _targetMesh = new ImmediateMesh();
            _targetLines = new MeshInstance3D
            {
                Name = "TargetLines",
                Mesh = _targetMesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    VertexColorUseAsAlbedo = true,
                    NoDepthTest = true,
                },
            };
            AddChild(_targetLines);
        }
        _targetMesh.ClearSurfaces();
        TargetLinesShown = 0;
        ProcessOrderNotes(delta); // UnitOrderNotes.cs
        bool active = _selected.Count > 0 && _view.Player is { } pl && pl.InputEnabled;
        if (!active)
        {
            if (_targets.Count > 0) _targets.Clear();
            HideLabels(0);
            return;
        }
        _targetRefresh -= delta;
        if (_targetRefresh <= 0)
        {
            _targetRefresh = 0.25;
            RefreshTargets();
        }
        bool begun = false;
        int n = 0;
        foreach (long id in _selected)
        {
            if (n >= MaxTargetLines) break;
            if (!_targets.TryGetValue(id, out var t) || !t.HasPoint || !_shown.TryGetValue(id, out var s) || !s.Visible) continue;
            if (!begun)
            {
                _targetMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
                begun = true;
            }
            DashedLine(s.Pos + new Vector3(0, 0.15f, 0), t.Point + new Vector3(0, 0.15f, 0), t.Color);
            n++;
        }
        // One ring per distinct target.
        if (n > 0)
        {
            var rings = new HashSet<(int, int)>();
            int m = 0;
            foreach (long id in _selected)
            {
                if (m++ >= MaxTargetLines) break;
                if (!_targets.TryGetValue(id, out var t) || !t.HasPoint || !rings.Add(((int)MathF.Round(t.Point.X * 2), (int)MathF.Round(t.Point.Z * 2)))) continue;
                Ring(t.Point + new Vector3(0, 0.12f, 0), t.Ring, t.Color);
            }
        }
        if (begun) _targetMesh.SurfaceEnd();
        TargetLinesShown = n;
        PlaceLabels();
    }

    /// <summary>
    /// 0.33: places the shown labels at their anchors and pushes overlapping ones up on screen (along the camera's up
    /// axis, so the shift is the same in pixels at any distance); fades them with the distance to the camera.
    /// </summary>
    void PlaceLabels()
    {
        TargetLabelRects.Clear();
        TargetLabelOverlaps = 0;
        var cam = _view.Rig?.Camera;
        if (cam == null) return;
        float vh = GetViewport().GetVisibleRect().Size.Y;
        float tanHalf = Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
        var camXf = cam.GlobalTransform;
        var up = camXf.Basis.Y.Normalized();
        var inv = camXf.AffineInverse();
        var font = ThemeDB.FallbackFont;
        var items = new List<(int I, Vector2 Screen, Vector2 Size, float Depth)>();
        for (int i = 0; i < _labelAnchors.Count && i < _targetLabels.Count; i++)
        {
            var l = _targetLabels[i];
            if (!l.Visible) continue;
            var a = _labelAnchors[i];
            float dist = a.DistanceTo(cam.GlobalPosition);
            float alpha = Mathf.Clamp(1f - (dist - LabelFadeFrom) / (LabelFadeTo - LabelFadeFrom), 0f, 1f);
            l.Modulate = new Color(1f, 0.97f, 0.85f, alpha);
            l.OutlineModulate = new Color(0f, 0f, 0f, 0.85f * alpha);
            l.Position = a;
            float depth = -(inv * a).Z;
            if (alpha <= 0.02f || depth <= 0.1f || cam.IsPositionBehind(a)) continue;
            // FixedSize: label pixels × PixelSize × depth metres → on screen PixelSize × vh / (2 tan(fov/2)) pixels per label pixel.
            float k = l.PixelSize * vh / (2f * tanHalf);
            var size = (font.GetStringSize(L.T(l.Text), HorizontalAlignment.Left, -1, l.FontSize) + new Vector2(l.OutlineSize, l.OutlineSize)) * k;
            items.Add((i, cam.UnprojectPosition(a), size, depth));
        }
        items.Sort((x, y) => y.Screen.Y.CompareTo(x.Screen.Y)); // lowest on screen keeps its place, the others move up
        foreach (var it in items)
        {
            var rect = new Rect2(it.Screen - it.Size * 0.5f, it.Size);
            for (int tries = 0; tries < 10; tries++)
            {
                int hit = TargetLabelRects.FindIndex(r => r.Intersects(rect));
                if (hit < 0) break;
                rect.Position = new Vector2(rect.Position.X, TargetLabelRects[hit].Position.Y - rect.Size.Y - 2f);
            }
            float shift = it.Screen.Y - it.Size.Y * 0.5f - rect.Position.Y;
            if (shift > 0.5f) _targetLabels[it.I].Position = _labelAnchors[it.I] + up * (shift * it.Depth * 2f * tanHalf / vh);
            TargetLabelRects.Add(rect);
        }
        for (int i = 0; i < TargetLabelRects.Count; i++)
            for (int j = i + 1; j < TargetLabelRects.Count; j++)
                if (TargetLabelRects[i].Intersects(TargetLabelRects[j])) TargetLabelOverlaps++;
    }

    void DashedLine(Vector3 a, Vector3 b, Color c)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 0.05f) return;
        var dir = d / len;
        const float dash = 0.55f, gap = 0.35f;
        var col = new Color(c, 0.85f);
        for (float t = 0; t < len; t += dash + gap)
        {
            float e = Mathf.Min(len, t + dash);
            _targetMesh.SurfaceSetColor(col);
            _targetMesh.SurfaceAddVertex(a + dir * t);
            _targetMesh.SurfaceSetColor(col);
            _targetMesh.SurfaceAddVertex(a + dir * e);
        }
    }

    void Ring(Vector3 c, float r, Color col)
    {
        const int seg = 20;
        var cc = new Color(col, 0.95f);
        for (int i = 0; i < seg; i++)
        {
            float a0 = i * Mathf.Tau / seg, a1 = (i + 1) * Mathf.Tau / seg;
            _targetMesh.SurfaceSetColor(cc);
            _targetMesh.SurfaceAddVertex(c + new Vector3(Mathf.Cos(a0) * r, 0, Mathf.Sin(a0) * r));
            _targetMesh.SurfaceSetColor(cc);
            _targetMesh.SurfaceAddVertex(c + new Vector3(Mathf.Cos(a1) * r, 0, Mathf.Sin(a1) * r));
        }
    }

    /// <summary>Works out target and activity of the selected units (four times a second) and places the labels.</summary>
    void RefreshTargets()
    {
        _targets.Clear();
        TargetLabelTexts.Clear();
        var groups = new List<LabelGroup>();
        int n = 0;
        foreach (long id in _selected)
        {
            if (n++ >= MaxTargetLines) break;
            var u = _store.Get(id);
            if (u == null) continue;
            var t = TargetOf(u);
            _targets[id] = t;
            Vector3 at;
            if (t.HasPoint) at = t.Point + new Vector3(0, 1.6f, 0);
            else if (_shown.TryGetValue(id, out var s) && s.Visible) at = s.Pos + new Vector3(0, 1.75f, 0);
            else continue;
            // Same target: one label (as before); 0.33: no target point (over the heads): one label per group of neighbours.
            LabelGroup g = null;
            foreach (var o in groups)
            {
                if (o.Text != t.Text || o.Point != t.HasPoint) continue;
                bool near = t.HasPoint
                    ? MathF.Round(o.At.X) == MathF.Round(at.X) && MathF.Round(o.At.Z) == MathF.Round(at.Z)
                    : new Vector2(o.At.X - at.X, o.At.Z - at.Z).Length() <= LabelClusterRadius;
                if (!near) continue;
                g = o;
                break;
            }
            if (g == null) groups.Add(new LabelGroup { At = at, Sum = at, Count = 1, Text = t.Text, Point = t.HasPoint });
            else
            {
                g.Count++;
                g.Sum += at;
                if (!g.Point) g.At = new Vector3(g.Sum.X / g.Count, Mathf.Max(g.At.Y, at.Y), g.Sum.Z / g.Count);
            }
        }
        int i = 0;
        _labelAnchors.Clear();
        foreach (var g in groups)
        {
            if (i >= MaxTargetLabels) break;
            if (i >= _targetLabels.Count)
            {
                var l = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    NoDepthTest = true,
                    FixedSize = true,
                    PixelSize = 0.0011f,
                    FontSize = 22,
                    OutlineSize = 6,
                    Modulate = new Color(1f, 0.97f, 0.85f),
                    OutlineModulate = new Color(0, 0, 0, 0.85f),
                };
                AddChild(l);
                _targetLabels.Add(l);
            }
            var label = _targetLabels[i++];
            label.Text = g.Count > 1 ? $"{g.Count}× {g.Text}" : g.Text;
            label.Position = g.At;
            label.Visible = true;
            _labelAnchors.Add(g.At);
            TargetLabelTexts.Add(label.Text);
        }
        HideLabels(i);
    }

    void HideLabels(int from)
    {
        for (int i = from; i < _targetLabels.Count; i++)
            if (_targetLabels[i].Visible) _targetLabels[i].Visible = false;
    }

    /// <summary>Target point and activity text of a unit from its synced state.</summary>
    TargetInfo TargetOf(Unit u)
    {
        var t = new TargetInfo { Text = "untätig", Color = ColIdle, Ring = 0.6f };
        if (MilitaryRules.IsSoldier(u) && u.Order is UnitOrder.Idle or UnitOrder.Patrol) // 0.30 military: guarding, fighting or patrolling, never "untätig"
        {
            t.Text = u.Activity == UnitActivity.Work ? "kämpft" : u.Order == UnitOrder.Patrol ? "Patrouille" : "bewacht";
            return t;
        }
        var buildings = _view.Session?.Buildings;
        Building b = u.Target != 0 ? buildings?.Get(u.Target) : null;
        if (u.Home != 0 && buildings?.Get(u.Home) is { } home) // 0.34: on the way home or asleep (GameAuthority.Sleep.cs)
        {
            SetBuilding(t, home, SleepRules.Text(u), ColMove);
            return t;
        }
        if (u.Activity == UnitActivity.Inside && b != null)
        {
            SetBuilding(t, b, DisplayTexts.InsideText(BuildingDatabase.Get(b.Def)), ColStone); // 0.36: "Im Turm", "In der Mühle" … by building type
            return t;
        }
        switch (u.Order)
        {
            case UnitOrder.Move:
                SetPoint(t, u.GoalX, u.GoalZ, "Unterwegs", ColMove, 0.5f);
                break;
            case UnitOrder.Work when UnitRules.Fells(u):
            case UnitOrder.Gather:
                if (u.Delivering || u.Fetching || u.NoDropOff)
                {
                    SetDropOff(t, u, u.Fetching ? "Holt Werkzeug" : "Tragen zum Lager");
                    break;
                }
                string what = u.GatherKind == ResourceKind.Rock ? "Stein abbauen" : "Baum fällen";
                var col = u.GatherKind == ResourceKind.Rock ? ColStone : ColWood;
                if (u.Node is { } nid && _view.Resources?.Get(nid) is { } node) SetPoint(t, node.X, node.Z, what, col, node.ReachRadius + 0.5f, node.Ground);
                else SetPoint(t, u.GoalX, u.GoalZ, what, col, 0.8f);
                break;
            case UnitOrder.Build:
                if (b != null && MilitaryRules.IsSoldier(u)) SetBuilding(t, b, "Greift an", new Color(0.9f, 0.2f, 0.15f)); // 0.33: the Rammbock
                else if (b != null) SetBuilding(t, b, "Bauen", ColBuild);
                else if (ConquestRules.IsSiegeTarget(u.Target) && ConquestView.TargetInfo(_view, _view.Session, u.Target, out double sx, out double sz, out float ring, out string st))
                    SetPoint(t, sx, sz, st, new Color(0.9f, 0.2f, 0.15f), ring); // 0.34: camps and settlements
                break;
            case UnitOrder.Haul:
                if (u.Delivering || u.CarryCount > 0) SetDropOff(t, u, "Tragen zum Lager");
                else SetPoint(t, u.GoalX, u.GoalZ, "Aufsammeln", ColCarry, 0.6f);
                break;
            case UnitOrder.Work:
                if (b != null)
                {
                    var def = BuildingDatabase.Get(b.Def);
                    string text = u.WaitReason != null ? $"Wartet: {u.WaitReason}" : b.Def == FoodRules.Field ? "Feld bestellen" : MineRules.IsMine(def) ? "Arbeitet in der Mine" : $"Arbeitet in {def?.Name ?? b.Def}";
                    SetBuilding(t, b, text, ColWork);
                }
                break;
            case UnitOrder.Carry:
                if (u.CarryCount > 0)
                {
                    if (b != null) SetBuilding(t, b, $"Tragen zu {BuildingDatabase.Get(b.Def)?.Name ?? b.Def}", ColCarry);
                    else SetDropOff(t, u, "Tragen zum Lager");
                }
                else
                {
                    var src = u.Source != 0 ? buildings?.Get(u.Source) : null;
                    string item = u.Want != null ? ItemDatabase.NameOf(u.Want) : "Waren";
                    if (src != null) SetBuilding(t, src, $"Holt {item}", ColCarry);
                    else SetDropOff(t, u, $"Holt {item}");
                }
                break;
            case UnitOrder.Attack: // 0.14
                if (_store.Get(u.Target) is { } enemy) SetPoint(t, enemy.X, enemy.Z, "Kämpft", new Color(0.9f, 0.2f, 0.15f), 0.7f);
                else t.Text = "Kämpft";
                break;
            case UnitOrder.Flee: // 0.14
                SetPoint(t, u.GoalX, u.GoalZ, u.Want == "alarm" ? "Alarm: zum Dorfzentrum" : "Flieht", new Color(0.95f, 0.75f, 0.2f), 0.6f);
                break;
        }
        if (UnitRules.WaitsAtFullStore(u)) // 0.49: only then; without fitting work the reason below says so
        {
            // 0.13: waiting at a full store counts as idle for the player (UnitRules.CountsAsIdle).
            t.Text = u.IsIdle || t.Text == "untätig" ? UnitRules.TextWaitingFull : $"{t.Text} ({UnitRules.TextWaitingFull})";
            t.Color = ColIdle;
        }
        else if (!string.IsNullOrEmpty(u.WaitReason) && u.Order is UnitOrder.Move or UnitOrder.Gather or UnitOrder.Build or UnitOrder.Haul && !t.Text.Contains(u.WaitReason))
            t.Text += $" – {u.WaitReason}"; // why he does nothing (OrderReasons, WaitReasons); 0.54: an idle one says it in the panel only
        if (WorkerFoodRules.Applies(u)) // 0.15 worker food (src/Game/WorkerFood.cs)
        {
            if (u.FoodTrip) SetDropOff(t, u, WorkerFoodRules.TextFetching);
            else if (WorkerFoodRules.IsStarving(u) && u.WaitReason == WaitReasons.Starving)
            {
                t.Text = WorkerFoodRules.TextStarving;
                t.Color = new Color(1f, 0.45f, 0.4f);
            }
            else if (WorkerFoodRules.IsHungry(u)) t.Text += $" ({WorkerFoodRules.TextHungry})";
        }
        return t;
    }

    void SetPoint(TargetInfo t, double x, double z, string text, Color c, float ring, float? ground = null)
    {
        t.HasPoint = true;
        float y = ground ?? Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), -0.5f);
        t.Point = new Vector3((float)(x - _view.OriginX), y, (float)(z - _view.OriginZ));
        t.Text = text;
        t.Color = c;
        t.Ring = ring;
    }

    void SetBuilding(TargetInfo t, Building b, string text, Color c)
    {
        var f = b.GetFootprint();
        SetPoint(t, f.CenterX, f.CenterZ, text, c, (float)Math.Max(f.W, f.D) * 0.5f + 0.4f);
    }

    void SetDropOff(TargetInfo t, Unit u, string text)
    {
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var b in _view.Session?.Buildings?.All ?? (IEnumerable<Building>)Array.Empty<Building>())
        {
            if (b.Construction != null || VillageRules.TeamOf(b) != u.Team || !VillageRules.IsDropOff(BuildingDatabase.Get(b.Def))) continue;
            double d = b.GetFootprint().DistanceTo(u.X, u.Z);
            if (d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        if (best != null) SetBuilding(t, best, text, ColCarry);
        else
        {
            t.Text = text;
            t.Color = ColCarry;
        }
    }
}
