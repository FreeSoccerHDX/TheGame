using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.15 performance overlays (like Minecraft's debug screen): "Bild" shows what a frame costs,
/// "Server-Takt" what an authority tick costs, each as a compact table sorted by cost (top
/// <see cref="MaxRows"/> sections, the rest as "sonstige"). Toggled with the debug key held:
/// F2 + F (frame), F2 + T (tick). F2 itself now opens/closes the debug window on release, unless
/// a combination was used while it was held. State persists in the settings
/// (<see cref="GameSettings.ProfilerFrame"/>, <see cref="GameSettings.ProfilerTick"/>).
/// The text is rebuilt 4 times a second; the profiler records only while an overlay is shown.
/// 0.31 drill-down: a click on a row marked "▸" zooms into that section and lists its sub-sections
/// (nested scopes) with the same columns plus the section's own time; the breadcrumb line leads back.
/// The frame table also shows render statistics (draw calls and objects of the visible and the shadow
/// passes, triangles, render time on CPU and GPU, see <see cref="RenderStats"/>).
/// </summary>
public partial class ProfilerOverlay : VBoxContainer
{
    public const Key FrameKey = Key.F, TickKey = Key.T;
    public const int MaxRows = 15;
    /// <summary>On a low screen each table is cut down to this many rows at most; the rest goes into "sonstige".</summary>
    const int FewestRows = 4;
    const double RefreshInterval = 0.25;
    const int NameWidth = 30;

    static readonly CultureInfo De = global::Gnomeworks.Game.GermanFormat.Culture;

    static readonly Dictionary<string, string> Labels = new()
    {
        // frame
        ["main"] = "Hauptschleife", ["authority"] = "Server-Takt (lokal)", ["terrain"] = "Gelände / Kacheln",
        ["buildings.lights"] = "Lichter bei Nacht", ["meadow"] = "Wiese",
        ["unitview"] = "Gnome (Ansicht)", ["buildings"] = "Gebäude", ["ui"] = "Oberfläche", ["ui.map"] = "Karte", ["ui.minimap"] = "Minikarte",
        ["camera"] = "Kamera", ["hero"] = "Held", ["hero.path"] = "Held: Wegsuche", ["net.client"] = "Netz (Client)",
        ["net.apply"] = "Netz: empfangen", ["net.server"] = "Netz (Server)", ["net.send"] = "Netz: senden",
        ["audio"] = "Audio", ["world"] = "Welt", ["entities"] = "Objekte", ["fields"] = "Felder", ["effects"] = "Effekte",
        ["piles"] = "Haufen", ["mines"] = "Minen", ["saplings"] = "Setzlinge", ["remotes"] = "Mitspieler",
        ["selection"] = "Auswahl", ["overlays"] = "Bereichsanzeige", ["daynight"] = "Tag / Nacht", ["snapshot"] = "Weltstand für Mitspieler",
        ["profiler"] = "Profiler selbst", ["droneview"] = "Drohnen (Ansicht)",
        ["unitview.collect"] = "Sichtbare auswählen", ["unitview.draw"] = "Menge zeichnen", ["unitview.full"] = "volle Modelle",
        ["unitview.control"] = "Auswahl, Befehle", ["unitview.combat"] = "Kampf, Lebensbalken",
        // 0.31: inside the hero ("Held")
        ["hero.input"] = "Eingabe, Klickziel", ["hero.work"] = "Arbeiten, Aufheben", ["hero.hover"] = "Zeiger-Ziel (Tooltip)",
        ["pick.ground"] = "Boden unter Zeiger", ["hero.pick.pile"] = "Haufen unter Zeiger", ["hero.pick.building"] = "Gebäude unter Zeiger",
        ["hero.pick.node"] = "Baum/Fels unter Zeiger", ["hero.pick.water"] = "Wasser unter Zeiger", ["hero.hover.text"] = "Tooltip-Text",
        ["hero.pickup"] = "Haufen in Reichweite", ["hero.jobs"] = "Abbau, Bau, Kampf", ["hero.highlight"] = "Hervorhebung",
        ["hero.move"] = "Bewegung, Kollision", ["hero.elevation"] = "Höhe, Schwimmen", ["hero.animate"] = "Figur-Animation",
        ["hero.marker"] = "Zielring, Wegpunkte", ["hero.death"] = "Niederlage",
        // 0.31: inside other sections
        ["terrain.drain"] = "fertige Kacheln einbauen", ["terrain.plan"] = "Kacheln planen", ["terrain.dispatch"] = "Aufträge verteilen",
        ["terrain.visibility"] = "Sichtbarkeit", ["terrain.regrowth"] = "nachwachsende Felsen",
        ["main.hud"] = "HUD-Werte, F2-Fenster", ["main.interaction"] = "Tooltip, Arbeitsbalken", ["main.village"] = "Bauarbeit des Helden",
        // 0.40: build menu and buildings
        ["build.costs"] = "Kosten der Baukarten", ["build.preview"] = "Bauvorschau", ["buildings.levels"] = "Ebenen", ["buildings.defense"] = "Balken, Tore, Pfeile",
        ["buildings.joints"] = "Maueranschlüsse", ["buildings.paths"] = "Wege", ["buildings.add"] = "neue Modelle", ["buildings.place"] = "Höhen neu setzen",
        // tick
        ["crafting"] = "Handwerk", ["vitals"] = "Hunger / Durst", ["stations"] = "Stationen", ["clock"] = "Uhr / Wetter",
        ["power"] = "Strom", ["machines"] = "Maschinen", ["village"] = "Dorf", ["tech"] = "Forschung",
        ["dirty_buildings"] = "Gebäude-Sync", ["units"] = "Einheiten", ["units.jobs"] = "Auftragsbörse",
        ["units.board"] = "Börse aufbauen", ["units.step"] = "30-Hz-Schritte", ["units.active"] = "nahe Einheiten",
        ["units.coarse"] = "ferne (grob)", ["units.search"] = "Pfadsuche", ["units.separate"] = "Abstoßung",
        ["units.net"] = "Netz-Abgleich", ["units.classify"] = "Einteilung", ["food"] = "Nahrung", ["forestry"] = "Forst", ["economy"] = "Lager & Ausbau",
        ["herds"] = "Herden", ["combat"] = "Kampf", ["defense"] = "Verteidigung", ["military"] = "Militär", ["hero_down"] = "Helden besiegt",
        ["player_health"] = "Helden-Leben", ["upgrades"] = "Ausbau, Sägewerk", ["hero_skills"] = "Helden-Skills, Auren", ["other"] = "übrige Systeme", ["tick:terrain"] = "Rampen (Gelände)", ["caves"] = "Höhlen", ["cavefinds"] = "Höhlen entdecken", ["factions"] = "Siedlungen", ["conquest"] = "Belagerungen (Lager, Siedlungen)", ["world_events"] = "Ereignisse", ["intelligence"] = "Arbeiter-Regeln", ["stock_history"] = "Lager-Verlauf", ["scripts"] = "Skript-Mods", ["seasons"] = "Jahreszeiten, Blitze", ["waypoints"] = "Wegpunkte", ["clearmarks"] = "Markierte Bäume und Felsen", ["boats"] = "Boote, Wasserwege", ["portals"] = "Portale", ["weapons"] = "Waffenschmiede", // 0.34: weapons
        ["ai_villages"] = "KI-Dörfer", ["transport"] = "Träger", ["drones"] = "Drohnen", ["fishing"] = "Fischerboote", ["oremap"] = "Erzkarte", ["interest"] = "Umkreis der Mitspieler",
    };

    readonly Hud _hud;
    readonly PanelContainer _framePanel, _tickPanel;
    readonly RichTextLabel _frameText, _tickText;
    /// <summary>0.31: the section each table is zoomed into (null = top level).</summary>
    ProfileSection _frameFocus, _tickFocus;
    long _lastFrame;
    double _refresh;
    bool _held, _combo;
    /// <summary>Rows per table now (<see cref="MaxRows"/>, fewer on a low screen).</summary>
    int _rowLimit = MaxRows;
    public int RowLimit => _rowLimit;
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
        OffsetTop = 176; // 0.31: follows HudColumn.ProfilerTop (below "Untätige Arbeiter" and "Ereignisse")
        (_framePanel, _frameText) = MakePanel();
        (_tickPanel, _tickText) = MakePanel();
        _frameText.MetaClicked += meta => OnMeta(_frameText, meta.AsString(), tick: false);
        _tickText.MetaClicked += meta => OnMeta(_tickText, meta.AsString(), tick: true);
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
            // 0.31: rows are links (drill-down); the panel itself stays click-through.
            MouseFilter = MouseFilterEnum.Stop,
            MetaUnderlined = false,
            CustomMinimumSize = new Vector2(610, 0),
            MouseDefaultCursorShape = CursorShape.PointingHand,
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
        RenderStats.Measure(GetViewport(), FrameOn);
    }

    public override void _EnterTree() => GameSettings.Changed += Sync;

    public override void _ExitTree()
    {
        GameSettings.Changed -= Sync;
        Profiler.SetEnabled(false);
        RenderStats.Measure(GetViewport(), false);
    }

    // ---------------------------------------------------------------- drill-down (0.31)

    /// <summary>Section the frame table shows the children of (null = top level).</summary>
    public ProfileSection FrameFocus => _frameFocus;

    /// <summary>Zooms the frame (or tick) table into <paramref name="s"/> (null = back to the top level); redraws at once.</summary>
    public void Focus(ProfileSection s, bool tick = false)
    {
        if (tick) _tickFocus = s;
        else _frameFocus = s;
        _refresh = 0;
    }

    /// <summary>Link in a table: "s:N" = zoom into section N, "top" = top level.</summary>
    void OnMeta(RichTextLabel label, string meta, bool tick)
    {
        var c = tick ? Profiler.Tick : Profiler.Frame;
        if (meta == "top") Focus(null, tick);
        else if (meta.StartsWith("s:", StringComparison.Ordinal) && int.TryParse(meta.AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && c.At(i) is { } s)
            Focus(s, tick);
        if (label.IsInsideTree()) label.AcceptEvent(); // the click does not reach the world
        Redraw();
    }

    /// <summary>Rebuilds the visible tables now (tests, clicks).</summary>
    public void Redraw()
    {
        _refresh = 0;
        if (!Profiler.Enabled) return;
        long now = Stopwatch.GetTimestamp();
        if (FrameOn)
        {
            Profiler.Frame.Compute(now);
        }
        if (TickOn) Profiler.Tick.Compute(now);
        WriteTables(now);
    }

    /// <summary>Meta id of a section row (tests).</summary>
    public static string MetaOf(ProfileSection s) => s == null ? "top" : "s:" + s.Index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Simulates a click on a link of a table (tests): the same handler as a mouse click.</summary>
    public void ClickMeta(string meta, bool tick = false) =>
        (tick ? _tickText : _frameText).EmitSignal(RichTextLabel.SignalName.MetaClicked, meta);

    public bool FrameOn => GameSettings.Current.ProfilerFrame && DebugAccess49.Allowed;
    /// <summary>0.33: screen rectangle of the overlay (tests: it stays on the screen).</summary>
    public Rect2 OverlayRect => (FrameOn || TickOn) && Visible ? GetGlobalRect() : new Rect2();
    public bool TickOn => GameSettings.Current.ProfilerTick && DebugAccess49.Allowed;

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
        if (IsInsideTree()) RenderStats.Measure(GetViewport(), FrameOn);
        if (!FrameOn) _frameFocus = null;
        if (!TickOn) _tickFocus = null;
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
        if (!_hud.IsVisibleInTree() || !DebugAccess49.Allowed)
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
        // 0.31: stacked below the idle button and the event button/card; 0.33: never off the bottom edge.
        // A container keeps its old size when its content gets shorter: follow the content.
        float height = GetCombinedMinimumSize().Y;
        if (Size.Y > height + 0.5f) Size = new Vector2(Size.X, height);
        var screen = GetViewportRect().Size;
        var (top, right) = HudColumn.ProfilerPlace(height, screen.X, screen.Y);
        OffsetTop = top;
        OffsetRight = -right;
        HudColumn.ReportProfiler(right <= 20.5f ? top + height : 0); // 0.33 (N2): in the column the feed stays below it
        using var prof = Profiler.Scope("profiler");
        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = RefreshInterval;
        UpdateClientRates(now);
        if (FrameOn)
        {
            RenderStats.Sample(GetViewport());
            Profiler.Frame.Compute(now);
        }
        if (TickOn) Profiler.Tick.Compute(now);
        WriteTables(now);
    }

    /// <summary>Writes the shown tables with as many rows as fit on the screen together.</summary>
    void WriteTables(long now)
    {
        float line = _frameText.GetThemeFont("normal_font").GetHeight(_frameText.GetThemeFontSize("normal_font_size"));
        float frame = _framePanel.GetThemeStylebox("panel").GetMinimumSize().Y;
        float room = HudColumn.ProfilerRoom(GetViewportRect().Size.Y);
        int tables = (FrameOn ? 1 : 0) + (TickOn ? 1 : 0);
        for (_rowLimit = MaxRows; ; _rowLimit--)
        {
            string a = FrameOn ? FrameText(now) : "", b = TickOn ? TickText(now) : "";
            int lines = (FrameOn ? a.Count('\n') + 1 : 0) + (TickOn ? b.Count('\n') + 1 : 0);
            if (lines * line + tables * frame + (tables - 1) * GetThemeConstant("separation") > room && _rowLimit > FewestRows) continue;
            if (FrameOn) _frameText.Text = a;
            if (TickOn) _tickText.Text = b;
            return;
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
        sb.Append("[b][color=#8fd3ff]BILD[/color][/b]  ").Append(F(fps, "0")).Append(" FPS · Bild Ø ").Append(F(c.AvgMs)).Append(" ms · p95 ")
            .Append(F(c.P95Ms)).Append(" · max ").Append(F(c.MaxMs)).Append('\n');
        sb.Append(Dim($"Logik {F(process)} ms · Physik {F(physics)} ms · Rendern CPU {F(RenderStats.CpuMs, "0.0")} ms · GPU {F(RenderStats.GpuMs, "0.0")} ms")).Append('\n');
        // 0.31: render statistics (visible pass incl. depth pre-pass, and all shadow passes).
        sb.Append(Dim($"Draw Calls {UiTheme.Number(RenderStats.TotalDrawCalls)} (Bild {UiTheme.Number(RenderStats.DrawCalls)} · Schatten {UiTheme.Number(RenderStats.ShadowDrawCalls)})"
            + $" · Objekte {UiTheme.Number(RenderStats.TotalObjects)} · Dreiecke {RenderStats.Count(RenderStats.TotalPrimitives)}")).Append('\n');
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
        sb.Append("[b][color=#ffc875]SERVER-TAKT[/color][/b]  ").Append($"{F(c.Rate, "0")} Takte/s · Einheiten {F(step?.CallsPerSecond ?? 0, "0.0")} Schritte/s (Ziel 30)\n");
        sb.Append("Takt Ø ").Append(T(c.AvgMs)).Append(" ms · p95 ").Append(T(c.P95Ms)).Append(" · max ").Append(T(c.MaxMs)).Append('\n');
        sb.Append(Dim($"Einheiten {UiTheme.Number(Profiler.UnitsTotal)} · aktiv {UiTheme.Number(Profiler.UnitsActive)} · grob {UiTheme.Number(Profiler.UnitsCoarse)}")).Append('\n');
        AppendTable(sb, c, null);
        AppendSpikes(sb, c, now);
        return sb.ToString();
    }

    /// <summary>One row of a table: a section and its indent (0.31: rows with children are links).</summary>
    readonly List<(ProfileSection S, int Indent)> _rows = new();
    readonly List<ProfileSection> _sorted = new();

    static readonly Comparison<ProfileSection> ByAvg = (a, b) => b.AvgMs.CompareTo(a.AvgMs);

    /// <summary>Children of <paramref name="parent"/> (null = top level) with time in the window, most expensive first.</summary>
    List<ProfileSection> SortedChildren(ProfileChannel c, ProfileSection parent, List<ProfileSection> into)
    {
        into.Clear();
        var list = parent == null ? c.Roots : parent.Children;
        foreach (var s in list)
            if (s.AvgMs > 0 || s.MaxMs > 0) into.Add(s);
        into.Sort(ByAvg);
        return into;
    }

    void AppendTable(StringBuilder sb, ProfileChannel c, string uncoveredLabel)
    {
        bool tick = c == Profiler.Tick;
        var focus = tick ? _tickFocus : _frameFocus;
        if (focus != null && c.At(focus.Index) != focus) focus = null; // channel was rebuilt
        AppendBreadcrumb(sb, focus, tick);
        sb.Append(Dim(Pad("Bereich", NameWidth) + Col("letzt") + Col("Ø") + Col("max") + Col("ms/s") + Col("×") + Col("%"))).Append('\n');

        // Rows: the children of the focus (top level: the roots), each followed by its own big children
        // (at least 5 % of the sample) so the expensive parts stay visible without a click.
        _rows.Clear();
        var top = SortedChildren(c, focus, new List<ProfileSection>());
        foreach (var s in top)
        {
            _rows.Add((s, 0));
            foreach (var k in SortedChildren(c, s, _sorted))
                if (k.SharePct >= 5 && k.AvgMs >= 0.05) _rows.Add((k, 1));
        }
        int shown = 0, rest = 0;
        double restAvg = 0, restMax = 0, restPerSecond = 0;
        foreach (var (s, indent) in _rows)
        {
            if (shown >= _rowLimit)
            {
                if (indent == 0)
                {
                    rest++;
                    restAvg += s.AvgMs;
                    restMax = Math.Max(restMax, s.MaxMs);
                    restPerSecond += s.MsPerSecond;
                }
                continue;
            }
            shown++;
            AppendRow(sb, s, indent, tick, LabelOf(s.Name, tick));
        }
        if (rest > 0)
            sb.Append(Dim(Pad($"sonstige ({rest})", NameWidth) + Col("") + Col(T(restAvg)) + Col(T(restMax)) + Col(F(restPerSecond, restPerSecond < 10 ? "0.0" : "0")))).Append('\n');
        if (focus != null)
        {
            // Own time of the zoomed section: what its sub-sections do not cover.
            if (focus.Children.Count > 0)
            {
                string line = Pad("  eigene Zeit (ohne Unterbereiche)", NameWidth + 7) + Col(T(focus.SelfAvgMs)) + Col(T(focus.SelfMaxMs)) + Col("") + Col("")
                    + Col(F(c.AvgMs > 0 ? focus.SelfAvgMs / c.AvgMs * 100 : 0, "0"));
                sb.Append(Dim(line)).Append('\n');
            }
            else sb.Append(Dim("  (keine Unterbereiche gemessen)")).Append('\n');
        }
        else if (uncoveredLabel != null && c.AvgMs > 0)
        {
            double uncovered = Math.Max(0, c.AvgMs - c.CoveredMs);
            sb.Append(Dim(Pad(uncoveredLabel, NameWidth + 7) + Col(T(uncovered)) + Col("") + Col("") + Col("") + Col(F(uncovered / c.AvgMs * 100, "0")))).Append('\n');
        }
    }

    /// <summary>Path of the zoomed section as links back up ("Bild › Held › …"), or the click hint at the top level.</summary>
    static void AppendBreadcrumb(StringBuilder sb, ProfileSection focus, bool tick)
    {
        if (focus == null)
        {
            sb.Append(Dim("▸ = Klick zeigt die Unterbereiche")).Append('\n');
            return;
        }
        var chain = new List<ProfileSection>();
        for (var s = focus; s != null; s = s.Parent) chain.Insert(0, s);
        sb.Append("[url=top][color=#8fd3ff]◂ ").Append(tick ? "Takt" : "Bildaufbau").Append("[/color][/url]");
        foreach (var s in chain)
        {
            sb.Append(Dim(" › "));
            string label = Escape(LabelOf(s.Name, tick));
            if (s == focus) sb.Append("[b]").Append(label).Append("[/b]");
            else sb.Append("[url=").Append(MetaOf(s)).Append("][color=#8fd3ff]").Append(label).Append("[/color][/url]");
        }
        sb.Append(Dim($"  Ø {T(focus.AvgMs)} ms · max {T(focus.MaxMs)} ms")).Append('\n');
    }

    static void AppendRow(StringBuilder sb, ProfileSection s, int indent, bool tick, string label)
    {
        bool link = s.Children.Count > 0;
        string name = new string(' ', indent * 2) + (link ? "▸ " : "  ") + L.T(label);
        string line = Pad(name, NameWidth) + Col(T(s.LastMs)) + Col(T(s.AvgMs)) + Col(T(s.MaxMs)) + Col(F(s.MsPerSecond, s.MsPerSecond < 10 ? "0.0" : "0"))
            + Col(F(s.CallsPerSample, s.CallsPerSample >= 10 ? "0" : "0.#")) + Col(F(s.SharePct, "0"));
        if (link) sb.Append("[url=").Append(MetaOf(s)).Append(']');
        sb.Append(Colored(line, s.SharePct, indent));
        if (link) sb.Append("[/url]");
        sb.Append('\n');
    }

    static void AppendSpikes(StringBuilder sb, ProfileChannel c, long now)
    {
        if (c.Spikes.Count == 0) return;
        sb.Append(Dim("Spitzen (> 2× Ø):")).Append('\n');
        foreach (var s in c.Spikes.Take(2))
        {
            double ago = (now - s.Stamp) / (double)Stopwatch.Frequency;
            string top = s.Top == null ? "" : $" · {LabelOf(s.Top, c == Profiler.Tick)} {T(s.TopMs)} ms";
            if (s.Sub != null) top += $" › {LabelOf(s.Sub, c == Profiler.Tick)} {T(s.SubMs)} ms"; // 0.31: the part that held most of it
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

    /// <summary>Translated before it is filled up: the columns stay in line in every language.</summary>
    static string Pad(string german, int width) => L.T(german) is var s && s.Length >= width ? s[..(width - 1)] + " " : s.PadRight(width);

    static string Col(string s) => L.T(s).PadLeft(7);
}
