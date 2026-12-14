using System.Collections.Generic;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// Short texts at the spot of an order that cannot be done ("Platz belegt durch Arbeiter #4", "Kein Weg dorthin"):
/// OrderNoteEvent of the authority. They stand over the clicked building, tree or ground for a few seconds, drift up a
/// little and fade; several at one spot are stacked.
/// </summary>
public partial class UnitView
{
    /// <summary>Seconds a note stays, and the last part of it in which it fades.</summary>
    public const float OrderNoteSeconds = 4.5f, OrderNoteFade = 1.0f;
    const int MaxOrderNotes = 6;

    sealed class OrderNoteLabel
    {
        public Label3D Label;
        public double X, Z;
        public float Height, Age;
        public Color Color;
    }

    readonly List<OrderNoteLabel> _orderNotes = new();

    /// <summary>Texts shown right now (tests).</summary>
    public IEnumerable<string> OrderNotesShown
    {
        get
        {
            foreach (var n in _orderNotes) yield return n.Label.Text;
        }
    }
    /// <summary>The last note that arrived (tests).</summary>
    public OrderNoteEvent LastOrderNote { get; private set; }

    /// <summary>Shows a note in the world; the oldest one goes when there are too many.</summary>
    public void ShowOrderNote(OrderNoteEvent e)
    {
        if (e == null || string.IsNullOrEmpty(e.Text)) return;
        LastOrderNote = e;
        while (_orderNotes.Count >= MaxOrderNotes) DropOrderNote(0);
        foreach (var o in _orderNotes)
            if (System.Math.Abs(o.X - e.X) < 2 && System.Math.Abs(o.Z - e.Z) < 2) o.Height += 0.9f;
        var label = new Label3D
        {
            Text = e.Text,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            FixedSize = true,
            PixelSize = 0.0011f,
            FontSize = 26,
            OutlineSize = 8,
            RenderPriority = 2,
            OutlineRenderPriority = 1,
        };
        AddChild(label);
        _orderNotes.Add(new OrderNoteLabel { Label = label, X = e.X, Z = e.Z, Height = 2.4f, Color = e.Warning ? new Color(1f, 0.62f, 0.45f) : new Color(1f, 0.97f, 0.85f) });
    }

    void ProcessOrderNotes(double delta)
    {
        for (int i = _orderNotes.Count - 1; i >= 0; i--)
        {
            var n = _orderNotes[i];
            n.Age += (float)delta;
            if (n.Age >= OrderNoteSeconds)
            {
                DropOrderNote(i);
                continue;
            }
            float alpha = Mathf.Clamp((OrderNoteSeconds - n.Age) / OrderNoteFade, 0f, 1f);
            n.Label.Modulate = new Color(n.Color, alpha);
            n.Label.OutlineModulate = new Color(0, 0, 0, 0.9f * alpha);
            float y = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, n.X, n.Z), -0.5f);
            n.Label.Position = new Vector3((float)(n.X - _view.OriginX), y + n.Height + n.Age * 0.12f, (float)(n.Z - _view.OriginZ));
        }
    }

    void DropOrderNote(int i)
    {
        _orderNotes[i].Label.QueueFree();
        _orderNotes.RemoveAt(i);
    }
}
