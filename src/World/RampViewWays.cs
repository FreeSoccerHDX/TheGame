using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37 "Wege und Ebenen" in the ramp view: the see-through plate of a planned levelling (and the build menu's
// levelling preview, Plate), and the paving of finished stone ramps: grey slabs on the ramp's surface with a stone
// kerb on both edges, so a stone ramp looks built rather than dug.
public partial class RampView
{
    readonly Dictionary<long, (MeshInstance3D Node, TerrainEdit Edit)> _paving = new();
    bool _pavingStale = true;

    /// <summary>Finished stone ramps showing their paving (tests).</summary>
    public int PavedCount => _paving.Count;

    static readonly Color Slab = new(0.62f, 0.61f, 0.58f), SlabDark = new(0.52f, 0.51f, 0.49f), Kerb = new(0.44f, 0.43f, 0.41f);

    void PlacePaving()
    {
        if (_view == null) return;
        if (_pavingStale)
        {
            _pavingStale = false;
            var done = new Dictionary<long, TerrainEdit>();
            foreach (var e in _store?.All ?? new List<TerrainEdit>())
                if (e.Done && e.Kind == RampRules.Kind && e.Style == WayRules.StyleStone) done[e.Id] = e;
            foreach (var id in new List<long>(_paving.Keys))
            {
                if (done.TryGetValue(id, out var e) && ReferenceEquals(e, _paving[id].Edit)) continue;
                _paving[id].Node.QueueFree();
                _paving.Remove(id);
            }
            foreach (var (id, e) in done)
            {
                if (_paving.ContainsKey(id)) continue;
                var node = new MeshInstance3D { Name = $"Paving_{id}", Mesh = Paving(e) };
                AddChild(node);
                _paving[id] = (node, e);
            }
        }
        foreach (var (node, e) in _paving.Values) node.Position = new Vector3((float)(e.X0 - _view.OriginX), 0f, (float)(e.Z0 - _view.OriginZ));
    }

    /// <summary>Slabs and kerbs of a stone ramp, relative to its bottom end (X0, Z0).</summary>
    public static ArrayMesh Paving(TerrainEdit e)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(WorksMaterial);
        double len = e.Length;
        if (len < 0.05) return st.Commit();
        double ux = (e.X1 - e.X0) / len, uz = (e.Z1 - e.Z0) / len;
        double half = e.Width * 0.5;
        Vector3 P(double t, double s, float lift) => new((float)(ux * t - uz * s), RampRules.Profile(e, t) + lift, (float)(uz * t + ux * s));
        int nt = Math.Max(1, (int)Math.Ceiling(len / 0.75)), ns = Math.Max(1, (int)Math.Round(2 * half / 0.75));
        for (int i = 0; i < nt; i++)
        for (int j = 0; j < ns; j++)
        {
            double t0 = len * i / nt + 0.03, t1 = len * (i + 1) / nt - 0.03;
            double s0 = -half + 2 * half * j / ns + 0.03, s1 = -half + 2 * half * (j + 1) / ns - 0.03;
            float lift = 0.05f + ((i * 7 + j * 3) % 4) * 0.006f;
            var a = P(t0, s0, lift);
            var b = P(t1, s0, lift);
            var c = P(t1, s1, lift);
            var d = P(t0, s1, lift);
            st.SetColor((i + j) % 3 == 0 ? SlabDark : Slab);
            st.SetNormal(Vector3.Up);
            st.AddVertex(a);
            st.AddVertex(c);
            st.AddVertex(b);
            st.AddVertex(a);
            st.AddVertex(d);
            st.AddVertex(c);
        }
        // Kerbs: a low stone edge along both sides, in pieces of about a metre that follow the rise.
        int nk = Math.Max(1, (int)Math.Ceiling(len));
        foreach (double side in new[] { -half - 0.1, half + 0.1 })
        {
            for (int i = 0; i < nk; i++)
            {
                double t0 = len * i / nk, t1 = len * (i + 1) / nk;
                var a = P(t0, side, 0.12f);
                var b = P(t1, side, 0.12f);
                var dir = (b - a).Normalized();
                var basis = Basis.LookingAt(dir, Vector3.Up);
                AddBox(st, new Transform3D(basis, (a + b) * 0.5f), new Vector3(0.2f, 0.32f, (b - a).Length() + 0.02f), Kerb);
            }
        }
        return st.Commit();
    }

    /// <summary>
    /// 0.37: a levelled area's target as a see-through plate at its height, relative to (X0, Z0): a light fill, solid
    /// edges and a line every 2 m (planned levellings and the build menu's preview).
    /// </summary>
    public static ArrayMesh Plate(TerrainEdit e, Color color)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(Material);
        float w = (float)(e.X1 - e.X0), d = (float)(e.Z1 - e.Z0), y = e.H0 + 0.06f;
        void Rect(float x0, float z0, float x1, float z1, Color c)
        {
            st.SetColor(c);
            st.AddVertex(new Vector3(x0, y, z0));
            st.AddVertex(new Vector3(x1, y, z0));
            st.AddVertex(new Vector3(x1, y, z1));
            st.AddVertex(new Vector3(x0, y, z0));
            st.AddVertex(new Vector3(x1, y, z1));
            st.AddVertex(new Vector3(x0, y, z1));
        }
        if (w < 0.05f || d < 0.05f) return st.Commit();
        Rect(0, 0, w, d, new Color(color, 0.28f));
        const float edge = 0.16f;
        Rect(0, 0, w, edge, new Color(color, 0.95f));
        Rect(0, d - edge, w, d, new Color(color, 0.95f));
        Rect(0, 0, edge, d, new Color(color, 0.95f));
        Rect(w - edge, 0, w, d, new Color(color, 0.95f));
        for (float x = 2; x < w - 0.5f; x += 2) Rect(x - 0.04f, 0, x + 0.04f, d, new Color(color, 0.6f));
        for (float z = 2; z < d - 0.5f; z += 2) Rect(0, z - 0.04f, w, z + 0.04f, new Color(color, 0.6f));
        return st.Commit();
    }
}
