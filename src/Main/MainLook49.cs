using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.49: "Held gestalten" in the pause menu: the hero wears the new look at once, and the other players see it (LookMsg).
public partial class Main
{
    /// <summary>The own hero wears the stored look; a host or guest tells the others.</summary>
    void WearLook49()
    {
        if (_world?.Player?.HeroModel is not { } hero) return;
        var look = HeroSkin.Parse(GameSettings.Current.Skin);
        if (hero.Skin.Equals(look)) return;
        hero.SetSkin(look);
        _server?.SetHostLook(GameSettings.Current.Skin);
        _client?.SendLook(GameSettings.Current.Skin);
    }

    /// <summary>Multiplayer test "look49" (role a): changes the look once Ben is there; tools/mp_test.ps1 reads the logs of the server and of Ben.</summary>
    async Task MpLook49()
    {
        bool ben = await WaitFor(() => !InGame || _client?.Players.Any(p => p.Name == "Ben") == true, 40);
        GameSettings.Current.Skin = HeroSkin.Costumes[2].Skin.Code;
        WearLook49();
        GD.Print($"[mp] look49: Ben is there {ben}, now wearing {GameSettings.Current.Skin} ok={ben && _world?.Player?.HeroModel?.Skin.Equals(HeroSkin.Costumes[2].Skin) == true}");
    }

    /// <summary>Host: a guest changed his look.</summary>
    void OnGuestLook(PlayerInfo info) => _world?.Remotes?.Add(info);
}
