using System;
using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// Overlay of the worker selection (0.11, created by World.UnitView on its own canvas layer below
/// the menus): the selection rectangle while dragging, a small panel with the selected workers
/// (count, jobs, load) above the hint bar and the button "Untätige Arbeiter (n)" at the top right.
/// </summary>
public partial class UnitPanel : Control
{
    readonly Panel _rect;
    readonly PanelContainer _panel;
    readonly Label _title;
    readonly Label _jobs;
    readonly Label _hint;
    readonly Button _idle;

    /// <summary>"Untätige Arbeiter" was clicked.</summary>
    public event Action IdleClicked;

    /// <summary>The idle button (tests).</summary>
    public Button IdleButton => _idle;
    /// <summary>The selection panel (tests, screenshots).</summary>
    public PanelContainer SelectionPanel => _panel;
    /// <summary>Text of the selection panel (tests).</summary>
    public string PanelText => _panel.Visible ? $"{_title.Text} | {_jobs.Text}" : "";

    public UnitPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiTheme.Create();

        _rect = new Panel { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        var box = new StyleBoxFlat { BgColor = new Color(0.45f, 1f, 0.5f, 0.12f), BorderColor = new Color(0.55f, 1f, 0.6f, 0.9f) };
        box.SetBorderWidthAll(2);
        _rect.AddThemeStyleboxOverride("panel", box);
        AddChild(_rect);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.82f), 8, new Color(0.45f, 1f, 0.5f, 0.5f), 1, 14, 8));
        _panel.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _panel.GrowHorizontal = GrowDirection.Both;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetBottom = -62;
        var v = UiTheme.VBox(2);
        _panel.AddChild(v);
        _title = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        _jobs = UiTheme.Label("", 14, UiTheme.TextDim);
        _hint = UiTheme.Label("Rechtsklick: Befehl (Baum, Stein, Baustelle, Haufen, Boden) · Esc: abwählen", 12, UiTheme.TextDim);
        foreach (var l in new[] { _title, _jobs, _hint })
        {
            l.HorizontalAlignment = HorizontalAlignment.Center;
            v.AddChild(l);
        }
        AddChild(_panel);

        _idle = UiTheme.Button("", 0, 30, 14);
        _idle.SetAnchorsPreset(LayoutPreset.TopRight);
        _idle.GrowHorizontal = GrowDirection.Begin;
        _idle.OffsetRight = -20;
        _idle.OffsetTop = 128;
        _idle.Visible = false;
        _idle.FocusMode = FocusModeEnum.None;
        _idle.TooltipText = "Wählt den nächsten untätigen Arbeiter aus (Taste .)";
        _idle.Pressed += () => IdleClicked?.Invoke();
        AddChild(_idle);
    }

    /// <summary>Shows the selection rectangle between two screen points; null hides it.</summary>
    public void ShowRect(Rect2? rect)
    {
        _rect.Visible = rect.HasValue;
        if (rect is not { } r) return;
        // Screen (viewport) coordinates → this control's coordinates (UI scaling).
        var inv = GetGlobalTransformWithCanvas().AffineInverse();
        var a = inv * r.Position;
        var b = inv * r.End;
        _rect.Position = new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y));
        _rect.Size = (b - a).Abs();
    }

    /// <summary>Selection panel: title ("3 Arbeiter ausgewählt") and the job line; empty title hides it.</summary>
    public void SetSelection(string title, string jobs)
    {
        _panel.Visible = !string.IsNullOrEmpty(title);
        _title.Text = title ?? "";
        _jobs.Text = jobs ?? "";
    }

    /// <summary>Number of idle workers of the own team (0 hides the button).</summary>
    public void SetIdleCount(int count)
    {
        _idle.Visible = count > 0;
        _idle.Text = $"Untätige Arbeiter ({count})";
    }
}
