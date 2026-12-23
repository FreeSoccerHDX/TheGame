using Gnomeworks.UI;

namespace Gnomeworks;

// 0.42 (agent C, playtest): the "Untätige Arbeiter" button is a symbol with the count in the top bar beside the workers
// (ResourceBar.AttachIdle; the unit panel of each world brings its own button).
public partial class Main
{
    void BindHud42()
    {
        if (_world?.Units?.Panel?.IdleButton is { } idle) _hud.Resources.AttachIdle(idle);
        if (_world?.Units?.Panel?.WaitingButton is { } waiting) _hud.Resources.AttachIdle(waiting); // 0.49: at a full store
        BindUnits49();
    }
}
