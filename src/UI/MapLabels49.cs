using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: the names of one map picture: the layer painters hand them over (<see cref="MapDrawContext.Label"/>), the map draws
/// them at the end on dark plates without one covering another (MapLabelRules).
/// </summary>
public sealed class MapLabels
{
    const int FontSize = 13;

    readonly List<MapLabelRules.Spot> _spots = new();
    readonly List<(string Text, Color Color)> _names = new();
    MapLabelRules.Box?[] _placed = System.Array.Empty<MapLabelRules.Box?>();

    /// <summary>The names drawn last and the ones left out (tests).</summary>
    public IReadOnlyList<string> Shown { get; private set; } = System.Array.Empty<string>();
    public IReadOnlyList<string> Hidden { get; private set; } = System.Array.Empty<string>();
    /// <summary>The plates drawn last (tests: none covers another).</summary>
    public IReadOnlyList<Rect2> Plates { get; private set; } = System.Array.Empty<Rect2>();

    public void Clear()
    {
        _spots.Clear();
        _names.Clear();
    }

    public void Add(Font font, string text, Vector2 at, float radius, Color color, int priority)
    {
        if (font == null || string.IsNullOrEmpty(text)) return;
        var size = font.GetStringSize(L.T(text), HorizontalAlignment.Left, -1, FontSize);
        _spots.Add(new MapLabelRules.Spot(at.X, at.Y, radius, size.X + 10f, size.Y + 2f, priority));
        _names.Add((text, color));
    }

    /// <summary>Name of the marker under a point of the map, null = none.</summary>
    public string NameAt(Vector2 p) => MapLabelRules.At(_spots, p.X, p.Y) is >= 0 and var i ? _names[i].Text : null;

    public void Draw(Control canvas, Font font, Vector2? mouse)
    {
        int hovered = mouse is { } m ? MapLabelRules.At(_spots, m.X, m.Y) : -1;
        _placed = MapLabelRules.Place(_spots, hovered, canvas.Size.X, canvas.Size.Y);
        for (int i = 0; i < _placed.Length; i++)
            if (i != hovered) DrawOne(canvas, font, i, false);
        if (hovered >= 0) DrawOne(canvas, font, hovered, true); // on top
        Shown = _names.Where((_, i) => _placed[i] != null).Select(n => n.Text).ToList();
        Hidden = _names.Where((_, i) => _placed[i] == null).Select(n => n.Text).ToList();
        Plates = _placed.Where(b => b != null).Select(b => new Rect2(b.Value.X, b.Value.Y, b.Value.W, b.Value.H)).ToList();
    }

    void DrawOne(Control canvas, Font font, int i, bool hovered)
    {
        if (_placed[i] is not { } b) return;
        var rect = new Rect2(b.X, b.Y, b.W, b.H);
        canvas.DrawRect(rect, new Color(0.03f, 0.05f, 0.07f, hovered ? 0.95f : 0.72f));
        if (hovered) canvas.DrawRect(rect, _names[i].Color with { A = 0.9f }, false, 1f);
        canvas.DrawString(font, new Vector2(b.X + 5f, b.Y + 1f + font.GetAscent(FontSize)), L.T(_names[i].Text), HorizontalAlignment.Left, -1, FontSize, _names[i].Color);
    }
}
