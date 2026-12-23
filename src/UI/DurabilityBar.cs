using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>0.13: the durability bar under the icon of a used tool (inventory, chest and worker slots).</summary>
public static class DurabilityBar
{
    static readonly Color Back = new(0f, 0f, 0f, 0.6f);

    /// <summary>Colour of a durability share: green, yellow, red.</summary>
    public static Color ColorOf(float fraction) =>
        fraction > 0.5f ? new Color(0.45f, 0.9f, 0.4f).Lerp(new Color(0.95f, 0.85f, 0.3f), (1f - fraction) * 2f)
            : new Color(0.95f, 0.85f, 0.3f).Lerp(new Color(0.95f, 0.3f, 0.25f), (0.5f - fraction) * 2f);

    /// <summary>Draws the bar at the bottom of a slot of <paramref name="size"/> (only for used items that wear out; <paramref name="always"/>: also new ones).</summary>
    public static void Draw(CanvasItem canvas, Vector2 size, string item, int wear, bool always = false)
    {
        if (string.IsNullOrEmpty(item) || ToolWear.Max(item) <= 0 || (wear <= 0 && !always)) return;
        DrawShare(canvas, size, ToolWear.Fraction(item, wear));
    }

    /// <summary>0.49: the bar itself for any share 0..1 (hunger of a worker).</summary>
    public static void DrawShare(CanvasItem canvas, Vector2 size, float f)
    {
        f = Mathf.Clamp(f, 0f, 1f);
        float inset = Mathf.Max(5f, size.X * 0.14f), h = Mathf.Max(3f, size.Y * 0.07f);
        var rect = new Rect2(inset, size.Y - h - 3f, size.X - inset * 2f, h);
        canvas.DrawRect(rect, Back);
        canvas.DrawRect(new Rect2(rect.Position, new Vector2(rect.Size.X * f, rect.Size.Y)), ColorOf(f));
    }
}
