using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// The group "Arbeiter-Stufe" (0.51: the word of the village, the research and the wiki; before "Selbstständigkeit") of the unit panel (0.49: title, "Träger" and "Stopp" above, the choices below). Four buttons hold the selected
/// workers at a level (Befehle = 0, Wiederholen = 1, Dorf koordiniert = 2) or let them use the village's level
/// ("Wie das Dorf"); UnitControl sends WorkerMindCommand, the authority checks the team and syncs Unit.Mind.
/// Choices above the team's level are greyed out (they would change nothing). The button "Träger" makes the
/// workers carriers of the village or lets them do other work again (TransportCommand; from level 2).
/// </summary>
public partial class UnitMindGroup : VBoxContainer
{
    readonly Button[] _buttons = new Button[IntelligenceRules.MindChoices.Length];
    readonly Label _title;

    /// <summary>A choice was pressed: the cap (-1 = the village's level, 0..2 = held there).</summary>
    public event Action<int> Requested;

    readonly Button _porter;

    /// <summary>Height of a button of the panel, and the first row (the panel puts "Stopp" at its end).</summary>
    public const int RowHeight = 25;
    public HBoxContainer HeadRow { get; } = UiTheme.HBox(4);

    /// <summary>"Träger" was pressed: true = they become carriers.</summary>
    public event Action<bool> PorterRequested;

    /// <summary>The button of a cap (-1, 0, 1, 2), tests.</summary>
    public Button ButtonOf(int cap)
    {
        for (int i = 0; i < _buttons.Length; i++)
            if (IntelligenceRules.MindChoices[i].Cap == cap) return _buttons[i];
        return null;
    }

    /// <summary>"Arbeiter-Stufe: Befehle" (the shared choice of the selection, or "gemischt"; tests).</summary>
    public string StateText { get; private set; } = "";

    public UnitMindGroup()
    {
        AddThemeConstantOverride("separation", 5);
        MouseFilter = MouseFilterEnum.Ignore;
        HeadRow.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(HeadRow);
        _title = UiTheme.Label("Arbeiter-Stufe", 14, UiTheme.AccentHover, bold: true);
        _title.MouseFilter = MouseFilterEnum.Pass;
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        HeadRow.AddChild(_title);
        var row = UiTheme.HBox(4);
        row.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(row);
        for (int i = 0; i < _buttons.Length; i++)
        {
            var (cap, label, tip) = IntelligenceRules.MindChoices[i];
            var b = CraftingStyle.SmallButton(label, 0, RowHeight, 14);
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
            row.AddChild(b);
        }
        _porter = CraftingStyle.SmallButton("Träger", 0, RowHeight, 14);
        _porter.Name = "Porter";
        _porter.FocusMode = FocusModeEnum.None;
        _porter.ToggleMode = true;
        _porter.MouseFilter = MouseFilterEnum.Stop;
        _porter.Pressed += () =>
        {
            PorterRequested?.Invoke(_porter.ButtonPressed);
            AudioManager.Play(Sfx.UiClick);
        };
        HeadRow.AddChild(_porter);
    }

    /// <summary>
    /// Shows the selection's choice: <paramref name="mind"/> = the shared Unit.Mind (null = mixed), <paramref name="teamLevel"/>
    /// = the village's level (choices at or above it are greyed out except "Wie das Dorf"), <paramref name="porters"/> of
    /// <paramref name="workers"/> selected ones are carriers, <paramref name="held"/> do not follow the village's level.
    /// </summary>
    public void Set(byte? mind, int teamLevel, int porters = 0, int workers = 1, int held = 0)
    {
        _title.TooltipText = "Auf welcher Arbeiter-Stufe die ausgewählten Arbeiter arbeiten. Niedriger halten geht immer,\nhöher als die Stufe des Dorfes (Forschung im Dorfzentrum) nicht.\n"
                             + $"Das Dorf: Arbeiter-{IntelligenceRules.LevelText(teamLevel)}." + (mind != null || held == 0 ? "" : held == 1 ? "\n1 Arbeiter der Auswahl wird niedriger gehalten." : $"\n{held} Arbeiter der Auswahl werden niedriger gehalten.");
        _porter.SetPressedNoSignal(workers > 0 && porters == workers);
        _porter.Disabled = !IntelligenceRules.UsesBoard(teamLevel);
        _porter.TooltipText = _porter.Disabled ? TransportRules.TextNeedsVillage
            : "Träger holen volle Ausgänge ab und bringen Material, sonst nichts.\nNochmal drücken: wieder jede Arbeit.";
        for (int i = 0; i < _buttons.Length; i++)
        {
            int cap = IntelligenceRules.MindChoices[i].Cap;
            _buttons[i].SetPressedNoSignal(mind is { } m && IntelligenceRules.CapOf(m) == cap);
            _buttons[i].Disabled = cap >= 0 && cap >= teamLevel && !(mind is { } m2 && IntelligenceRules.CapOf(m2) == cap);
        }
        StateText = "Arbeiter-Stufe: " + (mind is { } x ? IntelligenceRules.MindText(x) : "gemischt") + (porters == 0 ? "" : porters == workers ? " · Träger" : $" · {porters} Träger");
    }
}
