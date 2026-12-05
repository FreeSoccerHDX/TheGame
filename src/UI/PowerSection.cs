using System;
using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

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
    }

    /// <summary>The section shown last (tests).</summary>
    public static PowerSection Last { get; private set; }
    public string NetText => _net.Text;
    public string DetailText => _detail.Text;
    public long BuildingId => _buildingId;

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        var all = session?.Buildings?.All;
        Visible = b != null && b.Construction == null && PowerRules.IsPowerNode(def) && all != null;
        if (!Visible)
        {
            _buildingId = 0;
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
        _title.Text = def.PowerRange > 0 ? $"Strom · Reichweite {def.PowerRange:0} m" : "Strom";
    }

    static string Detail(Building b, BuildingDef def, int links, bool alone, System.Collections.Generic.IEnumerable<Building> all)
    {
        if (def.PowerRange > 0)
            return $"Verbunden mit {links} {(links == 1 ? "Gebäude" : "Gebäuden")}. Alles im Kreis wird von selbst angeschlossen – Leitungen verlegst du nicht.";
        if (def.Id == PowerRules.SteamEngine)
        {
            int logs = GameAuthority.StoredCount(b, PowerRules.SteamFuel);
            if (b.Power > 0.5f) return $"Läuft · liefert {def.PowerOutput:0} kW · Holz: {logs} (1 je {PowerRules.SteamSecondsPerLog:0} s, nur bei Verbrauch)";
            return logs <= 0 ? "Steht still – wartet auf Holz aus dem Dorflager" : "Steht still – wartet auf den Heizer";
        }
        if (def.PowerOutput > 0) return b.Power > 0.5f ? $"Läuft · liefert {def.PowerOutput:0} kW" : "Steht still";
        if (PowerRules.IsIndustry(def))
        {
            double f = PowerRules.SpeedFactor(b.Power);
            if (alone || b.Power <= 0.01f)
                return $"Ohne Strom: normale Geschwindigkeit. Mit Strom ({def.PowerUse:0} kW, Strommast zu einer Dampfmaschine) arbeitet es doppelt so schnell.";
            return $"Mit Strom: arbeitet ×{f:0.0} so schnell ({def.PowerUse:0} kW während der Arbeit)".Replace('.', ',');
        }
        if (def.PowerUse > 0) return b.Power > 0.01f ? $"Bekommt {(int)Math.Round(b.Power * 100)} % Strom ({def.PowerUse:0} kW)" : $"Kein Strom ({def.PowerUse:0} kW nötig)";
        return "";
    }

    long _set;

    public override void _Process(double delta)
    {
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
