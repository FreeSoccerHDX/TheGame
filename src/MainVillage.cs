using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Village economy in the game flow (0.11): sets up the authority's village part when a world opens
// (stockpile from the save, start stock and town centre for new worlds and old saves, the world's
// hunger/thirst setting, construction sites), binds the resource bar, opens the village window of a
// town centre or storehouse and lets the hero work on a construction site (one HeroBuildCommand per
// VillageRules.HeroCycle while the figure stands next to it).
public partial class Main
{
    long _heroSite;
    double _heroTimer;
    double _heroX, _heroZ;

    /// <summary>Hero work cycles sent so far (tests).</summary>
    public int HeroBuildCycles { get; private set; }

    /// <summary>
    /// Authority side (single player, host, dedicated server): village store, needs setting, which
    /// buildings become construction sites (all; with --shots, --mp-test or --village-sites-only only the
    /// "Dorf" buildings, a test helper so the older checks find working buildings), start stock for a
    /// village without a save file and a town centre near the spawn when the team has none.
    /// </summary>
    void InitVillage(GameAuthority authority, WorldSession session, SaveInfo save, WorldGenerator gen)
    {
        session.Village ??= new VillageStore();
        authority.Village = session.Village;
        session.NeedsEnabled = authority.NeedsEnabled = save.Config.NeedsEnabled;
        bool testSites = _args.Has("shots") || _args.Has("mp-test") || _args.Has("village-sites-only");
        authority.ConstructionSites = testSites ? def => def.Category == VillageRules.Category : _ => true;
        int team = VillageRules.DefaultTeam;
        if (!session.Village.FromFile) authority.SeedStartStock(team);
        InitTech(authority, session, testSites); // 0.12 (MainTech.cs)
        // 0.12 job board: idle workers take jobs by these priorities (the test modes start with all off).
        authority.EnsureJobPriorities(team, testSites ? JobRules.OffPriorities : JobRules.DefaultPriorities);
        var (sx, sz) = gen.FindSpawn();
        var tc = authority.EnsureTownCenter(team, sx, sz);
        if (tc != null) GD.Print($"[village] town centre #{tc.Id} placed at ({tc.X}, {tc.Z}) near the spawn ({sx:0}, {sz:0})");
        GD.Print($"[village] stockpile {VillageText(session.Village, team)}; hunger/thirst {(session.NeedsEnabled ? "on" : "off")}; "
            + $"construction sites {(testSites ? "village buildings only (test)" : "all buildings")}");
    }

    /// <summary>"team=1 item.wood=12 village.food=100 workers=0 cap=5" (logs, tools/mp_test.ps1).</summary>
    static string VillageText(VillageStore store, int team = VillageRules.DefaultTeam)
    {
        if (store == null) return $"team={team} none";
        var items = store.Of(team).Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, System.StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}");
        var (w, cap) = store.Population(team);
        return $"team={team} {string.Join(" ", items)} workers={w} cap={cap}".Replace("  ", " ");
    }

    /// <summary>A game started (BindGameWindows): resource bar and village window follow the session.</summary>
    void BindVillage()
    {
        _hud.Resources.Bind(_session?.Village);
        var buildings = _session?.Buildings;
        _hud.Resources.CapacityOf = buildings == null ? null : key => StorageRules.Capacity(buildings.All, VillageRules.DefaultTeam, key); // 0.12
        VillageWindow.Find(_hud)?.Close();
        BindTech(); // 0.12 (MainTech.cs)
        StopHeroBuild();
    }

    /// <summary>Main.OnBuildingUsed: a construction site is built by the hero, a town centre or storehouse opens its window.</summary>
    bool VillageBuildingUsed(Building building, BuildingDef def)
    {
        if (building.Construction != null)
        {
            StartHeroBuild(building);
            return true;
        }
        if (!VillageRules.IsDropOff(def) && !VillageRules.Trains(def)) return false;
        OpenVillage(building.Id);
        return true;
    }

    void OpenVillage(long buildingId)
    {
        if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
        _hud.Storage.Close();
        _hud.Crafting.Close();
        _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
        StationWindow.Find(_hud)?.Close();
        VillageWindow.OpenFor(_hud, _session, buildingId);
    }

    void StartHeroBuild(Building site)
    {
        _heroSite = site.Id;
        _heroTimer = 0;
        _heroX = _world?.Player?.WorldX ?? 0;
        _heroZ = _world?.Player?.WorldZ ?? 0;
    }

    void StopHeroBuild()
    {
        if (_heroSite == 0) return;
        _heroSite = 0;
        _hud.Interaction.HideWork();
    }

    /// <summary>Every frame while playing: the hero works on the chosen site until it is finished or the figure leaves.</summary>
    void TickVillage(double delta)
    {
        if (_heroSite == 0) return;
        var p = _world?.Player;
        var b = _session?.Buildings.Get(_heroSite);
        if (p == null || b == null || b.Construction == null || _state != State.Playing || _session.Actions == null)
        {
            if (b != null && b.Construction == null) AudioManager.Play(Sfx.CraftDone);
            StopHeroBuild();
            return;
        }
        // Walking away (a new target, WASD) or gathering ends the work.
        double moved = System.Math.Sqrt((p.WorldX - _heroX) * (p.WorldX - _heroX) + (p.WorldZ - _heroZ) * (p.WorldZ - _heroZ));
        if (p.HasTarget || p.IsGathering || moved > 0.8 || b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) > GameAuthority.HeroBuildReach)
        {
            StopHeroBuild();
            return;
        }
        _heroTimer -= delta;
        if (_heroTimer <= 0)
        {
            _heroTimer = VillageRules.HeroCycle;
            _session.Actions.Send(new HeroBuildCommand(b.Id));
            HeroBuildCycles++;
            AudioManager.Play(Sfx.ChopWood);
        }
        var def = BuildingDatabase.Get(b.Def);
        _hud.Interaction.ShowWork($"Bauen: {def?.Name ?? b.Def}", VillageRules.Progress(b, def));
    }
}
