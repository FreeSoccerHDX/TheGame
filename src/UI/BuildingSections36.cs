using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.36 (agent E, playtest feedback): the work area part of the building window for every building whose work area can
/// be moved (ForestryRules.AreaMovable: forester, hunter, gatherer – and every new one added there, e.g. the
/// Holzfällerhütte): radius, what grows, "Arbeitsbereich verschieben" (AreaOverlay.BeginMove: top-down view, the other
/// windows close until the click) and "Zurücksetzen". Replaces the big separate panel at the top of the screen.
/// </summary>
public partial class WorkAreaSection : PanelContainer, IBuildingWindowSection
{
    readonly Label _info;
    readonly Button _move, _reset;
    readonly Label _radiusLabel; // 0.38
    readonly HSlider _radius;
    bool _dragging;
    WorldSession _session;
    long _buildingId;

    public static void Register() => BuildingWindowSections.Register(() => new WorkAreaSection());

    /// <summary>The section shown last (tests).</summary>
    public static WorkAreaSection Last { get; private set; }
    public long BuildingId => _buildingId;
    public Button MoveButton => _move;
    public string InfoText => _info.Text;
    /// <summary>0.38: the radius slider (tests).</summary>
    public HSlider RadiusSlider => _radius;

    public WorkAreaSection()
    {
        Name = "WorkArea";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(4);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        col.AddChild(CraftingStyle.Text("Arbeitsbereich", 13, UiTheme.AccentHover, bold: true));
        _info = CraftingStyle.Text("", 14, UiTheme.Text);
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _info.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_info);
        // 0.38: the radius of the area (6 m to the level's maximum), the circle follows the slider at once.
        var radiusRow = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(radiusRow);
        _radiusLabel = CraftingStyle.Text("Radius", 14, UiTheme.Text);
        _radiusLabel.CustomMinimumSize = new Vector2(92, 0);
        radiusRow.AddChild(_radiusLabel);
        _radius = new HSlider
        {
            Name = "Radius", Step = 1, MinValue = ForestryRules.MinAreaRadius, MaxValue = 20, CustomMinimumSize = new Vector2(150, 24),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = "Wie weit die Arbeiter um die Mitte des Bereichs arbeiten.\nKleiner: sie bleiben näher beisammen. Der größte Radius wächst mit jeder Ausbaustufe (+25 %).\nDie Mitte darf höchstens so weit vom Gebäude weg liegen wie der größte Radius.",
        };
        _radius.DragStarted += () => _dragging = true;
        _radius.DragEnded += changed =>
        {
            _dragging = false;
            SendRadius();
        };
        _radius.ValueChanged += v =>
        {
            AreaOverlay.PreviewBuilding = _buildingId;
            AreaOverlay.PreviewRadius = v;
            _radiusLabel.Text = $"Radius {v:0} m";
            if (!_dragging) SendRadius();
        };
        radiusRow.AddChild(_radius);
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(row);
        _move = CraftingStyle.SmallButton(ForestryRules.TextMoveArea, 0, 30, 14);
        _move.Name = "MoveArea";
        _move.TooltipText = KeyText.Resolve("Zeigt das Gelände von oben; die anderen Fenster gehen so lange zu.\nKlicke dann auf den Boden: dort liegt die Mitte des Bereichs.\n{key:move} oder Mausrand schiebt die Kamera, Rechtsklick oder Esc bricht ab.");
        _move.Pressed += () =>
        {
            Core.AudioManager.Play(Core.Sfx.UiClick);
            AreaOverlay.Current?.BeginMove(_buildingId);
        };
        row.AddChild(_move);
        _reset = CraftingStyle.SmallButton("Zurücksetzen", 0, 30, 14);
        _reset.Name = "ResetArea";
        _reset.TooltipText = "Der Bereich liegt wieder um das Gebäude.";
        _reset.Pressed += () =>
        {
            if (_buildingId != 0) _session?.Actions?.Send(new SetWorkAreaCommand(_buildingId, 0, 0, true));
        };
        row.AddChild(_reset);
        _ = new SectionFold(col, "area"); // 0.49
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && def != null && b.Construction == null && ForestryRules.AreaMovable(def.Id);
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        _buildingId = b.Id;
        Last = this;
        _info.Text = AreaOverlay.AreaInfo(b, session);
        _reset.Visible = b.Food?.AreaSet == true;
        // 0.38: the slider shows the authority's radius (unless the player is dragging it).
        double max = ForestryRules.MaxAreaRadius(b, def), set = ForestryRules.AreaRadius(b);
        if (AreaOverlay.PreviewBuilding == b.Id && Math.Abs(AreaOverlay.PreviewRadius - set) < 0.01) AreaOverlay.PreviewBuilding = 0; // confirmed
        if (!_dragging && AreaOverlay.PreviewBuilding != b.Id)
        {
            _radius.MaxValue = max;
            _radius.SetValueNoSignal(set);
            _radiusLabel.Text = $"Radius {set:0} m";
        }
    }

    /// <summary>0.38: sends the slider's radius to the authority (SetWorkRadiusCommand).</summary>
    void SendRadius()
    {
        if (_buildingId == 0 || _session?.Actions == null) return;
        _session.Actions.Send(new SetWorkRadiusCommand(_buildingId, _radius.Value));
    }
}

/// <summary>
/// 0.36 (agent E, playtest feedback "Innenansicht"): the workers inside the building (asleep in a house, working in a
/// mine, the mill or a closed workplace) with "Rausholen" each (KickOutCommand): he comes out, is selected and waits
/// for the player's order. Shown for houses and buildings whose workers work inside, and whenever someone is inside.
/// </summary>
public partial class OccupantsSection : PanelContainer, IBuildingWindowSection
{
    readonly Label _title, _empty;
    readonly VBoxContainer _rows;
    readonly List<(long Id, Label Text, Button Kick)> _shown = new();
    WorldSession _session;
    long _buildingId;
    // 0.40: the list follows the units by itself (a kicked unit changes no building, so the window never refreshed it).
    const double RefreshSeconds = 0.2, KickedHideSeconds = 1.5;
    long _watched;
    double _timer, _clock;
    readonly Dictionary<long, double> _kickedUntil = new();

