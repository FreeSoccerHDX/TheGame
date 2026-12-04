using System;
using Godot;

namespace ModularSandbox.UI;

/// <summary>Esc menu. The world keeps running in the background (K37 default for multiplayer).</summary>
public partial class PauseMenu : Control
{
    public event Action ResumeRequested;
    public event Action SaveRequested;
    public event Action MainMenuRequested;
    public event Action QuitRequested;
    /// <summary>CONTRACT: button "Optionen" (added by the options agent).</summary>
    public event Action OptionsRequested;

    readonly Button _resume;

    public PauseMenu()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 380, 10);
        box.AddChild(UiTheme.Label("Pause", 30, UiTheme.Text, bold: true));
        box.AddChild(UiTheme.Spacer(6));
        _resume = Add(box, "Weiterspielen", () => ResumeRequested?.Invoke());
        Add(box, "Speichern", () => SaveRequested?.Invoke());
        Add(box, "Optionen", RaiseOptions);
        Add(box, "Speichern und Hauptmenü", () => MainMenuRequested?.Invoke());
        Add(box, "Speichern und beenden", () => QuitRequested?.Invoke());
    }

    static Button Add(VBoxContainer box, string text, Action action)
    {
        var b = UiTheme.Button(text, 0, 48);
        b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        b.Pressed += action;
        box.AddChild(b);
        return b;
    }

    void RaiseOptions() => OptionsRequested?.Invoke();

    public void Open()
    {
        Visible = true;
        _resume.GrabFocus();
    }
}
