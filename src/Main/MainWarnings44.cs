using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.44 (agent D): the warning column (WarningColumn44.cs) and the number key rule (DigitKeyHint44.cs) in the game flow.
// Warnings come from what the client gets anyway, nothing new on the network: an announced raid (RaidWarningEvent), own
// buildings hit or destroyed (BuildingHitEvent), own units killed (CombatHitEvent), and own workers that start waiting
// for no way, a full store or food (Unit.WaitReason, scanned once a second of the test clock; WarningRules.ForWaitReason).
// 0.49 (rule: HudLayout49.cs): a raid is told by its banner and only goes to the history when the countdown is over; notices
// of the server with a topic come here instead of the feed; states leave when they are solved, events after a minute.
// 0.54: a new line is told by a notice at the top centre (HudNotices54.cs), the left edge keeps only a chip.
// A click on a line pans the camera there like the idle worker jump (CameraRig.LookAway; not underground).
public partial class Main
{
    IGameActions _warnActions;
    readonly Dictionary<long, string> _warnReasons = new();
    readonly Dictionary<long, double> _warnHits = new();
    double _warnScan;
    /// <summary>The announced raid and when its countdown ends (test clock).</summary>
    (RaidWarningEvent Raid, double Until)? _warnRaid;

    /// <summary>Where the last warning jump went (tests; NaN = none).</summary>
    public (double X, double Z) LastWarningJump { get; private set; } = (double.NaN, double.NaN);

    WarningColumn Warnings => WarningColumn.Find(_hud);

    /// <summary>A game started (BindGameWindows): the column starts empty and listens to this session.</summary>
    void BindWarnings44()
    {
        if (_warnActions != null) _warnActions.EventReceived -= OnWarningEvent;
        _warnActions = null;
        _warnReasons.Clear();
        _warnHits.Clear();
        _warnRaid = null;
        LastWarningJump = (double.NaN, double.NaN);
        var column = WarningColumn.Ensure(_hud);
        column.Reset();
        column.Allowed = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        column.Jump = JumpToWarning;
        HudNotices.Ensure(_hud).Allowed = column.Allowed; // 0.54
        BindPower46(); // 0.46
        var digits = DigitKeyHint.Ensure(_hud);
        DigitKeyHint.Probe = () => DigitKeyRules.Decide(HeroUnderground, _caveFirstPerson != null && IsInstanceValid(_caveFirstPerson) && _caveFirstPerson.Active,
            _hud?.Build.IsOpen == true);
        digits.Shown = () => _state == State.Playing && _session != null && !_overlay.IsOpen && _world?.Player != null && !(_hud.Build.IsOpen && _hud.Build.Current == BuildMenu.Mode.Remove); // 0.49: no digits in the demolish tool
        digits.Menu = () => _hud.Build;
        digits.Hotbar = () => _hud.GetNodeOrNull<GearHotbar>("GearHotbar");
        digits.Groups = () => _world?.Units?.GroupTiles;
        digits.SoldiersSelected = () => _world?.Units?.SoldiersSelected == true;
        digits.GroupChosen = n => _world?.Units?.RecallGroup(n);
        digits.KeyBar = () => Onboard44.Find(_hud) is { KeyBarShown: true } bar ? bar.KeyBarRect : new Rect2();
        if (_session?.Actions == null) return;
        _warnActions = _session.Actions;
        _warnActions.EventReceived += OnWarningEvent;
    }

    /// <summary>Adds a warning with the test clock and the in-game time.</summary>
    WarningEntry AddWarning(string kind, string text, double x, double z, long unit = 0, double merge = WarningLog.MergeSeconds)
    {
        ForwardWarning(kind); // 0.51
        return Warnings?.Log.Add(kind, text, TestClock, x, z, unit, _session?.Clock?.ClockText ?? "", merge);
    }

