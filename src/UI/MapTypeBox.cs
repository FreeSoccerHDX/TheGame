using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Right column of "Neue Welt": choice of the map type with its description and a picture of the world that would be
/// created with the current seed and size (<see cref="WorldPreview"/>, the start as a red dot). The picture is drawn on a
/// worker thread a moment after the last change, so typing and the menu never wait for it.
/// </summary>
public partial class MapTypeBox : VBoxContainer
{
    const int Side = 264, Width = 304;
    /// <summary>Pixels of the picture (one height sample each: about 0.1 s on a worker thread).</summary>
    const int Px = 240;
    /// <summary>Seconds without a change before drawing starts.</summary>
    const double Delay = 0.2;

    /// <summary>The player chose another type.</summary>
    public event Action Changed;

    readonly OptionButton _type;
    readonly CheckBox _bridges;
    readonly TextureRect _picture;
    readonly Label _hint, _text;
    CancellationTokenSource _cts;
    (int Seed, int Width, int Height, MapType Type, bool Bridges)? _wanted, _shown;
    double _wait;
    bool _running;

    public MapTypeBox()
    {
        AddThemeConstantOverride("separation", 8);
        CustomMinimumSize = new Vector2(Width, 0);
        AddChild(UiTheme.Label("Kartentyp", 17, UiTheme.TextDim));
        _type = new OptionButton { Name = "MapType", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _type.AddThemeFontSizeOverride("font_size", 17);
        foreach (var t in MapTypes.All)
        {
            _type.AddItem(MapTypes.Label(t));
            _type.GetPopup().SetItemTooltip(_type.ItemCount - 1, MapTypes.Description(t));
        }
        _type.ItemSelected += _ => OnType();
        AddChild(_type);
        _bridges = new CheckBox { Name = "LandBridges", Text = "Landbrücken", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        _bridges.AddThemeFontSizeOverride("font_size", 17);
        _bridges.TooltipText = "An: Schmale Landbrücken verbinden die Kontinente. Aus: Andere Kontinente erreichst du nur mit dem Boot.";
        _bridges.Toggled += _ => Changed?.Invoke();
        AddChild(_bridges);

        var frame = new PanelContainer { CustomMinimumSize = new Vector2(Side + 4, Side + 4), SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        frame.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.07f, 0.17f, 0.33f), 6, new Color(1, 1, 1, 0.12f), 1, 2, 2));
        AddChild(frame);
        _picture = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(Side, Side),
            TooltipText = "So sieht die ganze Welt mit diesem Seed und dieser Größe aus.\nRoter Punkt: Hier startest du.",
        };
        frame.AddChild(_picture);
        _hint = UiTheme.Label("Karte …", 14, UiTheme.TextDim);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.MouseFilter = MouseFilterEnum.Ignore;
        frame.AddChild(_hint);

        _text = UiTheme.Label("", 15, UiTheme.Text);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.CustomMinimumSize = new Vector2(Width, 84); // four lines: the dialog keeps its size when the type changes
        _text.VerticalAlignment = VerticalAlignment.Top;
        AddChild(_text);
        Select(MapType.Continent);
    }

    public MapType Selected => MapTypes.All[Math.Clamp(_type.Selected, 0, MapTypes.All.Length - 1)];

    public void Select(MapType type)
    {
        _type.Select(Math.Max(0, Array.IndexOf(MapTypes.All, type)));
        OnType();
    }

    /// <summary>The option "Landbrücken" (only offered for the types with several continents).</summary>
    public bool LandBridges
    {
        get => _bridges.ButtonPressed;
        set => _bridges.ButtonPressed = value;
    }

    void OnType()
    {
        // Types without the option keep its room: the dialog does not jump.
        bool offer = MapTypes.HasLandBridges(Selected);
        _bridges.Modulate = offer ? Colors.White : Colors.Transparent;
        _bridges.MouseFilter = offer ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        _text.Text = MapTypes.Description(Selected);
        _type.TooltipText = MapTypes.Description(Selected);
        Changed?.Invoke();
    }

    /// <summary>Asks for the picture of this world; nothing happens while it is the one shown.</summary>
    public void Show(int seed, int width, int height)
    {
        var want = (seed, width, height, Selected, LandBridges || !MapTypes.HasLandBridges(Selected));
        if (_wanted == want && _shown != want) return;
        _wanted = want;
        if (_shown == want)
        {
            _cts?.Cancel();
            _hint.Visible = false;
            _picture.Modulate = Colors.White;
            return;
        }
        _wait = Delay;
        _cts?.Cancel();
        _hint.Text = "Karte …";
        _hint.Visible = true;
        _picture.Modulate = new Color(1, 1, 1, 0.35f); // the old picture no longer fits
    }

    /// <summary>Stops drawing (the dialog was closed).</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _wanted = _shown;
    }

    public override void _Process(double delta)
    {
        if (_wanted == null || _wanted == _shown || _running || !IsVisibleInTree()) return;
        _wait -= delta;
        if (_wait <= 0) Render(_wanted.Value);
    }

    async void Render((int Seed, int Width, int Height, MapType Type, bool Bridges) want)
    {
        _running = true; // one at a time; the next one starts when the cancelled one has stopped
        var cts = _cts = new CancellationTokenSource();
        try
        {
            var gen = await Task.Run(() => new WorldGenerator(want.Seed, want.Width, want.Height, want.Type, want.Bridges));
            var rgb = await Task.Run(() => WorldPreview.Render(gen, Px, cts.Token));
            if (!IsInstanceValid(this)) return;
            if (rgb == null || cts.IsCancellationRequested) return;
            SetPicture(rgb);
            var start = await Task.Run(gen.FindSpawn); // up to half a second on a map with much water
            if (!IsInstanceValid(this) || cts.IsCancellationRequested) return;
            WorldPreview.Mark(rgb, Px, gen, start.X, start.Z);
            SetPicture(rgb);
            _shown = want;
            _hint.Visible = false;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[menu] world preview failed: {e.Message}");
            if (!IsInstanceValid(this)) return;
            _shown = want; // not again until something changes
            _hint.Text = "keine Vorschau";
        }
        finally
        {
            _running = false;
        }
    }

    void SetPicture(byte[] rgb)
    {
        _picture.Texture = ImageTexture.CreateFromImage(Image.CreateFromData(Px, Px, false, Image.Format.Rgb8, rgb));
        _picture.Modulate = Colors.White;
        _hint.Visible = false;
    }

    // Tests (tour step "maptypes").
    internal bool PictureReady => _shown != null && _shown == _wanted;
    internal string ShownText => _shown is { } s ? $"{MapTypes.Key(s.Type)} {s.Seed} {s.Width}x{s.Height}{(s.Bridges ? "" : " sea")}" : "-";
    internal string Description => _text.Text;
    internal Image Picture => (_picture.Texture as ImageTexture)?.GetImage();
}
