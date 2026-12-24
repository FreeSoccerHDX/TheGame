using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks;

public partial class Main
{
    /// <summary>
    /// 0.49: start of a two-player step. A player is listed (dir.Players) while it still loads its world, which takes a
    /// minute on a busy machine: whatever the first one did then was missed by the other one. Here each process says
    /// "bereit" in the chat, again every 2 s, until it heard the other one's word and has answered it; both then stand in
    /// their step with their event handlers attached. False (with a log line) when the other one never came or left again.
    /// Pairs that start together already met before their step (MpPartner): then this takes one word to and fro.
    /// </summary>
    async Task<bool> MpMeet49(string step, IPlayerDirectory dir, double seconds = 150)
    {
        string word = $"bereit {step}";
        if (_mpAlone)
        {
            GD.Print($"[mp] {step}: no other player to meet");
            return false;
        }
        bool heard = false, listed = false;
        int said = 0;
        void OnChat(GameEvent e)
        {
            if (e is ChatEvent c && c.FromNetId != dir.LocalNetId && c.Text == word) heard = true;
        }
        _session.Actions.EventReceived += OnChat;
        try
        {
            double end = TestClock + seconds;
            while (InGame && !heard && TestClock < end)
            {
                if (dir.Players.Count >= 2) listed = true;
                else if (listed) break; // gone again
                _session.Actions.Send(new ChatCommand(word));
                said++;
                await WaitFor(() => !InGame || heard, 2);
            }
            if (!InGame) return false;
            if (heard) _session.Actions.Send(new ChatCommand(word)); // the other one may have attached after the last word
        }
        finally
        {
            if (_session != null) _session.Actions.EventReceived -= OnChat;
        }
        GD.Print($"[mp] {step}: met the other player {heard} after {said} calls, players {string.Join(", ", dir.Players.Select(p => p.Name))}");
        return heard;
    }
}