using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// "Held gestalten" in the main menu and (0.49) the pause menu: costumes, sliders and colours for the hero with a live, turnable figure. "Übernehmen"
/// stores the look (GameSettings.Skin); it is worn in every world and sent to servers when joining (Net/HeroSkin.cs).
/// 0.49: "Rückgängig" takes changes back one by one; leaving with changes asks first.
/// </summary>
public partial class SkinEditor : Control
{
    /// <summary>Raised when the window closes (applied or cancelled).</summary>
    public event Action Closed;

    static readonly (string Title, float Zoom, SkinSlot[] Slots)[] Pages =
    {
        ("Kostüme", 0f, Array.Empty<SkinSlot>()),
        ("Kopf", 0.6f, new[] { SkinSlot.Hat, SkinSlot.HatColor, SkinSlot.HatSize, SkinSlot.HatHeight, SkinSlot.Hair, SkinSlot.HeadSize, SkinSlot.SkinColor }),
        ("Gesicht", 1f, new[]
        {
            SkinSlot.Nose, SkinSlot.NoseSize, SkinSlot.NoseLength, SkinSlot.Ears, SkinSlot.EarSize, SkinSlot.EarLength, SkinSlot.EarAngle,
            SkinSlot.Eyes, SkinSlot.EyeSize, SkinSlot.EyeDistance, SkinSlot.BrowSize, SkinSlot.Glasses, SkinSlot.Mouth, SkinSlot.MouthWidth, SkinSlot.MouthHeight,
        }),
        ("Bart", 0.8f, new[] { SkinSlot.Beard, SkinSlot.BeardColor, SkinSlot.BeardLength, SkinSlot.BeardWidth, SkinSlot.Moustache, SkinSlot.MoustacheSize }),
        ("Körper", 0f, new[]
        {
            SkinSlot.Height, SkinSlot.Belly, SkinSlot.HandSize, SkinSlot.CoatColor, SkinSlot.PantsColor, SkinSlot.Feet, SkinSlot.FeetColor, SkinSlot.FootLength, SkinSlot.FootWidth,
        }),
        ("Extras", 0f, new[] { SkinSlot.Back, SkinSlot.Tail, SkinSlot.Shoulder, SkinSlot.ExtraColor }),
    };

    static readonly string[] Poses = { "Stehen", "Laufen", "Hacken", "Springen" };

    readonly Control[] _pages = new Control[Pages.Length];
    readonly Button[] _tabs = new Button[Pages.Length];
    readonly List<Action> _refresh = new();
    readonly TextureRect[] _thumbs = new TextureRect[HeroSkin.Costumes.Count];
    readonly Button[] _costumes = new Button[HeroSkin.Costumes.Count];
    readonly Random _rng = new();
    readonly SubViewport _view;
    readonly Camera3D _camera;
    readonly CharacterModel _model;
    readonly Button _pose, _undo;
    readonly Control _discard;
    /// <summary>0.49: earlier looks, the newest last.</summary>
    readonly List<HeroSkin> _history = new();
    SkinSlot? _lastSlot;
    ulong _lastChangeMsec;

    HeroSkin _skin = HeroSkin.Default;
    int _page, _poseIndex;
    float _turn = DefaultTurn, _turnShown = DefaultTurn, _wheel, _zoom, _top = 1.75f, _clock;
    bool _refreshing, _thumbsStarted;

    const float DefaultTurn = Mathf.Pi - 0.35f; // the figure faces -Z, the camera stands at +Z

    /// <summary>The look being edited.</summary>
    public HeroSkin Skin => _skin;
    public int Page => _page;
    public CharacterModel Model => _model;

