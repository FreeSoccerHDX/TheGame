using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated tour (--shots): UI scaling with the window size (0.10).
public partial class Main
{
    /// <summary>
    /// Resizes the window to 1024×600, 1280×720 and 1920×1080 and checks the UI scale factor,
    /// that the main panels (inventory, crafting, build menu, debug window, vitals, clock,
    /// compass, hint bar, pause menu, options) lie inside the visible rect and that inventory
    /// and crafting do not overlap. Also checks that a click pushed in UI units still hits a
    /// button, and the "UI-Größe" option (125 % and back to Auto).
    /// </summary>
    async Task TourUiScale(string dir)
    {
        var window = GetWindow();
        var oldSize = window.Size;
        var inv = _session.Inventory;
        bool allOk = true;
        try
        {
            foreach (var (size, shot) in new[] { (new Vector2I(1024, 600), "ui_small"), (new Vector2I(1280, 720), null), (new Vector2I(1920, 1080), "ui_large") })
            {
                window.Size = size;
                await Wait(0.5);
                var actual = window.Size;
                float expected = UiScale.FactorFor(actual.X, actual.Y, GameSettings.Current.UiScale);
                var view = GetViewport().GetVisibleRect();
                bool factorOk = Mathf.IsEqualApprox(UiScale.Factor, expected) && Mathf.IsEqualApprox(window.ContentScaleFactor, expected)
                    && Mathf.Abs(view.Size.X - actual.X / expected) < 2 && Mathf.Abs(view.Size.Y - actual.Y / expected) < 2;

                // Inventory + crafting + debug window together, then the build menu alone.
                _hud.Inventory.Open(inv);
                _hud.Crafting.Open();
                if (!_hud.Debug.IsOpen) _hud.ToggleDebug();
                await Wait(0.4);
                var ir = _hud.Inventory.PanelRect;
                var cr = _hud.Crafting.PanelRect;
                var problems = new List<string>();
                void Check(string name, Rect2 r)
                {
                    if (r.Size.X <= 0 || r.Size.Y <= 0) return;
                    if (!UiScale.Fits(r, view)) problems.Add($"{name} {r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}×{r.Size.Y:0} off screen");
                }
                Check("inventory", ir);
                Check("crafting", cr);
                Check("debug", _hud.Debug.GetGlobalRect());
                Check("vitals", PanelBox(_hud.Vitals));
                Check("clock", PanelBox(_hud.Clock));
                Check("compass", _hud.GetChildren().OfType<Compass>().FirstOrDefault()?.GetGlobalRect() ?? new Rect2());
                if (ir.Size.X > 0 && cr.Size.X > 0 && ir.Intersects(cr)) problems.Add("crafting overlaps inventory");
                if (shot != null) await Shot(dir, shot);
                if (_hud.Debug.IsOpen) _hud.ToggleDebug();
                _hud.Crafting.Close();
                _hud.Inventory.Close();

                _hud.Build.Open();
                await Wait(0.3);
                Check("build menu", _hud.Build.PanelRect);
                _hud.Build.Close();

                // Pause menu and options (graphics page).
                Pause();
                await Wait(0.2);
                Check("pause", PanelBox(_pause));
                _pause.Visible = false;
                _options.Open();
                _options.ShowSection(OptionsMenu.SectionGraphics);
                await Wait(0.3);
                Check("options", PanelBox(_options));
                if (shot == "ui_small") await Shot(dir, "ui_small_optionen");
                _options.Close(); // back to the pause menu
                await Wait(0.1);
                Resume();
                await Wait(0.1);

                bool ok = factorOk && problems.Count == 0;
                allOk &= ok;
                GD.Print($"[auto] ui scale {size.X}×{size.Y}: ok={ok} (window {actual.X}×{actual.Y}, factor {UiScale.Factor:0.00} expected {expected:0.00}, visible {view.Size.X:0}×{view.Size.Y:0}, inventory {ir.Position.X:0},{ir.Position.Y:0} {ir.Size.X:0}×{ir.Size.Y:0}, crafting to x {cr.End.X:0}{(problems.Count > 0 ? "; " + string.Join("; ", problems) : "")})");
            }

            // A click in UI units (as the tour and tooltips use them) hits the control at 1024×600.
            window.Size = new Vector2I(1024, 600);
            await Wait(0.4);
            var probe = new Button { Text = "Probe", Position = new Vector2(300, 200), Size = new Vector2(120, 40) };
            int presses = 0;
            probe.Pressed += () => presses++;
            _hud.AddChild(probe);
            await Frames(2);
            Click(probe.GetGlobalRect().GetCenter());
            await Frames(2);
            // Hover tooltip of the probe at the right screen edge: drawn at the UI scale and inside the window.
            probe.TooltipText = "Tooltip-Probe: ein längerer Text, der am rechten Rand nicht abgeschnitten werden darf";
            probe.Position = new Vector2(GetViewport().GetVisibleRect().Size.X - 130, 200);
            await Frames(2);
            var at = UiScale.ToWindow(probe.GetGlobalRect().GetCenter());
            GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(1.2);
            await Shot(dir, "ui_small_tooltip");
            probe.QueueFree();
            bool clickOk = presses == 1;
            allOk &= clickOk;
            GD.Print($"[auto] ui scale click: ok={clickOk} (factor {UiScale.Factor:0.00}, presses {presses})");

            // 3D picking in UI units: a world point projected to the screen and cast back hits itself.
            var cam = _world.Rig.Camera;
            var target = _world.Player.GlobalPosition + Vector3.Up;
            var screenPos = cam.UnprojectPosition(target);
            Vector3 o = cam.ProjectRayOrigin(screenPos), d = cam.ProjectRayNormal(screenPos);
            float miss = (target - o).Cross(d).Length();
            bool inView = GetViewport().GetVisibleRect().HasPoint(screenPos);
            bool pickOk = miss < 0.05f && inView;
            allOk &= pickOk;
            GD.Print($"[auto] ui scale picking: ok={pickOk} (player at {screenPos.X:0},{screenPos.Y:0} of {GetViewport().GetVisibleRect().Size.X:0}×{GetViewport().GetVisibleRect().Size.Y:0}, ray misses by {miss:0.000} m)");

            // The option: 125 % at 1024×600 = 1.25 × fit; Auto again afterwards.
            int choice = GameSettings.Current.UiScale;
            Pause();
            _pause.Visible = false;
            _options.Open();
            _options.ShowSection(OptionsMenu.SectionGraphics);
            await Wait(0.2);
            _options.UiScaleButton(3).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            var s = window.Size;
            float big = UiScale.Factor;
            bool bigOk = GameSettings.Current.UiScale == 3 && Mathf.IsEqualApprox(big, UiScale.FactorFor(s.X, s.Y, 3));
            await Wait(0.2);
            await Shot(dir, "ui_small_125");
            _options.UiScaleButton(0).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            bool backOk = GameSettings.Current.UiScale == 0 && Mathf.IsEqualApprox(UiScale.Factor, UiScale.FactorFor(s.X, s.Y, 0));
            float autoFactor = UiScale.Factor;
            _options.Close();
            Resume();

            // The smallest layout: 125 % in a 1600×900 window = 1280×720 units (as the old 720p checks).
            window.Size = new Vector2I(1600, 900);
            GameSettings.Current.UiScale = 3;
            GameSettings.Current.Apply();
            await Wait(0.5);
            _hud.Inventory.Open(inv);
            _hud.Crafting.Open();
            await Wait(0.4);
            var v = GetViewport().GetVisibleRect();
            var ir2 = _hud.Inventory.PanelRect;
            var cr2 = _hud.Crafting.PanelRect;
            bool minOk = Mathf.Abs(v.Size.X - 1280) < 2 && Mathf.Abs(v.Size.Y - 720) < 2 && UiScale.Fits(ir2, v) && UiScale.Fits(cr2, v) && !ir2.Intersects(cr2);
            await Shot(dir, "ui_1280x720_units");
            _hud.Crafting.Close();
            _hud.Inventory.Close();
            allOk &= minOk;
            GD.Print($"[auto] ui scale 1280×720 units: ok={minOk} (factor {UiScale.Factor:0.00}, visible {v.Size.X:0}×{v.Size.Y:0}, crafting {cr2.Position.X:0},{cr2.Position.Y:0} {cr2.Size.X:0}×{cr2.Size.Y:0}, inventory {ir2.Position.X:0},{ir2.Position.Y:0} {ir2.Size.X:0}×{ir2.Size.Y:0})");
            GameSettings.Current.UiScale = choice;
            GameSettings.Current.Apply();
            allOk &= bigOk && backOk;
            GD.Print($"[auto] ui scale option: ok={bigOk && backOk} (125 % -> factor {big:0.00}, Auto -> {autoFactor:0.00})");
        }
        finally
        {
            window.Size = oldSize;
            await Wait(0.4);
            GD.Print($"[auto] ui scale restored: ok={Mathf.IsEqualApprox(UiScale.Factor, UiScale.FactorFor(window.Size.X, window.Size.Y, GameSettings.Current.UiScale))} (window {window.Size.X}×{window.Size.Y}, factor {UiScale.Factor:0.00}, all sizes ok {allOk})");
        }
    }

    /// <summary>Union of the global rects of the visible panels inside a full-rect overlay control.</summary>
    static Rect2 PanelBox(Control root)
    {
        Rect2? box = null;
        void Walk(Node n)
        {
            foreach (var child in n.GetChildren())
            {
                if (child is not Control c || !c.Visible) continue;
                if (c is PanelContainer)
                {
                    var r = c.GetGlobalRect();
                    if (r.Size.X > 0 && r.Size.Y > 0) box = box is { } b ? b.Merge(r) : r;
                    continue;
                }
                Walk(c);
            }
        }
        if (root is PanelContainer && root.Visible) return root.GetGlobalRect();
        Walk(root);
        return box ?? new Rect2();
    }
}
