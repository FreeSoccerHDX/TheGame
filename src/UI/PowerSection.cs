using System;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.16 (agent A): the power part of the building window (StorageWindow, registered through BuildingWindowSections)
/// for every power building: the network line "Erzeugung … kW · Verbrauch … kW · … %" and what power means for this
/// building – a pole's reach and connections, an industry building's speed (×2 with full power, base speed without),
/// the steam engine's state (logs, stoker). While it is shown PowerView draws the building's connection lines and
/// AreaOverlay the pole's range circle. Computed from the mirrored buildings, so it works the same for clients.
/// </summary>
public partial class PowerSection : PanelContainer, IBuildingWindowSection
{
    readonly Label _title, _net, _detail;
    long _buildingId;
    // 0.32 fuel generators (GeneratorRules): burn bar of the burning item, time left, the on/off switch
    readonly VBoxContainer _fuelBox;
    readonly ProgressBar _burnBar;
    readonly Label _burnText;
    readonly Button _toggle;
    WorldSession _session;
    bool _generator, _off, _drawing;
    string _burnItem;
    float _syncLeft;
    double _syncAge, _stored, _demandCheck;

    /// <summary>Registers the section for every building window (Main._Ready, once).</summary>
    public static void Register() => BuildingWindowSections.Register(Create);

    static Control Create() => new PowerSection();

    public PowerSection()
    {
        Name = "PowerSection";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(4);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _title = CraftingStyle.Text("Strom", 13, UiTheme.AccentHover, bold: true);
        col.AddChild(_title);
        _net = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        col.AddChild(_net);
        _detail = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_detail);

