using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Gnomeworks.Game;

/// <summary>Replaces files all or none (update window, Updater.Window.cs): the new ones lie beside the old ones as "x.gw-new".</summary>
public static class FileSwap
{
    public const string NewSuffix = ".gw-new", OldSuffix = ".gw-old";

    /// <summary>"x.gw-new" becomes "x" for all files; if one does not work, everything goes back. Returns what went wrong, or null.</summary>
    public static string Run(IReadOnlyList<string> targets)
    {
        var done = new List<(string File, bool Had)>();
        try
        {
            foreach (string file in targets)
            {
                bool had = File.Exists(file);
                if (had) Retry(() => File.Move(file, file + OldSuffix, true));
                done.Add((file, had));
                Retry(() => File.Move(file + NewSuffix, file));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            bool whole = true;
            foreach (var (file, had) in Enumerable.Reverse(done))
            {
                try
                {
                    if (had) Retry(() => File.Move(file + OldSuffix, file, true));
                    else File.Delete(file);
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException)
                {
                    whole = false;
                }
            }
            foreach (string file in targets) TryDelete(file + NewSuffix);
            return whole
                ? "Eine Spieldatei ist noch in Benutzung, deine bisherige Version ist wiederhergestellt. Läuft das Spiel oder ein Server noch? " + e.Message
                : "Die Installation ist fehlgeschlagen, und einige Dateien ließen sich nicht zurücksetzen. Bitte installiere das Spiel neu. " + e.Message;
        }
        foreach (var (file, had) in done)
            if (had) TryDelete(file + OldSuffix); // a program that still runs: Updater.RemoveOldBinaries at the next start
        return null;
    }

    /// <summary>Virus scanners hold fresh files for a moment.</summary>
    static void Retry(Action action)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (i < 12 && (e is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(150);
            }
        }
    }

    public static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // in use
        }
    }
}
