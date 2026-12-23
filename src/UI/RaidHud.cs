using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// The banner of an attack on the own clan below the resource bar: "Überfall aus Osten in 0:48" while it is announced,
/// "Überfall: noch 3 von 5 Angreifern" while it runs (texts: <see cref="RaidBanner"/>). Fed by
/// <see cref="RaidWarningEvent"/> (GameAuthority.RaidState49.cs), one state per attacker; the most urgent one is shown.
/// The time runs with the world, so it stands still in a pause and runs faster at 2×/3×. A click looks there, the button
/// rings the alarm of the village. Child "RaidWarning" of the HUD, created by Main.BindFactions.
/// </summary>
public partial class RaidHud : PanelContainer
{
    sealed class Attack
    {
        public RaidBanner Banner;
        public double Left, X, Z;
    }

    static readonly StyleBox Calm = Panel(new Color(0.20f, 0.06f, 0.05f, 0.93f)), Hot = Panel(new Color(0.32f, 0.06f, 0.05f, 0.95f));

    readonly Label _title, _info;
    readonly Button _alarm;
    readonly Dictionary<int, Attack> _attacks = new();
    IGameActions _actions;
    bool _hot;
    double _alarmCheck;

    /// <summary>An attack is announced or under way (tests).</summary>
    public bool Showing => Visible;
    /// <summary>The shown attack (tests).</summary>
    public RaidBanner Shown { get; private set; }
    /// <summary>Attacks known now, announced or under way.</summary>
    public int Count => _attacks.Count;
    /// <summary>Where the attack comes from, later where the attackers are (map marker; only while showing).</summary>
    public (double X, double Z) From { get; private set; }
    /// <summary>Title and second line (tests).</summary>
    public string Text => Visible ? $"{_title.Text} / {_info.Text}" : "";
    /// <summary>The alarm button (tests).</summary>
    public Button AlarmButton => _alarm;

    /// <summary>World seconds per second (0 = pause); null = 1.</summary>
    public Func<double> Rate;
    /// <summary>The village's alarm rings; and switching it (Main).</summary>
    public Func<bool> AlarmOn;
    public Action ToggleAlarm;
    /// <summary>A click on the banner: look at the place.</summary>
    public Action<double, double> Jump;
    /// <summary>A new attack was announced (true) or the attackers arrived (false): sounds.</summary>
    public Action<bool> Raised;

    static StyleBox Panel(Color c) => UiTheme.Shadowed(UiTheme.Box(c, 8, UiTheme.Danger, 2, 16, 7), 8, 0.35f);

    public static RaidHud Find(Control hud) => hud?.GetNodeOrNull<RaidHud>("RaidWarning");

    public static RaidHud Ensure(Control hud, IGameActions actions)
    {
        var h = Find(hud);
        if (h == null) hud.AddChild(h = new RaidHud { Name = "RaidWarning", Visible = false });
        if (h._actions != null) h._actions.EventReceived -= h.OnEvent;
        h._actions = actions;
        if (actions != null) actions.EventReceived += h.OnEvent;
        h._attacks.Clear();
        h.Refresh(0);
        return h;
    }

    public RaidHud()
    {
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        TooltipText = "Klick: Die Kamera schaut dorthin";
        AddThemeStyleboxOverride("panel", Calm);
        var row = UiTheme.HBox(16);
        row.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(row);
        var col = UiTheme.VBox(1);
        col.MouseFilter = MouseFilterEnum.Ignore;
        col.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(col);
        _title = UiTheme.Label("", 19, new Color(1f, 0.83f, 0.72f), bold: true);
        _info = UiTheme.Label("", 15, UiTheme.Text);
        foreach (var l in new[] { _title, _info })
        {
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.MouseFilter = MouseFilterEnum.Ignore;
            col.AddChild(l);
        }
        _alarm = UiTheme.Button("Alarm", 118, 36, 16);
        _alarm.Name = "Alarm";
        _alarm.FocusMode = FocusModeEnum.None; // Space and Enter stay with the game
        _alarm.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _alarm.Pressed += () =>
        {
            ToggleAlarm?.Invoke();
            _alarmCheck = 0;
        };
        row.AddChild(_alarm);
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
        Jump?.Invoke(From.X, From.Z);
        AcceptEvent();
    }

    void OnEvent(GameEvent e)
    {
        if (e is not RaidWarningEvent w) return;
        var banner = new RaidBanner(w.Seconds, w.Left, w.Total, w.Leaving, w.Wind, w.Size, w.Village);
        _attacks.TryGetValue(w.From, out var a);
        if (!banner.Active) _attacks.Remove(w.From);
        else
        {
            bool announced = banner.Announced && a?.Banner.Announced != true, arrived = banner.Running && a?.Banner.Running != true;
            if (a == null) _attacks[w.From] = a = new Attack();
            (a.Banner, a.Left, a.X, a.Z) = (banner, w.Seconds, w.X, w.Z);
            if (announced || arrived) Raised?.Invoke(announced);
        }
        Refresh(0);
    }

    void Refresh(double delta)
    {
        Attack top = null;
        foreach (var a in _attacks.Values)
        {
            if (a.Banner.Announced)
            {
                a.Left = Math.Max(0.01, a.Left - delta);
                a.Banner = a.Banner with { Seconds = a.Left };
            }
            if (top == null || Urgency(a) < Urgency(top)) top = a;
        }
        Visible = top != null;
        if (top == null)
        {
            Shown = default;
            return;
        }
        Shown = top.Banner;
        From = (top.X, top.Z);
        Set(_title, top.Banner.Title());
        string info = top.Banner.Info();
        if (_attacks.Count > 1)
        {
            string more = _attacks.Count == 2 ? "ein weiterer Angriff" : $"{_attacks.Count - 1} weitere Angriffe";
            info = info.Length > 0 ? $"{info} · {more}" : more;
        }
        Set(_info, info);
        _info.Visible = info.Length > 0;
        bool hot = top.Banner.Running && !top.Banner.Leaving;
        if (hot != _hot) AddThemeStyleboxOverride("panel", (_hot = hot) ? Hot : Calm);
        Size = Vector2.Zero; // shrink to the text
        var view = GetViewportRect().Size;
        Position = new Vector2((view.X - Size.X) * 0.5f, Mathf.Max(64f, AgeProgressBanner.BottomOf(GetParent() as Control) + 8f));
    }

    /// <summary>Under way first, then the one that arrives soonest; attackers on their way home last.</summary>
    static double Urgency(Attack a) => a.Banner.Leaving ? 1e6 : a.Banner.Running ? 0 : a.Left;

    static void Set(Label l, string text)
    {
        if (l.Text != text) l.Text = text;
    }

    /// <summary>Lowest screen y the warning covers (0 while hidden): notices move below it.</summary>
    public static float BottomOf(Control hud) => Find(hud) is { Visible: true } h ? h.GetGlobalRect().End.Y : 0f;

    public override void _Process(double delta)
    {
        if (_attacks.Count == 0) return;
        Refresh(delta * (Rate?.Invoke() ?? 1));
        if ((_alarmCheck -= delta) > 0) return;
        _alarmCheck = 0.25;
        bool on = AlarmOn?.Invoke() == true;
        string text = on ? "Entwarnung" : "Alarm";
        if (_alarm.Text == text && _alarm.TooltipText.Length > 0) return;
        _alarm.Text = text;
        _alarm.TooltipText = KeyText.Resolve(on
            ? "Die Arbeiter gehen wieder an ihre Arbeit. Taste {key:village_alarm}"
            : "Alle Arbeiter laufen zum Dorfzentrum und warten dort. Taste {key:village_alarm}");
    }
}
