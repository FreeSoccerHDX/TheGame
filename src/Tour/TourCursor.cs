using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.13: automated checks of the game cursors (GameCursor.cs), single-player tour step "cursor".
public partial class Main
{
    /// <summary>
    /// Tour step "cursor": the cursor image chosen over a tree (axe), a rock (pickaxe), a construction site
    /// (hammer), a usable building and an own worker (hand), ground with selected workers (flag), a button
    /// (pointing hand), a disabled button and a text field, and in build mode over a blocked spot (blocked
    /// arrow) and a free one (arrow). The OS cursor is not in screenshots: the generator's preview sheet
    /// (docs/cursors_preview.png) shows the images. Prints "[auto] cursor: …".
    /// </summary>
    async Task TourCursor(string dir)
    {
        var p = _world?.Player;
        var cur = _cursor;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        if (p == null || cur == null || _authority == null || lagerDef == null || houseDef == null)
        {
            GD.Print("[auto] cursor: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        long siteId = 0;
        try
        {
            bool sizesOk = GameCursor.SizeFor(0.75f) == 32 && GameCursor.SizeFor(1.25f) == 40 && GameCursor.SizeFor(1.5f) == 48 && GameCursor.SizeFor(2f) == 64;
            GD.Print(Inv($"[auto] cursor: enabled {cur.Enabled}, size {cur.Size} px at UI factor {UiScale.Factor:0.00} (75/125/150/200 %: {GameCursor.SizeFor(0.75f)}/{GameCursor.SizeFor(1.25f)}/{GameCursor.SizeFor(1.5f)}/{GameCursor.SizeFor(2f)} px), arrow '{cur.ArrowImage}' ok={cur.Enabled && cur.Size >= 32 && cur.Size <= 256 && sizesOk}"));

            // Aims at a screen point like the mouse would (control hover ignored) and reads the cursor.
            async Task<string> At(Vector2 screen)
            {
                p.AimOverride = screen;
                await Wait(0.2);
                await Frames(2);
                return cur.Active;
            }

            // 1) Tree and rock: axe and pickaxe.
            // A tree without own workers or item piles next to it: a worker in front of it takes the click (and
            // shows the hand), as does a pile.
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id)
                && !_session.Units.All.Any(u => Dist(u.X, u.Z, n.X, n.Z) < 8)
                && !_session.Piles.All.Any(pl => Dist(pl.X, pl.Z, n.X, n.Z) < 4), 200);
            if (tree != null)
            {
                _world.TeleportPlayer(tree.X - 5, tree.Z);
                rig.RotateTo(0f);
                rig.ZoomTo(15f, 52f);
                rig.SnapToTarget();
                await Wait(0.8);
                var crown = new Vector3((float)(tree.X - _world.OriginX), tree.Ground + 2.5f * tree.Scale, (float)(tree.Z - _world.OriginZ));
                string c = await At(rig.Camera.UnprojectPosition(crown));
                GD.Print($"[auto] cursor: over tree {tree.Id} (hover {p.HoverNode?.Id.ToString() ?? "-"}): '{c}' ok={c == "axe" && cur.ArrowImage == "axe"}");
            }
            else GD.Print("[auto] cursor: no tree found ok=False");
            p.AimOverride = null;

            var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && n.Scale > 0.9f && !_session.Changes.IsDepleted(n.Id), 200);
            if (rock != null)
            {
                _world.TeleportPlayer(rock.X - (PlayerCharacter.Radius + rock.ReachRadius + 3.0), rock.Z);
                rig.ZoomTo(12f, 50f);
                rig.SnapToTarget();
                await Wait(0.8);
                var top = new Vector3((float)(rock.X - _world.OriginX), rock.Ground + rock.Scale * 0.3f, (float)(rock.Z - _world.OriginZ));
                string c = await At(rig.Camera.UnprojectPosition(top));
                GD.Print($"[auto] cursor: over rock {rock.Id} (hover {p.HoverNode?.Id.ToString() ?? "-"}): '{c}' ok={c == "pickaxe"}");
            }
            else GD.Print("[auto] cursor: no rock found ok=False");
            p.AimOverride = null;

            // 2) Back to the village: a construction site (hammer), then the same building finished (hand).
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
            if (tc != null)
            {
                // Earlier steps leave buildings and idle workers around the town centre: an open patch without workers.
                var f = tc.GetFootprint();
                var open = OpenGround(lagerDef, f.CenterX + 8, f.Z0 + f.D + 8, noUnits: true);
                _world.TeleportPlayer(open?.X ?? f.CenterX + 8, open?.Z ?? f.Z0 + f.D + 8);
            }
            // Earlier steps may leave the camera turned: look north again, so the spots in front of the hero are on screen.
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.8);
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 40);
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) - 6);
            if (spot is { } sp) menu.PlaceAt(sp.X, sp.Z);
            Building Site() => spot is { } s ? _session.Buildings.All.FirstOrDefault(b => b.Def == lagerDef.Id && b.X == s.X && b.Z == s.Z) : null;
            await WaitFor(() => Site() != null, 3);
            menu.Close();
            await Frames(2);
            var site = Site();
            if (site != null && spot is { } at)
            {
                siteId = site.Id;
                var screen = CellScreen(lagerDef, at.X, at.Z, site.Rotation, 0.6f);
                string c = await At(screen);
                GD.Print($"[auto] cursor: over construction site #{site.Id} (hover {p.HoverBuilding?.Id.ToString() ?? "-"}, site {site.Construction != null}): '{c}' ok={c == "hammer"}");
                _authority.AddBuildWork(site.Id, 10000);
                await WaitFor(() => _session.Buildings.Get(site.Id)?.Construction == null, 3);
                p.AimOverride = null;
                await Wait(0.2);
                c = await At(screen);
                var done = _session.Buildings.Get(site.Id);
                GD.Print($"[auto] cursor: over finished building #{site.Id} (usable {PlayerCharacter.CanUse(done)}): '{c}' ok={c == (p.CommandAt(done) == Game.ClickCommand.Deliver ? "grab" : "hand") && PlayerCharacter.CanUse(done)}");

                // 3) Build mode: a house on top of the storehouse is blocked, beside it free.
                p.AimOverride = null;
                menu.Open();
                menu.Select(houseDef.Id);
                menu.PointerOverride = screen;
                await Wait(0.2);
                await Frames(2);
                string blocked = cur.Active;
                GD.Print($"[auto] cursor: build mode over the storehouse (problem '{menu.Problem}'): '{blocked}' ok={blocked == "build_blocked" && menu.Problem != null}");
                var free = FreeCell(houseDef, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ) - 4, menu.BuildRotation);
                if (free is { } fr)
                {
                    menu.PointerOverride = CellScreen(houseDef, fr.X, fr.Z, menu.BuildRotation);
                    await Wait(0.2);
                    await Frames(2);
                    GD.Print($"[auto] cursor: build mode on a free spot {fr} (cell {menu.Cell}, problem '{menu.Problem}'): '{cur.Active}' ok={cur.Active == "arrow" && menu.Problem == null}");
                }
                await Shot(dir, "cursor_build_free");
                menu.PointerOverride = null;
                menu.Close();
            }
            else GD.Print("[auto] cursor: storehouse site not placed ok=False");
            p.AimOverride = null;

            // 4) An own worker (hand), then ground with the worker selected (flag).
            var units = _world.Units;
            // A worker in view (one behind or below the camera cannot be pointed at), else a new one in front of the hero.
            bool InView(Unit u)
            {
                float g = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, u.X, u.Z), -0.5f);
                var c = new Vector3((float)(u.X - _world.OriginX), g + 0.55f, (float)(u.Z - _world.OriginZ));
                return !rig.Camera.IsPositionBehind(c) && rig.Camera.IsPositionInFrustum(c);
            }
            var worker = _session.Units.All.Where(u => u.Team == units.LocalTeam && u.Activity != UnitActivity.Inside && InView(u))
                .OrderBy(u => Dist(u.X, u.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
            if (worker == null || Dist(worker.X, worker.Z, p.WorldX, p.WorldZ) > 25)
            {
                long id = _authority.SpawnWorker(team, p.WorldX + 3, p.WorldZ - 2);
                await Wait(0.5);
                worker = _session.Units.Get(id);
            }
            if (worker != null)
            {
                string c = "-";
                for (int i = 0; i < 20 && c != "grab"; i++)
                {
                    var w = _session.Units.Get(worker.Id) ?? worker;
                    float g = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, w.X, w.Z), -0.5f);
                    p.AimOverride = rig.Camera.UnprojectPosition(new Vector3((float)(w.X - _world.OriginX), g + 0.55f, (float)(w.Z - _world.OriginZ)));
                    await Wait(0.1);
                    c = cur.Active;
                }
                GD.Print($"[auto] cursor: over own worker #{worker.Id}: '{c}' ok={c == "grab"}");
                units.Select(new[] { worker.Id });
                // Probe a few spots around the hero for bare ground (no building, tree, rock or pile hovered).
                Vector3 ground = default;
                string g2 = "-";
                foreach (var (dx, dz) in new[] { (-4.0, 3.0), (4.0, 3.0), (-6.0, -2.0), (6.0, -2.0), (0.0, 5.0), (-3.0, -6.0) })
                {
                    double gx = p.WorldX + dx, gz = p.WorldZ + dz;
                    ground = new Vector3((float)(gx - _world.OriginX), Mathf.Max(_world.Generator.Height(gx, gz), 0f), (float)(gz - _world.OriginZ));
                    g2 = await At(rig.Camera.UnprojectPosition(ground));
                    if (p.HoverNode == null && p.HoverBuilding == null && p.HoverPile == null) break;
                }
                GD.Print($"[auto] cursor: ground with a worker selected: '{g2}' ok={g2 == "movehere"}");
                units.Select(Array.Empty<long>());
                string g3 = await At(rig.Camera.UnprojectPosition(ground));
                GD.Print($"[auto] cursor: same ground without selection: '{g3}' ok={g3 != "movehere"}");
            }
            else GD.Print("[auto] cursor: no worker ok=False");
            p.AimOverride = null;

            // 5) Controls: an enabled button shows the pointing hand, a disabled one the arrow, text fields the I-beam.
            var button = _hud.FindChildren("*", "Button", true, false).OfType<Button>()
                .FirstOrDefault(b => !b.Disabled && b.MouseDefaultCursorShape == Control.CursorShape.Arrow);
            string onButton = button != null ? GameCursor.ForControl(button) : "-";
            var off = new Button { Disabled = true };
            string onDisabled = GameCursor.ForControl(off);
            off.Free();
            var edit = new LineEdit();
            string onEdit = GameCursor.ImageOf((Input.CursorShape)edit.MouseDefaultCursorShape);
            edit.Free();
            GD.Print($"[auto] cursor: button '{button?.Name}': '{onButton}', disabled button '{onDisabled}', text field '{onEdit}', pointing-hand shape '{GameCursor.ImageOf(Input.CursorShape.PointingHand)}' ok={onButton == "hand" && onDisabled == "arrow" && onEdit == "ibeam"}");
            await Wait(0.2);
            GD.Print($"[auto] cursor: back to the arrow without aim: '{cur.ArrowImage}'");
        }
        finally
        {
            p.AimOverride = null;
            menu.PointerOverride = null;
            if (siteId != 0 && _session.Buildings.Get(siteId) is { } b)
            {
                menu.Open();
                menu.SetMode(BuildMenu.Mode.Remove);
                menu.RemoveBuilding(b);
            }
            menu.Close();
        }
    }
}
