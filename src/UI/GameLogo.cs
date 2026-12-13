using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// 0.40: the game's name and logo (assets/logo.png, drawn by tools/generate_logo.py). "Gnomeworks" is the name players
/// see; the technical names stay ModularSandbox (user folder, exe, release files, repo; guarded by Ui40Tests).
/// </summary>
public static class GameLogo
{
    public const string GameName = "Gnomeworks";
    const string FilePath = "res://assets/logo.png";
    static Texture2D _texture;

    /// <summary>The logo, from the raw PNG (source folder) or the imported one (exported build); null if it is missing.</summary>
    public static Texture2D Texture
    {
        get
        {
            if (_texture != null) return _texture;
            string global = ProjectSettings.GlobalizePath(FilePath);
            if (System.IO.File.Exists(global) && Image.LoadFromFile(global) is { } image && !image.IsEmpty())
            {
                image.GenerateMipmaps();
                _texture = ImageTexture.CreateFromImage(image);
            }
            else if (ResourceLoader.Exists(FilePath)) _texture = ResourceLoader.Load<Texture2D>(FilePath);
            return _texture;
        }
    }

    /// <summary>Static caches must not outlive the engine (leak warnings at exit).</summary>
    public static void Clear() => _texture = null;

    /// <summary>Logo and name side by side.</summary>
    public static HBoxContainer Title(float logo, int fontSize)
    {
        var row = UiTheme.HBox(Mathf.RoundToInt(logo * 0.16f));
        row.Name = "GameTitle";
        row.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(new TextureRect
        {
            Name = "Logo",
            Texture = Texture,
            CustomMinimumSize = new Vector2(logo, logo),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        var name = UiTheme.Label(GameName, fontSize, UiTheme.Text, bold: true);
        name.Name = "Name";
        name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(name);
        return row;
    }
}
