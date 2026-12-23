using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.20 async save in the game flow: SaveSystem captures on the main thread and SaveSystem.Writer writes in the
// background. Main pumps the writer's completions every frame, shows "Speichern …" while it works (SaveIndicator,
// over the menus too), the German notice when a background save failed, and quits only after the write is done.
public partial class Main
{
    /// <summary>0.49: seconds until the next automatic try after a failed save.</summary>
    const double RetrySaveSeconds = 60;

    SaveIndicator _saveIndicator;
    int? _quitCode;

    void SetupSaveIndicator()
    {
        var layer = new CanvasLayer { Name = "SaveLayer", Layer = 20 };
        AddChild(layer);
        _saveIndicator = new SaveIndicator { Name = "SaveIndicator", Theme = UiTheme.Create(), ProcessMode = ProcessModeEnum.Always };
        layer.AddChild(_saveIndicator);
    }

    /// <summary>Every frame (all states, dedicated server too): completions of background writes; a pending quit.</summary>
    void TickSaves()
    {
        SaveSystem.Writer.Pump();
        if (_quitCode is int code && !SaveSystem.Writing && !LoadWorkerBusy)
        {
            _quitCode = null;
            SaveSystem.WaitForWrites("quit"); // runs the last completions
            GetTree().Quit(code);
        }
    }

    /// <summary>Quits once every background write is on disk; meanwhile the "Speichern …" badge shows.</summary>
    void QuitWhenSaved(int code = 0)
    {
        CancelLoading(); // 0.39: quitting while a world loads: the worker finishes its step first (MainLoading.cs)
        CrashLog.End(); // 0.39: from here on this is a clean end
        if (!SaveSystem.Writing && !LoadWorkerBusy)
        {
            SaveSystem.WaitForWrites("quit");
            GetTree().Quit(code);
            return;
        }
        if (_world != null) _world.InputEnabled = false;
        GD.Print("[save] quitting after the background write");
        _quitCode = code;
    }

    /// <summary>Tours: waits (frames go on) until the background writer is done, then runs its completions.</summary>
    async System.Threading.Tasks.Task WaitSaved(double timeoutSeconds = 60)
    {
        await WaitUntil(() => !SaveSystem.Writing, timeoutSeconds);
        SaveSystem.WaitForWrites("tour");
    }

    /// <summary>A background save failed (the previous files stay): German notice for the player.</summary>
    void SaveFailed(string reason)
    {
        GD.PushWarning($"[save] failed: {reason}");
        _saveIndicator?.ShowError(reason);
    }
}
