using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.31 (agent U): the watchtower part of the building window (StorageWindow): range and damage at its level,
/// the crew (archers up / places, on the way), every archer with "Hinauswerfen" (SetCrewCommand with Release;
/// 0.33: a swap – another worker takes the place, the limit stays), the allowed crew with − / +, and the hit points with the repair state
/// ("Selbst reparieren" lets Main start the hero's repair work). The upgrade is the window's UpgradeSection.
/// </summary>
public partial class TowerSection : PanelContainer
{
    readonly Label _stats, _crewLine, _health, _repair;
    readonly VBoxContainer _archers;
    readonly Label _crewValue;
    readonly Button _less, _more, _repairButton, _call;
    readonly ProgressBar _healthBar;
    readonly List<(Label Text, Button Kick, long Id)> _rows = new();
    WorldSession _session;
    long _buildingId;
    double _update;

    /// <summary>"Selbst reparieren" was pressed for the tower (Main starts the hero's repair work).</summary>
    public event Action<long> RepairPressed;

    Control _crewRow;

    /// <summary>0.46: the parts about the crew (a Teslaturm has none).</summary>
    void ShowCrew(bool on) => _archers.Visible = _call.Visible = _crewRow.Visible = on;

    readonly Label _heading = CraftingStyle.Text("Wachturm", 13, UiTheme.AccentHover, bold: true);

    public TowerSection()
    {
        Name = "Tower";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(6);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        col.AddChild(_heading);
        _stats = CraftingStyle.Text("", 14, UiTheme.Text);
        _stats.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _stats.CustomMinimumSize = new Vector2(280, 0);
        col.AddChild(_stats);

        _crewLine = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        _crewLine.Name = "Crew";
        col.AddChild(_crewLine);
        _archers = CraftingStyle.Quiet(UiTheme.VBox(4));
        _archers.Name = "Archers";
        col.AddChild(_archers);
        _call = CraftingStyle.SmallButton("Bogenschützen holen", 0, 28, 13); // 0.34: only archers garrison towers
        _call.Name = "CallArchers";
        _call.TooltipText = "Freie Bogenschützen in der Nähe (bis 80 m) steigen auf die freien Plätze.\nArbeiter haben keinen Bogen und besetzen keinen Turm.\nDu kannst auch Bogenschützen auswählen und mit Rechtsklick auf den Turm schicken.\n" + CraftSources.TextArchersNoArrows; // 0.40
        _call.Pressed += () => Send(new TroopCommand(null, "garrison", Target: _buildingId));
        col.AddChild(_call);
        var crewRow = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(crewRow);
        _crewRow = crewRow;
        var crewLabel = CraftingStyle.Text("Erlaubte Besatzung", 14, UiTheme.TextDim);
        crewLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        crewLabel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        crewRow.AddChild(crewLabel);
        _less = CraftingStyle.SmallButton("−", 32, 28, 16);
        _less.Name = "CrewLess";
        _less.TooltipText = "Ein Platz weniger – ein Bogenschütze steigt herab\nund bewacht den Platz neben dem Turm.";
        _less.Pressed += () => ChangeCrew(-1);
        crewRow.AddChild(_less);
        _crewValue = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        _crewValue.CustomMinimumSize = new Vector2(44, 0);
        _crewValue.HorizontalAlignment = HorizontalAlignment.Center;
        _crewValue.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        crewRow.AddChild(_crewValue);
        _more = CraftingStyle.SmallButton("+", 32, 28, 16);
        _more.Name = "CrewMore";
        _more.TooltipText = "Ein Platz mehr – ein freier Bogenschütze\nin der Nähe steigt auf.";
        _more.Pressed += () => ChangeCrew(+1);
        crewRow.AddChild(_more);

        _health = CraftingStyle.Text("", 14, UiTheme.Text);
        _health.Name = "Health";
        col.AddChild(_health);
        _healthBar = UiTheme.WorkBar(280, 10);
        col.AddChild(_healthBar);
        _repair = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _repair.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _repair.CustomMinimumSize = new Vector2(280, 0);
        col.AddChild(_repair);
        _repairButton = CraftingStyle.SmallButton("Selbst reparieren", 0, 32, 14);
        _repairButton.Name = "Repair";
        _repairButton.TooltipText = "Dein Held hämmert am Turm, bis er heil ist\n(Material aus dem Dorflager, der Rest aus deinem Inventar).";
        _repairButton.Pressed += () =>
        {
            if (_buildingId != 0) RepairPressed?.Invoke(_buildingId);
        };
        col.AddChild(_repairButton);
    }

