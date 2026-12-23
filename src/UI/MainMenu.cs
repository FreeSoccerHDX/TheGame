using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// Start screen over the slowly orbiting demo world. Top level: Einzelspieler, Mehrspieler,
/// Held gestalten, Optionen, Mods, Beenden (update check and version in the footer). "Einzelspieler" opens a sub-page
/// with Weiterspielen, Neue Welt and Zurück on the left and the list of saved worlds in the
/// middle (0.13, <see cref="LoadWorldDialog"/>); "Mehrspieler" a sub-page with Server hinzufügen,
/// Direkt verbinden and Zurück and the server list (<see cref="MultiplayerDialog"/>), both
/// attached with <see cref="AttachBrowsers"/>. The page stays as it is while the menu is hidden,
/// so returning from "Neue Welt" lands on the Einzelspieler page; call <see cref="ShowTop"/> when
/// coming back from a game.
/// </summary>
public partial class MainMenu : Control
{
    public event Action ContinueRequested;
    public event Action NewWorldRequested;
    public event Action QuitRequested;
    /// <summary>CONTRACT: button "Optionen" (added by the options agent).</summary>
    public event Action OptionsRequested;
    /// <summary>CONTRACT: button "Nach Updates suchen" (added by the options agent).</summary>
    public event Action UpdateRequested;
    /// <summary>0.49: "Über das Spiel" in the footer (CreditsDialog49).</summary>
    public event Action CreditsRequested;
    /// <summary>0.18: button "Mods" (mod manager, UI/ModManagerWindow.cs).</summary>
    public event Action ModsRequested;
    /// <summary>Button "Held gestalten" (UI/SkinEditor.cs).</summary>
    public event Action SkinRequested;

    readonly Control _top;
    readonly Control _single;
    readonly Control _multi;
    readonly Control _col;
    readonly Button _mpAdd;
    readonly Button _mpDirect;
    readonly Button _mpBack;
    LoadWorldDialog _worlds;
    MultiplayerDialog _mp;
    readonly Button _singlePlayer;
    readonly Button _continue;
    readonly Button _newWorld;

