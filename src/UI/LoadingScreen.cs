using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>Full-screen loading screen with progress; fades out when the world is ready.</summary>
public partial class LoadingScreen : Control
{
    readonly Label _title;
    readonly Label _world;
    readonly ProgressBar _bar;
    readonly Label _status;
    readonly Label _tip;
    Tween _fade;

    /// <summary>0.49: tips for a new world: only what helps in the first minutes. "{key:action}" becomes the current binding (KeyText).</summary>
    static readonly string[] FirstTips =
    {
        "Tipp: Oben links im Spiel stehen deine nächsten Aufgaben. „Zeig mir“ öffnet das passende Fenster.",
        "Tipp: {key:select} wählt aus und öffnet, {key:command} gibt den Befehl – an deine ausgewählten Leute, sonst an deinen Helden.",
        "Tipp: {key:command} auf Baum, Felsen, Beutel, Baustelle oder Gegner: hinlaufen und loslegen. Auf freiem Boden läuft der Held; halte die Taste, und er folgt dem Zeiger.",
        "Tipp: Halte die mittlere Maustaste gedrückt, um die Kamera zu drehen und zu neigen. Ohne mittlere Taste gehen auch {key:cam_rot_left} und {key:cam_rot_right}.",
        "Tipp: Das Mausrad zoomt zwischen Nahansicht und Übersicht.",
        "Tipp: Am Anfang tun Arbeiter nur, was du befiehlst. Die Forschung „Arbeiter: Wiederholen“ im Dorfzentrum macht sie selbstständiger.",
        "Tipp: Ist der Ausgang eines Betriebs voll, steht er still. Öffne ihn und drücke „Träger schicken“ – ab Arbeiter-Stufe 2 holen Träger die Ware selbst.",
        "Tipp: Schickst du einen Arbeiter in ein Gebäude wie Mühle oder Mine, bleibt er dort und arbeitet, solange es etwas zu tun gibt.",
        "Tipp: {key:toggle_help} öffnet die Hilfe mit allen Tasten, Gebäuden und Abläufen.",
    };

    /// <summary>The other tips, for worlds played before.</summary>
    static readonly string[] MoreTips =
    {
        "Tipp: Gleicher Seed, gleiche Welt – teile den Seed mit Freunden.",
        "Tipp: Mit {key:move_sprint} rennt deine Figur, im tiefen Wasser schwimmt sie.",
        "Tipp: {key:troop_stance} wechselt die Haltung deiner ausgewählten Soldaten: Angreifen, Verteidigen, Fliehen oder Standhaft.",
        "Tipp: {key:attack_nearest} lässt deinen Helden den nächsten Gegner angreifen.",
        "Tipp: Doppelklick auf einen Arbeiter oder Soldaten wählt alle dieser Art auf dem Bildschirm, Umschalt fügt weitere hinzu.",
        "Tipp: In Höhlen läufst du nur mit den Bewegungstasten. Beutel, Truhe und Ausgang benutzt du mit {key:select}, wenn du nah genug bist.",
        "Tipp: Bäume fällst du mit einer Axt, Felsen baust du mit einer Spitzhacke ab. Gefällte Bäume wachsen nur langsam von selbst nach – ein Förster pflanzt Setzlinge schneller nach.",
        "Tipp: Tastenbelegung, Lautstärke und Grafik stellst du unter „Optionen“ im Pausen- oder Hauptmenü ein.",
        "Tipp: Umschalt+Rechtsklick hängt ein Ziel an: deine Auswahl geht erst dorthin, wenn sie mit dem laufenden Befehl fertig ist.", // 0.49
        "Tipp: {key:toggle_inventory} öffnet das Inventar. Ziehe einen Stapel aus dem Fenster, um ihn abzulegen; Rechtsklick teilt einen Stapel.",
        "Tipp: Mit {key:ping} setzt du ein Signal für deinen Clan an der Maus; hältst du die Taste, wählst du die Art im Auswahlrad.",
    };

    /// <summary>All tips (the first ones, then the others).</summary>
    public static readonly string[] Tips = FirstTips.Concat(MoreTips).ToArray();

    /// <summary>All tips as shown (keys resolved; tests).</summary>
    public static string[] ShownTips() => System.Array.ConvertAll(Tips, KeyText.Resolve);
    /// <summary>0.49: the tips while a new world is created (tests).</summary>
    public static string[] ShownFirstTips() => System.Array.ConvertAll(FirstTips, KeyText.Resolve);

