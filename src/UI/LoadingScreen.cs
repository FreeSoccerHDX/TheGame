using Godot;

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

    /// <summary>0.43: the loading tips; "{key:action}" becomes the current binding (KeyText).</summary>
    public static readonly string[] Tips =
    {
        "Tipp: Halte die mittlere Maustaste gedrückt, um die Kamera zu drehen und zu neigen. Eigene Tasten dafür legst du unter „Optionen“ → Tastenbelegung fest.",
        "Tipp: Das Mausrad zoomt zwischen Nahansicht und Übersicht.",
        "Tipp: Gleicher Seed, gleiche Welt – teile den Seed mit Freunden.",
        "Tipp: Mit {key:move_sprint} rennt deine Figur, im tiefen Wasser schwimmt sie.",
        "Tipp: {key:troop_stance} wechselt die Haltung deiner ausgewählten Soldaten: Angreifen, Verteidigen, Fliehen oder Standhaft.",
        "Tipp: {key:select} wählt aus und öffnet, {key:command} gibt den Befehl – an deine ausgewählten Leute, sonst an deinen Helden.",
        "Tipp: {key:command} auf Baum, Felsen, Beutel, Baustelle oder Gegner: hinlaufen und loslegen. Auf freiem Boden läuft der Held; halte die Taste, und er folgt dem Zeiger.",
        "Tipp: {key:attack_nearest} lässt deinen Helden den nächsten Gegner angreifen.",
        "Tipp: Doppelklick auf einen Arbeiter oder Soldaten wählt alle dieser Art auf dem Bildschirm, Umschalt fügt weitere hinzu.",
        "Tipp: In Höhlen läufst du nur mit den Bewegungstasten. Beutel, Truhe und Ausgang benutzt du mit {key:select}, wenn du nah genug bist.",
        "Tipp: Bäume fällst du mit einer Axt, Felsen baust du mit einer Spitzhacke ab. Gefällte Bäume wachsen nur langsam von selbst nach – ein Förster pflanzt Setzlinge schneller nach.",
        "Tipp: Tastenbelegung, Lautstärke und Grafik stellst du unter „Optionen“ im Pausen- oder Hauptmenü ein.",
        "Tipp: Am Anfang tun Arbeiter nur, was du befiehlst. Die Forschung „Arbeiter: Wiederholen“ im Dorfzentrum macht sie selbstständiger.",
        "Tipp: Ist der Ausgang eines Betriebs voll, steht er still. Öffne ihn und drücke „Träger schicken“ – ab Arbeiter-Stufe 2 holen Träger die Ware selbst.",
        "Tipp: Schickst du einen Arbeiter in ein Gebäude wie Mühle oder Mine, bleibt er dort und arbeitet, solange es etwas zu tun gibt.",
        "Tipp: {key:toggle_inventory} öffnet das Inventar. Ziehe einen Stapel aus dem Fenster, um ihn abzulegen; Rechtsklick teilt einen Stapel.",
        "Tipp: Mit {key:ping} setzt du ein Signal für deinen Clan an der Maus; hältst du die Taste, wählst du die Art im Auswahlrad.",
        "Tipp: {key:toggle_help} öffnet die Hilfe mit allen Tasten, Gebäuden und Abläufen.",
    };

    /// <summary>All tips as shown (keys resolved; tests).</summary>
    public static string[] ShownTips() => System.Array.ConvertAll(Tips, Gnomeworks.Game.KeyText.Resolve);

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
        _title = UiTheme.Label(LoadingTitle, 26, UiTheme.Text, bold: true);
        box.AddChild(_title);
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

    const string LoadingTitle = "Welt wird geladen";

    /// <summary>Shows the screen at once; 0.39: <paramref name="status"/> is the first step; 0.49: leaving a world shows it too, with its own title.</summary>
    public void Begin(string worldName, string detail, string status = "Gelände wird erzeugt …", string title = null)
    {
        _title.Text = title ?? LoadingTitle;
        _fade?.Kill();
        Modulate = Colors.White;
        Visible = true;
        SetWorld(worldName, detail);
        _bar.Value = 0;
        _status.Text = status;
        _tip.Text = Gnomeworks.Game.KeyText.Resolve(Tips[GD.Randi() % Tips.Length]);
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
