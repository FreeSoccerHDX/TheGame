using Godot;

namespace Gnomeworks.UI;

/// <summary>Full-screen loading screen with progress; fades out when the world is ready.</summary>
public partial class LoadingScreen : Control
{
    readonly Label _world;
    readonly ProgressBar _bar;
    readonly Label _status;
    readonly Label _tip;
    Tween _fade;

    static readonly string[] Tips =
    {
        "Tipp: Mit Q und E drehst du die Kamera, mit R und F neigst du sie.",
        "Tipp: Das Mausrad zoomt zwischen Nahansicht und Übersicht.",
        "Tipp: Halte die mittlere Maustaste gedrückt, um Kamera zu drehen und zu neigen.",
        "Tipp: Gleicher Seed, gleiche Welt – teile den Seed mit Freunden.",
        "Tipp: Mit Shift rennt deine Figur, im tiefen Wasser schwimmt sie.",
        "Tipp: V wechselt zwischen Direktsteuerung (WASD, Blick zur Maus) und Zielklick.",
        "Tipp: Links wählt aus und öffnet, rechts gibt den Befehl – an deine ausgewählten Leute, sonst an deinen Helden.",
        "Tipp: Rechtsklick auf Baum, Felsen, Beutel, Baustelle oder Gegner: hinlaufen und loslegen. Auf freiem Boden läuft der Held; halte die Taste, und er folgt dem Zeiger.",
        "Tipp: Doppelklick auf einen Arbeiter oder Soldaten wählt alle dieser Art auf dem Bildschirm, Umschalt fügt weitere hinzu.",
        "Tipp: In Höhlen läufst du nur mit den Bewegungstasten. Beutel, Truhe und Ausgang benutzt du mit Linksklick, wenn du nah genug bist.",
        "Tipp: Bäume fällst du mit einer Axt, Felsen baust du mit einer Spitzhacke ab. Gefällte Bäume wachsen nur langsam von selbst nach – ein Förster pflanzt Setzlinge schneller nach.",
        "Tipp: Tastenbelegung, Lautstärke und Grafik stellst du unter „Optionen“ im Pausen- oder Hauptmenü ein.",
        "Tipp: Am Anfang tun Arbeiter nur, was du befiehlst. Die Forschung „Arbeiter: Wiederholen“ im Dorfzentrum macht sie selbstständiger.",
        "Tipp: Ist der Ausgang eines Betriebs voll, steht er still. Öffne ihn und drücke „Träger schicken“ – ab Arbeiter-Stufe 2 holen Träger die Ware selbst.",
        "Tipp: Schickst du einen Arbeiter in ein Gebäude wie Mühle oder Mine, bleibt er dort und arbeitet, solange es etwas zu tun gibt.",
        "Tipp: I öffnet das Inventar. Ziehe einen Stapel aus dem Fenster, um ihn abzulegen; Rechtsklick teilt einen Stapel.",
    };

    public LoadingScreen()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var bg = new ColorRect { Color = new Color(0.035f, 0.07f, 0.095f, 1f), MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var box = UiTheme.VBox(14);
        box.CustomMinimumSize = new Vector2(560, 0);
        center.AddChild(box);

        box.AddChild(GameLogo.Title(84, 42)); // 0.40
        box.AddChild(UiTheme.Spacer(10));
        box.AddChild(UiTheme.Label("Welt wird geladen", 26, UiTheme.Text, bold: true));
        _world = UiTheme.Label("", 18, UiTheme.TextDim);
        box.AddChild(_world);
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(560, 14) };
        box.AddChild(_bar);
        _status = UiTheme.Label("", 15, UiTheme.TextDim);
        box.AddChild(_status);
        box.AddChild(UiTheme.Spacer(18));
        _tip = UiTheme.Label("", 15, UiTheme.TextDim);
        _tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_tip);
    }

    /// <summary>The text of the running step and the bar 0..1 (tests).</summary>
    public string StatusText => _status.Text;
    public double Progress => _bar.Value;

    /// <summary>The world shown in the second line.</summary>
    public void SetWorld(string worldName, string detail) => _world.Text = string.IsNullOrEmpty(detail) ? worldName : $"{worldName} · {detail}";

    /// <summary>Shows the screen at once; 0.39: <paramref name="status"/> is the first step.</summary>
    public void Begin(string worldName, string detail, string status = "Gelände wird erzeugt …")
    {
        _fade?.Kill();
        Modulate = Colors.White;
        Visible = true;
        SetWorld(worldName, detail);
        _bar.Value = 0;
        _status.Text = status;
        _tip.Text = Tips[GD.Randi() % Tips.Length];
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
