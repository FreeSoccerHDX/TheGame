using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.47 (package A) "Vogelschau" (src/Game/WideCamera47.cs). The server needs nothing new for it: a camera point within
// CameraFocusRules.OwnBuildingRadius of a building of the sender's team is accepted (0.37), any other point far from the
// hero is pulled back, so a clan sees only its own land. Here: test ops of DebugInterestCommand (AllowDebugCommands) for
// the tour and MP step "widecam" (src/Tour/TourWideCamera47.cs).
public sealed partial class GameAuthority
{
    /// <summary>Notice prefix of the "widecam-…" test ops.</summary>
    public const string WideCameraNotice = "Vogelschau-Test ";
    /// <summary>Team of the foreign test land ("widecam-land" with Count 1; no real clan).</summary>
    public const int WideCameraForeignTeam = 4747;

    /// <summary>
    /// "widecam-land": a chest at (X, Z) of the sender's team (Count 0) or of the foreign test team (Count 1, with two of
    /// its workers beside it); answers "land &lt;building&gt; [&lt;unit&gt; …]". "widecam-sees": is unit Count in the sender's
    /// unit interest now (hero radius or camera point)? answers "sees &lt;unit&gt; True|False". "widecam-remove": removes
    /// building Count and the foreign test team's units within 40 m of it.
    /// </summary>
    bool HandleWideCameraDebug(int netId, Player p, DebugInterestCommand d)
    {
        if (d.Op == null || !d.Op.StartsWith("widecam-", StringComparison.Ordinal)) return false;
        switch (d.Op)
        {
            case "widecam-land":
            {
                int team = d.Count == 1 ? WideCameraForeignTeam : TeamOf(netId);
                var b = Buildings.Add(new Building { Def = "building.chest", X = (int)Math.Floor(d.X), Z = (int)Math.Floor(d.Z), Team = team, Owner = "test" });
                Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                var ids = new List<long>();
                if (d.Count == 1)
                    for (int i = 0; i < 2; i++) ids.Add(SpawnWorker(team, d.X + 6 + i * 2, d.Z + 4));
                Sink?.Send(netId, new NoticeEvent(WideCameraNotice + "land " + b.Id + (ids.Count > 0 ? " " + string.Join(" ", ids) : ""), false));
                return true;
            }
            case "widecam-sees":
            {
                bool sees = Units.Get(d.Count) is { } u && InUnitInterest(p, ValidCamera(netId), u.X, u.Z, out _);
                Sink?.Send(netId, new NoticeEvent(WideCameraNotice + "sees " + d.Count + " " + sees, false));
                return true;
            }
            case "widecam-remove":
            {
                if (Buildings.Get(d.Count) is { } b)
                {
                    var f = b.GetFootprint();
                    foreach (long id in Units.All.Where(u => u.Team == WideCameraForeignTeam && f.DistanceTo(u.X, u.Z) < 40).Select(u => u.Id).ToList())
                        RemoveUnit(id);
                    if (Buildings.Remove(b.Id)) Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
                }
                Sink?.Send(netId, new NoticeEvent(WideCameraNotice + "removed " + d.Count, false));
                return true;
            }
        }
        return false;
    }
}
