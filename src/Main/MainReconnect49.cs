using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 (package L) the connection ended: what happened (removed, closed by the host, restart, broken line), "Erneut
// verbinden", and tries by itself after a broken line or a restart with a countdown the player can stop. Also the text of
// the connecting screen, who has to update, and the banner while the server is silent.
// Tests: --reconnect lets scripted clients try by themselves.
public partial class Main
{
    /// <summary>Seconds before the tries (about two and a half minutes in all: a server restart with a big world fits in).</summary>
    static readonly int[] RetryDelays = { 3, 5, 8, 12, 15, 20, 30, 30, 30 };

    string _retryTitle;
    int _retryNo = -1;
    double _retryIn;
    string _stepShown;
    /// <summary>Tour: seconds of silence the banner shows (there is no real server that falls silent).</summary>
    double? _silenceTest;

    /// <summary>A broken connection is being tried again.</summary>
    bool Retrying => _retryNo >= 0;

    /// <summary>How the last connection ended ("lost: …", "kicked: …"); for the scripted steps (MpWhy).</summary>
    string _lostReason;

    void OnConnectionLost(string reason)
    {
        string kind = _client?.EndKind;
        _lostReason = $"{kind ?? "lost"}: {reason}";
        if (_lastJoin != null && _client?.Password is { } typed) _lastJoin = _lastJoin with { Password = typed };
        DropClient();
        EnterMenu();
        bool again = kind is null or ByeKinds.Restart or ByeKinds.Rejoin;
        string title = kind switch
        {
            ByeKinds.Kicked => "Du wurdest entfernt",
            ByeKinds.Closed => "Die Welt wurde geschlossen",
            ByeKinds.Restart => "Der Server startet neu",
            ByeKinds.Rejoin => "Einmal neu verbinden",
            ByeKinds.Replaced => "An anderer Stelle angemeldet",
            _ => "Verbindung verloren",
        };
        GD.Print($"[net] ended: {kind ?? "lost"} – {title}: {reason}");
        if (_lastJoin != null && again && (!_args.Has("mp-test") || _args.Has("reconnect")))
        {
            _retryTitle = title;
            _retryNo = 0;
            WaitForRetry(reason);
            return;
        }
        if (_lastJoin == null) _overlay.ShowError(title, reason);
        else _overlay.ShowErrorAction(title, reason, "Erneut verbinden", JoinAgain);
    }

    void WaitForRetry(string reason)
    {
        _retryIn = RetryDelays[_retryNo];
        _overlay.ShowRetry(_retryTitle, reason, () => _retryIn = 0);
        ShowRetryTime();
    }

    void ShowRetryTime() => _overlay.SetRetryInfo($"Neuer Versuch in {Math.Ceiling(Math.Max(0, _retryIn)):0} s · Versuch {_retryNo + 1} von {RetryDelays.Length}");

    void JoinAgain()
    {
        _overlay.Close();
        if (_lastJoin != null) Join(_lastJoin);
    }

    void StopRetry() => _retryNo = -1;

    /// <summary>A join failed: during the tries a silent server means "later again", a refusal ends them. True = handled.</summary>
    bool RetryAfterFail(string text)
    {
        if (!Retrying) return false;
        if (_client?.FailReason != null || _client?.FailFit is { } fit && fit != FitKind.Ok || _retryNo + 1 >= RetryDelays.Length)
        {
            StopRetry();
            return false;
        }
        _retryNo++;
        DropClient();
        _mp.SetBusy(false);
        WaitForRetry(text);
        return true;
    }

    /// <summary>The error of a failed join: with the button that helps, if there is one.</summary>
    void ShowJoinError(string text, FitKind fit, RejectReason? reason)
    {
        if (fit == FitKind.ClientOlder)
        {
            _overlay.ShowErrorAction("Dein Spiel ist älter", text, "Jetzt aktualisieren", () =>
            {
                _overlay.Close();
                _menu.Visible = false;
                _update.Open();
            });
            return;
        }
        string title = fit == FitKind.HostOlder ? "Der Host muss aktualisieren" : fit == FitKind.Different ? "Die Spieldaten passen nicht zusammen" : "Beitreten fehlgeschlagen";
        if (reason == null && fit == FitKind.Ok && _lastJoin != null) _overlay.ShowErrorAction(title, text, "Noch einmal versuchen", JoinAgain);
        else _overlay.ShowError(title, text);
    }

    /// <summary>Every frame.</summary>
    void TickConnection49(double delta)
    {
        if (Retrying && _client == null && _state == State.Menu)
        {
            int before = (int)Math.Ceiling(_retryIn);
            _retryIn -= delta;
            if (_retryIn <= 0) JoinAgain();
            else if ((int)Math.Ceiling(_retryIn) != before) ShowRetryTime();
        }
        if (IsJoining && !_client.AwaitingPassword)
        {
            if (_stepShown != _client.StepText) _overlay.SetDetail(_stepShown = _client.StepText);
        }
        else _stepShown = null;
        if (_silenceTest is { } test) ConnectionBanner.Ensure(_hud).Update(test, 12);
        else if (_net == NetMode.Client && _client is { State: NetClient.Phase.Playing } && _state is State.Playing or State.Paused)
            ConnectionBanner.Ensure(_hud).Update(_client.SilentSeconds, NetClient.SilenceLimit);
        else if (ConnectionBanner.Find(_hud) is { Visible: true } banner) banner.Visible = false;
    }

    /// <summary>In the world: the tries are over; a player the server knows under his name as somebody else hears it.</summary>
    void OnJoined49()
    {
        StopRetry();
        if (_client?.NameKnown != true) return;
        string name = GameSettings.Current.PlayerName;
        _overlay.ShowInfo("Dieser Server kennt dich unter diesem Namen anders",
            $"Hier war schon einmal jemand namens „{name}“, aber mit einer anderen Kennung. Du beginnst deshalb mit einem neuen Helden.\n\n"
            + $"Warst du das selbst, zum Beispiel an einem anderen Rechner? Dann bitte den Host, in den Chat zu schreiben:\n/identity {name}\nDanach hast du deinen früheren Helden wieder.");
        GD.Print("[net] name known under another identity");
    }
}
