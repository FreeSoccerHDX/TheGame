using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.15 performance overlays (like Minecraft's debug screen): "Bild" shows what a frame costs,
/// "Server-Takt" what an authority tick costs, each as a compact table sorted by cost (top
/// <see cref="MaxRows"/> sections, the rest as "sonstige"). Toggled with the debug key held:
/// F2 + F (frame), F2 + T (tick). F2 itself now opens/closes the debug window on release, unless
/// a combination was used while it was held. State persists in the settings
/// (<see cref="GameSettings.ProfilerFrame"/>, <see cref="GameSettings.ProfilerTick"/>).
/// The text is rebuilt 4 times a second; the profiler records only while an overlay is shown.
/// </summary>
public partial class ProfilerOverlay : VBoxContainer
{
    public const Key FrameKey = Key.F, TickKey = Key.T;
    public const int MaxRows = 15;
    const double RefreshInterval = 0.25;
    const int NameWidth = 24;

    static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    static readonly Dictionary<string, string> Labels = new()
    {
        // frame
        ["main"] = "Hauptschleife", ["authority"] = "Server-Takt (lokal)", ["terrain"] = "Gelände/Kacheln",
        ["unitview"] = "Gnome (Ansicht)", ["buildings"] = "Gebäude", ["ui"] = "Oberfläche", ["ui.map"] = "Karte",
        ["camera"] = "Kamera", ["hero"] = "Held", ["hero.path"] = "Held: Wegsuche", ["net.client"] = "Netz (Client)",
        ["net.apply"] = "Netz: empfangen", ["net.server"] = "Netz (Server)", ["net.send"] = "Netz: senden",
        ["audio"] = "Audio", ["world"] = "Welt", ["entities"] = "Objekte", ["fields"] = "Felder", ["effects"] = "Effekte",
        ["piles"] = "Haufen", ["mines"] = "Minen", ["saplings"] = "Setzlinge", ["remotes"] = "Mitspieler",
        ["selection"] = "Auswahl", ["overlays"] = "Bereichsanzeige", ["daynight"] = "Tag/Nacht", ["snapshot"] = "Snapshot",
        ["profiler"] = "Profiler selbst",
        // tick
        ["crafting"] = "Handwerk", ["vitals"] = "Hunger/Durst", ["stations"] = "Stationen", ["clock"] = "Uhr/Wetter",
        ["power"] = "Strom", ["machines"] = "Maschinen", ["village"] = "Dorf", ["tech"] = "Forschung",
        ["dirty_buildings"] = "Gebäude-Sync", ["units"] = "Einheiten", ["units.jobs"] = "Auftragsbörse",
        ["units.board"] = "Börse aufbauen", ["units.step"] = "30-Hz-Schritte", ["units.active"] = "nahe Einheiten",
        ["units.coarse"] = "ferne (grob)", ["units.search"] = "Pfadsuche", ["units.separate"] = "Abstoßung",
        ["units.net"] = "Netz-Abgleich", ["units.classify"] = "Einteilung", ["food"] = "Nahrung", ["forestry"] = "Forst",
        ["herds"] = "Herden", ["combat"] = "Kampf", ["defense"] = "Verteidigung", ["military"] = "Militär", ["hero_down"] = "Helden besiegt",
        ["player_health"] = "Helden-Leben", ["upgrades"] = "Ausbau, Sägewerk", ["hero_skills"] = "Helden-Skills, Auren", ["other"] = "übrige Systeme", ["tick:terrain"] = "Rampen (Gelände)", ["caves"] = "Höhlen", ["factions"] = "NPC-Fraktionen", ["world_events"] = "Ereignisse", ["intelligence"] = "Arbeiter-Regeln", ["scripts"] = "Skript-Mods", ["seasons"] = "Jahreszeiten, Blitze",
    };

    readonly Hud _hud;
    readonly PanelContainer _framePanel, _tickPanel;
    readonly RichTextLabel _frameText, _tickText;
    long _lastFrame;
    double _refresh;
    bool _held, _combo;
    // Client rates (once a second from the counters).
    long _rateStamp, _packets0, _bytes0, _events0, _moves0;
    double _packetRate, _byteRate, _eventRate, _moveRate;

    public ProfilerOverlay(Hud hud)
    {
        _hud = hud;
        Name = "Profiler";
        MouseFilter = MouseFilterEnum.Ignore;
        ProcessMode = ProcessModeEnum.Always;
        // First node of every frame: closes the previous frame's sample.
        ProcessPriority = -100000;
        AddThemeConstantOverride("separation", 8);
        SetAnchorsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        OffsetRight = -20;
        OffsetTop = 176; // below the "Untätige Arbeiter" button (UnitPanel)
        (_framePanel, _frameText) = MakePanel();
        (_tickPanel, _tickText) = MakePanel();
        Sync();
    }

    static (PanelContainer, RichTextLabel) MakePanel()
    {
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.03f, 0.06f, 0.08f, 0.82f), 6, new Color(1, 1, 1, 0.08f), 1, 10, 8));
        var mono = new SystemFont { FontNames = new[] { "Consolas", "Cascadia Mono", "DejaVu Sans Mono", "Courier New", "monospace" } };
        var text = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            AutowrapMode = TextServer.AutowrapMode.Off,
            ScrollActive = false,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(560, 0),
        };
        text.AddThemeFontOverride("normal_font", mono);
        text.AddThemeFontOverride("bold_font", mono);
        text.AddThemeFontSizeOverride("normal_font_size", 13);
        text.AddThemeFontSizeOverride("bold_font_size", 13);
        text.AddThemeColorOverride("default_color", UiTheme.Text);
        panel.AddChild(text);
        return (panel, text);
    }

    public override void _Ready()
    {
        AddChild(_framePanel);
        AddChild(_tickPanel);
    }

    public override void _EnterTree() => GameSettings.Changed += Sync;

    public override void _ExitTree()
    {
        GameSettings.Changed -= Sync;
        Profiler.SetEnabled(false);
    }

    public bool FrameOn => GameSettings.Current.ProfilerFrame;
    public bool TickOn => GameSettings.Current.ProfilerTick;

    /// <summary>Text of the frame table (tour log).</summary>
    public string FrameDump => _frameText.GetParsedText();
    public string TickDump => _tickText.GetParsedText();

    /// <summary>Switches the frame overlay on or off (saved). Switching on clears the max values.</summary>
    public void SetFrame(bool on) => Set(on, TickOn);

    public void SetTick(bool on) => Set(FrameOn, on);

    void Set(bool frame, bool tick)
    {
        var s = GameSettings.Current;
        if (s.ProfilerFrame == frame && s.ProfilerTick == tick) return;
        s.ProfilerFrame = frame;
        s.ProfilerTick = tick;
        s.Save();
        Profiler.Reset();
        Sync();
        _hud.Debug.Refresh();
    }

    /// <summary>Settings → visibility and recording.</summary>
    void Sync()
    {
        _framePanel.Visible = FrameOn;
        _tickPanel.Visible = TickOn;
        Profiler.SetEnabled(FrameOn || TickOn);
        _refresh = 0;
    }

    /// <summary>Hint line of the debug window.</summary>
    public string HintText()
    {
        string key = InputSetup.DescribeAction("toggle_debug", 0, shortForm: true);
        if (string.IsNullOrEmpty(key)) return null;
        return $"{key}+F Bild-Profiler ({(FrameOn ? "an" : "aus")}) · {key}+T Takt-Profiler ({(TickOn ? "an" : "aus")})";
    }

    // ---------------------------------------------------------------- keys

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey k) return;
        if (!_hud.IsVisibleInTree())
        {
            _held = false;
            return;
        }
        if (k.IsActionPressed("toggle_debug"))
        {
            _held = true;
            _combo = false;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (k.IsActionReleased("toggle_debug"))
        {
            if (_held && !_combo) _hud.ToggleDebug();
            _held = false;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (k.IsAction("toggle_debug"))
        {
            GetViewport().SetInputAsHandled(); // echo
            return;
        }
        if (!_held) return;
        Key key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
        if (key != FrameKey && key != TickKey) return;
        if (k.Pressed && !k.Echo)
        {
            _combo = true;
            if (key == FrameKey) SetFrame(!FrameOn);
            else SetTick(!TickOn);
        }
        GetViewport().SetInputAsHandled(); // the key's normal action (F = attack) does not run
    }

    // ---------------------------------------------------------------- frame loop

    public override void _Process(double delta)
    {
        long now = Stopwatch.GetTimestamp();
        if (Profiler.Enabled && _lastFrame != 0) Profiler.Frame.EndFrame(now - _lastFrame, now);
        _lastFrame = now;
        if (!Profiler.Enabled) return;
        using var prof = Profiler.Scope("profiler");
        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = RefreshInterval;
        UpdateClientRates(now);
        if (FrameOn)
        {
            Profiler.Frame.Compute(now);
            _frameText.Text = FrameText(now);
        }
        if (TickOn)
        {
            Profiler.Tick.Compute(now);
            _tickText.Text = TickText(now);
        }
    }

    void UpdateClientRates(long now)
    {
        double dt = (now - _rateStamp) / (double)Stopwatch.Frequency;
        if (_rateStamp != 0 && dt < 1.0) return;
        if (_rateStamp != 0 && dt > 0)
        {
            _packetRate = (Profiler.ClientPackets - _packets0) / dt;
            _byteRate = (Profiler.ClientBytes - _bytes0) / dt;
            _eventRate = (Profiler.ClientEvents - _events0) / dt;
            _moveRate = (Profiler.ClientMoves - _moves0) / dt;
        }
        _rateStamp = now;
        _packets0 = Profiler.ClientPackets;
        _bytes0 = Profiler.ClientBytes;
        _events0 = Profiler.ClientEvents;
        _moves0 = Profiler.ClientMoves;
    }

    string FrameText(long now)
    {
        var c = Profiler.Frame;
        var sb = new StringBuilder(2048);
        double fps = Engine.GetFramesPerSecond();
        double process = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
        double physics = Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0;
        int draws = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        int objects = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        sb.Append("[b][color=#8fd3ff]BILD[/color][/b]  ").Append(F(fps, "0")).Append(" FPS · Bild Ø ").Append(F(c.AvgMs)).Append(" ms · p95 ")
            .Append(F(c.P95Ms)).Append(" · max ").Append(F(c.MaxMs)).Append('\n');
        sb.Append(Dim($"Logik {F(process)} ms · Physik {F(physics)} ms · Draw Calls {UiTheme.Number(draws)} · Objekte {UiTheme.Number(objects)}")).Append('\n');
        AppendTable(sb, c, "nicht erfasst (Rendern/Warten)");
        AppendSpikes(sb, c, now);
        return sb.ToString();
    }

    string TickText(long now)
    {
        var c = Profiler.Tick;
        var sb = new StringBuilder(2048);
        double age = c.LastStamp == 0 ? double.MaxValue : (now - c.LastStamp) / (double)Stopwatch.Frequency;
        if (age > 1.5)
        {
            sb.Append("[b][color=#ffc875]SERVER-TAKT[/color][/b]  ");
            bool client = Profiler.ClientLastPacket != 0 && (now - Profiler.ClientLastPacket) / (double)Stopwatch.Frequency < 5;
            if (client)
            {
                sb.Append("nicht lokal – der Takt läuft auf dem Server\n");
                string ping = Profiler.ClientRttMs >= 0 ? $"{Profiler.ClientRttMs} ms" : "–";
                sb.Append($"Ping {ping} · {F(_packetRate, "0")} Pakete/s · {F(_byteRate / 1024.0, "0.0")} kB/s\n");
                sb.Append($"Ereignisse {F(_eventRate, "0")}/s · Bewegungen {F(_moveRate, "0")}/s\n");
                var apply = Profiler.Frame.Find("net.apply");
                if (apply != null)
                {
                    if (!FrameOn) Profiler.Frame.Compute(now);
                    sb.Append($"Empfangen+anwenden Ø {F(apply.AvgMs, "0.00")} ms/Bild · max {F(apply.MaxMs)} ms · {F(apply.MsPerSecond, "0.0")} ms/s\n");
                }
            }
            else sb.Append(Dim("kein Takt (pausiert oder keine Welt)")).Append('\n');
            return sb.ToString().TrimEnd('\n');
        }
        var step = c.Find("units.step");
        sb.Append("[b][color=#ffc875]SERVER-TAKT[/color][/b]  ").Append(F(c.Rate, "0")).Append(" Takte/s · Einheiten ")
            .Append(F(step?.CallsPerSecond ?? 0, "0.0")).Append(" Schritte/s (Ziel 30)\n");
        sb.Append("Takt Ø ").Append(T(c.AvgMs)).Append(" ms · p95 ").Append(T(c.P95Ms)).Append(" · max ").Append(T(c.MaxMs)).Append('\n');
        sb.Append(Dim($"Einheiten {UiTheme.Number(Profiler.UnitsTotal)} · aktiv {UiTheme.Number(Profiler.UnitsActive)} · grob {UiTheme.Number(Profiler.UnitsCoarse)}")).Append('\n');
        AppendTable(sb, c, null);
        AppendSpikes(sb, c, now);
        return sb.ToString();
    }

    void AppendTable(StringBuilder sb, ProfileChannel c, string uncoveredLabel)
    {
        sb.Append(Dim(Pad("Bereich", NameWidth) + Col("letzt") + Col("Ø") + Col("max") + Col("ms/s") + Col("×") + Col("%"))).Append('\n');
        var rows = c.Sections.Where(s => s.AvgMs > 0 || s.MaxMs > 0).OrderByDescending(s => s.AvgMs).ToList();
        int shown = 0;
        double restAvg = 0, restMax = 0, restPerSecond = 0;
        foreach (var s in rows)
        {
            if (shown >= MaxRows)
            {
                if (s.Depth == 0)
                {
                    restAvg += s.AvgMs;
                    restMax = Math.Max(restMax, s.MaxMs);
                    restPerSecond += s.MsPerSecond;
                }
                continue;
            }
            shown++;
            string name = new string(' ', Math.Min(s.Depth, 3) * 2) + LabelOf(s.Name, c == Profiler.Tick);
            string line = Pad(name, NameWidth) + Col(T(s.LastMs)) + Col(T(s.AvgMs)) + Col(T(s.MaxMs)) + Col(F(s.MsPerSecond, s.MsPerSecond < 10 ? "0.0" : "0"))
                + Col(F(s.CallsPerSample, s.CallsPerSample >= 10 ? "0" : "0.#")) + Col(F(s.SharePct, "0"));
            sb.Append(Colored(line, s.SharePct, s.Depth)).Append('\n');
        }
        if (rows.Count > shown)
            sb.Append(Dim(Pad($"sonstige ({rows.Count - shown})", NameWidth) + Col("") + Col(T(restAvg)) + Col(T(restMax)) + Col(F(restPerSecond, restPerSecond < 10 ? "0.0" : "0")))).Append('\n');
        if (uncoveredLabel != null && c.AvgMs > 0)
        {
            double rest = Math.Max(0, c.AvgMs - c.CoveredMs);
            sb.Append(Dim(Pad(uncoveredLabel, NameWidth + 7) + Col(T(rest)) + Col("") + Col("") + Col("") + Col(F(rest / c.AvgMs * 100, "0")))).Append('\n');
        }
    }

    static void AppendSpikes(StringBuilder sb, ProfileChannel c, long now)
    {
        if (c.Spikes.Count == 0) return;
        sb.Append(Dim("Spitzen (> 2× Ø):")).Append('\n');
        foreach (var s in c.Spikes.Take(2))
        {
            double ago = (now - s.Stamp) / (double)Stopwatch.Frequency;
            string top = s.Top == null ? "" : $" · {LabelOf(s.Top, c == Profiler.Tick)} {T(s.TopMs)} ms";
            sb.Append("[color=#ffc875]").Append($"  vor {F(ago, "0")} s: {T(s.Ms)} ms (Ø {T(s.AvgMs)}){top}").Append("[/color]\n");
        }
    }

    static string Colored(string line, double share, int depth)
    {
        string color = share >= 25 ? "#ff7a6b" : share >= 10 ? "#ffc875" : share >= 2 ? (depth == 0 ? "#eaf2f7" : "#c9d6de") : "#8b9aa4";
        return $"[color={color}]{Escape(line)}[/color]";
    }

    static string Dim(string text) => $"[color=#a1b5c4]{Escape(text)}[/color]";

    static string Escape(string text) => text.Replace("[", "[lb]");

    /// <summary>German label of a section (tick sections may have their own: "tick:terrain").</summary>
    public static string LabelOf(string name, bool tick = false) =>
        tick && Labels.TryGetValue("tick:" + name, out var t) ? t : Labels.TryGetValue(name, out var l) ? l : name;

    static string F(double v, string format = "0.0") => v.ToString(format, De);

    /// <summary>Milliseconds with as many decimals as fit 7 columns (0,012 · 1,23 · 12,3 · 123).</summary>
    static string T(double ms) => ms <= 0 ? "0" : F(ms, ms < 1 ? "0.000" : ms < 10 ? "0.00" : ms < 100 ? "0.0" : "0");

    static string Pad(string s, int width) => s.Length >= width ? s[..(width - 1)] + " " : s.PadRight(width);

    static string Col(string s) => s.PadLeft(7);
}
