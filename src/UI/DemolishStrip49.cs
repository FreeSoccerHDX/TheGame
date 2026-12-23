using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: the last row of every building window: "Abreißen" with the time it takes and what comes back, "Bau abbrechen" for a
/// site, "Abriss anhalten" while it runs. One is added to each window (Main, MainDemolish49.cs); it follows the window's
/// building by itself and is hidden for buildings of others.
/// </summary>
public partial class DemolishStrip : HBoxContainer
{
    readonly Control _window;
    readonly Func<long> _id;
    readonly Func<WorldSession> _session;
    readonly Action<Building> _remove;
    readonly Button _button;
    readonly Label _info;
    double _timer;

    /// <summary>The own building of the open window (null = closed, or not ours).</summary>
    public Building Building => _window.IsVisibleInTree() && _session()?.Buildings.Get(_id()) is { } b && VillageRules.TeamOf(b) == VillageRules.LocalTeam ? b : null;
    public string ButtonText => _button.Text;
    public string InfoText => _info.Text;
    public Rect2 ButtonRect => _button.IsVisibleInTree() ? _button.GetGlobalRect() : new Rect2();

    DemolishStrip(Control window, Func<long> id, Func<WorldSession> session, Action<Building> remove)
    {
        (_window, _id, _session, _remove) = (window, id, session, remove);
        Name = "DemolishStrip";
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 10);
        _button = CraftingStyle.SmallButton("", 150, 28, 14);
        _button.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger.Darkened(0.35f), 6, UiTheme.Danger, 1, 0, 0));
        _button.Pressed += Press;
        AddChild(_button);
        _info = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _info.CustomMinimumSize = new Vector2(120, 0);
        _info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(_info);
    }

    /// <summary>Adds the row at the end of the window's column (once); null = the window has none.</summary>
    public static DemolishStrip Attach(Control window, Func<long> id, Func<WorldSession> session, Action<Building> remove)
    {
        if (Column(window) is not { } col) return null;
        if (col.GetNodeOrNull<DemolishStrip>("DemolishStrip") is { } there) return there;
        var strip = new DemolishStrip(window, id, session, remove);
        col.AddChild(strip);
        return strip;
    }

    static VBoxContainer Column(Node node)
    {
        foreach (var c in node.GetChildren())
        {
            if (c is VBoxContainer col) return col;
            if (c is Container && Column(c) is { } deeper) return deeper;
        }
        return null;
    }

    void Press()
    {
        if (Building is not { } b) return;
        _remove(b);
        _timer = 0;
    }

    public override void _Process(double delta)
    {
        if (!_window.Visible || (_timer -= delta) > 0) return;
        _timer = 0.2;
        var b = Building;
        _button.Visible = _info.Visible = b != null;
        if (b == null) return;
        var def = BuildingDatabase.Get(b.Def);
        string refund = DemolishRules.RefundText(b, def), key = InputSetup.DescribeAction("toggle_demolish", 0, true);
        string text, info;
        if (DemolishRules.Running(b))
        {
            text = "Abriss anhalten";
            info = $"wird abgerissen ({(int)(DemolishRules.Progress(b, def) * 100)} %)";
        }
        else if (b.Construction != null)
        {
            text = "Bau abbrechen";
            info = refund.Length > 0 ? $"zurück: {refund}" : "";
        }
        else
        {
            text = key.Length > 0 ? $"Abreißen [{key}]" : "Abreißen";
            info = refund.Length > 0 ? $"{DemolishRules.Seconds(def):0} s Arbeit, dann zurück: {refund}" : $"{DemolishRules.Seconds(def):0} s Arbeit";
        }
        if (_button.Text != text) _button.Text = text;
        if (_info.Text != info) _info.Text = info;
    }
}
