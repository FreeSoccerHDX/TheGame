using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.32 window "Wegpunkt": name, symbol, colour and "Teilen mit" (Nur ich, Clan, Verbündete, Alle) of one waypoint;
/// opened by using a built marker (click / E), by a click on a waypoint on the map, or for a new one with
/// Umschalt + Klick on the map. "Speichern" sends a WaypointCommand (the server checks the rights), "Löschen" removes a
/// waypoint set on the map. Without the right to change it, everything is shown read-only.
/// Created by Main.BindWaypoints as child "Waypoint" of the HUD.
/// </summary>
public partial class WaypointWindow : Control, INeedsMouse
{
    readonly PanelContainer _panel;
    readonly Label _title, _info, _hint;
    readonly LineEdit _name;
    readonly List<WaypointIconButton> _icons = new();
    readonly List<Button> _colors = new();
    readonly List<Button> _shares = new();
    readonly Button _save, _delete;
    WorldSession _session;
    WaypointStore _store;

    string _icon = WaypointRules.DefaultIcon;
    int _color;
    WaypointShare _share = WaypointShare.Me;

    /// <summary>The waypoint shown (0 = a new one at <see cref="NewX"/>, <see cref="NewZ"/>).</summary>
    public long WaypointId { get; private set; }
    public double NewX { get; private set; }
    public double NewZ { get; private set; }
    public bool IsOpen => Visible;
    public bool Editable { get; private set; }
    /// <summary>Main: may the local player change this waypoint (owner; shared ones also the clan)?</summary>
    public Func<Waypoint, bool> CanEdit { get; set; }
    /// <summary>Main: where the hero stands (distance line); null = unknown.</summary>
    public Func<(double X, double Z)?> HeroPosition { get; set; }
    /// <summary>Everything the window shows as text (tests, screenshots).</summary>
    public string ShownText { get; private set; } = "";
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static WaypointWindow Find(Control hud) => hud?.GetNodeOrNull<WaypointWindow>("Waypoint");

