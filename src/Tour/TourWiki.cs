using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.42 tour step "wiki" (list workers,village before it): the help window (src/UI/WikiWindow.cs, data/wiki.json).
public partial class Main
{
    /// <summary>
    /// Tour step "wiki": the "?" in the top left corner opens the help (a real click), F1 closes and opens it, the search
    /// finds "Förster" entries (umlaut-free typing too), the Förster/Holzfäller entry has its picture and links, a click on
    /// the link "Holzfällerhütte" opens that generated entry with its cost, "Zurück" returns, Esc closes; the small "?"
    /// over the town centre window opens the town centre's entry; an event without enemies (lone scout with enemies off)
    /// shows no "{placeholder}". Screenshots wiki_open, wiki_search, wiki_forestry, wiki_link, wiki_context.
    /// Prints "[auto] wiki: … ok=…".
    /// </summary>
    async Task TourWiki(string dir)
    {
        var w = WikiWindow.Find(_hud);
        int team = VillageRules.LocalTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
        if (w == null || _authority == null || tc == null)
        {
            GD.Print("[auto] wiki: setup ok=False (no help window, authority or town centre)");
            return;
        }
        var mode0 = _authority.EnemyMode;
        try
        {
            CloseBuildingWindows();
            _hud.Build.Close();
            _hud.Crafting.Close();
            w.Close();
            await Frames(3);

            // 1) The corner button and F1.
            var corner = w.HudButtonRect;
            bool inCorner = corner.Size.X > 0 && corner.Position.X < 60 && corner.Position.Y < 60;
            Click(corner.GetCenter());
            bool opened = await WaitFor(() => w.IsOpen, 3);
            await Wait(0.4);
            await Shot(dir, "wiki_open");
            PressKey(Key.F1);
            bool closedF1 = await WaitFor(() => !w.IsOpen, 3);
            PressKey(Key.F1);
            bool openedF1 = await WaitFor(() => w.IsOpen, 3);
            GD.Print($"[auto] wiki: '?' at {corner.Position.X:0},{corner.Position.Y:0} opens {opened}, F1 closes {closedF1} and opens {openedF1}, {WikiDatabase.All.Count} entries in {WikiDatabase.Categories.Count} categories ok={inCorner && opened && closedF1 && openedF1 && WikiDatabase.All.Count > 80 && WikiDatabase.Warnings.Count == 0}");

            // 2) Search (with and without umlauts).
            w.Search("förster");
            await Frames(3);
            var hits = w.ListedIds.ToList();
            w.Search("forster");
            await Frames(2);
            bool folded = w.ListedIds.SequenceEqual(hits);
            w.Search("förster");
            await Wait(0.3);
            await Shot(dir, "wiki_search");
            bool search = hits.Contains("wiki.forestry") && hits.Contains(FoodRules.Forester) && hits.Count < 20;
            w.Search("");
            GD.Print($"[auto] wiki: search 'förster' {hits.Count} hits [{string.Join(", ", hits.Take(5))}], 'forster' the same {folded} ok={search && folded}");

            // 3) The synergy entry with its picture, a link click, back.
            w.Open("wiki.forestry");
            await Wait(0.4);
            bool picture = w.ImageShown;
            var links = w.ShownLinks.ToList();
            int history = w.HistoryCount;
            await Shot(dir, "wiki_forestry");
            bool clicked = w.ClickLink(ForestryRules.WoodcutterHut);
            await Wait(0.3);
            string text = w.ShownText;
            bool generated = w.CurrentId == ForestryRules.WoodcutterHut && text.Contains("Kosten:") && !text.Contains("[url");
            await Shot(dir, "wiki_link");
            w.Back();
            await Frames(2);
            bool back = w.CurrentId == "wiki.forestry" && w.HistoryCount == history;
            PressKey(Key.Escape);
            bool esc = await WaitFor(() => !w.IsOpen, 3);
            GD.Print($"[auto] wiki: Förster und Holzfäller: picture {picture}, links [{string.Join(", ", links)}], click on Holzfällerhütte {clicked} (cost shown {generated}), back {back}, Esc {esc} ok={picture && links.Contains(ForestryRules.WoodcutterHut) && clicked && generated && back && esc}");

            // 4) The small "?" over a building window. The hero stands at the town centre: out of reach its window closes
            // by itself (VillageWindow, 0.40), e.g. after step "buildingui" left him at the sawmill.
            var tcf = tc.GetFootprint();
            _world.TeleportPlayer(tcf.CenterX, tcf.Z0 + tcf.D + 1.2);
            await Frames(2);
            OpenBuildingWindow(tc, BuildingDatabase.Get(tc.Def));
            bool ctx = await WaitFor(() => w.ContextId == VillageRules.TownCenter, 3);
            var ctxRect = w.ContextButtonRect;
            await Wait(0.3);
            if (ctxRect.Size.X > 0) Click(ctxRect.GetCenter());
            bool ctxOpen = await WaitFor(() => w.IsOpen && w.CurrentId == VillageRules.TownCenter, 3);
            await Wait(0.3);
            await Shot(dir, "wiki_context");
            w.Close();
            CloseBuildingWindows();
            GD.Print($"[auto] wiki: '?' over the town centre window {ctx} opens its entry {ctxOpen} ok={ctx && ctxOpen}");

            // 5) Event texts: a lone scout with enemies off brings nobody – the popup text has no placeholder.
            _authority.EnemyMode = EnemyMode.Off;
            var store = _session.WorldEvents;
            int before = store?.Data.Log.Count ?? 0;
            _session.Actions.Send(new DebugEventCommand("event.bandit_lone_scout"));
            bool fired = await WaitFor(() => store != null && store.Data.Log.Count > before, 5);
            var entry = store?.Data.Log.LastOrDefault();
            bool clean = entry != null && !EventRules.HasPlaceholder(entry.Text) && store.Data.Log.All(e => !EventRules.HasPlaceholder(e.Text) && !EventRules.HasPlaceholder(e.Result));
            GD.Print($"[auto] wiki: event text '{entry?.Text}' fired {fired}, no placeholder in the chronicle {clean} ok={fired && clean}");
            _session.Actions.Send(new DebugEventCommand(null, "reset"));
            await Wait(0.3);
        }
        finally
        {
            _authority.EnemyMode = mode0;
            w.Close();
            CloseBuildingWindows();
        }
        if (_args.Get("wiki-images") is { Length: > 0 } images) await WikiImages(images);
    }

