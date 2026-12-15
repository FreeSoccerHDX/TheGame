using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.42: "Anzeige-Treiber" (Linux): automatic (Wayland, else X11) or X11, for the next start (src/Core/DisplayDriver.cs).
public partial class OptionsMenu
{
    Button[] _displayDriver;
    Label _displayNote;

    /// <summary>The two choice buttons (their row is hidden where the system has no choice).</summary>
    internal Button[] DisplayDriverButtons => _displayDriver;
    internal Label DisplayDriverNote => _displayNote;

    void AddDisplayDriver(VBoxContainer box)
    {
        _displayDriver = AddChoice(box, "Anzeige-Treiber",
            $"Wirkt beim nächsten Start. Automatisch: Wayland, ohne Wayland X11. X11 hilft, wenn das Spiel unter Wayland abstürzt oder flackert. Gerade läuft: {DisplayDriver.Current}.",
            DisplayDriverRules.ChoiceNames, choice =>
            {
                string error = DisplayDriver.Choose(choice == 1);
                _displayNote.Text = error ?? (choice == 1 ? "Beim nächsten Start mit X11." : "Beim nächsten Start automatisch (Wayland).");
                if (error != null) SyncDisplayDriver(keepNote: true);
            });
        _displayNote = Hint("");
        box.AddChild(_displayNote);
        SyncDisplayDriver();
    }

    /// <summary>Shown only where there is a choice (exported Linux game, or a test folder); selects the current choice.</summary>
    void SyncDisplayDriver(bool keepNote = false)
    {
        if (_displayDriver == null) return;
        bool show = DisplayDriver.CanChoose;
        if (_displayDriver[0].GetParent()?.GetParent()?.GetParent() is Control row) row.Visible = show;
        _displayNote.Visible = show;
        if (!show) return;
        Select(_displayDriver, DisplayDriver.UsesX11 ? 1 : 0);
        if (!keepNote) _displayNote.Text = "";
    }
}
