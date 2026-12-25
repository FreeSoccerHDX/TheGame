using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 (package L) the host's side: the dialog "Für Mitspieler öffnen" (HostDialog49.cs) and its settings, the home clan
// (HomeClan49.cs), answers to calls from the local network, opening a world again when it is loaded.
// server.json keeps password, slots, access and new players; world_config.json keeps PvP and "openForPlayers"; the port
// and the internet address are options of this player.
// Tests: --new-players=members|guests, --access=…, --lan-port=N, --host-password=…
public partial class Main
{
    HostDialog _hostDialog;
    LanResponder _lan;

    /// <summary>A run of tests or pictures: nothing leaves this machine (no call into the network, no status question to saved addresses).</summary>
    bool Scripted49 => _args.Has("mp-test") || _args.Has("host") || _args.Has("tour-only") || _args.Has("shots") || _args.Has("saves");

    /// <summary>Test runs open worlds on this machine only.</summary>
    string Bind49 => _args.Get("bind") ?? (Scripted49 ? "127.0.0.1" : null);

    void SetupHost49(Control root)
    {
        JoinFit.LocalData = BaseDataHash();
        GD.Print($"[net] base data {JoinFit.LocalData}, generator {World.WorldGenerator.Version}");
        ServerProbe.LoopbackOnly = Scripted49;
        _hostDialog = new HostDialog { Name = "HostDialog", NoClipboard = Scripted49 };
        root.AddChild(_hostDialog);
        root.MoveChild(_hostDialog, _overlay.GetIndex());
        _hostDialog.LocalAddresses = () => LocalAddresses(_server?.BindAddress ?? _args.Get("bind"));
        _hostDialog.Guests = () => _server?.GuestCount ?? 0;
        _hostDialog.OpenRequested += c =>
        {
            KeepChoices(c, live: false);
            if (OpenToNetwork(c.Port, Bind49)) _hostDialog.Fill(CurrentChoices(), true);
        };
        _hostDialog.Changed += c => KeepChoices(c, live: true);
        _hostDialog.CloseWorldRequested += () =>
        {
            CloseToNetwork();
            _hostDialog.Close();
        };
        _hostDialog.Closed += () =>
        {
            if (_state == State.Paused) _pause.Open();
        };
        _pause.OpenToNetworkRequested += OpenHostDialog;
        _pause.HostSettingsRequested += OpenHostDialog;
        _mp.LanPort = int.TryParse(_args.Get("lan-port"), out int lan) ? lan : Scripted49 ? 0 : LanCall.Port;
        _mp.LanTarget = Scripted49 ? "127.0.0.1" : "255.255.255.255";
    }

    void OpenHostDialog()
    {
        _pause.Visible = false;
        _hostDialog.Open(CurrentChoices(), _server != null);
    }

    HostChoices CurrentChoices()
    {
        var cfg = _authority?.Chat.Admin?.Config ?? ServerConfig.Load(ServerConfigPath(), out _);
        return new HostChoices
        {
            Port = _server?.Port ?? GameSettings.Current.HostPort, Password = cfg.Password, Slots = _server?.MaxPlayers ?? cfg.MaxPlayers,
            NewMembers = _session?.Teams?.Home?.NewAreMembers ?? cfg.NewPlayers == "members", Access = cfg.Access,
            Pvp = _authority?.PvpEnabled == true, Reopen = _save?.Config.OpenForPlayers == true, PublicAddress = GameSettings.Current.HostPublicAddress ?? "",
        };
    }

