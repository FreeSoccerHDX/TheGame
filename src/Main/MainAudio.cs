using Gnomeworks.World;

namespace Gnomeworks;

// 0.19 situation audio (roadmap stage 49 part 2): the AudioManager (a child of Main) asks for the running game
// here, so it can pick the music state, the ambience layers and the building loops (AudioManager.Situation.cs).
public partial class Main
{
    /// <summary>The running game for the situation audio; World null = menu (the plain music and nature bed play).</summary>
    internal (WorldView World, WorldSession Session, DayNightCycle DayNight) AudioHandles() =>
        (_state is State.Playing or State.Paused) && _world != null && _session != null ? (_world, _session, _dayNight) : (null, null, null);

    /// <summary>0.49: the world stands still (pause menu alone, speed 0): no working sounds, the music steps back.</summary>
    internal bool WorldStands49 => _world != null && _state is State.Playing or State.Paused && ViewRate49 <= 0;
}
