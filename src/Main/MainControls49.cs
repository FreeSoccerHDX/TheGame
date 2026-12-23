using Gnomeworks.Core;

namespace Gnomeworks;

// 0.49 package "Steuerung und Optionen": the window and the background in the game flow (Core/WindowKeeper49.cs).
// Tour step "controls49" in TourControls49.cs.
public partial class Main
{
    WindowKeeper _window;

    void AddWindowKeeper()
    {
        _window = new WindowKeeper
        {
            Name = "Window",
            Playing = () => _state == State.Playing,
            Loading = () => _state == State.Loading,
            Alone = () => _authority != null && _net == NetMode.Offline,
        };
        AddChild(_window);
    }

    /// <summary>The world stands still while another program has the focus (alone only, option "Im Hintergrund anhalten").</summary>
    bool AwayPaused49 => _window?.Paused == true;
}