    /// <summary>"Rausholen" was pressed for this unit (Main selects him).</summary>
    public static event Action<long> KickPressed;
    public static void Register() => BuildingWindowSections.Register(() => new OccupantsSection());
    /// <summary>The section shown last (tests).</summary>
    public static OccupantsSection Last { get; private set; }
    public long BuildingId => _buildingId;
    /// <summary>Unit ids listed (tests).</summary>
    public IReadOnlyList<long> Listed => _buildingId == 0 ? new List<long>() : _shown.Select(r => r.Id).ToList();
    /// <summary>The "Rausholen" button of a listed unit (tests).</summary>
    public Button KickButton(long unitId) => _shown.FirstOrDefault(r => r.Id == unitId).Kick;

    public OccupantsSection()
    {
        Name = "Occupants";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(4);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _title = CraftingStyle.Text(OccupantRules.TextTitle, 13, UiTheme.AccentHover, bold: true);
        col.AddChild(_title);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(4));
        col.AddChild(_rows);
        _empty = CraftingStyle.Text(OccupantRules.TextNone, 13, UiTheme.TextDim);
        col.AddChild(_empty);
        _fold = new SectionFold(col, "occupants"); // 0.49
    }

    readonly SectionFold _fold;

    /// <summary>0.40: five times a second while the window shows a building: somebody went in or came out.</summary>
    public override void _Process(double delta)
    {
        _clock += delta;
        if (_watched == 0 || GetParent() is not Control { } parent || !parent.IsVisibleInTree()) return;
        _timer -= delta;
        if (_timer > 0) return;
        _timer = RefreshSeconds;
        var b = _session?.Buildings?.Get(_watched);
        if (b != null) ShowFor(b, BuildingDatabase.Get(b.Def), _session);
    }

    static bool MayHaveOccupants(BuildingDef def) =>
        def != null && (def.Population > 0 || HeroWorkRules.IsMine(def.Id) || def.Id == FoodRules.Mill || def.Id == SawmillRules.Sawmill || WeaponRules.IsWorkshop(def.Id) || SmeltRules.Is(def.Id)); // 0.39: and the toolmaker; 0.38: the smith works inside

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        var inside = b == null || session?.Units == null ? new List<Unit>() : OccupantRules.Inside(session.Units.All, b.Id);
        if (_watched != (b?.Id ?? 0)) _kickedUntil.Clear();
        _watched = b?.Id ?? 0;
        if (_kickedUntil.Count > 0) inside.RemoveAll(u => _kickedUntil.TryGetValue(u.Id, out double until) && _clock < until); // 0.40: gone at the click; back in the list only if the server kept him
        // 0.40: the tower section lists the archers with "Hinauswerfen" already.
        Visible = b != null && b.Construction == null && !DefenseRules.IsTower(def) && (inside.Count > 0 || MayHaveOccupants(def));
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        Last = this;
        bool same = _buildingId == b.Id && _shown.Count == inside.Count && _shown.Select(r => r.Id).SequenceEqual(inside.Select(u => u.Id));
        _buildingId = b.Id;
        _title.Text = $"{(SleepRules.IsHouse(def) ? "Gerade im Haus" : OccupantRules.TextTitle)} ({inside.Count})"; // 0.45: a house's residents are in HousingSection
        _empty.Visible = inside.Count == 0;
        _fold.Slim = inside.Count == 0; // 0.49: nobody inside is one line
        if (inside.Count == 0) _title.Text = SleepRules.IsHouse(def) ? "Gerade ist niemand im Haus" : "Gerade ist niemand im Gebäude";
        _title.AddThemeColorOverride("font_color", inside.Count == 0 ? UiTheme.TextDim : UiTheme.AccentHover);
        if (!same)
        {
            foreach (var c in _rows.GetChildren())
            {
                _rows.RemoveChild(c);
                c.QueueFree();
            }
            _shown.Clear();
            foreach (var u in inside)
            {
                var row = CraftingStyle.Quiet(UiTheme.HBox(8));
                var text = CraftingStyle.Text("", 14, UiTheme.Text);
                text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                text.CustomMinimumSize = new Vector2(150, 0);
                UnitLinks.Attach(text, () => u.Id); // 0.49
                row.AddChild(text);
                var kick = CraftingStyle.SmallButton(OccupantRules.TextButton, 104, 28, 13);
                kick.Name = $"Kick{u.Id}";
                kick.TooltipText = OccupantRules.TextTooltip;
                long id = u.Id, building = b.Id;
                kick.Pressed += () =>
                {
                    _session?.Actions?.Send(new KickOutCommand(building, id));
                    Core.AudioManager.Play(Core.Sfx.UiClick);
                    _kickedUntil[id] = _clock + KickedHideSeconds; // 0.40
                    _timer = 0;
                    KickPressed?.Invoke(id);
                };
                row.AddChild(kick);
                _rows.AddChild(row);
                _shown.Add((u.Id, text, kick));
            }
        }
        for (int i = 0; i < _shown.Count && i < inside.Count; i++)
        {
            var u = inside[i];
            string t = $"{GnomeNames.Full(u)} · {OccupantRules.StateText(u, b)}"; // 0.49: his name
            if (_shown[i].Text.Text == t) continue;
            _shown[i].Text.Text = t;
            UnitLinks.Mark(_shown[i].Text, u);
        }
    }
}