    /// <summary>
    /// Only with --wiki-images=&lt;folder&gt; (makes the example pictures of data/wiki.json, then copied to assets/wiki/):
    /// a finished Holzfällerhütte at the forest and the build preview of a Förster next to it, both areas on the ground
    /// ("forestry.png", 480 px wide). Prints "[auto] wiki images: …".
    /// </summary>
    async Task WikiImages(string folder)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var menu = _hud.Build;
        int team = VillageRules.LocalTeam;
        System.IO.Directory.CreateDirectory(folder);
        var hutDef = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
        var def = BuildingDatabase.Get(FoodRules.Forester);
        var place = FindPlace(h => h > 3f && h < 14f, biome: "Wald", near: (p.WorldX, p.WorldZ)) ?? (p.WorldX, p.WorldZ);
        var hutCell = FoodCell(hutDef, place.X - 9, place.Z, 20);
        Building hut = null;
        try
        {
            if (hutCell is not { } hc)
            {
                GD.Print("[auto] wiki images: no place for the hut");
                return;
            }
            hut = _authority.Buildings.Add(new Building { Def = hutDef.Id, X = hc.X, Z = hc.Z, Team = team });
            var cell = FoodCell(def, hc.X + 22, hc.Z + 4, 20);
            if (hut == null || cell is not { } c)
            {
                GD.Print("[auto] wiki images: no place for the forester");
                return;
            }
            var hf = hut.GetFootprint();
            var f = Footprint.Of(def, c.X, c.Z, 0);
            _world.TeleportPlayer(f.CenterX - 7, f.CenterZ + 6); // near the forester: no "zu weit weg"
            double mx = (hf.CenterX + f.CenterX) * 0.5, mz = (hf.CenterZ + f.CenterZ) * 0.5;
            rig.RotateTo(0f);
            rig.SetFreeMode(true);
            rig.Focus = new Vector3((float)(mx - _world.OriginX), p.GroundAt(mx, mz), (float)(mz - _world.OriginZ));
            rig.ZoomTo(58f, 60f);
            rig.SnapToTarget();
            await Wait(1.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            menu.PointerOverride = CellScreen(def, c.X, c.Z, 0);
            await Wait(1.0);
            var img = GetViewport().GetTexture().GetImage();
            menu.PointerOverride = null;
            menu.Close();
            // The middle of the picture (no HUD), 480 px wide.
            int w = img.GetWidth(), h = img.GetHeight();
            var crop = img.GetRegion(new Rect2I((int)(w * 0.2), (int)(h * 0.08), (int)(w * 0.6), (int)(h * 0.58)));
            crop.Resize(480, (int)Math.Round(480.0 * crop.GetHeight() / crop.GetWidth()), Image.Interpolation.Lanczos);
            string file = System.IO.Path.Combine(folder, "forestry.png");
            crop.SavePng(file);
            GD.Print($"[auto] wiki images: {file} {crop.GetWidth()}x{crop.GetHeight()}");
        }
        finally
        {
            menu.PointerOverride = null;
            menu.Close();
            rig?.SetFreeMode(false);
            if (hut != null && _session.Buildings.Get(hut.Id) != null) _session.Buildings.Remove(hut.Id);
        }
    }
}