    public SkinEditor()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
        var dim = new ColorRect { Color = UiTheme.Dim, MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var outer = UiTheme.Margin(48, 36, 48, 36);
        outer.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(outer);
        var panel = new PanelContainer();
        outer.AddChild(panel);
        var margin = UiTheme.Margin(28, 22, 28, 22);
        panel.AddChild(margin);
        var box = UiTheme.VBox(14);
        margin.AddChild(box);

        var head = UiTheme.HBox(16);
        head.AddChild(UiTheme.Label("Held gestalten", 30, UiTheme.Text, bold: true));
        var hint = UiTheme.Label("So sehen dich auch die anderen Spieler auf Servern.", 16, UiTheme.TextDim);
        hint.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(hint);
        box.AddChild(head);

        var body = UiTheme.HBox(24);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        box.AddChild(body);

        // ---- left: the figure
        var left = UiTheme.VBox(10);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 0.8f;
        body.AddChild(left);
        var frame = new SubViewportContainer
        {
            Stretch = true,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseDefaultCursorShape = CursorShape.Drag,
            TooltipText = "Ziehen dreht den Helden, das Mausrad zoomt.",
        };
        frame.GuiInput += OnPreviewInput;
        left.AddChild(frame);
        _view = Studio(out _camera, out _model);
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible;
        frame.AddChild(_view);
        var poses = UiTheme.HBox(10);
        poses.Alignment = BoxContainer.AlignmentMode.Center;
        left.AddChild(poses);
        _pose = Small("", () => ShowPose((_poseIndex + 1) % Poses.Length));
        poses.AddChild(_pose);
        poses.AddChild(Small("Umdrehen", () => _turn += Mathf.Pi));

        // ---- right: pages
        var right = UiTheme.VBox(12);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(right);
        var tabs = UiTheme.HBox(6);
        right.AddChild(tabs);
        for (int i = 0; i < Pages.Length; i++)
        {
            int index = i;
            var tab = UiTheme.Button(Pages[i].Title, 0, 42, 17);
            tab.ToggleMode = true;
            tab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tab.Pressed += () => ShowPage(index);
            tabs.AddChild(tab);
            _tabs[i] = tab;
            var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Visible = false };
            right.AddChild(scroll);
            var inner = UiTheme.Margin(0, 0, 12, 0);
            inner.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            scroll.AddChild(inner);
            var list = UiTheme.VBox(8);
            inner.AddChild(list);
            _pages[i] = scroll;
            if (i == 0) BuildCostumes(list);
            else foreach (var slot in Pages[i].Slots) list.AddChild(SlotRow(slot));
        }

        var foot = UiTheme.HBox(12);
        box.AddChild(foot);
        var dice = UiTheme.Button("Zufall", 150);
        dice.TooltipText = "Würfelt einen verrückten Helden.";
        dice.Pressed += () => Edit(HeroSkin.Random(_rng));
        foot.AddChild(dice);
        var reset = UiTheme.Button("Zurücksetzen", 170);
        reset.TooltipText = "Zurück zum gewöhnlichen Gnom.";
        reset.Pressed += () => Edit(HeroSkin.Default);
        foot.AddChild(reset);
        _undo = UiTheme.Button("Rückgängig", 160);
        _undo.TooltipText = "Nimmt die letzte Änderung zurück (Strg+Z).";
        _undo.Pressed += Undo;
        foot.AddChild(_undo);
        foot.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var cancel = UiTheme.Button("Abbrechen", 170);
        cancel.Pressed += Cancel;
        foot.AddChild(cancel);
        var apply = UiTheme.Button("Übernehmen", 190);
        apply.Pressed += Apply;
        foot.AddChild(apply);
        ShowPose(0);

