using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.13: what the selected workers do. For every selected worker (at most <see cref="MaxTargetLines"/>) a thin
/// dashed line runs from it to its target – the tree or rock, the site, the workplace, the pile, the store it
/// carries to, the goal of a walk – with a ring on the target, and a small label above the target says what it
/// is ("Baum fällen", "Stein abbauen", "Feld bestellen", "Bauen", "Tragen zum Lager", "Arbeitet in Mühle",
/// "In der Mine"; units on the same target share one label with a count; idle ones get "untätig" above their
/// head). Local UI only, from the synced unit state (order, target, node, goal, carrying, activity): targets are
/// worked out four times a second, the lines follow the units every frame (one ImmediateMesh).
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
        var groups = new Dictionary<(int, int, string), (Vector3 At, int Count, string Text)>();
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
            var key = ((int)MathF.Round(at.X), (int)MathF.Round(at.Z), t.Text);
            groups[key] = groups.TryGetValue(key, out var g) ? (g.At, g.Count + 1, g.Text) : (at, 1, t.Text);
        }
        int i = 0;
        foreach (var g in groups.Values)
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
        if (u.Activity == UnitActivity.Inside && b != null)
        {
            SetBuilding(t, b, "In der Mine", ColStone);
            return t;
        }
        switch (u.Order)
        {
            case UnitOrder.Move:
                SetPoint(t, u.GoalX, u.GoalZ, "Unterwegs", ColMove, 0.5f);
                break;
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
                if (b != null) SetBuilding(t, b, "Bauen", ColBuild);
                break;
            case UnitOrder.Haul:
                if (u.Delivering || u.CarryCount > 0) SetDropOff(t, u, "Tragen zum Lager");
                else SetPoint(t, u.GoalX, u.GoalZ, "Aufsammeln", ColCarry, 0.6f);
                break;
            case UnitOrder.Work:
                if (b != null)
                {
                    var def = BuildingDatabase.Get(b.Def);
                    string text = b.Def == FoodRules.Field ? "Feld bestellen" : MineRules.IsMine(def) ? "Arbeitet in der Mine" : $"Arbeitet in {def?.Name ?? b.Def}";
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
        if (u.Resting)
        {
            // 0.13: waiting at a full store counts as idle for the player (UnitRules.CountsAsIdle).
            t.Text = u.IsIdle || t.Text == "untätig" ? UnitRules.TextWaitingFull : $"{t.Text} ({UnitRules.TextWaitingFull})";
            t.Color = ColIdle;
        }
        if (WorkerFoodRules.Applies(u)) // 0.15 worker food (src/Game/WorkerFood.cs)
        {
            if (u.FoodTrip) SetDropOff(t, u, WorkerFoodRules.TextFetching);
            else if (WorkerFoodRules.IsStarving(u) && WorkerFoodRules.MayFetch(u.Order))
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
