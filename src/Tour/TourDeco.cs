using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.34 decoration: the build menu tab "Deko" with ten cheap objects (DecoModels.cs), placed and built in a row.
public partial class Main
{
    /// <summary>
    /// Tour step "deco": the "Deko" tab shows the ten deco objects with their icons ("deco_menu"), each one is placed
    /// from the menu on open ground and finished, every model is a real low-poly model (not the plain box), the row is
    /// photographed ("deco_row", "deco_close"). Prints "[auto] deco: … ok=…".
    /// </summary>
    async Task TourDeco(string dir)
    {
        var p = _world?.Player;
        var menu = _hud?.Build;
        if (p == null || menu == null || _authority == null)
        {
            GD.Print("[auto] deco: setup ok=False (no player, menu or authority)");
            return;
        }
        var rig = _world.Rig;
        var defs = DecoModels.Ids.Select(BuildingDatabase.Get).ToList();
        bool known = defs.All(d => d != null && BuildMenu.CategoryOf(d) == "Deko");
        var parts = defs.Select(d => d == null ? -1 : BuildingModels.Create(d) is { } m ? Parts(m) : 0).ToList();
        bool models = parts.All(n => n >= 4);
        bool cheap = defs.All(d => d != null && d.Cost.Sum(c => c.Amount) <= 8);
        var bench = BuildingDatabase.Get("building.stone_bench");
        bool benchModel = bench == null || (BuildingModels.Create(bench) is { } bm && Parts(bm) >= 4);
        GD.Print($"[auto] deco: {defs.Count(d => d != null)} deco objects in 'Deko', low-poly models {models} (parts {string.Join("/", parts)}), cheap {cheap}, stone bench {(bench == null ? "not loaded" : benchModel ? "model" : "box")} ok={known && models && cheap && benchModel}");

        // The tab with its cards.
        foreach (var d in defs.Where(d => d != null))
            foreach (var c in d.Cost) _session.Inventory.Add(c.Item, c.Amount);
        var row = OpenGround(defs[4], p.WorldX + 10, p.WorldZ + 8, half: 9, maxR: 150, noUnits: true);
        if (row is not { } r0)
        {
            GD.Print("[auto] deco: no open ground ok=False");
            return;
        }
        int x0 = (int)Math.Floor(r0.X) - 9, z0 = (int)Math.Floor(r0.Z);
        _world.TeleportPlayer(x0 + 9.5, z0 + 5.5);
        rig.RotateTo(0f);
        rig.ZoomTo(22f, 45f);
        rig.SnapToTarget();
        await Wait(0.6);
        menu.Open();
        menu.ShowCategory("Deko");
        await Frames(3);
        var cards = menu.VisibleCards.ToList();
        bool tab = menu.Category == "Deko" && DecoModels.Ids.All(cards.Contains);
        await Shot(dir, "deco_menu");
        GD.Print($"[auto] deco: menu tab '{menu.Category}' cards {cards.Count} ({string.Join(", ", cards.Select(c => BuildingDatabase.Get(c)?.Name))}) ok={tab}");

        // Place them in a row (2 m apart) through the menu, finish the sites.
        int placed = 0;
        int x = x0;
        foreach (var d in defs.Where(d => d != null))
        {
            menu.Select(d.Id);
            await Frames(2);
            int cx = x, cz = z0;
            _world.TeleportPlayer(cx + 0.5, cz + 3.5);
            await Frames(2);
            string problem = menu.PlaceAt(cx, cz);
            await Frames(3);
            var b = _session.Buildings.All.FirstOrDefault(o => o.Def == d.Id && o.X == cx && o.Z == cz);
            if (b?.Construction != null) _authority.AddBuildWork(b.Id, 1000);
            if (b != null) placed++;
            else GD.Print($"[auto] deco: {d.Name} not placed at {cx},{cz}: {problem}");
            x += d.SizeX + 1;
        }
        menu.Close();
        await Wait(1.0);
        int built = defs.Count(d => d != null && _session.Buildings.All.Any(o => o.Def == d.Id && o.Construction == null && o.Z == z0));
        _world.TeleportPlayer(x0 + (x - x0) / 2.0, z0 + 6.5);
        rig.RotateTo(0f);
        rig.ZoomTo(17f, 38f);
        rig.SnapToTarget();
        await Wait(1.2);
        await Shot(dir, "deco_row");
        _world.TeleportPlayer(x0 + 4, z0 + 4);
        rig.RotateTo(0.5f);
        rig.ZoomTo(8f, 30f);
        rig.SnapToTarget();
        await Wait(1.0);
        await Shot(dir, "deco_close");
        GD.Print($"[auto] deco: placed {placed}, finished {built} of {defs.Count} ok={placed == defs.Count && built == defs.Count}");
    }

    /// <summary>Mesh parts of a probe model (built only to count them; freed).</summary>
    static int Parts(Node3D model)
    {
        int n = model.FindChildren("*", "MeshInstance3D", true, false).Count;
        model.Free();
        return n;
    }
}
