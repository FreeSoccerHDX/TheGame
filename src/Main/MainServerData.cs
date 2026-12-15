using System;
using System.IO;
using System.Text;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.42 the dedicated server keeps its files where it was started (ServerDataDir): "Server starten.cmd" and
// start-server.sh pass --data-dir=<script folder>/Server; the exported game started with --server directly uses the
// folder "Server" beside the program. Worlds, server.json, bans.json, settings, mods and logs all lie in there.
public partial class Main
{
    /// <summary>The dedicated server's data folder (null = the user folder, e.g. a run from the source folder).</summary>
    string _serverData;
    static ServerLog _serverLog;

    /// <summary>--server: saves, settings, mods folder and log of the data folder (switches for one part win).</summary>
    void InitServerData()
    {
        string exeDir = Path.GetDirectoryName(OS.GetExecutablePath());
        string dir = ServerDataDir.Resolve(_args.Get("data-dir"), OS.HasFeature("template"), exeDir);
        if (dir != null)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".write_test.tmp");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                GD.PushWarning($"[server] cannot write the data folder {dir} ({e.Message}); using the user folder {OS.GetUserDataDir()}");
                dir = null;
            }
        }
        _serverData = dir;
        if (dir != null)
        {
            try
            {
                if (_serverLog == null)
                {
                    _serverLog = new ServerLog(ServerDataDir.RotateLog(ServerDataDir.Logs(dir)));
                    OS.AddLogger(_serverLog);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning($"[server] no log file in {ServerDataDir.Logs(dir)}: {e.Message}");
            }
            if (!_args.Has("mods")) ModLoader.UserFolderOverride = ServerDataDir.Mods(dir);
        }
        SaveSystem.Init(_args.Get("saves") ?? (dir != null ? ServerDataDir.Worlds(dir) : null));
        GameSettings.Load(_args.Get("settings") ?? (dir != null ? ServerDataDir.Settings(dir) : null));
        GD.Print($"[server] data folder: {dir ?? $"(user folder) {OS.GetUserDataDir()}"}");
        if (dir == null) return;
        var old = ServerDataDir.OldData(OS.GetUserDataDir());
        if (old.Count > 0 && !string.Equals(Path.GetFullPath(OS.GetUserDataDir()).TrimEnd('\\', '/'), dir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            GD.Print($"[server] Hinweis: alte Serverdaten gefunden ({string.Join(", ", old)}; Welten in {Path.Combine(OS.GetUserDataDir(), "Saves")}). "
                + $"Sie werden nicht mehr benutzt – bei Bedarf nach {dir} kopieren (server.json, bans.json; Welten nach {ServerDataDir.Worlds(dir)}).");
    }

    /// <summary>Everything the server prints also goes into Server/logs/server.log (any thread).</summary>
    sealed partial class ServerLog : Logger
    {
        readonly StreamWriter _out;
        readonly object _gate = new();

        public ServerLog(string path)
        {
            _out = new StreamWriter(new FileStream(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
        }

        public override void _LogMessage(string message, bool error)
        {
            lock (_gate)
            {
                try { _out.Write(message); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }

        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            string kind = errorType == (int)ErrorType.Warning ? "WARNING" : "ERROR";
            _LogMessage($"{kind}: {(string.IsNullOrEmpty(rationale) ? code : rationale)}\n   at: {function} ({file}:{line})\n", true);
        }
    }
}
