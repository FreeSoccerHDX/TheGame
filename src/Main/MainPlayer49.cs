using System;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 player builds: src/Tour (tour, multiplayer test scripts, benchmarks) is not compiled into the game players get
// (GW_PLAYER, Gnomeworks.csproj, tools/build_release.ps1). What the game itself needs of it lives here.
public partial class Main
{
    bool InGame => (_state is State.Playing or State.Paused) && _world?.Player != null;

    static string Inv(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>--join=HOST[:PORT] [--name=NAME]: joins through the multiplayer dialog, like a player.</summary>
    async Task AutoJoin(string target)
    {
        await Frames(3);
#if !GW_PLAYER
        if (_args.Has("mp-test")) await MpCalmStart(); // MpReady49.cs, with --mp-join-when
#endif
        string name = _args.Get("name") ?? GameSettings.Current.PlayerName;
        GD.Print($"[mp] auto-join {target} as '{name}' (player id {GameSettings.Current.PlayerId})");
        _menu.ShowMultiplayer(); // 0.13: the server list is a page of the menu
        _mp.Fill(name, target);
        _mp.Submit();
        if (_client == null) _lastJoinError = "the dialog refused the input";
#if !GW_PLAYER
        if (_args.Has("mp-test")) await MpTest(_args.Get("mp-test"));
#endif
    }

    /// <summary>--host=PORT [--bind=ADDR] [--world=NAME] [--seed=TEXT]: loads or creates a world and opens it.</summary>
    async Task AutoHost()
    {
        await Frames(3);
        if (!int.TryParse(_args.Get("host"), out int port)) port = GameSettings.Current.HostPort;
        string name = _args.Get("world") ?? "Mehrspieler-Test";
        var save = SaveSystem.FindWorld(name);
        if (save != null) LoadWorld(save);
        else CreateWorld(new NewWorldRequest(name, _args.Get("seed") ?? "4242", 10000, 10000, Needs: true)); // hunger/thirst on like a dedicated server (0.11)
        if (await WaitInWorld(() => false) is { } stuck) GD.Print($"[mp] {stuck}"); // MpReady49.cs
        bool ok = _state == State.Playing && OpenToNetwork(port, _args.Get("bind"));
        GD.Print($"[mp] host open on port {port}: {ok}");
        if (!ok)
        {
            GetTree().Quit(1);
            return;
        }
#if !GW_PLAYER
        _server.RemoteMoved += TrackHostSeen;
        if (_args.Has("mp-test")) await MpTest(_args.Get("mp-test"));
#endif
    }

    static void LoadUnits(SaveInfo save, WorldSession session)
    {
        session.Units.Load(SaveSystem.EntitiesFolder(save));
        if (session.Units.LastError != null) GD.PushWarning($"[save] {session.Units.LastError}");
        GD.Print($"[save] units: {session.Units.Count}");
    }

    /// <summary>0.54: only one window at a time stands beside the inventory; what it opened closes with it. <paramref name="keep"/> stays.</summary>
    void CloseItemWindows(Control keep = null)
    {
        if (keep != _hud.Storage) _hud.Storage.Close();
        if (StationWindow.Find(_hud) is { } station && station != keep) station.Close();
        if (_hud.GetNodeOrNull<MachineWindow>("Machine") is { } machine && machine != keep) machine.Close();
        VillageWindow.Find(_hud)?.Close();
    }

    /// <summary>Opens the machine window of a machine building with the inventory (Main.OpenBuildingWindow).</summary>
    void OpenMachine(long buildingId)
    {
        CloseItemWindows(_hud.GetNodeOrNull<MachineWindow>("Machine"));
        MachineWindow.OpenFor(_hud, _session, buildingId);
    }

    /// <summary>Opens a crafting station's own window (centred) with the inventory; the C window and other building windows close.</summary>
    void OpenStation(long buildingId)
    {
        CloseItemWindows(StationWindow.Find(_hud));
        _hud.Crafting.Close();
        StationWindow.OpenFor(_hud, _session, buildingId);
    }

    /// <summary>Authority side: "[military] …" lines (commands, training, refusals) for the MP test.</summary>
    void InitMilitary(GameAuthority authority)
    {
        authority.MilitaryChanged -= OnMilitaryChanged;
        authority.MilitaryChanged += OnMilitaryChanged;
    }

    static void OnMilitaryChanged(string text) => GD.Print($"[military] {text}");
}
