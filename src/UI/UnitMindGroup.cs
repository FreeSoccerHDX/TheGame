using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.30 worker intelligence levels 0-2: the row "Selbstständigkeit" of the unit panel. Four buttons hold the selected
/// workers at a level ("Nur Befehle" = 0, "Wiederholen" = 1, "Selbst wählen" = 2) or let them use the village's level
/// ("Wie das Dorf"); UnitControl sends WorkerMindCommand, the authority checks the team and syncs Unit.Mind.
/// Choices above the team's level are greyed out (they would change nothing).
/// </summary>
public partial class UnitMindGroup : HBoxContainer
{
    readonly Button[] _buttons = new Button[IntelligenceRules.MindChoices.Length];
    readonly Label _title;

    /// <summary>A choice was pressed: the cap (-1 = the village's level, 0..2 = held there).</summary>
    public event Action<int> Requested;

    /// <summary>The button of a cap (-1, 0, 1, 2), tests.</summary>
    public Button ButtonOf(int cap)
    {
        for (int i = 0; i < _buttons.Length; i++)
            if (IntelligenceRules.MindChoices[i].Cap == cap) return _buttons[i];
        return null;
    }

    /// <summary>"Selbstständigkeit: Nur Befehle" (the shared choice of the selection, or "gemischt"; tests).</summary>
    public string StateText { get; private set; } = "";

    public UnitMindGroup()
    {
        AddThemeConstantOverride("separation", 4);
        Alignment = AlignmentMode.Center;
        MouseFilter = MouseFilterEnum.Ignore;
        _title = UiTheme.Label("Selbstständigkeit:", 12, UiTheme.AccentHover, bold: true);
        _title.MouseFilter = MouseFilterEnum.Pass;
        _title.TooltipText = "Wie selbstständig die ausgewählten Arbeiter arbeiten. Niedriger halten geht immer, höher als die "
                             + "Arbeiter-Intelligenz des Dorfes (Forschung im Dorfzentrum) nicht.";
        AddChild(_title);
        for (int i = 0; i < _buttons.Length; i++)
        {
            var (cap, label, tip) = IntelligenceRules.MindChoices[i];
            var b = UiTheme.Button(label, 0, 22, 12);
            b.Name = "Mind_" + (cap < 0 ? "team" : cap.ToString());
            b.FocusMode = FocusModeEnum.None;
            b.ToggleMode = true;
            b.TooltipText = tip;
            b.MouseFilter = MouseFilterEnum.Stop;
            b.Pressed += () =>
            {
                Requested?.Invoke(cap);
                AudioManager.Play(Sfx.UiClick);
            };
            _buttons[i] = b;
            AddChild(b);
        }
    }

    /// <summary>
    /// Shows the selection's choice: <paramref name="mind"/> = the shared Unit.Mind (null = mixed), <paramref name="teamLevel"/>
    /// = the village's level (choices at or above it are greyed out except "Wie das Dorf").
    /// </summary>
    public void Set(byte? mind, int teamLevel)
    {
        for (int i = 0; i < _buttons.Length; i++)
        {
            int cap = IntelligenceRules.MindChoices[i].Cap;
            _buttons[i].SetPressedNoSignal(mind is { } m && IntelligenceRules.CapOf(m) == cap);
            _buttons[i].Disabled = cap >= 0 && cap >= teamLevel && !(mind is { } m2 && IntelligenceRules.CapOf(m2) == cap);
        }
        StateText = "Selbstständigkeit: " + (mind is { } x ? IntelligenceRules.MindText(x) : "gemischt");
    }
}
