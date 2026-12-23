using System;
using Godot;

namespace Gnomeworks.UI;

/// <summary>Which pause menu to show: own world, own world open to others, or joined someone else's.</summary>
public enum PauseMode { Single, Host, Client }

/// <summary>
/// Esc menu. The world keeps running in the background (K37 default for multiplayer).
/// Single: save, options, help, hero look (0.49), "Für Mitspieler öffnen", main menu, quit. Host: the same without
/// "Für Mitspieler öffnen", plus a network line. Client: options, "Verbindung trennen" and
/// "Beenden" (nothing to save; the world belongs to the host).
/// </summary>
public partial class PauseMenu : Control
{
    /// <summary>Button "Für Mitspieler öffnen" (Single only).</summary>
    public event Action OpenToNetworkRequested;
    /// <summary>0.49: button "Mitspieler und Einstellungen" (Host only; HostDialog).</summary>
    public event Action HostSettingsRequested;
    /// <summary>Button "Verbindung trennen" (Client only; back to the main menu).</summary>
    public event Action DisconnectRequested;

    public event Action ResumeRequested;
    public event Action SaveRequested;
    public event Action MainMenuRequested;
    /// <summary>"Speichern und beenden" (Single, Host) or "Beenden" (Client).</summary>
    public event Action QuitRequested;
    /// <summary>CONTRACT: button "Optionen" (added by the options agent).</summary>
    public event Action OptionsRequested;
    /// <summary>0.49: button "Hilfe" (the wiki).</summary>
    public event Action HelpRequested;
    /// <summary>0.49: button "Fehler melden" (BugReportDialog49).</summary>
    public event Action ReportRequested;
    /// <summary>0.49: button "Held gestalten".</summary>
    public event Action SkinRequested;

    readonly Button _resume;
    readonly Button _save;
    readonly Button _openToNetwork;
    readonly Button _hostSettings;
    readonly Button _mainMenu;
    readonly Button _disconnect;
    readonly Button _quit;
    readonly Control _info;
    readonly Label _infoText;
    readonly Label _infoDot;

    public PauseMode Mode { get; private set; } = PauseMode.Single;

    public PauseMenu()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 380, 10);
        box.AddChild(UiTheme.Label("Pause", 30, UiTheme.Text, bold: true));

        // Network line under the title (Host/Client): coloured dot + text.
        var info = UiTheme.HBox(8);
        info.MouseFilter = MouseFilterEnum.Ignore;
        _infoDot = UiTheme.Label("●", 16, UiTheme.Positive);
        _infoDot.VerticalAlignment = VerticalAlignment.Center;
        info.AddChild(_infoDot);
        _infoText = UiTheme.Label("", 15, UiTheme.TextDim);
        _infoText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _infoText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _infoText.VerticalAlignment = VerticalAlignment.Center;
        info.AddChild(_infoText);
        info.Visible = false;
        box.AddChild(info);
        _info = info;

        box.AddChild(UiTheme.Spacer(6));
        _resume = Add(box, "Weiterspielen", () => ResumeRequested?.Invoke());
        _save = Add(box, "Speichern", () => SaveRequested?.Invoke());
        Add(box, "Optionen", RaiseOptions);
        var help = UiTheme.HBox(10); // one row: the menu fits on a small screen
        box.AddChild(help);
        Add(help, "Hilfe", () => HelpRequested?.Invoke());
        Add(help, "Fehler melden", () => ReportRequested?.Invoke());
        Add(box, "Held gestalten", () => SkinRequested?.Invoke());
        _openToNetwork = Add(box, "Für Mitspieler öffnen", RaiseOpenToNetwork);
        _hostSettings = Add(box, "Mitspieler und Einstellungen", () => HostSettingsRequested?.Invoke()); // 0.49
        _mainMenu = Add(box, "Speichern und Hauptmenü", () => MainMenuRequested?.Invoke());
        _disconnect = Add(box, "Verbindung trennen", RaiseDisconnect);
        _quit = Add(box, "Speichern und beenden", () => QuitRequested?.Invoke());
        SetMode(PauseMode.Single);
    }

    static Button Add(BoxContainer box, string text, Action action)
    {
        var b = UiTheme.Button(text, 0, 48);
        b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        b.Pressed += action;
        box.AddChild(b);
        return b;
    }

    /// <summary>
    /// Switches the buttons; <paramref name="networkInfo"/> is shown under the title for
    /// Host/Client (e.g. "Offen auf Port 7777 · 2 Spieler"). Can be called again while open
    /// to update the line.
    /// </summary>
    public void SetMode(PauseMode mode, string networkInfo = null)
    {
        Mode = mode;
        bool client = mode == PauseMode.Client;
        _save.Visible = !client;
        _mainMenu.Visible = !client;
        _openToNetwork.Visible = mode == PauseMode.Single;
        _hostSettings.Visible = mode == PauseMode.Host;
        _disconnect.Visible = client;
        _quit.Text = client ? "Beenden" : "Speichern und beenden";

        bool showInfo = mode != PauseMode.Single && !string.IsNullOrWhiteSpace(networkInfo);
        _info.Visible = showInfo;
        _infoText.Text = showInfo ? networkInfo.Trim() : "";
        _infoDot.AddThemeColorOverride("font_color", client ? UiTheme.AccentHover : UiTheme.Positive);

        // A button that just disappeared loses the focus; keyboard users land on "Weiterspielen".
        if (IsVisibleInTree())
        {
            var owner = GetViewport().GuiGetFocusOwner();
            if (owner == null || !owner.IsVisibleInTree()) _resume.GrabFocus();
        }
    }

    void RaiseOptions() => OptionsRequested?.Invoke();
    void RaiseOpenToNetwork() => OpenToNetworkRequested?.Invoke();
    void RaiseDisconnect() => DisconnectRequested?.Invoke();

    public void Open()
    {
        Visible = true;
        _resume.GrabFocus();
    }
}