        // 0.32: fuel generators – what burns, how long it lasts, and the switch
        _fuelBox = CraftingStyle.Quiet(UiTheme.VBox(4));
        _fuelBox.Visible = false;
        col.AddChild(_fuelBox);
        _burnBar = UiTheme.WorkBar(230, 12);
        _burnBar.MouseFilter = MouseFilterEnum.Pass;
        var fire = UiTheme.Box(UiTheme.Warning, 5, null, 0, 0, 0);
        _burnBar.AddThemeStyleboxOverride("fill", fire);
        _burnBar.TooltipText = "Wie viel vom brennenden Stück noch übrig ist.\nEs brennt nur herunter, solange im Netz Strom gebraucht wird.\nEingelegter Brennstoff wird sofort angezündet und kann dann nicht mehr herausgenommen werden.";
        _fuelBox.AddChild(_burnBar);
        _burnText = CraftingStyle.Text("", 13, UiTheme.Text);
        _burnText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _burnText.CustomMinimumSize = new Vector2(230, 0);
        _fuelBox.AddChild(_burnText);
        _toggle = CraftingStyle.SmallButton(GeneratorRules.TextOn, 0, 32, 15);
        _toggle.Name = "GeneratorToggle";
        _toggle.Pressed += Toggle;
        _fuelBox.AddChild(_toggle);
    }

    /// <summary>0.32: the on/off button of a generator (tests).</summary>
    public Button ToggleButton => _toggle;
    /// <summary>0.32: the burn line of a generator (tests).</summary>
    public string BurnText => _burnText.Text;
    /// <summary>0.32: the burn bar value 0..1 (tests).</summary>
    public double BurnValue => _burnBar.Value;
    /// <summary>0.32: the fuel part is shown (tests).</summary>
    public bool FuelVisible => _fuelBox.Visible && Visible;

    void Toggle()
    {
        if (_session?.Actions == null || _buildingId == 0 || !_generator) return;
        _session.Actions.Send(new SetGeneratorCommand(_buildingId, _off));
        Core.AudioManager.Play(Core.Sfx.UiClick);
    }

    /// <summary>The section shown last (tests).</summary>
    public static PowerSection Last { get; private set; }
    public string NetText => _net.Text;
    public string DetailText => _detail.Text;
    /// <summary>0.33: the section's title ("Strom · Reichweite …"; tests).</summary>
    public string TitleText => _title.Text;
    public long BuildingId => _buildingId;

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        var all = session?.Buildings?.All;
        _session = session;
        Visible = b != null && b.Construction == null && PowerRules.IsPowerNode(def) && all != null;
        if (!Visible)
        {
            _buildingId = 0;
            _generator = false;
            return;
        }
        _buildingId = b.Id;
        Last = this;
        var graph = PowerInfo.Graph(all);
        var ids = graph.NetworkIds(b.Id);
        int links = graph.Links.Count(l => l.A == b.Id || l.B == b.Id);
        bool alone = ids == null || ids.Length <= 1;
        _net.Text = alone
            ? def.PowerRange > 0 ? "Noch nichts in Reichweite" : "Nicht verbunden – kein Strommast in Reichweite"
            : "Netz: " + PowerInfo.NetworkLine(b, all);
        _detail.Text = Detail(b, def, links, alone, all);
        var problem = PowerNeedRules.Problem(b, def, ids?.Length ?? 0); // 0.46: required power
        _detail.AddThemeColorOverride("font_color", problem == PowerProblem.None ? UiTheme.TextDim : problem == PowerProblem.Starting ? UiTheme.Positive : UiTheme.Danger);
        if (problem != PowerProblem.None)
        {
            var (s, d) = PowerInfo.Of(b, all) ?? (0f, 0f);
            _detail.Text = $"{PowerNeedRules.Title(problem)} – {(problem == PowerProblem.Starting ? "" : "steht still: ")}{PowerNeedRules.Cause(problem, s, Math.Max(d, def.PowerUse))}. Braucht {def.PowerUse:0} kW.";
        }
        _title.Text = def.PowerRange > 0 && PowerRules.LocalRange(def) < def.PowerRange ? $"Strom · Reichweite {def.PowerRange:0} m zu Masten, {PowerRules.LocalRange(def):0} m zu Gebäuden" // 0.33
            : def.PowerRange > 0 ? $"Strom · Reichweite {def.PowerRange:0} m" : "Strom";
        ShowFuel(b, def, all);
    }

    /// <summary>0.32: the fuel part of a generator window (bar, time left, stored fuel, switch); synced values, the bar runs on in _Process.</summary>
    void ShowFuel(Building b, BuildingDef def, System.Collections.Generic.IEnumerable<Building> all)
    {
        _generator = GeneratorRules.IsFuelGenerator(def);
        _fuelBox.Visible = _generator;
        if (!_generator) return;
        _off = b.Off;
        if (b.BurnItem != _burnItem || System.Math.Abs(b.BurnLeft - _syncLeft) > 0.01f)
        {
            _burnItem = b.BurnItem;
            _syncLeft = b.BurnLeft;
            _syncAge = 0;
        }
        _stored = PowerRules.StoredFuelSeconds(b, def);
        _drawing = Drawing(b, all);
        _toggle.Text = _off ? $"○ {GeneratorRules.TextOff}" : $"● {GeneratorRules.TextOn}";
        _toggle.AddThemeColorOverride("font_color", _off ? UiTheme.Danger : UiTheme.Positive);
        _toggle.TooltipText = _off
            ? "Ausgeschaltet: verbrennt nichts und liefert keinen Strom.\nDer Brennstoff bleibt drin.\nKlicken zum Einschalten."
            : "Eingeschaltet: zündet Brennstoff an und liefert Strom.\nKlicken zum Ausschalten (der Brennstoff bleibt drin).";
        UpdateBurn(b, def);
    }

    static bool Drawing(Building b, System.Collections.Generic.IEnumerable<Building> all) =>
        b.Power > 0.5f && PowerInfo.Of(b, all) is { } net && net.Demand > 0;

    /// <summary>Bar and text from the last synced time left, run down locally while the network draws power.</summary>
    void UpdateBurn(Building b, BuildingDef def)
    {
        double left = System.Math.Max(0, _syncLeft - _syncAge);
        double total = _burnItem == null ? 0 : PowerRules.FuelSecondsOf(b, def, _burnItem);
        _burnBar.Value = total > 0 ? System.Math.Clamp(left / total, 0, 1) : 0;
        string name = _burnItem == null ? "" : VillageRules.NameOf(_burnItem);
        string state = _off ? (_burnItem != null && left > 0 ? $"Ausgeschaltet – {name} wartet (noch {GeneratorRules.Duration(left)})" : "Ausgeschaltet – verbrennt nichts")
            : _burnItem == null || left <= 0 ? (_stored > 0 ? (def.WorkerSlots > 0 ? "Wartet auf den Heizer" : "Zündet an …") : def.WorkerSlots > 0 ? "Kalt – wartet auf Brennstoff aus dem Dorflager" : "Kalt – lege Brennstoff ein")
            : _drawing ? $"Brennt: {name} – noch {GeneratorRules.Duration(left)}"
            : $"Glüht: {name} – noch {GeneratorRules.Duration(left)} (brennt nur bei Verbrauch)";
        double all = left + _stored;
        string reserve = _stored > 0 ? $"Vorrat im Fach: {GeneratorRules.Duration(_stored)}" : "Kein Vorrat im Fach";
        string sum = all > 0 && !_off ? $" · zusammen {GeneratorRules.Duration(all)}" : "";
        _burnText.Text = $"{state}\n{reserve}{sum} · {GeneratorRules.Output(b, def):0} kW";
    }

    static string Detail(Building b, BuildingDef def, int links, bool alone, System.Collections.Generic.IEnumerable<Building> all)
    {
        if (def.PowerRange > 0 && PowerRules.LocalRange(def) < def.PowerRange) // 0.33: Hochspannungsmast
            return Plural.Text(links, "Verbunden mit {0} Gebäude.", "Verbunden mit {0} Gebäuden.") + $" Andere Masten bis {def.PowerRange:0} m, Erzeuger und Verbraucher bis {PowerRules.LocalRange(def):0} m werden von selbst angeschlossen.";
        if (def.PowerRange > 0)
            return Plural.Text(links, "Verbunden mit {0} Gebäude.", "Verbunden mit {0} Gebäuden.") + " Alles im Kreis wird von selbst angeschlossen – Leitungen verlegst du nicht.";
        if (PowerRules.IsBoiler(def.Id))
        {
            if (b.Off) return "Ausgeschaltet – der Heizer wartet";
            if (b.Power > 0.5f) return $"Läuft · liefert {GeneratorRules.Output(b, def):0} kW · verbrennt nur bei Verbrauch Brennstoff"; // 0.33: by level; 0.40: the fuels are in FuelSection
            return PowerRules.StoredFuelSeconds(b, def) <= 0 && b.BurnLeft <= 0 ? "Steht still – wartet auf Brennstoff aus dem Dorflager" : "Steht still – wartet auf den Heizer";
        }
        if (def.PowerOutput > 0) return b.Power > 0.5f ? $"Läuft · liefert {GeneratorRules.Output(b, def):0} kW" : b.Off ? "Ausgeschaltet" : "Steht still";
        if (PowerRules.IsIndustry(def))
        {
            double f = PowerRules.SpeedFactor(b.Power);
            if (alone || b.Power <= 0.01f)
                return $"Ohne Strom: normale Geschwindigkeit. Mit Strom ({def.PowerUse:0} kW, über einen Strommast mit einem Stromerzeuger verbunden) arbeitet es doppelt so schnell.";
            return $"Mit Strom: arbeitet ×{f:0.0} so schnell ({def.PowerUse:0} kW während der Arbeit)".Replace('.', ',');
        }
        if (SleepRules.IsHouse(def)) return HousingRules.PowerText(b, def); // 0.46
        if (PowerNeedRules.Requires(def)) return $"Versorgt · braucht {def.PowerUse:0} kW, ohne Strom steht es still"; // 0.46
        if (def.PowerUse > 0) return b.Power > 0.01f ? $"Bekommt {(int)Math.Round(b.Power * 100)} % Strom ({def.PowerUse:0} kW)" : $"Kein Strom ({def.PowerUse:0} kW nötig)";
        return "";
    }

    long _set;

    public override void _Process(double delta)
    {
        if (_generator && Visible && IsVisibleInTree() && _session?.Buildings?.Get(_buildingId) is { } gb)
        {
            if (_drawing && !_off) _syncAge += delta; // the item runs down only while power is drawn
            _demandCheck -= delta;
            var gdef = BuildingDatabase.Get(gb.Def);
            if (_demandCheck <= 0)
            {
                _demandCheck = 1.0;
                _drawing = Drawing(gb, _session.Buildings.All); // other consumers may start or stop
            }
            UpdateBurn(gb, gdef);
        }
        // The building window is open on this power building: PowerView highlights its connection lines.
        long id = Visible && IsVisibleInTree() ? _buildingId : 0;
        if (id != 0)
        {
            PowerView.SelectedId = _set = id;
        }
        else if (_set != 0)
        {
            if (PowerView.SelectedId == _set) PowerView.SelectedId = 0;
            _set = 0;
        }
    }
}