    /// <summary>Writes what changed; with <paramref name="live"/> the open world follows at once.</summary>
    void KeepChoices(HostChoices c, bool live)
    {
        var s = GameSettings.Current;
        if (s.HostPort != c.Port || s.HostPublicAddress != c.PublicAddress)
        {
            if (!live) s.HostPort = c.Port;
            s.HostPublicAddress = c.PublicAddress;
            s.Save();
        }
        if (_authority != null && _authority.PvpEnabled != c.Pvp) SetWorldPvp(c.Pvp);
        if (_save != null && _save.Config.OpenForPlayers != c.Reopen)
        {
            _save.Config.OpenForPlayers = c.Reopen;
            WriteWorldConfig();
        }
        var admin = live ? _authority?.Chat.Admin : null;
        admin ??= ServerAdmin.Load(ServerConfigPath());
        var cfg = admin.Config;
        string players = c.NewMembers ? "members" : "guests";
        if (cfg.Password != c.Password || cfg.MaxPlayers != c.Slots || cfg.Access != c.Access || cfg.NewPlayers != players)
        {
            bool closes = live && cfg.Access == ServerAccess.Open && c.Access != ServerAccess.Open;
            admin.Change(x =>
            {
                (x.Password, x.MaxPlayers, x.Access, x.NewPlayers) = (c.Password, c.Slots, c.Access, players);
                // Who plays along right now stays welcome.
                if (closes) x.Allowed.AddRange(_server.Players.Where(p => p.NetId != NetConst.HostNetId).Select(p => p.PlayerId));
            });
            foreach (string e in admin.Errors) GD.PushWarning($"[admin] {e}");
            admin.Errors.Clear();
        }
        if (!live || _server == null) return;
        _server.SetMaxPlayers(c.Slots);
        _authority.SetNewPlayers(c.NewMembers);
        UpdatePauseInfo();
    }

    /// <summary>The world was opened (OpenToNetwork, dedicated server): slots, home clan, local network.</summary>
    void OnOpened49(int port, string bind, bool dedicated)
    {
        JoinFit.LocalData ??= BaseDataHash();
        var cfg = _authority.Chat.Admin.Config;
        if (_args.Get("access") is { } access) cfg.Access = ServerAccess.Clean(access);
        if (_args.Get("host-password") is { } password) cfg.Password = password;
        if (!dedicated) _server.SetMaxPlayers(cfg.MaxPlayers);
        if (double.TryParse(_args.Get("ask-seconds"), System.Globalization.CultureInfo.InvariantCulture, out double ask)) _server.AskSeconds = ask;
        // Scripted hosts keep the shared village of the older steps unless a step asks for guests.
        string players = _args.Get("new-players") ?? (cfg.NewPlayers.Length > 0 ? cfg.NewPlayers : dedicated ? "" : _args.Has("mp-test") ? "members" : "guests");
        if (players.Length > 0) _authority.OpenHome(dedicated ? 0 : NetConst.HostNetId, players == "members");
        else _authority.CloseHome();
        int lan = int.TryParse(_args.Get("lan-port"), out int l) ? l : !dedicated && Scripted49 || ConnectionGuard.IsLoopback(bind) ? 0 : LanCall.Port;
        if (lan <= 0) return;
        _lan = new LanResponder { Name = "Lan" };
        AddChild(_lan);
        _lan.Start(port, bind, lan);
    }

    void StopLan()
    {
        _lan?.QueueFree();
        _lan = null;
    }

    /// <summary>"Für Mitspieler schließen": the world goes on as a single-player world.</summary>
    void CloseToNetwork()
    {
        if (_net != NetMode.Host || _server == null || _state == State.Server) return;
        StopNetwork();
        _net = NetMode.Offline;
        _pause.SetMode(PauseMode.Single);
        if (_save != null && _save.Config.OpenForPlayers)
        {
            _save.Config.OpenForPlayers = false;
            WriteWorldConfig();
        }
        _hud.Toast("Die Welt ist für Mitspieler geschlossen");
        GD.Print("[game] world closed to other players");
    }

    /// <summary>After loading: "Beim Laden wieder öffnen".</summary>
    void ReopenLoaded49()
    {
        if (_net != NetMode.Offline || _save?.Config.OpenForPlayers != true || _args.Has("host")) return;
        OpenToNetwork(GameSettings.Current.HostPort, Bind49);
    }

    /// <summary>world_config.json of the running world (read at the next load).</summary>
    void WriteWorldConfig()
    {
        string path = Path.Combine(_save.FolderPath, "world_config.json");
        try
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_save.Config, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), new UTF8Encoding(false));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[game] world settings not written: {e.Message}");
        }
    }

    /// <summary>Checksum of the rules both sides compute with (without mods: those are compared on their own).</summary>
    static string BaseDataHash()
    {
        var files = new List<KeyValuePair<string, string>>();
        foreach (string f in DirAccess.GetFilesAt(GameData.DataFolder))
            if (f.EndsWith(".json", StringComparison.Ordinal) && !JoinFit.TextOnly.Contains(f)) files.Add(new(f, Godot.FileAccess.GetFileAsString(GameData.DataFolder + f)));
        return files.Count == 0 ? null : JoinFit.DataHash(files);
    }
}
