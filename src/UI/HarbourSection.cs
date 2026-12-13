using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// 0.40 (agent W): the shipyard part of the Hafen's window: one card per ship (seats, speed, price table, "Bauen"), the
/// queue with the progress of the ship on the stocks and an "×" per order (refund), and what the workers do at the moment.
/// Shows the mirrored building, sends BoatCommand "build" / "cancel"; the server checks material and rights.
/// </summary>
public partial class HarbourSection : PanelContainer, IBuildingWindowSection
{
    readonly Dictionary<string, (Button Build, GridContainer Cost)> _cards = new();
    readonly Label _state;
    readonly ProgressBar _bar;
    readonly VBoxContainer _queue;
    WorldSession _session;
    long _buildingId;
    string _shownQueue = "";

    public static void Register() => BuildingWindowSections.Register(() => new HarbourSection());

    /// <summary>The section shown last (tests).</summary>
    public static HarbourSection Last { get; private set; }
    public Button BuildButton(string kind) => _cards.TryGetValue(kind, out var c) ? c.Build : null;
    public string StateText => _state.Text;
    public int QueueRows => _queue.GetChildCount();
    public Button CancelButton(int index) => index < _queue.GetChildCount() ? _queue.GetChild(index).GetNodeOrNull<Button>("Cancel") : null;

    public HarbourSection()
    {
        Name = "Harbour";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(6));
        AddChild(col);
        col.AddChild(CraftingStyle.Text("Schiff bauen", 14, UiTheme.AccentHover, bold: true));
        foreach (var spec in HarbourRules.Offers)
        {
            var row = CraftingStyle.Quiet(UiTheme.HBox(10));
            col.AddChild(row);
            string file = "res://assets/icons/" + spec.Icon;
            row.AddChild(new TextureRect
            {
                Texture = ResourceLoader.Exists(file) ? GD.Load<Texture2D>(file) : null,
                CustomMinimumSize = new Vector2(46, 46),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            });
            var text = CraftingStyle.Quiet(UiTheme.VBox(1));
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(text);
            text.AddChild(CraftingStyle.Text($"{spec.Name} – für {spec.Capacity} Leute", 15, UiTheme.Text, bold: true));
            text.AddChild(CraftingStyle.Text($"{spec.Speed:0.#} m/s · {spec.Health:0} Leben · {spec.BuildSeconds:0} s Arbeit", 12, UiTheme.TextDim));
            var cost = UiTables.CostRows(spec.Cost, null, 12);
            text.AddChild(cost);
            var build = CraftingStyle.SmallButton("Bauen", 84, 30, 14);
            build.Name = "Build_" + spec.Id.Replace('.', '_');
            build.FocusMode = FocusModeEnum.None;
            build.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            string kind = spec.Id;
            build.Pressed += () => Send(new BoatCommand("build", Building: _buildingId, Kind: kind));
            row.AddChild(build);
            _cards[kind] = (build, cost);
        }
        _state = CraftingStyle.Text("", 14, UiTheme.Text);
        _state.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_state);
        _bar = new ProgressBar { Name = "Progress", MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 10), MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(_bar);
        _queue = CraftingStyle.Quiet(UiTheme.VBox(2));
        col.AddChild(_queue);
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && b.Construction == null && HarbourRules.IsHarbour(def);
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        Last = this;
        _buildingId = b.Id;
        int team = VillageRules.TeamOf(b), queued = b.Ships?.Queue?.Count ?? 0;
        var purse = PaySource.Of(session.Village, team, session.Inventory);
        foreach (var spec in HarbourRules.Offers)
        {
            var (build, cost) = _cards[spec.Id];
            var rows = TableRules.CostRows(spec.Cost, purse.Have);
            UiTables.Fill(cost, rows);
            bool paid = TableRules.AllThere(rows);
            string problem = team != VillageRules.LocalTeam ? DiplomacyRules.TextNotYours : queued >= HarbourRules.MaxQueue ? HarbourRules.TextQueueFull : paid ? null : BuildRules.TextMissing;
            build.Disabled = problem != null;
            build.TooltipText = problem ?? $"{spec.Name} in Auftrag geben. Bezahlt wird {PayRules.TextSources}.";
        }
        _bar.Visible = queued > 0;
        _bar.Value = HarbourRules.Progress(b);
        _state.Text = StateOf(b, session);
        _state.AddThemeColorOverride("font_color", b.Ships?.Status is { Length: > 0 } ? UiTheme.Warning : UiTheme.Text);
        string key = queued == 0 ? "" : string.Join("|", b.Ships.Queue);
        if (key == _shownQueue) return;
        _shownQueue = key;
        foreach (var c in _queue.GetChildren())
        {
            _queue.RemoveChild(c);
            c.QueueFree();
        }
        for (int i = 0; i < queued; i++)
        {
            int at = i;
            string kind = b.Ships.Queue[i];
            var row = CraftingStyle.Quiet(UiTheme.HBox(6));
            _queue.AddChild(row);
            var text = CraftingStyle.Text($"{i + 1}. {BoatRules.Get(kind).Name}", 13, UiTheme.TextDim);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(text);
            var cancel = CraftingStyle.SmallButton("×", 28, 24, 14);
            cancel.Name = "Cancel";
            cancel.FocusMode = FocusModeEnum.None;
            cancel.TooltipText = "Auftrag streichen – das Material kommt zurück ins Dorflager";
            cancel.Pressed += () => Send(new BoatCommand("cancel", Building: _buildingId, Kind: kind, Index: at));
            row.AddChild(cancel);
        }
    }

    /// <summary>What happens in the harbour at the moment.</summary>
    static string StateOf(Building b, WorldSession session)
    {
        if (b.Ships?.Status is { Length: > 0 } status) return status;
        int inside = session.Units == null ? 0 : OccupantRules.Inside(session.Units.All, b.Id).Count;
        if (HarbourRules.Current(b) is { } now)
            return string.Format(HarbourRules.TextBuilding, now.Name) + $" ({HarbourRules.Progress(b) * 100:0} %)" + (inside == 0 ? $" – {HarbourRules.TextWaitWorker}" : "");
        var hurt = session.Boats?.All.Where(s => s.Team == VillageRules.TeamOf(b) && s.Spec.Orderable && s.Damage > 0.01f && !s.Moving).OrderByDescending(s => s.Damage).FirstOrDefault();
        return inside > 0 && hurt != null ? string.Format(HarbourRules.TextRepairing, hurt.Spec.Name) : HarbourRules.TextIdle;
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }
}