        // 0.49: leaving with changes asks first.
        _discard = new Control { Visible = false };
        _discard.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_discard);
        var shade = new ColorRect { Color = UiTheme.Dim, MouseFilter = MouseFilterEnum.Stop };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        _discard.AddChild(shade);
        var ask = UiTheme.CenteredPanel(_discard, 440, 12);
        ask.AddChild(UiTheme.Label("Änderungen verwerfen?", 24, UiTheme.Text, bold: true));
        ask.AddChild(UiTheme.Label("Dein Held ist verändert, aber noch nicht übernommen.", 16, UiTheme.TextDim));
        ask.AddChild(UiTheme.Spacer(6));
        var answers = UiTheme.HBox(12);
        ask.AddChild(answers);
        var stay = UiTheme.Button("Weiter gestalten", 0, 46);
        stay.Name = "Stay";
        stay.Pressed += () => _discard.Visible = false;
        var drop = UiTheme.Button("Verwerfen", 0, 46);
        drop.Pressed += Close;
        foreach (var b in new[] { stay, drop })
        {
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            answers.AddChild(b);
        }
    }

    static Button Small(string text, Action action)
    {
        var b = UiTheme.Button(text, 170, 38, 16);
        b.Pressed += action;
        return b;
    }

    // ---------------------------------------------------------------- open, close

    public void Open()
    {
        Visible = true;
        _discard.Visible = false;
        _history.Clear();
        _lastSlot = null;
        _turn = _turnShown = DefaultTurn;
        _wheel = 0f;
        ShowPage(0);
        Show(HeroSkin.Parse(GameSettings.Current.Skin));
        _tabs[0].GrabFocus();
        if (!_thumbsStarted) MakeThumbnails();
    }

    public void Apply()
    {
        GameSettings.Current.Skin = _skin.Code;
        GameSettings.Current.Save();
        Close();
    }

    /// <summary>"Abbrechen" and Esc: closes, or asks first when the look was changed (0.49).</summary>
    public void Cancel()
    {
        if (!Changed) Close();
        else
        {
            _discard.Visible = true;
            _discard.FindChild("Stay", owned: false).CallDeferred(Control.MethodName.GrabFocus);
        }
    }

    /// <summary>0.49: the look differs from the stored one.</summary>
    public bool Changed => !_skin.Equals(HeroSkin.Parse(GameSettings.Current.Skin));
    /// <summary>0.49: the question about unsaved changes is open (tests).</summary>
    public bool AsksDiscard => _discard.Visible;
    /// <summary>0.49: answers the question with "Verwerfen" (tests).</summary>
    public void Discard()
    {
        if (_discard.Visible) Close();
    }

    public bool CanUndo => _history.Count > 0;

    /// <summary>0.49: back to the look before the last change.</summary>
    public void Undo()
    {
        if (_history.Count == 0) return;
        var before = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        _lastSlot = null;
        Show(before);
    }

    /// <summary>A change by the player: the look before it can be brought back. One pull at a slider is one step.</summary>
    void Edit(HeroSkin skin, SkinSlot? slot = null)
    {
        if (skin.Equals(_skin)) return;
        ulong now = Time.GetTicksMsec();
        if (slot == null || slot != _lastSlot || now - _lastChangeMsec > 700)
        {
            _history.Add(_skin);
            if (_history.Count > 100) _history.RemoveAt(0);
        }
        (_lastSlot, _lastChangeMsec) = (slot, now);
        Show(skin);
    }

    void Close()
    {
        _discard.Visible = false;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        bool undo = e is InputEventKey { Pressed: true, Keycode: Key.Z } key && key.IsCommandOrControlPressed() && !_discard.Visible;
        if (!undo && !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        if (undo) Undo();
        else if (_discard.Visible) _discard.Visible = false;
        else Cancel();
    }

    /// <summary>Wears a look in the preview and moves all controls to it.</summary>
    public void Show(HeroSkin skin)
    {
        _skin = skin;
        _model.SetSkin(skin);
        _refreshing = true; // the sliders' change signals are not input now
        foreach (var refresh in _refresh) refresh();
        _refreshing = false;
        _undo.Disabled = _history.Count == 0;
    }

    void Change(SkinSlot slot, int value)
    {
        if (!_refreshing) Edit(_skin.With(slot, value), slot);
    }

    public void ShowPage(int page)
    {
        _page = page;
        _wheel = 0f;
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == page;
            _tabs[i].SetPressedNoSignal(i == page);
        }
        if (Pages[page].Title == "Extras") _turn = Mathf.Round((_turn - DefaultTurn - 2.9f) / Mathf.Tau) * Mathf.Tau + DefaultTurn + 2.9f; // show his back
        else _turn = Mathf.Round((_turn - DefaultTurn) / Mathf.Tau) * Mathf.Tau + DefaultTurn;
    }

    void ShowPose(int pose)
    {
        _poseIndex = pose;
        _clock = 0f;
        _pose.Text = "Pose: " + Poses[pose];
        _model.SetTool(pose == 2 ? "axe" : null);
    }

    // ---------------------------------------------------------------- controls

    /// <summary>False when the value changes nothing on the current look (no hat, no beard …): the row is greyed out.</summary>
    bool Matters(SkinSlot slot) => slot switch
    {
        SkinSlot.HatColor or SkinSlot.HatSize or SkinSlot.HatHeight => _skin[SkinSlot.Hat] != 1,
        SkinSlot.BeardLength or SkinSlot.BeardWidth => _skin[SkinSlot.Beard] != 1,
        SkinSlot.MoustacheSize => _skin[SkinSlot.Moustache] != 1,
        SkinSlot.NoseSize or SkinSlot.NoseLength => _skin[SkinSlot.Nose] != 5,
        SkinSlot.EarSize or SkinSlot.EarLength or SkinSlot.EarAngle => _skin[SkinSlot.Ears] != 4,
        SkinSlot.EyeDistance => _skin[SkinSlot.Eyes] != 2,
        SkinSlot.MouthWidth or SkinSlot.MouthHeight => _skin[SkinSlot.Mouth] != 0,
        _ => true,
    };

    /// <summary>0.49: the next option of a style; what is still locked is passed over.</summary>
    int Next49(SkinSlot slot, int step)
    {
        int count = HeroSkin.Spec(slot).Max + 1, value = _skin[slot];
        do value = Mathf.PosMod(value + step, count);
        while (Locked49(slot, value));
        return value;
    }

    static bool Locked49(SkinSlot slot, int value) => HeroSkin.Reward(slot, value) && !GameSettings.Current.WonderFinished;

    Control SlotRow(SkinSlot slot)
    {
        var spec = HeroSkin.Spec(slot);
        var row = new PanelContainer();
        row.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.RowBg, 6, padH: 16, padV: 8));
        var h = UiTheme.HBox(14);
        row.AddChild(h);
        var label = UiTheme.Label(spec.Kind == SkinKind.Color && !spec.Label.StartsWith("Extras") ? $"Farbe: {spec.Label}" : spec.Label, 17, UiTheme.Text);
        label.CustomMinimumSize = new Vector2(210, 0);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(label);
        switch (spec.Kind)
        {
            case SkinKind.Style:
            {
                Button Arrow(string text, int step)
                {
                    var b = UiTheme.Button(text, 46, 38, 20);
                    b.Pressed += () => Change(slot, Next49(slot, step));
                    return b;
                }
                var value = UiTheme.Label("", 18, UiTheme.Text, bold: true);
                value.HorizontalAlignment = HorizontalAlignment.Center;
                value.VerticalAlignment = VerticalAlignment.Center;
                value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                h.AddChild(Arrow("‹", -1));
                h.AddChild(value);
                h.AddChild(Arrow("›", 1));
                _refresh.Add(() => value.Text = spec.Options[_skin[slot]]);
                break;
            }
            case SkinKind.Size:
            {
                var slider = new HSlider
                {
                    MinValue = spec.Min, MaxValue = spec.Max, Step = 1,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, FocusMode = FocusModeEnum.All,
                };
                slider.ValueChanged += v => Change(slot, Mathf.RoundToInt(v));
                var value = UiTheme.Label("", 16, UiTheme.TextDim);
                value.CustomMinimumSize = new Vector2(62, 0);
                value.HorizontalAlignment = HorizontalAlignment.Right;
                value.VerticalAlignment = VerticalAlignment.Center;
                h.AddChild(slider);
                h.AddChild(value);
                _refresh.Add(() =>
                {
                    slider.Value = _skin[slot];
                    slider.Editable = Matters(slot);
                    value.Text = slot == SkinSlot.EarAngle ? $"{_skin[slot]}°" : $"{_skin[slot]} %";
                });
                break;
            }
            default:
            {
                var flow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                flow.AddThemeConstantOverride("h_separation", 5);
                flow.AddThemeConstantOverride("v_separation", 5);
                h.AddChild(flow);
                var swatches = new List<Button>();
                for (int i = 0; i <= HeroSkin.Palette.Length; i++)
                {
                    int index = i;
                    var b = new Button { CustomMinimumSize = new Vector2(i == 0 ? 84 : 30, 30), Text = i == 0 ? "Normal" : "" };
                    b.AddThemeFontSizeOverride("font_size", 14);
                    b.Pressed += () => Change(slot, index);
                    flow.AddChild(b);
                    swatches.Add(b);
                }
                _refresh.Add(() =>
                {
                    for (int i = 0; i < swatches.Count; i++)
                    {
                        bool on = _skin[slot] == i;
                        var fill = i == 0 ? UiTheme.PanelLight : new Color(HeroSkin.Palette[i - 1]);
                        var normal = UiTheme.Box(fill, 6, on ? UiTheme.AccentHover : new Color(1, 1, 1, 0.16f), on ? 3 : 1, 6, 2);
                        var hover = UiTheme.Box(fill, 6, Colors.White, 2, 6, 2);
                        foreach (string state in new[] { "normal", "pressed", "disabled" }) swatches[i].AddThemeStyleboxOverride(state, normal);
                        swatches[i].AddThemeStyleboxOverride("hover", hover);
                    }
                });
                break;
            }
        }
        _refresh.Add(() => row.Modulate = Matters(slot) ? Colors.White : new Color(1, 1, 1, 0.4f));
        return row;
    }

    void BuildCostumes(VBoxContainer list)
    {
        var grid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        list.AddChild(grid);
        for (int i = 0; i < _costumes.Length; i++)
        {
            var (name, skin) = HeroSkin.Costumes[i];
            var b = new Button { CustomMinimumSize = new Vector2(0, 196), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true, TooltipText = name };
            b.Pressed += () => Edit(skin);
            var stack = UiTheme.VBox(2);
            stack.SetAnchorsPreset(LayoutPreset.FullRect);
            stack.OffsetTop = stack.OffsetLeft = 6;
            stack.OffsetBottom = stack.OffsetRight = -6;
            stack.MouseFilter = MouseFilterEnum.Ignore;
            b.AddChild(stack);
            var image = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore,
            };
            stack.AddChild(image);
            var label = UiTheme.Label(name, 15, UiTheme.Text);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            stack.AddChild(label);
            grid.AddChild(b);
            _thumbs[i] = image;
            _costumes[i] = b;
            int index = i;
            _refresh.Add(() =>
            {
                bool on = _skin.Equals(HeroSkin.Costumes[index].Skin);
                bool locked = skin.HasReward && !GameSettings.Current.WonderFinished; // 0.49
                b.Disabled = locked;
                b.TooltipText = locked ? $"{name}: Vollende in einer Welt mit deinem Clan die Weltenuhr, dann gehört dir dieses Kostüm." : name;
                label.Text = locked ? "Gesperrt" : name; // the tooltip says how to get it
                stack.Modulate = locked ? new Color(1, 1, 1, 0.4f) : Colors.White;
                b.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.RowBg, 8, on ? UiTheme.AccentHover : new Color(1, 1, 1, 0.08f), on ? 3 : 1, 6, 6));
                b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.RowBgHover, 8, UiTheme.AccentHover, on ? 3 : 1, 6, 6));
            });
        }
        var hint = UiTheme.Label("", 15, UiTheme.TextDim);
        list.AddChild(hint);
        _refresh.Add(() => hint.Text = GameSettings.Current.WonderFinished
            ? "Jedes Kostüm lässt sich auf den anderen Seiten weiter verändern."
            : "Alle lassen sich weiter verändern. Das letzte gibt es für eine vollendete Weltenuhr.");
    }

    /// <summary>For tests: the costume cannot be chosen yet (0.49).</summary>
    public bool CostumeLocked(int index) => _costumes[index].Disabled;

    /// <summary>For tests: presses the button of a costume.</summary>
    public void PressCostume(int index) => _costumes[index].EmitSignal(BaseButton.SignalName.Pressed);

    // ---------------------------------------------------------------- preview

    /// <summary>A little stage of its own: light, a round plinth, a camera and the figure.</summary>
    static SubViewport Studio(out Camera3D camera, out CharacterModel model, bool plinth = true)
    {
        var view = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, HandleInputLocally = false, TransparentBg = !plinth };
        view.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.12f, 0.2f, 0.26f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.78f, 0.86f, 0.95f),
                AmbientLightEnergy = 0.55f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
            },
        });
        view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-38f, 32f, 0f), LightEnergy = 1.15f, LightColor = new Color(1f, 0.95f, 0.87f), ShadowEnabled = true, DirectionalShadowMaxDistance = 12f });
        view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-20f, -140f, 0f), LightEnergy = 0.4f, LightColor = new Color(0.6f, 0.78f, 1f) });
        if (plinth)
            view.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.95f, BottomRadius = 1.02f, Height = 0.12f, RadialSegments = 48 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.5f, 0.3f), Roughness = 1f },
                Position = new Vector3(0f, -0.06f, 0f),
            });
        camera = new Camera3D { Fov = 30f, Near = 0.1f, Far = 40f };
        view.AddChild(camera);
        model = new CharacterModel { Name = "Model" };
        view.AddChild(model);
        return view;
    }

    static void Aim(Camera3D camera, float top, float face)
    {
        // face 0 = the whole figure, 1 = the head fills the picture.
        float span = Mathf.Lerp(Mathf.Max(top, 1.6f) + 0.35f, 0.8f, face), centre = Mathf.Lerp(Mathf.Max(top, 1.6f) * 0.5f, 1.12f, face);
        float distance = span / (2f * Mathf.Tan(Mathf.DegToRad(camera.Fov) / 2f)) + 0.35f;
        camera.LookAtFromPosition(new Vector3(0f, centre + distance * 0.12f, distance), new Vector3(0f, centre, 0f), Vector3.Up);
    }

    void OnPreviewInput(InputEvent e)
    {
        if (e is InputEventMouseMotion motion && (motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0) _turn = _turnShown += motion.Relative.X * 0.011f;
        else if (e is InputEventMouseButton { Pressed: true } button)
        {
            if (button.ButtonIndex == MouseButton.WheelUp) _wheel += 0.12f;
            else if (button.ButtonIndex == MouseButton.WheelDown) _wheel -= 0.12f;
            else return;
            _wheel = Mathf.Clamp(_wheel, -0.3f - Pages[_page].Zoom, 1f - Pages[_page].Zoom);
            AcceptEvent();
        }
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        float dt = (float)delta, k = 1f - Mathf.Exp(-dt * 8f);
        _clock += dt;
        _turnShown = Mathf.Lerp(_turnShown, _turn, k);
        _zoom = Mathf.Lerp(_zoom, Pages[_page].Zoom + _wheel, k);
        _top = Mathf.Lerp(_top, _model.TopHeight, k);
        _model.Rotation = new Vector3(0f, _turnShown, 0f);
        float jump = _poseIndex == 3 ? _clock % 1.5f : 0f; // 0.7 s in the air, then a rest
        bool air = jump is > 0f and < 0.7f;
        _model.Position = new Vector3(0f, air ? 4f * 0.45f * (jump / 0.7f) * (1f - jump / 0.7f) : 0f, 0f);
        _model.Animate(dt, _poseIndex == 1 ? 3.2f : 0f, false, false, _poseIndex == 2 ? _clock / 1.1f % 1f : -1f, air);
        Aim(_camera, _top, _zoom);
    }

    /// <summary>Photographs every costume once, one per frame, for the buttons.</summary>
    async void MakeThumbnails()
    {
        _thumbsStarted = true;
        if (DisplayServer.GetName() == "headless") return;
        var view = Studio(out var camera, out var model, plinth: false);
        view.Size = new Vector2I(260, 300);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        AddChild(view);
        for (int i = 0; i < _thumbs.Length; i++)
        {
            model.SetSkin(HeroSkin.Costumes[i].Skin);
            model.Rotation = new Vector3(0f, DefaultTurn - 0.15f, 0f);
            model.Animate(0.016f, 0f, false, false);
            Aim(camera, model.TopHeight, 0.12f);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); // the changes reach the renderer with the next frame
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInsideTree()) return;
            var image = view.GetTexture().GetImage();
            if (image != null && !image.IsEmpty()) _thumbs[i].Texture = ImageTexture.CreateFromImage(image);
        }
        view.QueueFree();
    }
}
