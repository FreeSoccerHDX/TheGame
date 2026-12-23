using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Small window of a ruin (click on it): what stood there, the price of the rebuild (half the normal price) and the
/// buttons "Wieder aufbauen", "Alle wieder aufbauen" and "Abräumen" (RuinCommand). Closes with Esc, × and when the ruin
/// is gone.
/// </summary>
public partial class RuinWindow : PanelContainer, INeedsMouse
{
    WorldSession _session;
    long _id;
    readonly Label _title, _info;
    readonly GridContainer _cost;
    readonly Button _rebuild, _all, _clear;
    double _refresh;

    public static RuinWindow Find(Control hud) => hud?.GetNodeOrNull<RuinWindow>("RuinWindow");

    public static RuinWindow Ensure(Control hud, WorldSession session)
    {
        var w = Find(hud);
        if (w == null) hud.AddChild(w = new RuinWindow { Name = "RuinWindow", Visible = false });
        w._session = session;
        w.Visible = false;
        return w;
    }

    /// <summary>The ruin shown (0 = closed) and its text (tests).</summary>
    public long Shown => Visible ? _id : 0;
    public string Text => Visible ? $"{_title.Text} / {_info.Text}" : "";

    public RuinWindow()
    {
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.AccentHover with { A = 0.35f }, 1, 18, 14), 14, 0.45f));
        SetAnchorsPreset(LayoutPreset.Center);
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.Both;
        var col = UiTheme.VBox(10);
        col.CustomMinimumSize = new Vector2(380, 0);
        AddChild(col);
        var head = UiTheme.HBox(8);
        col.AddChild(head);
        _title = UiTheme.Label("", 21, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.Pressed += Close;
        head.AddChild(close);
        _info = UiTheme.Label("", 15, UiTheme.TextDim);
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_info);
        _cost = UiTables.Table(null, 14); // 0.49: have / need like everywhere
        col.AddChild(_cost);
        _rebuild = UiTheme.Button(RuinRules.TextRebuild, 0, 40, 17);
        _rebuild.Pressed += () => Send(_id, true);
        col.AddChild(_rebuild);
        _all = UiTheme.Button(RuinRules.TextRebuildAll, 0, 34, 15);
        _all.Pressed += () => Send(0, true);
        col.AddChild(_all);
        _clear = UiTheme.Button(RuinRules.TextClear, 0, 34, 15);
        ConfirmPanel.Danger(_clear);
        _clear.Pressed += AskClear; // 0.49
        col.AddChild(_clear);
        foreach (var b in new[] { _rebuild, _all, _clear }) b.FocusMode = FocusModeEnum.None;
    }

    void AskClear()
    {
        long id = _id;
        ConfirmPanel.Ask(this, $"{_title.Text} abräumen?", "Der Bauplatz wird frei. Der Wiederaufbau zum halben Preis ist dann nicht mehr möglich.", RuinRules.TextClear, () => Send(id, false));
    }

    void Send(long id, bool rebuild) => _session?.Actions?.Send(new RuinCommand(id, rebuild));

    public void Open(Ruin r)
    {
        if (r == null) return;
        _id = r.Id;
        Visible = true;
        Refresh();
    }

    public void Close() => Visible = false;

    void Refresh()
    {
        var r = _session?.Buildings?.Ruins.Get(_id);
        if (r == null)
        {
            Close();
            return;
        }
        var def = BuildingDatabase.Get(r.Of.Def);
        bool own = r.Of.Team == VillageRules.LocalTeam;
        _title.Text = $"Ruine: {def?.Name ?? r.Of.Def}";
        _info.Text = own ? $"Wiederaufbau zum halben Preis, bezahlt {PayRules.TextSources}:" : RuinRules.TextNotOwn;
        var cost = own ? RuinRules.Cost(def) : null;
        var purse = PaySource.Of(_session.Village, VillageRules.LocalTeam, _session.Inventory);
        UiTables.Fill(_cost, cost == null ? null : TableRules.CostRows(cost, purse.Have));
        string missing = cost == null ? null : PayRules.Missing(cost, purse);
        _rebuild.Disabled = !string.IsNullOrEmpty(missing);
        _rebuild.TooltipText = missing ?? "";
        int ruins = _session.Buildings.Ruins.All.Count(x => x.Of.Team == VillageRules.LocalTeam);
        _rebuild.Visible = _clear.Visible = own;
        _all.Visible = own && ruins > 1;
        _all.Text = $"{RuinRules.TextRebuildAll} ({ruins})";
    }

    public override void _Process(double delta)
    {
        if (!Visible || (_refresh -= delta) > 0) return;
        _refresh = 0.25;
        Refresh();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
