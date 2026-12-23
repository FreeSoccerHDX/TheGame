using System.Collections.Generic;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// The other players in the world: one <see cref="RemotePlayer"/> per remote player with name
/// tag, colour and interpolated movement. Driven by the network layer (Add/Remove/Apply);
/// the local player is never added here. Child of the WorldView.
/// </summary>
public partial class RemotePlayerSet : Node3D
{
    WorldView _view;
    readonly Dictionary<int, RemotePlayer> _players = new();
    readonly List<(RemotePlayer Player, Rect2 Rect)> _tags = new();
    readonly List<Rect2> _placed = new();

    public void Init(WorldView view)
    {
        _view = view;
        // Lays out the name tags after the figures and the camera have moved in this frame.
        ProcessPriority = 10;
    }

    /// <summary>Number of remote players (shown or still waiting for their first state).</summary>
    public int Count => _players.Count;

    /// <summary>Net ids of all remote players.</summary>
    public IEnumerable<int> NetIds => _players.Keys;

    /// <summary>0.37: positions of the remote players that have a state (the build preview keeps buildings off them, like the server).</summary>
    public IEnumerable<(double X, double Z)> Positions
    {
        get
        {
            foreach (var p in _players.Values)
                if (p.HasState) yield return (p.WorldX, p.WorldZ);
        }
    }

    /// <summary>0.49: place, height, swimming and speed of the players shown (ripples in the water).</summary>
    public IEnumerable<(double X, double Z, float Y, bool Swims, float Speed)> InWater()
    {
        foreach (var p in _players.Values)
            if (p.HasState && p.Visible) yield return p.WaterState;
    }

    /// <summary>A player joined (or is already there when we join). Shown once the first state arrives. Adding a known net id updates name and colour.</summary>
    public void Add(PlayerInfo info)
    {
        if (info == null) return;
        if (_players.TryGetValue(info.NetId, out var known))
        {
            known.SetInfo(info);
            return;
        }
        var player = new RemotePlayer { Name = $"Remote{info.NetId}" };
        player.Init(_view, info);
        _players[info.NetId] = player;
        AddChild(player);
    }

    /// <summary>0.49: the look a figure wears (HeroSkin code), null = no such figure.</summary>
    public string LookOf(int netId) => _players.TryGetValue(netId, out var p) ? p.Look : null;

    /// <summary>0.30: clans changed: every name tag shows the current clan.</summary>
    public void RefreshInfo()
    {
        foreach (var player in _players.Values) player.SetInfo(player.Info);
    }

    public void Remove(int netId)
    {
        if (!_players.Remove(netId, out var player)) return;
        RemoveChild(player);
        player.QueueFree();
    }

    /// <summary>Latest movement state of a remote player (states older than the last one are ignored; unknown net ids too).</summary>
    public void Apply(int netId, MoveState state)
    {
        if (_players.TryGetValue(netId, out var player) && player.Push(state)) StateApplied?.Invoke(netId, state);
    }

    /// <summary>0.38 (tests): every movement state a remote figure accepted, as received (not frame-sampled).</summary>
    public event System.Action<int, MoveState> StateApplied;

    public void Clear()
    {
        foreach (var player in _players.Values)
        {
            RemoveChild(player);
            player.QueueFree();
        }
        _players.Clear();
    }

    /// <summary>Re-applies render positions after a floating-origin shift.</summary>
    public void OnOriginChanged()
    {
        foreach (var player in _players.Values) player.OnOriginChanged();
    }

    /// <summary>
    /// Name tags of players standing close together would overlap (especially zoomed out): the
    /// lowest tag on screen keeps its place, each one above is lifted just clear of those below.
    /// </summary>
    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("remotes"); // 0.15 profiler
        float dt = (float)delta;
        var cam = _players.Count > 0 ? GetViewport()?.GetCamera3D() : null;
        if (cam == null) return;
        _tags.Clear();
        foreach (var player in _players.Values)
        {
            if (player.TagRect(cam, out var rect)) _tags.Add((player, rect));
            else player.SetTagLift(0f, dt);
        }
        if (_tags.Count == 0) return;
        _tags.Sort((a, b) =>
        {
            int c = b.Rect.End.Y.CompareTo(a.Rect.End.Y); // lowest on screen first
            return c != 0 ? c : a.Player.Info.NetId.CompareTo(b.Player.Info.NetId);
        });
        _placed.Clear();
        foreach (var (player, rect) in _tags)
        {
            float lift = 0f;
            for (int guard = 0; guard < 8; guard++)
            {
                bool moved = false;
                var lifted = new Rect2(rect.Position.X, rect.Position.Y - lift, rect.Size.X, rect.Size.Y);
                foreach (var other in _placed)
                {
                    if (!lifted.Intersects(other)) continue;
                    lift = rect.End.Y - other.Position.Y + 2f;
                    moved = true;
                    break;
                }
                if (!moved) break;
            }
            _placed.Add(new Rect2(rect.Position.X, rect.Position.Y - lift, rect.Size.X, rect.Size.Y));
            player.SetTagLift(lift, dt);
        }
    }

    /// <summary>The figure of a remote player, or null.</summary>
    public RemotePlayer Get(int netId) => _players.TryGetValue(netId, out var player) ? player : null;

    /// <summary>World position where a remote player is drawn; false if unknown or no state yet.</summary>
    public bool TryGetPosition(int netId, out double x, out double z)
    {
        x = z = 0;
        if (!_players.TryGetValue(netId, out var player) || !player.HasState) return false;
        x = player.WorldX;
        z = player.WorldZ;
        return true;
    }
}
