using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.42 help wiki in the game flow: the "?" in the top left corner and F1 open WikiWindow; a small "?" above an open
// building window or the build menu (with a building chosen) opens that building's entry. Tour step "wiki" in TourWiki.cs.
public partial class Main
{
    bool _wikiHooked;

    /// <summary>A game started (BindGameWindows): the help window and its buttons.</summary>
    void BindWiki()
    {
        if (WikiDatabase.All.Count == 0) WikiDatabase.Rebuild(); // data reloaded for a world's mods: entries follow the data
        var w = WikiWindow.Ensure(_hud);
        w.Close();
        w.CanToggle = () => (_state == State.Playing || _wikiFromPause) && _session != null && !_overlay.IsOpen;
        w.HideHudButton = () => _hud.Debug.IsOpen;
        w.Context = WikiContext;
        if (_wikiHooked) return;
        _wikiHooked = true;
        w.Closed += () =>
        {
            if (!_wikiFromPause) return;
            _wikiFromPause = false;
            if (_state == State.Paused) _pause.Open();
        };
        w.TypingChanged += typing =>
        {
            if (_world != null && _state == State.Playing) _world.InputEnabled = !typing && !_overlay.IsOpen;
        };
    }

    /// <summary>0.49: the help window was opened from the pause menu: it stays open while paused and leads back there.</summary>
    bool _wikiFromPause;

    /// <summary>0.49: "Hilfe" in the pause menu.</summary>
    void HelpFromPause()
    {
        if (_session == null) return;
        _pause.Visible = false;
        _wikiFromPause = true;
        WikiWindow.Ensure(_hud).Open();
    }

    /// <summary>The building of the open building window (or the one chosen in the build menu) and that window's rectangle.</summary>
    (string Id, Rect2 Rect)? WikiContext()
    {
        if (_session == null) return null;
        if (ResearchWindow.Find(_hud) is { IsOpen: true }) return null; // 0.54: it covers the others, their "?" must not shine through
        string DefOf(long id) => id > 0 ? _session.Buildings.Get(id)?.Def : null;
        if (VillageWindow.Find(_hud) is { IsOpen: true } v && DefOf(v.BuildingId) is { } a) return (a, WikiWindow.SpotOf(v, v.PanelRect));
        if (_hud.Storage.IsOpen && DefOf(_hud.Storage.BuildingId) is { } b) return (b, WikiWindow.SpotOf(_hud.Storage, _hud.Storage.PanelRect));
        if (StationWindow.Find(_hud) is { IsOpen: true } s && DefOf(s.BuildingId) is { } c) return (c, WikiWindow.SpotOf(s, s.PanelRect));
        if (_hud.GetNodeOrNull<MachineWindow>("Machine") is { IsOpen: true } m && DefOf(m.BuildingId) is { } d) return (d, WikiWindow.SpotOf(m, m.PanelRect));
        if (TroopWindow.Find(_hud) is { IsOpen: true } t && DefOf(t.BuildingId) is { } e) return (e, WikiWindow.SpotOf(t, t.PanelRect));
        if (_hud.Build.IsOpen && _hud.Build.Selected is { } sel) return (sel.Id, WikiWindow.SpotOf(_hud.Build, _hud.Build.PanelRect));
        return null;
    }
}
