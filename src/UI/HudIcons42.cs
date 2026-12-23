using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.42 (agent C, playtest "durch Symbole ersetzen"): small icons for counters that used to be words: workers, idle
// workers, soldiers, living places. Drawn once in code (no asset files), cached; the counters keep their words in the
// tooltip. Also a helper for "Symbol + Zahl" rows.
public static class HudIcons
{
    static Texture2D _worker, _idle, _places;

    /// <summary>A worker: head and shoulders (light figure).</summary>
    public static Texture2D Worker => Alive(_worker) ? _worker : _worker = Person(new Color(0.93f, 0.86f, 0.70f), false);

    /// <summary>An idle worker: the figure with a "z" (resting).</summary>
    public static Texture2D Idle => Alive(_idle) ? _idle : _idle = Person(new Color(0.93f, 0.86f, 0.70f), true);

    /// <summary>A soldier: the sword icon.</summary>
    public static Texture2D Soldier => GameData.Icon("item.sword");

    /// <summary>An archer: the bow icon.</summary>
    public static Texture2D Archer => GameData.Icon("item.bow");

    /// <summary>Living places: the house icon.</summary>
    public static Texture2D Places => Alive(_places) ? _places : _places = GameData.IconFile("house.png");

    /// <summary>0.49: workers waiting because the store is full: the storehouse icon.</summary>
    public static Texture2D WaitingAtStore => GameData.IconFile("storehouse.png");

    static bool Alive(Texture2D t) => t != null && GodotObject.IsInstanceValid(t);

    /// <summary>"Symbol + Zahl" (0.49: like the resources, the symbol always left): an HBox with the icon and the count label.</summary>
    public static (HBoxContainer Box, Label Count) Counter(Texture2D icon, string text, float iconSize, int font, string tooltip)
    {
        var box = CraftingStyle.Quiet(UiTheme.HBox(3));
        box.MouseFilter = Control.MouseFilterEnum.Pass;
        box.TooltipText = tooltip ?? "";
        var label = CraftingStyle.Text(text ?? "", font, UiTheme.Text, bold: true);
        label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        box.AddChild(Icon(icon, iconSize));
        box.AddChild(label);
        return (box, label);
    }

    /// <summary>A texture rect of the icon, <paramref name="size"/> pixels square, ignoring the mouse.</summary>
    public static TextureRect Icon(Texture2D icon, float size) => new()
    {
        Texture = icon,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        CustomMinimumSize = new Vector2(size, size),
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    /// <summary>Head and shoulders on a transparent 64×64 image, with a dark outline; <paramref name="zz"/> adds a "z".</summary>
    static Texture2D Person(Color fill, bool zz)
    {
        const int n = 64;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        var outline = new Color(0.08f, 0.07f, 0.05f, 1f);
        float hx = zz ? 26 : 32, hy = 20, hr = 11; // head
        float bx = hx, by = 58, brx = 21, bry = 22; // shoulders: upper half of an ellipse
        bool Inside(float x, float y, float grow)
        {
            float dx = x - hx, dy = y - hy;
            if (dx * dx + dy * dy <= (hr + grow) * (hr + grow)) return true;
            if (y > by + grow) return false;
            float ex = (x - bx) / (brx + grow), ey = (y - by) / (bry + grow);
            return ex * ex + ey * ey <= 1f && y <= 61 + grow;
        }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                if (Inside(px, py, 0)) img.SetPixel(x, y, fill);
                else if (Inside(px, py, 3)) img.SetPixel(x, y, outline);
            }
        if (zz)
        {
            // A small "z" top right: top bar, diagonal, bottom bar (3 px thick, outlined).
            var zc = new Color(0.62f, 0.86f, 1f);
            void Dot(int x, int y, Color c, int r)
            {
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (x + dx >= 0 && x + dx < n && y + dy >= 0 && y + dy < n) img.SetPixel(x + dx, y + dy, c);
            }
            foreach (var (r, c) in new[] { (3, outline), (1, zc) })
            {
                for (int x = 44; x <= 58; x++) { Dot(x, 6, c, r); Dot(x, 22, c, r); }
                for (int i = 0; i <= 16; i++) Dot(58 - (int)Math.Round(i * 14 / 16.0), 6 + i, c, r);
            }
        }
        return ImageTexture.CreateFromImage(img);
    }
}
