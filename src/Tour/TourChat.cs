using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.31 tour step "chatcmds" (chat/admin feedback): completion popup and Tab cycling, /help pages with clickable
// "Weiter »", a rich line with hover highlight, copy feedback, link confirmation and a "run as server" link.
public partial class Main
{
    async Task TourChatCommands(string dir)
    {
        if (_session?.Actions == null || _state != State.Playing || _authority == null)
        {
            GD.Print("[auto] chatcmds: setup ok=False (no single-player game)");
            return;
        }
        try
        {
            // 1. Completion: the owner of a single-player world sees every command.
            _chat.NoClipboard = true; // do not overwrite the clipboard of the machine running the tour
            _chat.Open();
            await Wait(0.3);
            int known = _chat.Commands.Count;
            _chat.TypeForTest("/");
            bool all = _chat.Suggestions.Any(s => s.Label == "/kick") && _chat.Suggestions.Any(s => s.Label == "/help") && _chat.PopupVisible;
            _chat.TypeForTest("/b");
            _chat.TabForTest();
            string t1 = _chat.InputText;
            _chat.TabForTest();
            string t2 = _chat.InputText;
            _chat.TabForTest(back: true);
            string t3 = _chat.InputText;
            bool cycle = t1 == "/backup " && t2 == "/ban " && t3 == "/backup ";
            GD.Print($"[auto] chatcmds: completion {known} commands known, all listed {all}, Tab '/b' -> '{t1}' -> '{t2}', Shift+Tab -> '{t3}' ok={known >= 15 && all && cycle}");

            _chat.TypeForTest("/weather ");
            await Wait(0.3);
            var weather = _chat.Suggestions.Select(s => s.Label).ToList();
            bool usage = _chat.PopupVisible;
            await Shot(dir, "chatcmds_vervollstaendigen");
            _chat.TypeForTest("/weather ra");
            _chat.TabForTest();
            string tabbed = _chat.InputText;
            bool weatherOk = weather.Contains("rain") && weather.Contains("auto") && tabbed == "/weather rain ";
            _chat.TypeForTest("/kick ");
            int players = _chat.Suggestions.Count;
            _chat.TypeForTest("/give " + _authority.Chat.HostName + " bre");
            bool items = _chat.Suggestions.Any(s => s.Label == "bread");
            GD.Print($"[auto] chatcmds: weather values [{string.Join(",", weather)}] -> '{tabbed}', players {players}, items {items} ok={weatherOk && usage && players >= 1 && items}");

            // 2. /help page 1, then "Weiter »".
            _chat.TypeForTest("");
            int before = _chat.LineTexts.Count();
            _chat.Send("/help");
            await WaitFor(() => _chat.LineTexts.Skip(before).Any(l => l.Contains("Seite 1 von")), 5);
            await Wait(0.3);
            bool page1 = _chat.LineTexts.Skip(before).Any(l => l.Contains("Befehle – Seite 1/"));
            int lines1 = _chat.LineTexts.Skip(before).Count();
            _chat.HoverForTest("Seite 1 von", "Weiter »");
            await Wait(0.2);
            await Shot(dir, "chatcmds_hilfe");
            before = _chat.LineTexts.Count();
            bool clicked = _chat.ClickForTest("Seite 1 von", "Weiter »");
            await WaitFor(() => _chat.LineTexts.Skip(before).Any(l => l.Contains("Befehle – Seite 2/")), 5);
            bool page2 = _chat.LineTexts.Skip(before).Any(l => l.Contains("Befehle – Seite 2/"));
            _chat.Send("/help weather");
            await WaitFor(() => _chat.LastLineText.Contains("game.command.weather"), 5);
            bool details = _chat.LastLineText.Contains("/weather") && _chat.LastLineText.Contains("game.command.weather");
            GD.Print($"[auto] chatcmds: /help page 1 {page1} ({lines1} lines), click 'Weiter »' {clicked} -> page 2 {page2}, details {details} ok={page1 && lines1 == HelpPages.PerPage + 2 && clicked && page2 && details}");

            // 3. A rich line: hover highlight, copy with feedback, link with confirmation, run as server.
            var run = _authority.Chat.ServerRunPart(NetConst.HostNetId, "[Uhr auf 09:00]", "/time 09:00");
            var b = new ChatBuilder().Text("Tour: ", "#e8c860", bold: true).Copy("Spieler-Id kopieren", "tour-id-123", "Deine Spieler-Id\nfür server.json")
                .Text(" · ").Url("Hilfeseite", "https://example.org/hilfe", "Öffnet die Hilfeseite im Browser").Text(" · ");
            _authority.Chat.SendChat(NetConst.HostNetId, b.Add(run).Build());
            await WaitFor(() => _chat.LastLineText.StartsWith("Tour:"), 5);
            await Wait(1.0); // earlier click confirmations have faded
            bool hovered = _chat.HoverForTest("Tour:", "Spieler-Id kopieren");
            await Wait(0.2);
            await Shot(dir, "chatcmds_hover");
            bool copied = _chat.ClickForTest("Tour:", "Spieler-Id kopieren") && _chat.LastFeedback == "Kopiert";
            string clip = _chat.LastCopied;
            await Wait(0.15);
            await Shot(dir, "chatcmds_kopiert");
            _chat.ClickForTest("Tour:", "Hilfeseite");
            await Wait(0.2);
            bool asks = _chat.UrlConfirmOpen;
            await Shot(dir, "chatcmds_link");
            _chat.AnswerUrlForTest(false);
            bool closed = !_chat.UrlConfirmOpen && _chat.LastFeedback == "Link abgebrochen";
            _chat.ClickForTest("Tour:", "[Uhr auf 09:00]");
            await WaitFor(() => Math.Abs((_session.Clock?.HourOfDay ?? 0) - 9.0) < 0.05, 5);
            bool ran = run != null && Math.Abs((_session.Clock?.HourOfDay ?? 0) - 9.0) < 0.05;
            GD.Print($"[auto] chatcmds: rich line hover {hovered}, copy {copied} (clipboard '{clip}'), link asks {asks} and cancels {closed}, server link ran /time {ran} ok={hovered && copied && asks && closed && ran}");
            _chat.Close();
            _chat.NoClipboard = false;
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] chatcmds failed: {e}");
            GD.Print("[auto] chatcmds: exception ok=False");
            _chat.Close();
        }
    }
}
