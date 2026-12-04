using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Shows the items on conveyor belts and animates inserter arms (roadmap stage 25). The authority
/// sends belt contents only when items enter or leave a belt; in between this view moves them
/// with the same deterministic rule (ConveyorRules.Advance) from the last received state. Item
/// visuals are icon sprites attached to the building nodes of BuildingView ("Building{id}"), so
/// position, rotation and level fading come for free.
/// </summary>
public partial class ConveyorView : Node3D
{
    sealed class State
    {
        public List<BeltItem> Ref;
        public float[] Raw;
        public List<BeltItem> Base;
        public double Time;
        public Node3D Items;
        public readonly List<Sprite3D> Sprites = new();
    }

    WorldView _view;
    BuildingStore _store;
    readonly Dictionary<long, State> _states = new();
    double _now;

    public static ConveyorView For(WorldView view, BuildingStore store) => new() { Name = "Conveyors", _view = view, _store = store };

    public override void _Process(double delta)
    {
        if (_store == null || _view?.Buildings == null) return;
        _now += delta;
        var seen = new HashSet<long>();
        foreach (var b in _store.All)
        {
            bool belt = ConveyorRules.IsBelt(b), ins = !belt && ConveyorRules.IsInserter(b);
            if (!belt && !ins) continue;
            var node = _view.Buildings.GetNodeOrNull<Node3D>($"Building{b.Id}");
            if (node == null) continue;
            seen.Add(b.Id);
            if (!_states.TryGetValue(b.Id, out var st))
            {
                st = new State();
                _states[b.Id] = st;
            }
            if (st.Items == null || !IsInstanceValid(st.Items) || st.Items.GetParent() != node)
            {
                st.Items = new Node3D { Name = "BeltItems" };
                node.AddChild(st.Items);
                st.Sprites.Clear();
            }
            if (Changed(st, b.Belt))
            {
                st.Ref = b.Belt;
                st.Raw = b.Belt?.Select(i => i.Progress).ToArray() ?? System.Array.Empty<float>();
                st.Base = b.Belt?.Select(i => i.Clone()).ToList() ?? new List<BeltItem>();
                st.Time = _now;
            }
            if (belt) ShowBelt(st);
            else ShowInserter(st, node);
        }
        foreach (var id in _states.Keys.Where(id => !seen.Contains(id)).ToList()) _states.Remove(id);
    }

    static bool Changed(State st, List<BeltItem> items)
    {
        if (!ReferenceEquals(st.Ref, items) || st.Raw == null) return true;
        int n = items?.Count ?? 0;
        if (n != st.Raw.Length) return true;
        for (int i = 0; i < n; i++)
            if (items[i].Progress != st.Raw[i]) return true;
        return false;
    }

    void ShowBelt(State st)
    {
        var items = st.Base.Select(i => i.Clone()).ToList();
        ConveyorRules.Advance(items, (float)((_now - st.Time) * ConveyorRules.Speed));
        Sprites(st, items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var s = st.Sprites[i];
            SetIcon(s, items[i].Item);
            s.Position = new Vector3(0, ConveyorModels.BeltTop + 0.14f, 0.5f - items[i].Progress);
        }
    }

    void ShowInserter(State st, Node3D node)
    {
        var arm = node.GetNodeOrNull<Node3D>("Model/Arm");
        float t = st.Base.Count == 0 ? 1f : Mathf.Clamp((float)(_now - st.Time) / ConveyorRules.InserterSeconds, 0f, 1f);
        // Swing from the back (angle π) to the front (0) while carrying, then rest at the front.
        float angle = Mathf.Pi * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.6f)));
        if (arm != null) arm.Rotation = new Vector3(0, angle, 0);
        bool carrying = st.Base.Count > 0 && t < 0.62f;
        Sprites(st, carrying ? 1 : 0);
        if (!carrying) return;
        SetIcon(st.Sprites[0], st.Base[0].Item);
        st.Sprites[0].Position = new Vector3(-Mathf.Sin(angle) * ConveyorModels.ArmLength, ConveyorModels.HandY - 0.12f, -Mathf.Cos(angle) * ConveyorModels.ArmLength);
    }

    void Sprites(State st, int n)
    {
        while (st.Sprites.Count < n)
        {
            var s = new Sprite3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                Shaded = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            st.Items.AddChild(s);
            st.Sprites.Add(s);
        }
        for (int i = 0; i < st.Sprites.Count; i++) st.Sprites[i].Visible = i < n;
    }

    static void SetIcon(Sprite3D s, string item)
    {
        if (s.HasMeta("item") && (string)s.GetMeta("item") == item) return;
        s.SetMeta("item", item ?? "");
        var tex = GameData.Icon(item);
        s.Texture = tex;
        s.PixelSize = tex == null ? 0.004f : 0.3f / Mathf.Max(1, tex.GetWidth());
    }
}
