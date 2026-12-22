using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.40 boats and ships in the game flow (agent W; rules: GameAuthority.Boats.cs, GameAuthority.Ships.cs).
public partial class Main
{
    /// <summary>Boats keep this far from the edge of the world (m).</summary>
    const double BoatEdge = 32;

    /// <summary>Authority side (InitVillage): the store of the save and the area boats may sail in.</summary>
    void InitBoats(GameAuthority authority, WorldSession session, WorldGenerator gen)
    {
        session.Boats ??= new BoatStore();
        authority.Boats = session.Boats;
        authority.WaterBounds = (gen.MinX + BoatEdge, gen.MinZ + BoatEdge, gen.MaxX - BoatEdge, gen.MaxZ - BoatEdge);
        if (session.Boats.Count > 0) GD.Print($"[boats] {session.Boats.Count} boats loaded");
    }

    IGameActions _boatActions;

    /// <summary>Client side: the own hero going ashore (BoatHeroEvent); everything else reads the boat store.</summary>
    void BindBoats()
    {
        if (_boatActions != null) _boatActions.EventReceived -= OnBoatEvent;
        _boatActions = _session?.Actions;
        if (_boatActions != null) _boatActions.EventReceived += OnBoatEvent;
    }

    void OnBoatEvent(GameEvent e)
    {
        if (e is not BoatHeroEvent h || _world?.Player == null || h.NetId != _boatActions?.LocalNetId) return;
        _world.Player.SeatChanged(h.Boat);
        if (h.Boat != 0)
        {
            AudioManager.Play(Sfx.InventoryOpen);
            if (_session.Boats.Get(h.Boat) is { } b) _hud.Feed.Message(ShipTexts.BoardedHero(b.Spec));
            return;
        }
        _world.TeleportPlayer(h.X, h.Z);
        AudioManager.Play(Sfx.InventoryClose);
    }
}