    /// <summary>Seconds a tip stays.</summary>
    const double TipSeconds = 8;
    /// <summary>Pictures behind the bar: views of the game itself (tools/build_loading.ps1).</summary>
    static readonly string[] Pictures = { "res://assets/ui/loading/village.jpg", "res://assets/ui/loading/town.jpg", "res://assets/ui/loading/coast.jpg" };

    readonly TextureRect _picture;
    string[] _tips = Tips;
    int _tipIndex;
    double _tipLeft;

    public LoadingScreen()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var bg = new ColorRect { Color = new Color(0.035f, 0.07f, 0.095f, 1f), MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        _picture = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _picture.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_picture);
        // Darker towards the bottom, where the texts are; the picture stays clear above.
        var shade = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient { Offsets = new[] { 0f, 0.45f, 1f }, Colors = new[] { new Color(0.02f, 0.05f, 0.07f, 0.35f), new Color(0.02f, 0.05f, 0.07f, 0.12f), new Color(0.02f, 0.05f, 0.07f, 0.94f) } },
                FillFrom = Vector2.Zero, FillTo = new Vector2(0, 1), Width = 4, Height = 256,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "margin_left", "margin_right" }) margin.AddThemeConstantOverride(side, 96);
        foreach (var side in new[] { "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 48);
        AddChild(margin);
        var box = UiTheme.VBox(10);
        margin.AddChild(box);
        box.AddChild(GameLogo.Title(64, 32)); // 0.40
        box.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _tip = Bright("", 18);
        _tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _tip.VerticalAlignment = VerticalAlignment.Bottom;
        _tip.CustomMinimumSize = new Vector2(0, 54); // two lines: the lines below stay in place
        box.AddChild(_tip);
        box.AddChild(UiTheme.Spacer(6));
        var line = UiTheme.HBox(16);
        _world = Bright("", 22, bold: true);
        _world.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _world.ClipText = true;
        line.AddChild(_world);
        _status = Bright("", 15);
        _status.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        line.AddChild(_status);
        box.AddChild(line);
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 14) };
        box.AddChild(_bar);
    }

    /// <summary>A label that stays readable on the picture.</summary>
    static Label Bright(string text, int size, bool bold = false)
    {
        var l = UiTheme.Label(text, size, UiTheme.Text, bold: bold);
        l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.7f));
        l.AddThemeConstantOverride("shadow_offset_y", 1);
        return l;
    }

    /// <summary>The tip and the picture shown (tests).</summary>
    public string TipText => _tip.Text;
    public Texture2D Picture => _picture.Texture;

    void ShowTip()
    {
        _tip.Text = KeyText.Resolve(_tips[_tipIndex % _tips.Length]);
        _tipLeft = TipSeconds;
    }

    public override void _Process(double delta)
    {
        if (!Visible || (_tipLeft -= delta) > 0) return;
        _tipIndex++;
        ShowTip();
    }

    /// <summary>The text of the running step and the bar 0..1 (tests).</summary>
    public string StatusText => _status.Text;
    public double Progress => _bar.Value;

    /// <summary>The world shown in the second line.</summary>
    public void SetWorld(string worldName, string detail) => _world.Text = string.IsNullOrEmpty(detail) ? worldName : $"{worldName} · {detail}";

    /// <summary>Shows the screen at once; 0.39: <paramref name="status"/> is the first step; 0.49: a new world shows the tips for the start, leaving a world its own title.</summary>
    public void Begin(string worldName, string detail, string status = "Gelände wird erzeugt …", bool newWorld = false, string title = null)
    {
        _fade?.Kill();
        Modulate = Colors.White;
        Visible = true;
        SetWorld(title == null ? worldName : $"{title}: {worldName}", detail);
        _bar.Value = 0;
        _status.Text = status;
        _tips = newWorld ? FirstTips : Tips;
        _tipIndex = newWorld ? 0 : (int)(GD.Randi() % (uint)_tips.Length);
        ShowTip();
        string file = Pictures[GD.Randi() % Pictures.Length];
        _picture.Texture = ResourceLoader.Exists(file) ? GD.Load<Texture2D>(file) : null;
    }

    public void SetProgress(float value, string status)
    {
        _bar.Value = Mathf.Max((float)_bar.Value, value);
        _status.Text = status;
    }

    public void FadeOut()
    {
        _fade?.Kill();
        _fade = CreateTween();
        _fade.TweenProperty(this, "modulate:a", 0f, 0.45f);
        _fade.TweenCallback(Callable.From(() => Visible = false));
    }
}