    // ---------------------------------------------------------------- tests

    public string StatsText => _stats.Text;
    public string CrewText => _crewLine.Text;
    public string CrewValueText => _crewValue.Text;
    public string HealthText => _health.Text;
    public string RepairText => _repair.Text;
    public bool RepairButtonShown => Visible && _repairButton.Visible;
    /// <summary>Archer rows shown (unit ids).</summary>
    public IEnumerable<long> ArcherIds => _rows.Where(r => r.Id != 0 && r.Text.GetParent() is Control { Visible: true }).Select(r => r.Id);

    /// <summary>Presses "Hinauswerfen" of an archer (tests).</summary>
    public bool PressKick(long unitId)
    {
        var row = _rows.FirstOrDefault(r => r.Id == unitId);
        if (row.Kick == null || !row.Kick.IsVisibleInTree()) return false;
        Kick(unitId);
        return true;
    }

    /// <summary>Presses − (−1) or + (+1) of the crew (tests).</summary>
    public bool PressCrew(int delta)
    {
        var b = delta < 0 ? _less : _more;
        if (!Visible || b.Disabled) return false;
        ChangeCrew(delta);
        return true;
    }

    // ---------------------------------------------------------------- content

    public void Show(Building b, WorldSession session)
    {
        _session = session;
        var def = BuildingDatabase.Get(b?.Def);
        Visible = b != null && b.Construction == null && DefenseRules.IsTower(def);
        _buildingId = Visible ? b.Id : 0;
        if (!Visible) return;
        _heading.Text = CastleRules.IsCastle(def) ? "Verteidigung" : LateTowerRules.IsLate(def) ? def.Name : "Wachturm"; // 0.45
        var d = def.Defense;
        int slots = UpgradeRules.WorkerSlots(b, def), crew = TowerRules.CrewSlots(b, def);
        _stats.Text = $"{(UpgradeRules.CanUpgrade(def) ? $"Stufe {UpgradeRules.Level(b)}: " : "")}Reichweite {TowerRules.Range(b, d):0} m · {TowerRules.Damage(b, d):0.#} Schaden je Pfeil · ein Pfeil je {d.Seconds:0.#} s und Schütze";
        if (LateTowerRules.IsLate(def)) _stats.Text = LateTowerRules.ShotText(d, TowerRules.Range(b, d), TowerRules.Damage(b, d)); // 0.46
        _stats.TooltipText = slots <= 0 ? "Forschung in der Kriegsakademie und Nebel ändern Reichweite und Schaden noch." : "Forschung in der Kriegsakademie und Nebel ändern Reichweite und Schaden noch.\nBei Alarm steigen freie Bogenschützen in der Nähe auf alle Plätze.\nNur Bogenschützen besetzen Türme – Arbeiter haben keinen Bogen.";

        // Archers employed here (up or on the way).
        var archers = new List<Unit>();
        foreach (var u in session?.Units?.All ?? Enumerable.Empty<Unit>())
            if (u.Order == UnitOrder.Work && u.Target == b.Id) archers.Add(u);
        archers.Sort((x, y) => x.Id.CompareTo(y.Id));
        int up = archers.Count(u => u.Activity == UnitActivity.Inside);
        _crewLine.Text = TowerRules.GarrisonText(up, archers.Count, b, def);
        while (_rows.Count < archers.Count) AddRow();
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var line = (Control)row.Text.GetParent();
            line.Visible = i < archers.Count;
            if (i >= archers.Count) continue;
            var u = archers[i];
            _rows[i] = (row.Text, row.Kick, u.Id);
            row.Text.Text = $"{GnomeNames.Full(u)} · {(u.Activity == UnitActivity.Inside ? "oben, schießt" : "auf dem Weg")}";
            UnitLinks.Mark(row.Text, u); // 0.49
        }
        if (archers.Count == 0)
        {
            if (_rows.Count == 0) AddRow();
            var line = (Control)_rows[0].Text.GetParent();
            line.Visible = true;
            _rows[0] = (_rows[0].Text, _rows[0].Kick, 0);
            UnitLinks.Mark(_rows[0].Text, null);
            _rows[0].Text.Text = crew > 0 ? "Noch kein Schütze – nur Bogenschützen besetzen den Turm.\nWähle welche aus und klicke mit Rechts auf den Turm\noder drücke „Bogenschützen holen“." : "Keine Besatzung erlaubt.";
            _rows[0].Kick.Visible = false;
        }
        else foreach (var r in _rows) r.Kick.Visible = r.Id != 0;
        _crewValue.Text = $"{crew} / {slots}";
        _less.Disabled = crew <= 0;
        _more.Disabled = crew >= slots;
        _call.Disabled = archers.Count >= crew; // 0.34
        ShowCrew(slots > 0); // 0.46: nobody sits in a Teslaturm
        if (slots <= 0) _crewLine.Text = PowerNeedRules.Powered(b, def) ? "Ohne Besatzung: lädt sich, sobald Gegner in der Nähe sind." : "Ohne Strom schießt er nicht.";

