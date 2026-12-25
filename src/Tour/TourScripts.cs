using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.18 script mods (roadmap stage 46): the single-player tour step "scripts" and the multiplayer step "scripts".
// Both load the bundled (switched-off) example mods with DebugScriptCommand, so the normal game is not changed.
public partial class Main
{
    const string ScriptExampleMod = "script_example", ScriptRunawayMod = "script_runaway";

    /// <summary>
    /// Tour step "scripts": the example mod "Morgenbrot" (dawn.lua) is loaded by the authority; bread is taken from the
    /// stockpile and the clock is set just before dawn: at 6:00 the script gives 5 apples and its German notice appears
    /// in the message feed. Then "Endlosschleife" (runaway.lua) is loaded and dawn is triggered again: the sandbox stops
    /// the endless loop after its budget, switches the script off with a German message (feed, debug window "Skripte")
    /// and the game goes on; the example script keeps running. Prints "[auto] scripts: … ok=…".
    /// </summary>
    async Task TourScripts(string dir)
    {
        if (_authority == null || _session?.Actions == null || _hud == null)
        {
            GD.Print("[auto] scripts: setup ok=False (no authority)");
            return;
        }
        var a = _session.Actions;
        int team = VillageRules.DefaultTeam;
        var notices = new List<NoticeEvent>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n);
        }
        a.EventReceived += OnEvent;
        double hour0 = _authority.Clock.HourOfDay;
        bool frozen0 = _authority.Clock.Frozen;
        try
        {
            // 1) Example mod: every dawn, bread < 10 → notice and 5 apples.
            _authority.Village.Take(team, "item.bread", 100000);
            a.Send(new DebugScriptCommand("load", ScriptExampleMod));
            await Wait(0.3);
            var good = _authority.Scripts.Runtime?.Units.FirstOrDefault(u => u.Source.ModId == ScriptExampleMod);
            int apples0 = _session.Village.Count(team, "item.apple");
            _authority.Clock.SetHourOfDay(5.97);
            _authority.Clock.Frozen = false; // the tour's clock stands still otherwise
            _authority.BroadcastClock();
            bool dawn = await WaitFor(() => notices.Any(n => n.Text.Contains("Äpfel")), 12);
            await Wait(0.3);
            int apples1 = _session.Village.Count(team, "item.apple");
            var note = notices.FirstOrDefault(n => n.Text.Contains("Äpfel"));
            _world?.Rig?.ZoomTo(30f, 50f);
            await Shot(dir, "scripts_dawn");
            GD.Print($"[auto] scripts: example '{good?.ModName}' hooks {string.Join(",", good?.Hooks ?? new List<string>())} at {_authority.Clock.ClockText}: notice '{note?.Text}' apples {apples0}->{apples1} "
                + $"ok={good != null && !good.Disabled && dawn && apples1 == apples0 + 5 && note is { Warning: false }}");

            // 2) The endless loop is stopped, switched off with a German message; the game and the good script go on.
            a.Send(new DebugScriptCommand("load", ScriptRunawayMod));
            await Wait(0.3);
            var bad = _authority.Scripts.Runtime?.Units.FirstOrDefault(u => u.Source.ModId == ScriptRunawayMod);
            long calls0 = good?.Calls ?? 0;
            notices.Clear();
            ulong t0 = Time.GetTicksMsec();
            a.Send(new DebugScriptCommand("hook", null, ScriptHooks.DayStart));
            bool off = await WaitFor(() => bad?.Disabled == true, 5);
            double ms = Time.GetTicksMsec() - t0;
            await Wait(0.5);
            var warn = notices.FirstOrDefault(n => n.Warning && n.Text.Contains("abgeschaltet"));
            if (!_hud.Debug.IsOpen) _hud.ToggleDebug();
            await Wait(0.4);
            string dump = _hud.Debug.Dump();
            await Shot(dir, "scripts_runaway");
            if (_hud.Debug.IsOpen) _hud.ToggleDebug();
            bool debugOk = dump.Contains("[Skripte]") && dump.Contains("1 von 2 Skripten laufen") && dump.Contains("abgeschaltet");
            GD.Print(Inv($"[auto] scripts: runaway disabled={bad?.Disabled} after {ms:0} ms: '{bad?.Error}' feed '{warn?.Text}' debug window {debugOk} example calls {calls0}->{good?.Calls} ")
                + $"ok={off && warn != null && warn.Text.Contains("Endlosschleife") && debugOk && good?.Disabled == false && good.Calls == calls0 + 1}");
        }
        finally
        {
            a.EventReceived -= OnEvent;
            a.Send(new DebugScriptCommand("unload", ScriptExampleMod));
            a.Send(new DebugScriptCommand("unload", ScriptRunawayMod));
            _authority.Clock.SetHourOfDay(hour0);
            _authority.Clock.Frozen = frozen0;
            _authority.BroadcastClock();
        }
        await Wait(0.3);
        GD.Print($"[auto] scripts: unloaded, {_authority.Scripts.Runtime?.Units.Count ?? 0} scripts left ok={(_authority.Scripts.Runtime?.Units.Count ?? 0) == 0}");
    }

    /// <summary>
    /// Multiplayer step "scripts" (client roles a and walk): the client asks the server (debug command) to load the
    /// example mod and to run its dawn hook. The server runs the script; the client runs nothing itself (no authority,
    /// no "[scripts]" lines) and sees the effect through the normal events: the notice and 5 more apples in her mirror.
    /// Prints "[mp] scripts: … ok=…". Observers log the notice (MpWatchScripts).
    /// </summary>
    async Task MpScripts()
    {
        var a = _session.Actions;
        int team = VillageRules.DefaultTeam;
        string text = null;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n && n.Text.Contains("die Nachbarn bringen")) text = n.Text;
        }
        a.EventReceived += OnEvent;
        try
        {
            a.Send(new DebugGrantCommand("item.bread", -100000)); // the dawn script needs fewer than 10 bread (the full run bakes more)
            a.Send(new DebugScriptCommand("load", ScriptExampleMod));
            await Wait(1.0);
            int apples0 = _session.Village.Count(team, "item.apple");
            int bread = _session.Village.Count(team, "item.bread");
            a.Send(new DebugScriptCommand("hook", null, ScriptHooks.DayStart));
            bool seen = await WaitFor(() => !InGame || text != null, 8);
            bool more = await WaitFor(() => !InGame || _session.Village.Count(team, "item.apple") >= apples0 + 5, 4);
            int apples1 = _session.Village.Count(team, "item.apple");
            GD.Print($"[mp] scripts: notice '{text}' apples {apples0}->{apples1} bread {bread} runs-scripts-here={_authority != null} ok={seen && more && apples1 == apples0 + 5 && _authority == null && bread < 10}");
        }
        finally
        {
            a.EventReceived -= OnEvent;
            a.Send(new DebugScriptCommand("unload", ScriptExampleMod));
        }
        await Wait(0.5);
    }

    /// <summary>Every multiplayer role: the example script's notice as it arrives ("[mp] scripts-seen: …").</summary>
    void MpWatchScripts()
    {
        var a = _session?.Actions;
        if (a == null) return;
        a.EventReceived += e =>
        {
            if (e is NoticeEvent n && n.Text.Contains("die Nachbarn bringen"))
                GD.Print($"[mp] scripts-seen: notice '{n.Text}' apples {_session.Village.Count(VillageRules.DefaultTeam, "item.apple")} authority={_authority != null}");
        };
    }
}