    void OnWarningEvent(GameEvent e)
    {
        if (_session == null || Warnings == null) return;
        int team = VillageRules.LocalTeam;
        switch (e)
        {
            case RaidWarningEvent r:
                if (_warnRaid is { } other && other.Raid.From != r.From)
                {
                    if (r.Seconds <= 0) break; // another attack ended or arrived: this one is still announced
                    NoteRaid(); // two attacks at once: one line each
                }
                if (r.Seconds > 0) _warnRaid = (r, TestClock + r.Seconds);
                else NoteRaid();
                break;
            case NoticeEvent { Topic: { } topic } n:
                if (Warnings.Log.Told(topic, TestClock, WarningRules.ToldSeconds(topic))) break; // the hit itself told it
                AddWarning(topic, n.Text, n.X ?? double.NaN, n.Z ?? double.NaN);
                break;
            case BuildingHitEvent h when _session.Buildings.Get(h.Building) is { } b && b.Team == team:
            {
                string name = BuildingDatabase.Get(b.Def)?.Name ?? "Gebäude";
                WarnTone49(); // 0.49
                if (h.Destroyed) AddWarning(WarningRules.KindDestroyed, WarningRules.TextDestroyed(name), h.X, h.Z);
                else if (!_warnHits.TryGetValue(b.Id, out double last) || TestClock - last > WarningLog.MergeSeconds)
                {
                    _warnHits[b.Id] = TestClock; // one line per building and half minute, not one per blow
                    AddWarning(WarningRules.KindAttack, WarningRules.TextAttacked(name), h.X, h.Z);
                }
                break;
            }
            case CombatHitEvent c when c.Killed && c.Target != 0 && _session.Units.Get(c.Target) is { } u && u.Team == team:
                WarnTone49();
                AddWarning(WarningRules.KindFallen, WarningRules.TextFallen(MilitaryRules.IsSoldier(u) ? "Soldat" : "Arbeiter"), c.X, c.Z);
                break;
        }
    }

    /// <summary>The raid's banner is done: one line in the history, already read.</summary>
    void NoteRaid()
    {
        if (_warnRaid is not { } w) return;
        _warnRaid = null;
        if (AddWarning(WarningRules.KindRaid, new RaidBanner(w.Raid.Seconds, 0, 0, false, w.Raid.Wind, w.Raid.Size, w.Raid.Village).Announcement(), w.Raid.X, w.Raid.Z, merge: 600) is { } e) Warnings.Log.MarkRead(e.Id);
    }

    /// <summary>Every frame in game (Main._Process): once a second the own workers' wait reasons.</summary>
    void TickWarnings44()
    {
        if (_state != State.Playing || _session == null || Warnings == null) return;
        if (TestClock - _warnScan < 1.0 && TestClock >= _warnScan) return;
        _warnScan = TestClock;
        int team = VillageRules.LocalTeam;
        if (_warnRaid is { } raid && TestClock >= raid.Until) NoteRaid();
        var lasting = new HashSet<(string, string)>(); // 0.49: the states of now
        if (ScanPowerWarnings46(team)) lasting.Add((WarningRules.KindPower, "")); // 0.46: buildings without power (MainPower46.cs)
        foreach (var b in _session.Buildings.All)
            if (b.Def == VillageRules.TownCenter && b.Team == team && b.Damage > 0 && DefenseRules.Wrecked(b)) lasting.Add((WarningRules.KindTownCentre, ""));
        var seen = new HashSet<long>();
        foreach (var u in _session.Units.All)
        {
            if (u.Team != team || MilitaryRules.IsSoldier(u)) continue;
            seen.Add(u.Id);
            string reason = WarningRules.ForWaitReason(u.WaitReason) is { } w ? w.Text : null;
            if (reason != null) lasting.Add((WarningRules.ForWaitReason(u.WaitReason).Value.Kind, reason));
            _warnReasons.TryGetValue(u.Id, out string before);
            if (reason == before) continue;
            if (reason == null) _warnReasons.Remove(u.Id);
            else
            {
                _warnReasons[u.Id] = reason;
                var (kind, text) = WarningRules.ForWaitReason(u.WaitReason).Value;
                AddWarning(kind, text, u.X, u.Z, u.Id, WarningRules.WorkerMergeSeconds);
            }
        }
        Warnings.Log.Keep(lasting, TestClock);
        Warnings.Log.Expire(TestClock);
        if (_warnReasons.Count > seen.Count)
            foreach (long id in new List<long>(_warnReasons.Keys)) if (!seen.Contains(id)) _warnReasons.Remove(id);
    }

    /// <summary>A click on a warning: the camera pans to its place (following the unit while it exists).</summary>
    void JumpToWarning(WarningEntry e)
    {
        if (e == null || !e.HasPlace || _world?.Rig == null || HeroUnderground) return;
        var view = _world;
        double x = e.X, z = e.Z;
        long unit = e.Unit;
        LastWarningJump = (x, z);
        view.Rig.LookAway(() =>
        {
            if (unit != 0 && _session?.Units.Get(unit) is { } u) { x = u.X; z = u.Z; }
            return new Vector3((float)(x - view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(view.Generator, x, z), 0f), (float)(z - view.OriginZ));
        });
    }
}