        float hp = DefenseRules.Health(b), max = DefenseRules.MaxHealth(b);
        _health.Text = $"Zustand: {hp:0} / {max:0} Lebenspunkte";
        _healthBar.Value = max > 0 ? hp / max : 0;
        bool damaged = DefenseRules.NeedsRepair(b);
        if (damaged)
        {
            var cost = DefenseRules.RepairCost(def, b.Damage).Select(c => VillageRules.Amount(c.Item, (long)Math.Ceiling(c.Amount)));
            _repair.Text = $"Beschädigt – Arbeiter („Bauen“) reparieren ihn, solange das Material im Dorflager reicht.\nVolle Reparatur kostet: {string.Join(", ", cost)}";
            _repair.AddThemeColorOverride("font_color", UiTheme.Warning);
        }
        else
        {
            _repair.Text = "Unbeschädigt.";
            _repair.AddThemeColorOverride("font_color", UiTheme.TextDim);
        }
        _repairButton.Visible = damaged;
    }

    void AddRow()
    {
        var line = CraftingStyle.Quiet(UiTheme.HBox(6));
        _archers.AddChild(line);
        var text = CraftingStyle.Text("", 14, UiTheme.Text);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(text);
        var kick = CraftingStyle.SmallButton("Hinauswerfen", 0, 28, 13);
        kick.TooltipText = "Tauscht den Schützen aus: Er steigt herab und bewacht den Platz neben dem Turm,\nein freier Bogenschütze in der Nähe übernimmt seinen Platz.\nEr selbst darf erst nach einer Minute wieder auf diesen Turm.\nDie erlaubte Besatzung bleibt gleich (dafür − / +).";
        int index = _rows.Count;
        UnitLinks.Attach(text, () => _rows[index].Id); // 0.49
        kick.Pressed += () => Kick(_rows[index].Id);
        line.AddChild(kick);
        _rows.Add((text, kick, 0));
    }

    void Kick(long unitId)
    {
        var b = _session?.Buildings?.Get(_buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || unitId == 0) return;
        Send(new SetCrewCommand(b.Id, TowerRules.CrewSlots(b, def), unitId)); // 0.33: a swap, the limit stays
    }

    void ChangeCrew(int delta)
    {
        var b = _session?.Buildings?.Get(_buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null) return;
        Send(new SetCrewCommand(b.Id, TowerRules.CrewSlots(b, def) + delta));
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
        _update = 0;
    }

    public override void _Process(double delta)
    {
        if (!Visible || _session == null) return;
        _update -= delta;
        if (_update > 0) return;
        _update = 0.25;
        Show(_session.Buildings?.Get(_buildingId), _session);
    }
}
