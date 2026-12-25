using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.18 script mods in the game flow (roadmap stage 46): the authority (single player, host, dedicated server) loads the
// scripts of the active mods (ModLoader.ActiveScripts); clients load none. Script messages go to the log ("[scripts] …"),
// a switched-off script also to every player's message feed (NoticeEvent from the authority) and to the section
// "Skripte" of the debug window (F2), which lists every script with its state (the stand-in for a mod manager status).
// The test runs may load scripts of switched-off mods with DebugScriptCommand (ScriptCatalogue).
public partial class Main
{
    GameAuthority _scriptAuthority;

    /// <summary>Authority side (from InitVillage): the active mods' scripts start; a previous world's scripts end.</summary>
    void InitScripts(GameAuthority authority)
    {
        if (_scriptAuthority != null && _scriptAuthority != authority) _scriptAuthority.Scripts.Stop();
        _scriptAuthority = authority;
        authority.Scripts.Log -= OnScriptLog;
        authority.Scripts.Log += OnScriptLog;
        authority.Scripts.Message -= OnScriptMessage;
        authority.Scripts.Message += OnScriptMessage;
        if (authority.AllowDebugCommands) authority.Scripts.Catalogue = ModLoader.ScriptSourcesOf;
        var sources = ModLoader.ActiveScripts();
        if (sources.Count > 0) authority.Scripts.Load(sources);
        GD.Print($"[scripts] {sources.Count} scripts of the active mods, {authority.Scripts.Runtime?.Running ?? 0} running; scripts run only here (authority)");
        // 0.39: no UI here (this runs on the loading thread); StartGame calls BindScriptDebug (MainLoading.cs).
    }

    static void OnScriptLog(string text) => GD.Print($"[scripts] {text}");

    static void OnScriptMessage(string text) => GD.Print($"[scripts] Meldung: {text}");

    /// <summary>Debug window (F2), section "Skripte": the state of every script (a switched-off one with its reason).</summary>
    void BindScriptDebug()
    {
        if (_hud?.Debug == null) return;
        _hud.Debug.AddLine("Skripte", "scripts", () =>
        {
            if (_net == NetMode.Client) return "Skripte laufen nur auf dem Server";
            var s = _scriptAuthority?.Scripts.Runtime;
            if (s == null || s.Units.Count == 0) return null;
            return $"{s.Running} von {s.Units.Count} Skripten laufen\n" + string.Join("\n", s.Units.Select(u => u.Status));
        });
    }
}
