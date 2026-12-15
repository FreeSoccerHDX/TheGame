using System;
using System.Linq;
using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// Modal message over everything for network states: "Verbinde mit …" with "Abbrechen", and
/// errors such as "Verbindung verloren" with "OK". While open, a dim layer stops all mouse
/// input to the world and the UI below; the overlay moves itself to the top of its parent.
/// </summary>
public partial class ConnectionOverlay : Control
{
    /// <summary>"Abbrechen" while connecting.</summary>
    public event Action CancelRequested;
    /// <summary>"OK" on an error.</summary>
    public event Action Acknowledged;

    enum Mode { Closed, Connecting, Error, Password } // 0.42: Password (ConnectionOverlay.Join42.cs)

    readonly Label _title;
    readonly Label _detail;
    readonly VBoxContainer _body;
    readonly VBoxContainer _blocks; // 0.38: headings and lists of ShowNotice
    readonly BoundedScroll _scroll;
    readonly ProgressBar _bar;
    readonly Button _cancel;
    readonly Button _ok;
    readonly PanelContainer _panel;
    readonly StyleBoxFlat _panelNormal;
    readonly StyleBoxFlat _panelError;
    Mode _mode;
    string _connectTo;
    double _time;

    public ConnectionOverlay()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;
        ZIndex = 50; // drawn above sibling overlays even if the parent adds controls later

        var dim = new ColorRect { Color = new Color(0f, 0.02f, 0.04f, 0.68f), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);

