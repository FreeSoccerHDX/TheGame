using Godot;

namespace ModularSandbox.UI;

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
        "Tipp: Linksklick auf einen Baum, Felsen oder Beutel – die Figur läuft hin und baut ab bzw. hebt auf.",
        "Tipp: Rechtsklick lässt die Figur dorthin laufen. Halte die rechte Maustaste gedrückt, und sie folgt dem Zeiger.",
        "Tipp: Bäume fällst du mit einer Axt, Felsen baust du mit einer Spitzhacke ab. Gefällte Bäume wachsen nur langsam von selbst nach – ein Förster pflanzt Setzlinge schneller nach.",
        "Tipp: Tastenbelegung, Lautstärke und Grafik stellst du unter „Optionen“ im Pausen- oder Hauptmenü ein.",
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

        box.AddChild(UiTheme.Label("Welt wird geladen", 30, UiTheme.Text, bold: true));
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

    public void Begin(string worldName, string detail)
    {
        _fade?.Kill();
        Modulate = Colors.White;
        Visible = true;
        _world.Text = $"{worldName} · {detail}";
        _bar.Value = 0;
        _status.Text = "Gelände wird erzeugt …";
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