    public MainMenu()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Dark gradient on the left keeps the text readable over the 3D scene.
        var shade = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient
                {
                    Colors = new[] { new Color(0.02f, 0.05f, 0.07f, 0.88f), new Color(0.02f, 0.05f, 0.07f, 0.0f) },
                    Offsets = new[] { 0.35f, 1f },
                },
                FillFrom = new Vector2(0, 0),
                FillTo = new Vector2(1, 0),
                Width = 256,
                Height = 8,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            AnchorRight = 0.62f,
            AnchorBottom = 1f,
        };
        AddChild(shade);

        var margin = UiTheme.Margin(96, 40, 40, 40);
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        margin.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(margin);

        var col = UiTheme.VBox(12);
        col.Alignment = BoxContainer.AlignmentMode.Center;
        col.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        margin.AddChild(col);
        _col = col;

        col.AddChild(GameLogo.Title(112, 60)); // 0.40: "Gnomeworks"
        col.AddChild(UiTheme.Label("Bauen · Erkunden · Automatisieren", 20, UiTheme.TextDim));
        col.AddChild(UiTheme.Spacer(22));

        // Both pages share one area of fixed height, so the title does not move when switching.
        var pages = new Control { CustomMinimumSize = new Vector2(360, PageHeight), MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(pages);

        var top = PageBox(pages);
        _top = top;
        _singlePlayer = MenuButton(top, "Einzelspieler", ShowSinglePlayer);
        MenuButton(top, "Mehrspieler", ShowMultiplayer);
        MenuButton(top, "Held gestalten", () => SkinRequested?.Invoke());
        MenuButton(top, "Optionen", RaiseOptions);
        MenuButton(top, "Mods", () => ModsRequested?.Invoke()); // 0.18
        MenuButton(top, "Beenden", () => QuitRequested?.Invoke());

        var single = PageBox(pages);
        _single = single;
        Caption(single, "Einzelspieler");
        _continue = MenuButton(single, "Weiterspielen", () => ContinueRequested?.Invoke());
        _newWorld = MenuButton(single, "Neue Welt", () => NewWorldRequested?.Invoke());
        // 0.13: no "Welt laden" any more, the saved worlds are listed next to the buttons.
        MenuButton(single, "Zurück", ShowTop);
        single.Visible = false;

        var multi = PageBox(pages);
        _multi = multi;
        Caption(multi, "Mehrspieler");
        _mpAdd = MenuButton(multi, "Server hinzufügen", () => _mp?.OpenAddForm());
        _mpDirect = MenuButton(multi, "Direkt verbinden", () => _mp?.OpenDirectForm());
        _mpBack = MenuButton(multi, "Zurück", () =>
        {
            if (_mp != null) _mp.Back();
            else ShowTop();
        });
        multi.Visible = false;

        // Bottom left, on the dark side of the gradient: update check and version, small and quiet.
        var footer = UiTheme.HBox(16);
        footer.SetAnchorsPreset(LayoutPreset.BottomLeft);
        footer.GrowVertical = GrowDirection.Begin;
        footer.OffsetLeft = 96;
        footer.OffsetBottom = -26;
        AddChild(footer);
        _update = UiTheme.Button("", 0, 36, 15);
        _update.Pressed += RaiseUpdate;
        footer.AddChild(_update);
        ShowFoundUpdate(null);
        var about = UiTheme.Button("Über das Spiel", 0, 36, 15);
        about.AddThemeStyleboxOverride("normal", QuietBox());
        about.AddThemeColorOverride("font_color", UiTheme.TextDim);
        about.Pressed += () => CreditsRequested?.Invoke();
        footer.AddChild(about);
        var version = UiTheme.Label(
            $"Version {ProjectSettings.GetSetting("application/config/version", "0.1.0")}",
            14, UiTheme.TextDim);
        version.VerticalAlignment = VerticalAlignment.Center;
        version.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        footer.AddChild(version);
    }

    readonly Button _update;

    /// <summary>The button "Nach Updates suchen" / "Version … verfügbar" (tests).</summary>
    internal Button UpdateButton => _update;

    static StyleBoxFlat QuietBox() => UiTheme.Box(new Color(0.12f, 0.21f, 0.27f, 0.6f), 6, new Color(1, 1, 1, 0.08f), 1, 14, 6);

    /// <summary>0.49: a newer version is known (coloured, opens the update page), or null: the quiet "Nach Updates suchen".</summary>
    public void ShowFoundUpdate(string version)
    {
        bool found = !string.IsNullOrEmpty(version);
        _update.Text = found ? $"Version {version} verfügbar" : "Nach Updates suchen";
        _update.AddThemeStyleboxOverride("normal", found ? UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover, 1, 14, 6) : QuietBox());
        _update.AddThemeColorOverride("font_color", found ? UiTheme.Text : UiTheme.TextDim);
    }

    /// <summary>Shows "Weiterspielen – name" when a save exists.</summary>
    public void SetContinueTarget(string worldName)
    {
        ContinueTarget = worldName;
        _continue.Visible = !string.IsNullOrEmpty(worldName);
        _continue.Text = $"Weiterspielen – {worldName}";
    }

    /// <summary>0.39: the world "Weiterspielen" loads (shown on the loading screen at once).</summary>
    public string ContinueTarget { get; private set; }

    void RaiseOptions() => OptionsRequested?.Invoke();
    void RaiseUpdate() => UpdateRequested?.Invoke();

    const float ButtonHeight = 52, Gap = 12, CaptionHeight = 26;
    /// <summary>Height of the tallest page: six buttons (the top page; caption + three buttons are less).</summary>
    const float PageHeight = 6 * ButtonHeight + 5 * Gap;

    static VBoxContainer PageBox(Control pages)
    {
        var box = UiTheme.VBox((int)Gap);
        box.SetAnchorsPreset(LayoutPreset.TopWide);
        box.MouseFilter = MouseFilterEnum.Ignore;
        pages.AddChild(box);
        return box;
    }

    static void Caption(VBoxContainer box, string text)
    {
        var caption = UiTheme.Label(text, 18, UiTheme.AccentHover, bold: true);
        caption.CustomMinimumSize = new Vector2(0, CaptionHeight);
        caption.VerticalAlignment = VerticalAlignment.Bottom;
        box.AddChild(caption);
    }

    static Button MenuButton(VBoxContainer box, string text, Action action)
    {
        var b = UiTheme.Button(text, 360, (int)ButtonHeight, 20);
        b.Alignment = HorizontalAlignment.Left;
        b.Pressed += action;
        box.AddChild(b);
        return b;
    }

    /// <summary>True while the Einzelspieler page is shown.</summary>
    public bool IsSinglePlayerPage => _single.Visible;

    /// <summary>True while the Mehrspieler page is shown.</summary>
    public bool IsMultiplayerPage => _multi.Visible;

    /// <summary>
    /// 0.13: the world list and the server list become part of the menu pages (drawn next to
    /// the buttons, see <see cref="MenuBrowser"/>). Call once after the menu is in the tree.
    /// </summary>
    public void AttachBrowsers(LoadWorldDialog worlds, MultiplayerDialog mp)
    {
        _worlds = worlds;
        _mp = mp;
        worlds.Visible = false;
        mp.Visible = false;
        AddChild(worlds);
        AddChild(mp);
        mp.BackFocus = _mpBack;
        worlds.WorldRenamed += _ => SetContinueTarget(SaveSystem.LatestPlayable()?.Meta.Name);
    }

    /// <summary>Top level (Einzelspieler, Mehrspieler, Optionen, Beenden); focuses its first button if visible.</summary>
    public void ShowTop()
    {
        _single.Visible = false;
        _multi.Visible = false;
        _top.Visible = true;
        if (_worlds != null) _worlds.Visible = false;
        if (_mp != null) _mp.Visible = false;
        FocusFirst();
    }

    /// <summary>The Einzelspieler page (Weiterspielen, Neue Welt, Zurück) with the world list.</summary>
    public void ShowSinglePlayer()
    {
        _top.Visible = false;
        _multi.Visible = false;
        _single.Visible = true;
        if (_mp != null) _mp.Visible = false;
        _worlds?.Open(SaveSystem.ListWorlds());
        PlaceBrowsers();
        FocusFirst();
    }

    /// <summary>The Mehrspieler page (Server hinzufügen, Direkt verbinden, Zurück) with the server list.</summary>
    public void ShowMultiplayer()
    {
        _top.Visible = false;
        _single.Visible = false;
        _multi.Visible = true;
        if (_worlds != null) _worlds.Visible = false;
        _mp?.Open();
        PlaceBrowsers();
        if (_mp == null) FocusFirst();
    }

    /// <summary>
    /// When the menu comes back (from "Neue Welt", options, a failed join): the list of the
    /// current page is shown again and the world list reread (a world may have been saved).
    /// </summary>
    public void RefreshPage()
    {
        if (_single.Visible) _worlds?.Open(SaveSystem.ListWorlds());
        else if (_worlds != null) _worlds.Visible = false;
        if (_multi.Visible)
        {
            if (_mp != null && !_mp.Visible) _mp.Open();
        }
        else if (_mp != null) _mp.Visible = false;
        PlaceBrowsers();
    }

    /// <summary>Esc: closes the delete question, else from a sub-page back to the top level. True if Esc was used.</summary>
    public bool HandleCancel()
    {
        if (!IsVisibleInTree()) return false;
        if (_multi.Visible)
        {
            if (_mp == null || !_mp.HandleCancel()) ShowTop();
            return true;
        }
        if (!_single.Visible) return false;
        if (_worlds != null && _worlds.ConfirmOpen) _worlds.CloseConfirm();
        else ShowTop();
        return true;
    }

    /// <summary>Focuses the first button of the current page ("Weiterspielen" if there is a save).</summary>
    public void FocusFirst()
    {
        if (!IsVisibleInTree()) return;
        if (_top.Visible) _singlePlayer.GrabFocus();
        else if (_multi.Visible)
        {
            if (_mp != null && _mp.Visible) _mp.FocusStart();
            else _mpBack.GrabFocus();
        }
        else if (_continue.Visible) _continue.GrabFocus();
        else _newWorld.GrabFocus();
    }

    /// <summary>The list panel's rect: right of the title and buttons, from the top margin down to the footer.</summary>
    public Rect2 BrowserRect()
    {
        var own = GetGlobalRect();
        float left = _col.GetGlobalRect().End.X - own.Position.X + 56f;
        float right = own.Size.X - 40f;
        // Never narrower than 520 units: on very narrow windows the panel may cover the title's end.
        if (right - left < 520f) left = Mathf.Max(right - 520f, 96f + 360f + 24f);
        return new Rect2(left, 40f, right - left, own.Size.Y - 40f - 64f);
    }

    void PlaceBrowsers()
    {
        if (!IsVisibleInTree()) return;
        if (_single.Visible && _worlds != null && _worlds.Visible) _worlds.Place(BrowserRect());
        if (_multi.Visible && _mp != null && _mp.Visible) _mp.Place(BrowserRect());
    }

    public override void _Process(double delta)
    {
        if (!Visible || _top.Visible) return;
        PlaceBrowsers();
        if (_multi.Visible && _mp != null)
        {
            _mpAdd.Disabled = !_mp.CanAdd;
            _mpAdd.TooltipText = _mp.IsBusy || _mp.CanAdd ? "" : $"Höchstens {GameSettings.MaxServers} Server.";
            _mpDirect.Disabled = _mp.IsBusy;
            _mpBack.Text = _mp.IsBusy ? "Abbrechen" : "Zurück";
        }
    }
}
