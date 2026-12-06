using ModularSandbox.UI;

namespace ModularSandbox;

// Map and free camera in the game flow (0.13): the map window (M) and the free camera badge follow the
// running game. The free camera itself lives in CameraRig (Z) and PlayerCharacter (hero stands still).
public partial class Main
{
    bool _mapRefuseHooked;

    /// <summary>A game started (BindGameWindows): map window and free camera badge show this world.</summary>
    void BindMap()
    {
        var map = MapWindow.Ensure(_hud, _world, _session);
        map.Close();
        map.CanToggle = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        map.Refuse = () => HeroUnderground ? ModularSandbox.Game.CaveRules.TextNoMap : null; // 0.31: no map in caves (MainCaves.cs)
        if (!_mapRefuseHooked)
        {
            _mapRefuseHooked = true;
            map.Refused += text =>
            {
                _hud.Feed.Message(text, true);
                Core.AudioManager.Play(Core.Sfx.Denied);
            };
        }
        FreeCameraBadge.Ensure(_hud, _world);
    }
}