    public static WaypointWindow Ensure(Control hud, WorldSession session, WaypointStore store)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new WaypointWindow { Name = "Waypoint", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session, store);
        return w;
    }

    public WaypointWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        col.CustomMinimumSize = new Vector2(520, 0);
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        _title = CraftingStyle.Text("Wegpunkt", 24, UiTheme.Text, bold: true);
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

        col.AddChild(Caption("Name"));
        _name = new LineEdit { Name = "NameEdit", PlaceholderText = WaypointRules.DefaultName, MaxLength = WaypointRules.MaxNameLength, CustomMinimumSize = new Vector2(0, 36) };
        _name.TooltipText = $"Name des Wegpunkts\nHöchstens {WaypointRules.MaxNameLength} Zeichen; erscheint auf Karte, Kompass und über dem Pfosten.\nEnter speichert.";
        _name.TextSubmitted += _ => Save();
        col.AddChild(_name);

        col.AddChild(Caption("Symbol"));
        var icons = new GridContainer { Columns = 6 };
        icons.AddThemeConstantOverride("h_separation", 6);
        icons.AddThemeConstantOverride("v_separation", 6);
        col.AddChild(icons);
        foreach (var (id, name) in WaypointRules.Icons)
        {
            var b = new WaypointIconButton { Symbol = id, ToggleMode = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(50, 44) };
            b.Name = "Icon_" + id;
            b.TooltipText = $"Symbol: {name}\nSo erscheint der Wegpunkt auf Karte und Kompass.";
            string icon = id;
            b.Pressed += () => { _icon = icon; ShowChoices(); };
            icons.AddChild(b);
            _icons.Add(b);
        }

        col.AddChild(Caption("Farbe"));
        var colors = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(colors);
        for (int i = 0; i < WaypointRules.Colors.Count; i++)
        {
            int index = i;
            var b = new Button { ToggleMode = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(34, 30), Name = "Color_" + i };
            b.TooltipText = $"Farbe: {WaypointRules.Colors[i].Name}";
            b.Pressed += () => { _color = index; ShowChoices(); };
            colors.AddChild(b);
            _colors.Add(b);
        }

        col.AddChild(Caption("Teilen mit"));
        var shares = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(shares);
        foreach (var s in WaypointRules.Shares)
        {
            var share = s;
            var b = UiTheme.Button(WaypointRules.ShareText(s), 0, 34, 15);
            b.Name = "Share_" + WaypointRules.ShareKey(s);
            b.ToggleMode = true;
            b.FocusMode = FocusModeEnum.None;
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.TooltipText = WaypointRules.ShareTooltip(s);
            b.Pressed += () => { _share = share; ShowChoices(); };
            shares.AddChild(b);
            _shares.Add(b);
        }

        _hint = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.CustomMinimumSize = new Vector2(500, 0);
        col.AddChild(_hint);

        var buttons = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(buttons);
        _save = UiTheme.Button("Speichern", 0, 38, 16);
        _save.Name = "Save";
        _save.FocusMode = FocusModeEnum.None;
        _save.TooltipText = "Speichern\nName, Symbol, Farbe und „Teilen mit“ übernehmen.\nDer Server sendet den Wegpunkt dann an alle, die ihn sehen dürfen.";
        _save.Pressed += Save;
        buttons.AddChild(_save);
        _delete = UiTheme.Button("Löschen", 0, 38, 16);
        _delete.Name = "Delete";
        _delete.FocusMode = FocusModeEnum.None;
        _delete.TooltipText = "Löschen\nEntfernt diesen Wegpunkt für alle.\nGebaute Wegpunkte verschwinden mit ihrem Pfosten (Abrissmodus).";
        ConfirmPanel.Danger(_delete);
        _delete.Pressed += AskDelete; // 0.49
        buttons.AddChild(_delete);
        var cancel = UiTheme.Button("Schließen", 0, 38, 16);
        cancel.FocusMode = FocusModeEnum.None;
        cancel.Pressed += Close;
        buttons.AddChild(cancel);
    }

    static Label Caption(string text) => CraftingStyle.Text(text, 14, UiTheme.AccentHover, bold: true);

    public void Bind(WorldSession session, WaypointStore store)
    {
        if (_store != null) _store.Changed -= OnStoreChanged;
        _session = session;
        _store = store;
        if (_store != null) _store.Changed += OnStoreChanged;
        Close();
    }

    public override void _ExitTree()
    {
        if (_store != null) _store.Changed -= OnStoreChanged;
        _store = null;
    }

    void OnStoreChanged()
    {
        if (!Visible || WaypointId == 0) return;
        var w = _store?.Get(WaypointId);
        if (w == null) Close(); // removed, or no longer shared with us
        else UpdateInfo(w);
    }

    /// <summary>Shows an existing waypoint of the view.</summary>
    public void OpenFor(long id)
    {
        var w = _store?.Get(id);
        if (w == null) return;
        WaypointId = id;
        _name.Text = w.Name;
        _icon = WaypointRules.CleanIcon(w.Icon);
        _color = WaypointRules.CleanColor(w.Color);
        _share = w.Share;
        Editable = CanEdit?.Invoke(w) ?? false;
        _title.Text = w.Building != 0 ? "Wegpunkt (Pfosten)" : "Wegpunkt";
        UpdateInfo(w);
        ShowWindow();
    }

    /// <summary>A new waypoint at (x, z) (Umschalt + Klick on the map).</summary>
    public void OpenNew(double x, double z)
    {
        WaypointId = 0;
        NewX = x;
        NewZ = z;
        _name.Text = "";
        _icon = WaypointRules.DefaultIcon;
        _color = 0;
        _share = WaypointShare.Me;
        Editable = true;
        _title.Text = "Neuer Wegpunkt";
        _info.Text = $"Bei {Math.Round(x):0} / {Math.Round(z):0}{DistanceText(x, z)}";
        ShowWindow();
        _name.GrabFocus();
    }

    void ShowWindow()
    {
        Visible = true;
        _name.Editable = Editable;
        foreach (var b in _icons) b.Disabled = !Editable;
        foreach (var b in _colors) b.Disabled = !Editable;
        foreach (var b in _shares) b.Disabled = !Editable;
        _save.Visible = Editable;
        var w = WaypointId == 0 ? null : _store?.Get(WaypointId);
        _delete.Visible = Editable && WaypointId != 0 && w?.Building == 0;
        _hint.Text = !Editable ? "Nur der Besitzer kann diesen Wegpunkt ändern – geteilte Wegpunkte auch sein Clan."
            : w?.Building != 0 && w != null ? "Dieser Wegpunkt gehört zum Pfosten: Reißt du ihn ab, verschwindet der Wegpunkt."
            : KeyText.Resolve("Tipp: Umschalt + Klick auf der Karte ({key:toggle_map}) setzt weitere Wegpunkte, ein Klick auf einen Wegpunkt öffnet ihn.");
        ShowChoices();
        Core.AudioManager.Play(Core.Sfx.InventoryOpen);
    }

    void UpdateInfo(Waypoint w)
    {
        string owner = w.Owner == Core.GameSettings.Current.MyId ? "dir" : string.IsNullOrEmpty(w.OwnerName) ? "einem Mitspieler" : w.OwnerName;
        _info.Text = $"Gesetzt von {owner} · bei {Math.Round(w.X):0} / {Math.Round(w.Z):0}{DistanceText(w.X, w.Z)}";
        UpdateShown();
    }

    string DistanceText(double x, double z)
    {
        if (HeroPosition?.Invoke() is not { } h) return "";
        double d = Math.Sqrt((x - h.X) * (x - h.X) + (z - h.Z) * (z - h.Z));
        return $" · {UiTheme.Number(d)} m {WaypointRules.Direction(x - h.X, z - h.Z)}";
    }

    void ShowChoices()
    {
        var color = WaypointIcons.ColorOf(_color);
        foreach (var b in _icons)
        {
            b.SetPressedNoSignal(b.Symbol == _icon);
            b.SymbolColor = color;
            b.QueueRedraw();
        }
        for (int i = 0; i < _colors.Count; i++)
        {
            var c = WaypointIcons.ColorOf(i);
            bool on = i == _color;
            _colors[i].SetPressedNoSignal(on);
            var box = UiTheme.Box(c, 6, on ? Colors.White : new Color(0, 0, 0, 0.6f), on ? 3 : 1, 0, 0);
            foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "hover_pressed" }) _colors[i].AddThemeStyleboxOverride(state, box);
        }
        for (int i = 0; i < _shares.Count; i++) _shares[i].SetPressedNoSignal(WaypointRules.Shares[i] == _share);
        UpdateShown();
    }

    void UpdateShown()
    {
        ShownText = string.Join(" | ", new[]
        {
            _title.Text, _info.Text, $"Name: {_name.Text}", $"Symbol: {WaypointRules.IconName(_icon)}", $"Farbe: {WaypointRules.Colors[_color].Name}",
            $"Teilen mit: {WaypointRules.ShareText(_share)}", Editable ? "[Speichern]" : "(nur ansehen)", _delete.Visible ? "[Löschen]" : "", _hint.Text,
        }.Where(s => s.Length > 0));
    }

    void Save()
    {
        if (!Visible || !Editable || _session?.Actions == null) return;
        string name = WaypointRules.CleanName(_name.Text);
        if (WaypointId == 0)
            _session.Actions.Send(new WaypointCommand("add", X: NewX, Z: NewZ, Name: name, Icon: _icon, Share: (int)_share, Color: _color));
        else
            _session.Actions.Send(new WaypointCommand("edit", WaypointId, Name: name, Icon: _icon, Share: (int)_share, Color: _color));
        Close();
    }

    /// <summary>0.49: the question before deleting (also from the list of waypoints).</summary>
    public static string DeleteTitle(Waypoint w) => $"Wegpunkt „{w.Name}“ löschen?";
    public static string DeleteText(Waypoint w) => w.Share == WaypointShare.Me
        ? "Er verschwindet von Karte, Kompass und Minikarte. Das lässt sich nicht rückgängig machen."
        : "Er verschwindet auch für alle Mitspieler, mit denen er geteilt ist. Das lässt sich nicht rückgängig machen.";

    void AskDelete()
    {
        long id = WaypointId;
        if (_store?.Get(id) is { } w) ConfirmPanel.Ask(this, DeleteTitle(w), DeleteText(w), "Löschen", () => { if (WaypointId == id) Delete(); });
    }

    void Delete()
    {
        if (!Visible || !Editable || WaypointId == 0 || _session?.Actions == null) return;
        _session.Actions.Send(new WaypointCommand("remove", WaypointId));
        Close();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        _name.ReleaseFocus();
        Core.AudioManager.Play(Core.Sfx.InventoryClose);
    }

    /// <summary>Tests: set the fields as a player would and press "Speichern".</summary>
    public void SetAndSave(string name, string icon, WaypointShare share, int color = -1)
    {
        _name.Text = name ?? _name.Text;
        if (icon != null) _icon = WaypointRules.CleanIcon(icon);
        _share = share;
        if (color >= 0) _color = WaypointRules.CleanColor(color);
        ShowChoices();
        Save();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Input(InputEvent e)
    {
        // Esc while typing the name closes the window too (the LineEdit would keep it).
        if (IsOpen && e.IsActionPressed("ui_cancel") && GetViewport().GuiGetFocusOwner() == _name)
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
        var size = GetViewportRect().Size;
        _panel.Size = _panel.GetCombinedMinimumSize();
        _panel.Position = new Vector2(Mathf.Round((size.X - _panel.Size.X) * 0.5f), Mathf.Max(60f, Mathf.Round((size.Y - _panel.Size.Y) * 0.4f)));
    }
}
