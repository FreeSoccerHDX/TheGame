using System;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: the question before something that cannot be taken back (declare war, delete a waypoint, leave a clan): what will
/// happen, a red button that names the deed and "Abbrechen". Covers the screen; Esc cancels. One at a time.
/// </summary>
public partial class ConfirmPanel : Control, INeedsMouse
{
    readonly Label _title, _text;
    readonly Button _yes, _no;
    readonly PanelContainer _panel;
    Action _action;

    public bool IsOpen => Visible;
    /// <summary>Texts and buttons (tests).</summary>
    public string Title => _title.Text;
    public string Text => _text.Text;
    public Button Yes => _yes;
    public Button No => _no;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static ConfirmPanel Find(Node hud) => hud?.GetNodeOrNull<ConfirmPanel>("Confirm");

    /// <summary>Asks; <paramref name="yes"/> is the deed ("Krieg erklären"), <paramref name="action"/> runs after that button only.</summary>
    public static ConfirmPanel Ask(Node inHud, string title, string consequences, string yes, Action action)
    {
        Node hud = inHud;
        while (hud != null && hud is not Hud) hud = hud.GetParent();
        return hud == null ? null : AskIn(hud, title, consequences, yes, action);
    }

    /// <summary>The question over a screen that is not part of the HUD (options menu).</summary>
    public static ConfirmPanel AskIn(Node hud, string title, string consequences, string yes, Action action)
    {
        var p = Find(hud);
        if (p == null)
        {
            p = new ConfirmPanel { Name = "Confirm", Visible = false };
            hud.AddChild(p);
        }
        hud.MoveChild(p, -1); // above every window
        p._title.Text = title;
        p._text.Text = consequences;
        p._yes.Text = yes;
        p._action = action;
        p.Visible = true;
        AudioManager.Play(Sfx.UiClick);
        return p;
    }

    public ConfirmPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.45f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Danger with { A = 0.7f }, 1, 0, 0), 18, 0.5f));
        _panel.SetAnchorsPreset(LayoutPreset.Center);
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(22, 16, 22, 18));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(12));
        col.CustomMinimumSize = new Vector2(460, 0);
        margin.AddChild(col);
        _title = CraftingStyle.Text("", 21, UiTheme.Text, bold: true);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_title);
        _text = CraftingStyle.Text("", 15, UiTheme.TextDim);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_text);
        var row = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(row);
        _no = CraftingStyle.SmallButton("Abbrechen", 130, 36, 15);
        _no.Name = "No";
        _no.Pressed += Cancel;
        row.AddChild(_no);
        var gap = CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        row.AddChild(gap);
        _yes = Danger(CraftingStyle.SmallButton("", 150, 36, 15));
        _yes.Name = "Yes";
        _yes.Pressed += () =>
        {
            var action = _action;
            Close();
            AudioManager.Play(Sfx.UiClick);
            action?.Invoke();
        };
        row.AddChild(_yes);
    }

    /// <summary>The look of a button that starts something grave.</summary>
    public static Button Danger(Button b)
    {
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Danger.Darkened(0.35f), 5, UiTheme.Danger, 1, 10, 3));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Danger.Darkened(0.1f), 5, UiTheme.Danger.Lightened(0.3f), 1, 10, 3));
        b.AddThemeColorOverride("font_color", UiTheme.Text);
        b.AddThemeColorOverride("font_hover_color", Colors.White);
        return b;
    }

    public void Cancel()
    {
        AudioManager.Play(Sfx.UiClick);
        Close();
    }

    void Close()
    {
        Visible = false;
        _action = null;
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        Cancel();
        GetViewport().SetInputAsHandled();
    }
}