        _panelNormal = UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 18, 0.45f);
        _panelError = UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(UiTheme.Danger, 0.75f), 2, 0, 0), 18, 0.45f);
        _panel = new PanelContainer { CustomMinimumSize = new Vector2(NormalWidth, 0), MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", _panelNormal);
        center.AddChild(_panel);
        var margin = UiTheme.Margin(32, 28, 32, 26);
        _panel.AddChild(margin);
        var box = UiTheme.VBox(14);
        margin.AddChild(box);

        // Left-aligned title: the animated dots at its end do not move the text.
        _title = UiTheme.Label("", 24, UiTheme.Text, bold: true);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        box.AddChild(_title);

        _bar = new ProgressBar
        {
            Indeterminate = true,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 8),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        box.AddChild(_bar);

        // 0.38: the text (an error, a long notice) scrolls inside a bounded area: the button below always stays on screen.
        _body = UiTheme.VBox(10);
        _detail = UiTheme.Label("", 16, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _body.AddChild(_detail);
        _blocks = UiTheme.VBox(12);
        _blocks.Visible = false;
        _body.AddChild(_blocks);
        _scroll = UiDialogs.Scroll(_body);
        _scroll.Name = "TextScroll";
        box.AddChild(_scroll);

        box.AddChild(UiTheme.Spacer(2));
        var buttons = UiTheme.HBox(12);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        _cancel = UiTheme.Button("Abbrechen", 160);
        _cancel.Pressed += RaiseCancel;
        buttons.AddChild(_cancel);
        _ok = UiTheme.Button("OK", 160);
        _ok.Pressed += RaiseAck;
        buttons.AddChild(_ok);
        box.AddChild(buttons);
    }

    public bool IsOpen => Visible;

    /// <summary>"Verbinde mit &lt;address&gt; …" with animated dots and "Abbrechen".</summary>
    public void ShowConnecting(string address)
    {
        ClearBlocks();
        _mode = Mode.Connecting;
        _time = 0;
        _panel.AddThemeStyleboxOverride("panel", _panelNormal);
        _connectTo = string.IsNullOrWhiteSpace(address) ? "Verbinde" : $"Verbinde mit {address.Trim()}";
        _title.Text = _connectTo + ".";
        _title.AddThemeColorOverride("font_color", UiTheme.Text);
        _bar.Visible = true;
        _detail.Text = "Die Welt des Hosts wird geladen, sobald die Verbindung steht.";
        _cancel.Visible = true;
        _ok.Visible = false;
        Present(_cancel);
    }

    /// <summary>An error with a title ("Verbindung verloren"), a detail line and "OK".</summary>
    public void ShowError(string title, string detail)
    {
        ClearBlocks();
        _mode = Mode.Error;
        _panel.AddThemeStyleboxOverride("panel", _panelError);
        _title.Text = string.IsNullOrWhiteSpace(title) ? "Verbindung fehlgeschlagen" : title;
        _title.AddThemeColorOverride("font_color", UiTheme.Danger.Lightened(0.35f));
        _bar.Visible = false;
        _detail.Text = detail?.Trim() ?? "";
        _cancel.Visible = false;
        _ok.Visible = true;
        Present(_ok);
    }

    /// <summary>0.35: an information (normal frame) with a title, a multi-line text and "OK" (e.g. the terrain conversion notice).</summary>
    public void ShowInfo(string title, string detail)
    {
        ClearBlocks();
        _mode = Mode.Error; // acknowledged with "OK" like an error
        _panel.AddThemeStyleboxOverride("panel", _panelNormal);
        _title.Text = title ?? "";
        _title.AddThemeColorOverride("font_color", UiTheme.Text);
        _bar.Visible = false;
        _detail.Text = detail?.Trim() ?? "";
        _cancel.Visible = false;
        _ok.Visible = true;
        Present(_ok);
    }

    /// <summary>
    /// 0.38: a notice with a short summary on top and detail blocks (bold heading, lines) below, all in the scrolling
    /// area; "OK" stays below it.
    /// </summary>
    public void ShowNotice(string title, string summary, System.Collections.Generic.IEnumerable<(string Heading, System.Collections.Generic.IReadOnlyList<string> Lines)> details)
    {
        ShowInfo(title, summary);
        _panel.CustomMinimumSize = new Vector2(NoticeWidth, 0);
        _detail.AddThemeColorOverride("font_color", UiTheme.Text);
        foreach (var (heading, lines) in details)
        {
            var block = UiTheme.VBox(4);
            block.AddChild(UiTheme.Label(heading, 17, UiTheme.Text, bold: true));
            foreach (var line in lines)
            {
                var l = UiTheme.Label(line, 15, UiTheme.TextDim);
                l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                block.AddChild(l);
            }
            _blocks.AddChild(block);
        }
        _blocks.Visible = _blocks.GetChildCount() > 0;
        _scroll.ScrollVertical = 0;
        _scroll.Fit();
    }

    const float NormalWidth = 520, NoticeWidth = 660;

    void ClearBlocks()
    {
        foreach (var c in _blocks.GetChildren())
        {
            _blocks.RemoveChild(c);
            c.QueueFree();
        }
        _blocks.Visible = false;
        HideJoin42(); // 0.42: password row and the extra button (ConnectionOverlay.Join42.cs)
        _panel.CustomMinimumSize = new Vector2(NormalWidth, 0);
        _detail.AddThemeColorOverride("font_color", UiTheme.TextDim);
        _scroll.ScrollVertical = 0;
    }

    /// <summary>0.38 tests: the scrolling text area, the "OK" button and the whole text shown (summary and blocks).</summary>
    public BoundedScroll TextScroll => _scroll;
    public Button OkButton => _ok;
    public string ShownText => !Visible ? "" : _detail.Text + string.Concat(_blocks.GetChildren()
        .SelectMany(b => b.GetChildren()).OfType<Label>().Select(l => "\n" + l.Text));

    public void Close()
    {
        _mode = Mode.Closed;
        Visible = false;
    }

    /// <summary>Esc: "Abbrechen" while connecting, "OK" on an error. True if the overlay was open.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        if (_mode is Mode.Connecting or Mode.Password) RaiseCancel();
        else RaiseAck();
        return true;
    }

    void Present(Button focus)
    {
        _detail.Visible = _detail.Text.Length > 0;
        _body.Visible = _scroll.Visible = _detail.Visible || _blocks.Visible;
        // Last child of the parent = drawn on top and first to get mouse input.
        if (GetParent() is { } parent && GetIndex() != parent.GetChildCount() - 1) parent.MoveChild(this, -1);
        Visible = true;
        if (focus.IsVisibleInTree()) focus.GrabFocus();
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (Visible && _mode == Mode.Password) TickPassword(delta); // 0.42 (ConnectionOverlay.Join42.cs)
        if (!Visible || _mode != Mode.Connecting) return;
        _time += delta;
        int n = 1 + (int)(_time / 0.45) % 3;
        _title.Text = _connectTo + new string('.', n);
    }

    void RaiseCancel() => CancelRequested?.Invoke();
    void RaiseAck() => Acknowledged?.Invoke();
}
