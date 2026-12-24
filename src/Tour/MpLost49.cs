using System;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.49: a multiplayer step whose connection breaks. The game drops its session at once, so whatever the step touches next is
// null; the "Object reference not set" of that hid what had happened. The steps end with the reason instead.
public partial class Main
{
    /// <summary>Stops listening to the server's events; also when the session is already gone (a finally after a lost connection).</summary>
    void Unwatch(Action<GameEvent> handler)
    {
        if (_session?.Actions is { } actions) actions.EventReceived -= handler;
    }

    /// <summary>Why a step ended by <paramref name="e"/>: the lost connection with its reason, else the message of the exception.</summary>
    string MpWhy(Exception e) => !InGame && _lostReason != null ? $"connection lost ({_lostReason})" : e.Message;

    /// <summary>A step ended by an exception: an error with its stack, but only the reason after a lost connection.</summary>
    void MpFail(string step, Exception e)
    {
        if (!InGame && _lostReason != null) GD.Print($"[mp] {step}: {MpWhy(e)} ok=False");
        else GD.PushError($"[mp] {step} failed: {e}");
    }
}
