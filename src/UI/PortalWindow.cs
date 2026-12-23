using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.37 window "Portal": opened by using a finished portal (click). Shows the trip fee (green what the village store
/// has, red what lacks), the bound Heimportal and every other portal of the village or clan, nearest first: those in
/// range (and the Heimportal at any distance) have "Reisen", every one can be bound as Heimportal ("Lösen" unbinds).
/// Sends PortalCommand; the server checks everything. Closes on Esc, when the hero walks away or when a trip starts
/// (0.40: it warms up first, GameAuthority.PortalGate.cs).
/// Created by Main.BindPortals as child "Portal" of the HUD.
/// 0.42: a name field ("Umbenennen", PortalCommand "name"; the server's name shows in every list and on the map) and the
/// "Ausbau" part (UpgradeSection): each level adds PortalRules.RangePerLevel metres of range.
/// </summary>
public partial class PortalWindow : Control, INeedsMouse
{
    const int ListHeight = 190;

    readonly PanelContainer _panel;
    readonly Label _title, _info, _homeLine, _hint, _empty;
    readonly GridContainer _fee;
    readonly VBoxContainer _rows;
    readonly Button _homeTravel;
    readonly LineEdit _nameEdit; // 0.42
    readonly Button _rename;
    readonly UpgradeSection _upgrade = new(); // 0.42: the range grows with the level
    string _shownName;
    WorldSession _session;
    double _refresh;
    string _rowsKey = "";

    public long PortalId { get; private set; }
    public bool IsOpen => Visible;
    /// <summary>The portal of the open window (0 = closed).</summary>
    public long BuildingId => IsOpen ? PortalId : 0;
    /// <summary>Main: where the local hero stands (null = unknown).</summary>
    public Func<(double X, double Z)?> HeroPosition { get; set; }
    /// <summary>Everything the window shows as text (tests, screenshots).</summary>
    public string ShownText { get; private set; } = "";
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();
    /// <summary>The last command the window sent (tests).</summary>
    public PortalCommand LastSent { get; private set; }
    /// <summary>0.42: the name field (tests).</summary>
    public LineEdit NameEdit => _nameEdit;
    /// <summary>0.42: the "Ausbau" part (tests).</summary>
    public UpgradeSection Upgrade => _upgrade;
    /// <summary>0.42: true while the name field has the keyboard (Main stops the hero's keys meanwhile).</summary>
    public event Action<bool> Typing;

    public static PortalWindow Find(Control hud) => hud?.GetNodeOrNull<PortalWindow>("Portal");

    public static PortalWindow Ensure(Control hud, WorldSession session)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new PortalWindow { Name = "Portal", Visible = false };
            hud.AddChild(w);
        }
        w._session = session;
        w.Close();
        return w;
    }

    public PortalWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        col.CustomMinimumSize = new Vector2(560, 0);
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        _title = CraftingStyle.Text("Portal", 24, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(_title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.TooltipText = "Schließen (Esc)";
        close.Pressed += Close;
        header.AddChild(close);

        _info = CraftingStyle.Text("", 14, UiTheme.TextDim);
        col.AddChild(_info);

        // 0.42: the name, for every player of the village or clan (lists, map).
        var nameRow = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(nameRow);
        _nameEdit = new LineEdit { Name = "NameEdit", PlaceholderText = PortalRules.TextNameHint, MaxLength = PortalRules.MaxNameLength, CustomMinimumSize = new Vector2(0, 34) };
        _nameEdit.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _nameEdit.TooltipText = $"Name des Portals (bis {PortalRules.MaxNameLength} Zeichen)\nErscheint in den Ziellisten aller Portale und auf der Karte.\nLeer = „Portal bei x / z“.";
        _nameEdit.TextSubmitted += t => { Rename(t); _nameEdit.ReleaseFocus(); };
        _nameEdit.FocusEntered += () => Typing?.Invoke(true);
        _nameEdit.FocusExited += () => Typing?.Invoke(false);
        nameRow.AddChild(_nameEdit);
        _rename = UiTheme.Button("Umbenennen", 130, 34, 14);
        _rename.Name = "Rename";
        _rename.FocusMode = FocusModeEnum.None;
        _rename.TooltipText = "Umbenennen\nDen Namen aus dem Feld übernehmen (auch mit Eingabe).";
        _rename.Pressed += () => { Rename(_nameEdit.Text); _nameEdit.ReleaseFocus(); };
        nameRow.AddChild(_rename);
        col.AddChild(_upgrade);

        col.AddChild(Caption("Kosten je Reise, fällig bei der Abreise (Dorflager, dann Inventar)"));
        _fee = UiTables.CostRows(Array.Empty<BuildCost>(), null, 14);
        _fee.TooltipText = "Kosten einer Reise des Helden\nNahrung zählt jedes Essen nach seinem Nahrungswert.\nGrün: genug im Dorflager, rot: fehlt (vorhanden/nötig).\nForschung im Dorfzentrum und im Labor macht Reisen billiger.";
        _fee.MouseFilter = MouseFilterEnum.Pass;
        col.AddChild(_fee);

        col.AddChild(Caption("Heimportal"));
        var homeRow = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(homeRow);
        _homeLine = CraftingStyle.Text("", 15, UiTheme.Text);
        _homeLine.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _homeLine.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _homeLine.AutowrapMode = TextServer.AutowrapMode.WordSmart; // 0.49: a long name or reason does not widen the window
        homeRow.AddChild(_homeLine);
        _homeTravel = UiTheme.Button("Zum Heimportal", 0, 34, 15);
        _homeTravel.Name = "HomeTravel";
        _homeTravel.FocusMode = FocusModeEnum.None;
        _homeTravel.TooltipText = "Zum Heimportal reisen\nDas gebundene Heimportal ist immer erreichbar, egal wie weit.\nKostet die Gebühr oben.";
        _homeTravel.Pressed += () => { if (_session?.Buildings?.Get(PortalId) is { PortalHome: > 0 } b) Travel(b.PortalHome); };
        homeRow.AddChild(_homeTravel);

        col.AddChild(Caption("Ziele (nächste zuerst)"));
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, ListHeight), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve };
        col.AddChild(scroll);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(4));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_rows);
        _empty = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _empty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _empty.CustomMinimumSize = new Vector2(520, 0);
        _rows.AddChild(_empty);

        _hint = CraftingStyle.Text("Mit Heimportal: einfach in das Tor gehen (Rechtsklick auf das Portal). Weggehen oder ein Treffer bricht das Aufladen ab.\nArbeiter und Soldaten: auswählen und mit Rechtsklick auf dieses Portal schicken – sie reisen zum Heimportal (je ein Viertel der Gebühr).", 13, UiTheme.TextDim);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.CustomMinimumSize = new Vector2(540, 0);
        col.AddChild(_hint);
    }

    static Label Caption(string text) => CraftingStyle.Text(text, 14, UiTheme.AccentHover, bold: true);

    int Team => _session?.Buildings?.Get(PortalId) is { } b ? VillageRules.TeamOf(b) : VillageRules.LocalTeam;
    bool MayUse(int team) => team == VillageRules.LocalTeam;
    double Range => PortalRules.Range(_session?.Tech?.Modifier(Team, PortalRules.KeyRange) ?? 0, _session?.Buildings?.Get(PortalId)); // 0.42: with its level
    List<BuildCost> Fee => PortalRules.Fee(_session?.Tech?.Modifier(Team, PortalRules.KeyFee) ?? 0);
    PaySource Purse => PaySource.Of(_session?.Village, Team, _session?.Inventory); // 0.39: stockpile, then backpack
    int Stock(string key) => Purse.Have(key);

    /// <summary>Shows the portal (a finished portal of the session).</summary>
    public void OpenFor(long portalId)
    {
        var b = _session?.Buildings?.Get(portalId);
        if (!PortalRules.IsPortal(b)) return;
        PortalId = portalId;
        _rowsKey = "";
        _shownName = null;
        Visible = true;
        Refresh();
        _upgrade.Show(b, _session); // 0.42: then it refreshes itself
        Core.AudioManager.Play(Core.Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        if (_nameEdit.HasFocus()) _nameEdit.ReleaseFocus();
        Visible = false;
        PortalId = 0;
        Core.AudioManager.Play(Core.Sfx.InventoryClose);
    }

    /// <summary>Sends "travel" to the target portal (tests use it like the button).</summary>
    public void Travel(long target)
    {
        if (!Visible || PortalId == 0 || _session?.Actions == null) return;
        LastSent = new PortalCommand("travel", PortalId, target);
        _session.Actions.Send(LastSent);
    }

    /// <summary>Sends "bind" (target 0 = unbind).</summary>
    public void Bind(long target)
    {
        if (!Visible || PortalId == 0 || _session?.Actions == null) return;
        LastSent = new PortalCommand("bind", PortalId, target);
        _session.Actions.Send(LastSent);
    }

    /// <summary>0.42: sends "name" (empty = back to "Portal bei x / z"); the server cleans it.</summary>
    public void Rename(string name)
    {
        if (!Visible || PortalId == 0 || _session?.Actions == null) return;
        LastSent = new PortalCommand("name", PortalId, Name: PortalRules.CleanName(name));
        _session.Actions.Send(LastSent);
    }

    void Refresh()
    {
        var from = _session?.Buildings?.Get(PortalId);
        if (!PortalRules.IsPortal(from))
        {
            Close();
            return;
        }
        var ff = from.GetFootprint();
        double range = Range;
        _title.Text = PortalRules.Label(from);
        if (_shownName != (from.PortalName ?? "") && !_nameEdit.HasFocus()) // 0.42: the server's name, unless she is typing
        {
            _shownName = from.PortalName ?? "";
            _nameEdit.Text = _shownName;
        }
        int level = UpgradeRules.Level(from);
        _info.Text = (string.IsNullOrEmpty(from.PortalName) ? "" : PortalRules.PlaceLabel(from) + " · ")
            + $"Stufe {level} / {UpgradeRules.MaxLevel} · Reichweite {UiTheme.Number(range)} m"
            + (level < UpgradeRules.MaxLevel ? $" (Stufe {level + 1}: {UiTheme.Number(range + PortalRules.RangePerLevel)} m)" : "")
            + " · das Heimportal ist immer erreichbar";
        var fee = Fee;
        UiTables.Fill(_fee, TableRules.CostRows(fee, Stock));
        bool affordable = PortalRules.Missing(fee, Stock).Length == 0;

        var home = PortalRules.Home(from, id => _session.Buildings.Get(id), MayUse);
        if (home != null)
        {
            _homeLine.Text = $"{PortalRules.Label(home)} · {UiTheme.Number(PortalRules.Distance(from, home))} m";
            _homeTravel.Disabled = !affordable;
            _homeTravel.Visible = true;
        }
        else
        {
            _homeLine.Text = from.PortalHome != 0 ? PortalRules.HomeProblem(from, id => _session.Buildings.Get(id), MayUse) + "." : "Kein Heimportal gebunden – unten „Als Heimportal binden“ wählen."; // 0.38: gone, site or wrecked
            _homeTravel.Visible = false;
        }

        var all = _session.Buildings.All.Where(b => PortalRules.IsPortal(b) && b.Id != from.Id && MayUse(VillageRules.TeamOf(b)))
            .Select(b => (B: b, D: PortalRules.Distance(from, b))).OrderBy(t => t.D).ThenBy(t => t.B.Id).ToList();
        string key = $"{from.Id}|{PortalRules.Label(from)}|{UpgradeRules.Level(from)}|{from.PortalHome}|{affordable}|{Math.Round(range)}|" + string.Join(",", all.Select(t => $"{t.B.Id}:{PortalRules.Label(t.B)}:{PortalRules.TargetProblem(from, t.B, range, MayUse) ?? ""}"));
        if (key == _rowsKey) return; // unchanged: keep the buttons (hover, tooltips)
        _rowsKey = key;
        foreach (var child in _rows.GetChildren())
            if (child != _empty) { _rows.RemoveChild(child); child.QueueFree(); }
        var lines = new List<string>();
        foreach (var (b, d) in all)
        {
            bool isHome = from.PortalHome == b.Id;
            string problem = PortalRules.TargetProblem(from, b, range, MayUse);
            var row = CraftingStyle.Quiet(UiTheme.HBox(8));
            row.Name = "Target_" + b.Id;
            var name = CraftingStyle.Text($"{(isHome ? "⌂ " : "")}{PortalRules.Label(b)}", 15, problem == null ? UiTheme.Text : UiTheme.TextDim);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            CraftingStyle.Ellipsis(name); // 0.49
            row.AddChild(name);
            string state = problem == null ? $"{UiTheme.Number(d)} m" : !PortalRules.Ready(b) ? (DefenseRules.Wrecked(b) ? "beschädigt" : "noch nicht fertig") : $"{UiTheme.Number(d)} m – zu weit";
            var dist = CraftingStyle.Text(state, 14, problem == null ? UiTheme.Positive : UiTheme.TextDim);
            dist.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(dist);
            var go = UiTheme.Button("Reisen", 96, 32, 14);
            go.Name = "Travel";
            go.FocusMode = FocusModeEnum.None;
            go.Disabled = problem != null || !affordable;
            go.TooltipText = problem != null ? $"Reisen nicht möglich\n{problem}" : !affordable ? $"Reisen nicht möglich\n{string.Format(PortalRules.TextMissing, PayRules.MissingList(fee, Purse))}" : $"Reisen\nZu {PortalRules.Label(b)} ({UiTheme.Number(d)} m).\nKostet {PortalRules.FeeText(fee)}, {PayRules.TextSources}.";
            long target = b.Id;
            go.Pressed += () => Travel(target);
            row.AddChild(go);
            var bind = UiTheme.Button(isHome ? "Lösen" : "Als Heimportal binden", 190, 32, 14);
            bind.Name = isHome ? "Unbind" : "Bind";
            bind.FocusMode = FocusModeEnum.None;
            bind.TooltipText = isHome ? "Heimportal lösen\nDieses Portal ist dann nicht mehr fest verbunden." : "Als Heimportal binden\nDas Heimportal ist immer erreichbar, egal wie weit.\nArbeiter und Soldaten, die du auf dieses Portal schickst, reisen dorthin.\nJederzeit änderbar.";
            bind.Pressed += () => Bind(isHome ? 0 : target);
            row.AddChild(bind);
            _rows.AddChild(row);
            lines.Add($"{(isHome ? "Heim " : "")}{PortalRules.Label(b)} {state}{(go.Disabled ? "" : " [Reisen]")}");
        }
        _empty.Visible = all.Count == 0;
        _empty.Text = $"Noch kein anderes Portal. Baue ein zweites Portal (bis {UiTheme.Number(range)} m entfernt) oder ein Heimportal an einem beliebigen Ort.";
        ShownText = string.Join(" | ", new[] { _title.Text, _info.Text, "Kosten: " + PortalRules.FeeText(fee) + (affordable ? "" : " (fehlt)"), "Heimportal: " + _homeLine.Text }
            .Concat(all.Count == 0 ? new[] { _empty.Text } : lines));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (_session?.Actions == null)
        {
            Close();
            return;
        }
        _refresh -= delta;
        if (_refresh <= 0)
        {
            _refresh = 0.5;
            var b = _session.Buildings?.Get(PortalId);
            if (HeroPosition?.Invoke() is { } h && b != null && b.GetFootprint().DistanceTo(h.X, h.Z) > PortalRules.UseReach + 4)
            {
                Close();
                return;
            }
            Refresh();
        }
        var size = GetViewportRect().Size;
        _panel.Size = _panel.GetCombinedMinimumSize();
        _panel.Position = new Vector2(Mathf.Round((size.X - _panel.Size.X) * 0.5f), Mathf.Max(60f, Mathf.Round((size.Y - _panel.Size.Y) * 0.4f)));
    }
}
