using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.20 async save: a small "Speichern …" badge in the bottom-right corner while a save or backup is written in
/// the background (also over the menus and while quitting), and the German notice when a background save failed.
/// Polls <see cref="SaveSystem.Writing"/>; shown at least <see cref="MinSeconds"/> so a fast save does not flicker.
/// </summary>
public partial class SaveIndicator : Control
{
    const double MinSeconds = 0.6, ErrorSeconds = 8.0;

    readonly PanelContainer _panel;
    readonly Label _label;
    double _shown, _error;

    /// <summary>The badge is visible (tests and screenshots).</summary>
    public bool Showing => _panel.Visible;
    /// <summary>Text on the badge ("Speichern …" or the failure notice).</summary>
    public string Text => _label.Text;

    public SaveIndicator()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(UiTheme.Panel, 0.82f), 6, new Color(1, 1, 1, 0.08f), 1, 12, 6));
        _panel.SetAnchorsPreset(LayoutPreset.BottomRight);
        _panel.GrowHorizontal = GrowDirection.Begin;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetRight = -16;
        _panel.OffsetBottom = -48; // above the key help line at the bottom
        _label = UiTheme.Label("Speichern …", 15, UiTheme.TextDim);
        _panel.AddChild(_label);
        AddChild(_panel);
    }

    /// <summary>Shows "Speichern fehlgeschlagen: …" for a few seconds (main thread).</summary>
    public void ShowError(string reason) =>
        ShowNotice("Speichern fehlgeschlagen: " + (string.IsNullOrWhiteSpace(reason) ? "Unbekannter Fehler." : reason.Trim()));

    /// <summary>0.49: any failure notice around saving (e.g. an automatic backup) for a few seconds.</summary>
    public void ShowNotice(string text)
    {
        if (text.Length > 160) text = text[..157] + "…";
        _label.Text = text;
        _label.AddThemeColorOverride("font_color", UiTheme.Danger.Lightened(0.25f));
        _error = ErrorSeconds;
        _panel.Visible = true;
    }

    /// <summary>0.49: the failure is dealt with or asked about elsewhere.</summary>
    public void ClearNotice() => _error = _error > 0 ? 0.001 : 0;

    public override void _Process(double delta)
    {
        if (_error > 0)
        {
            _error -= delta;
            if (_error > 0) return;
            _label.AddThemeColorOverride("font_color", UiTheme.TextDim);
        }
        if (SaveSystem.Writing)
        {
            _label.Text = "Speichern …";
            _panel.Visible = true;
            _shown = MinSeconds;
            return;
        }
        _shown -= delta;
        _panel.Visible = _shown > 0;
    }
}
