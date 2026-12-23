using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>0.46: "Drohnen" in the window of a Drohnenhafen: what they can do (research), range, what they do now and goods waiting here.</summary>
public partial class DroneSection : PanelContainer, IBuildingWindowSection
{
    const string Tip = "Drohnen nehmen dieselben Aufträge wie Träger und Bauarbeiter, nach deiner Priorität bei „Transport“ und „Bauen“.\n"
        + "Sie zählen nicht zur Bevölkerung, essen und schlafen nicht.\nOhne Strom kehren sie mit ihrer Ladung zurück und warten.";

    readonly Label _count, _skill, _waiting;
    WorldSession _session;
    long _watched;
    double _timer;

    public static void Register() => BuildingWindowSections.Register(() => new DroneSection());

    /// <summary>The section shown last (tests).</summary>
    public static DroneSection Last { get; private set; }
    public long BuildingId => _watched;
    public string Text => $"{_count.Text}\n{_skill.Text}\n{_waiting.Text}";

    public DroneSection()
    {
        Name = "Drones";
        Visible = false;
        MouseFilter = MouseFilterEnum.Pass;
        TooltipText = Tip;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        AddChild(col);
        col.AddChild(CraftingStyle.Text("Drohnen", 13, UiTheme.AccentHover, bold: true));
        _count = Line(col, 15, true);
        _skill = Line(col, 14, false);
        _waiting = Line(col, 14, false);
    }

    static Label Line(Control parent, int size, bool bold)
    {
        var l = CraftingStyle.Text("", size, UiTheme.Text, bold: bold);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(230, 0);
        parent.AddChild(l);
        return l;
    }

    public override void _Process(double delta)
    {
        if (_watched == 0 || !IsVisibleInTree() || (_timer -= delta) > 0) return;
        _timer = 0.5;
        if (_session?.Buildings?.Get(_watched) is { } b) ShowFor(b, BuildingDatabase.Get(b.Def), _session);
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && b.Construction == null && DroneRules.IsPort(def);
        _watched = Visible ? b.Id : 0;
        if (!Visible) return;
        Last = this;
        int team = VillageRules.TeamOf(b);
        double Mod(string key) => session?.Tech?.Modifier(team, key) ?? 0;
        _count.Text = DroneRules.CountText(b);
        _skill.Text = $"{DroneRules.SkillText(Mod(DroneRules.KeyCarry), Mod(DroneRules.KeyBuild), Mod(DroneRules.KeyNet))}\nReichweite {DroneRules.Range(b):0} m";
        string waiting = DroneRules.WaitingText(b);
        _waiting.Visible = waiting.Length > 0;
        _waiting.Text = waiting.Length > 0 ? $"Wartet hier: {waiting}" : "";
    }
}
