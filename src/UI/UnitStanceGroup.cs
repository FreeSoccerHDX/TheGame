using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.34 military control: the group "Haltung" of the unit panel when soldiers are selected (instead of the workers'
/// "Selbstständigkeit"). Four toggle buttons for the stances (Angreifen, Verteidigen, Fliehen, Standhaft – V cycles),
/// then "Stellung halten" (G, a flag of its own) and "Patrouille" (T, starts placing the patrol points). UnitView sends
/// the TroopCommands; the authority checks the team.
/// </summary>
public partial class UnitStanceGroup : VBoxContainer
{
    readonly Button[] _stances = new Button[MilitaryRules.Stances.Length];
    readonly Button _hold, _patrol;
    string _keys;
    readonly HBoxContainer _stanceRow = UiTheme.HBox(4);

    /// <summary>0.49: the second row with the commands (the panel puts "Stopp" at its end).</summary>
    public HBoxContainer CommandRow { get; } = UiTheme.HBox(4);

    /// <summary>A stance button was pressed.</summary>
    public event Action<TroopStance> StanceRequested;
    /// <summary>"Stellung halten" was toggled (true = hold).</summary>
    public event Action<bool> HoldRequested;
    /// <summary>"Patrouille" was pressed.</summary>
    public event Action PatrolRequested;

    /// <summary>"Haltung: Angreifen · Stellung halten" (tests).</summary>
    public string StateText { get; private set; } = "";

    /// <summary>The button of a stance (tests).</summary>
    public Button ButtonOf(TroopStance s) => _stances[Math.Max(0, Array.IndexOf(MilitaryRules.Stances, s))];
    public Button HoldButton => _hold;

    public UnitStanceGroup()
    {
        AddThemeConstantOverride("separation", 5);
        foreach (var row in new[] { _stanceRow, CommandRow })
        {
            row.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(row);
        }
        MouseFilter = MouseFilterEnum.Ignore;
        var title = UiTheme.Label("Haltung", 13, UiTheme.AccentHover, bold: true);
        title.MouseFilter = MouseFilterEnum.Pass;
        title.TooltipText = KeyText.Resolve("Wie die ausgewählten Soldaten von selbst handeln,\nwenn sie keinen Befehl ausführen. Taste {key:troop_stance} wechselt reihum.");
        title.CustomMinimumSize = new Vector2(62, 0);
        _stanceRow.AddChild(title);
        for (int i = 0; i < _stances.Length; i++)
        {
            var s = MilitaryRules.Stances[i];
            var b = Make(MilitaryRules.StanceName(s), "Stance_" + s, MilitaryRules.StanceTip(s), _stanceRow);
            b.Pressed += () =>
            {
                StanceRequested?.Invoke(s);
                AudioManager.Play(Sfx.UiClick);
            };
            _stances[i] = b;
        }
        _hold = Make(KeyText.Resolve("Stellung halten ({key:troop_hold})"), "Hold", MilitaryRules.HoldTip, CommandRow);
        _hold.Pressed += () =>
        {
            HoldRequested?.Invoke(_hold.ButtonPressed);
            AudioManager.Play(Sfx.UiClick);
        };
        _patrol = Make(KeyText.Resolve("Patrouille ({key:troop_patrol})"), "Patrol", MilitaryRules.PatrolTip, CommandRow);
        _patrol.ToggleMode = false;
        _patrol.Pressed += () =>
        {
            PatrolRequested?.Invoke();
            AudioManager.Play(Sfx.UiClick);
        };
    }

    Button Make(string text, string name, string tip, HBoxContainer row)
    {
        var b = CraftingStyle.SmallButton(text, 0, UnitMindGroup.RowHeight, 12);
        b.Name = name;
        b.FocusMode = FocusModeEnum.None;
        b.ToggleMode = true;
        b.TooltipText = tip;
        b.MouseFilter = MouseFilterEnum.Stop;
        row.AddChild(b);
        return b;
    }

    /// <summary>Shows the selection's stance (null = mixed) and hold flag (null = mixed); <paramref name="placing"/> = patrol points are being set.</summary>
    public void Set(TroopStance? stance, bool? holding, bool placing)
    {
        for (int i = 0; i < _stances.Length; i++)
            _stances[i].SetPressedNoSignal(stance == MilitaryRules.Stances[i]);
        _hold.SetPressedNoSignal(holding == true);
        _patrol.Disabled = placing;
        RefreshKeys();
        StateText = "Haltung: " + (stance is { } s ? MilitaryRules.StanceName(s) : "gemischt")
                    + (holding == true ? " · Stellung halten" : holding == null ? " · Stellung teils gehalten" : "");
    }

    /// <summary>0.43: button texts and tooltips follow rebound keys ("{key:…}").</summary>
    void RefreshKeys()
    {
        string keys = KeyText.Resolve("{key:troop_hold}|{key:troop_patrol}|{key:troop_stance}|{key:select}|{key:command}");
        if (keys == _keys) return; // unchanged bindings (called with every panel refresh)
        _keys = keys;
        _hold.Text = KeyText.Resolve("Stellung halten ({key:troop_hold})");
        _hold.TooltipText = MilitaryRules.HoldTip;
        _patrol.Text = KeyText.Resolve("Patrouille ({key:troop_patrol})");
        _patrol.TooltipText = MilitaryRules.PatrolTip;
        for (int i = 0; i < _stances.Length; i++) _stances[i].TooltipText = MilitaryRules.StanceTip(MilitaryRules.Stances[i]);
    }
}
