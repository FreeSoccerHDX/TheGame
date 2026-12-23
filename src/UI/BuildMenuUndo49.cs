using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.49 "Rückgängig" (button and Strg+Z while the build menu is open): takes the last placement back – a building, or a
// whole drawn line – as long as nobody has worked on it (everything paid comes back), or stops the last tear-down.
public partial class BuildMenu
{
    const int MaxUndo = 20;
    readonly List<(List<long> Ids, bool Raze)> _undo = new();
    Button _undoButton, _undoSlim;

    /// <summary>Something can be taken back (tests; the button is shown).</summary>
    public bool CanUndo => _undo.Any(g => g.Ids.Any(id => Undoable(id, g.Raze)));

    /// <summary>What the local player did last: sites placed, or tear-downs started (<paramref name="raze"/>).</summary>
    void NoteDone(List<long> ids, bool raze)
    {
        if (ids.Count == 0) return;
        _undo.Add((ids, raze));
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
    }

    bool Undoable(long id, bool raze) => _session?.Buildings.Get(id) is { } b && (raze ? b.Construction == null && b.Demolish != null : b.Construction is <= 0f);

    /// <summary>Takes the last step back; false = there is nothing (told in the feed).</summary>
    public bool Undo()
    {
        while (_undo.Count > 0)
        {
            var (ids, raze) = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            var left = ids.Where(id => _session?.Buildings.Get(id) is { } b && (raze || b.Construction != null)).ToList();
            if (left.Count == 0) continue; // gone or finished: the step before
            if (!left.Any(id => Undoable(id, raze)))
            {
                if (raze) continue;
                Refuse(DemolishManyRules.TextBegun);
                return false;
            }
            _session.Actions?.Send(raze ? new RemoveBuildingsCommand(left, Cancel: true) : new RemoveBuildingsCommand(left, Undo: true));
            AudioManager.Play(Sfx.UiClick);
            return true;
        }
        Refuse(DemolishManyRules.TextNothing);
        return false;
    }

    void Refuse(string text)
    {
        AudioManager.Play(Sfx.Denied);
        Told?.Invoke(text);
    }

    /// <summary>Strg+Z (the key with the Z on it) with the menu open and no text field focused.</summary>
    bool UndoKey(InputEvent e)
    {
        if (!Visible || _session == null || e is not InputEventKey { Pressed: true, Echo: false, CtrlPressed: true, AltPressed: false } k || k.Keycode != Key.Z) return false;
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return false;
        Undo();
        GetViewport().SetInputAsHandled(); // the same key without Strg is another action
        return true;
    }

    Button UndoButton()
    {
        var b = BuildCard.Toggle("Rückgängig", "Strg+Z\nNimmt die letzte Baustelle oder Linie zurück, solange niemand daran gebaut hat.\nDas Material kommt ganz zurück.\nEinen gerade begonnenen Abriss hält es an.");
        b.CustomMinimumSize = new Vector2(118, 28);
        b.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        b.Visible = false;
        b.Pressed += () => Undo();
        return b;
    }

    double _undoLook;

    /// <summary>Shows the buttons while something can be taken back (a few times a second).</summary>
    void TickUndo(double delta)
    {
        if ((_undoLook -= delta) > 0) return;
        _undoLook = 0.2;
        bool can = _undo.Count > 0 && CanUndo;
        _undoButton.Visible = _undoSlim.Visible = can;
    }

    ulong _removeSoundAt;

    /// <summary>Many buildings go at once (a whole wall): one sound.</summary>
    void RemoveSound()
    {
        ulong now = Time.GetTicksMsec();
        if (now - _removeSoundAt < 120) return;
        _removeSoundAt = now;
        AudioManager.Play(Sfx.BuildRemove);
    }
}
