using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.Tour;

// 0.52: --weapon-sheet=DIR draws crossbow and bow close up: each phase of a shot (columns) from the front, both sides, behind and the
// game's camera (rows), and in first person; it prints the largest step per frame of hands and weapon and what of the weapon is
// inside the figure. --weapon-skin=N takes costume N, --weapon-only=bow one weapon.
public partial class SkinSheet
{
    const int CellW = 250, CellH = 300, ViewW = 640, ViewH = 360;

    /// <summary>Columns: name, phase (−1 = carried), speed.</summary>
    static readonly (string Name, float Phase, float Speed)[] XbowColumns =
    {
        ("carried", -1f, 0f), ("run", -1f, 6.5f), ("aim", 0.53f, 0f), ("recoil", 0.571f, 0f), ("nose down", 0.68f, 0f), ("cord", 0.765f, 0f), ("hooked", 0.86f, 0f), ("pull", 0.97f, 0f),
        ("click", 0.065f, 0f), ("lift", 0.16f, 0f), ("quiver", 0.2f, 0f), ("bolt on", 0.282f, 0f), ("raise", 0.36f, 0f),
    };
    static readonly (string Name, float Phase, float Speed)[] BowColumns =
    {
        ("carried", -1f, 0f), ("run", -1f, 6.5f), ("full draw", 0.53f, 0f), ("release", 0.565f, 0f), ("follow", 0.63f, 0f), ("to quiver", 0.73f, 0f), ("quiver", 0.82f, 0f), ("arrow", 0.92f, 0f),
        ("lay on", 0.01f, 0f), ("nocked", 0.1f, 0f), ("draw", 0.26f, 0f), ("draw 2", 0.32f, 0f), ("anchor", 0.42f, 0f),
    };

    async Task WeaponSheets(string dir, int costume, string only)
    {
        Directory.CreateDirectory(dir);
        GameData.LoadAll();
        AddChild(new DirectionalLight3D { Rotation = new Vector3(-0.9f, 0.6f, 0f), ShadowEnabled = true, LightEnergy = 1.1f });
        var sky = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.63f, 0.68f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.55f };
        AddChild(new WorldEnvironment { Environment = sky });
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(40f, 40f) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.6f, 0.35f) } });
        var views = new List<SubViewport>();
        foreach (var (from, fov) in new[] { (new Vector3(-0.35f, 1.0f, -5f), 24f), (new Vector3(5f, 1.0f, -0.6f), 24f), (new Vector3(-5f, 1.0f, -0.9f), 24f), (new Vector3(1.2f, 1.6f, 4.8f), 24f), (new Vector3(4.2f, 5.6f, -3.4f), 24f) })
        {
            var v = new SubViewport { Size = new Vector2I(CellW, CellH), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
            AddChild(v);
            var cam = new Camera3D { Fov = fov };
            v.AddChild(cam);
            cam.LookAtFromPosition(from, new Vector3(0f, 0.8f, -0.1f), Vector3.Up);
            cam.MakeCurrent();
            views.Add(v);
        }
        var firstPerson = Image.CreateEmpty(ViewW * 4, ViewH * 6, false, Image.Format.Rgb8);
        int row = 0;
        foreach (string tool in new[] { "crossbow", "bow" })
        {
            if (only != null && only != tool) continue;
            var columns = tool == "bow" ? BowColumns : XbowColumns;
            float seconds = tool == "bow" ? 1.4f : 3f;
            var model = new CharacterModel();
            AddChild(model);
            model.SetSkin(HeroSkin.Costumes[costume].Skin);
            model.SetTool(tool);
            var sheet = Image.CreateEmpty(CellW * columns.Length, CellH * views.Count, false, Image.Format.Rgb8);
            async Task Take(int column)
            {
                await Wait(2);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                for (int r = 0; r < views.Count; r++)
                {
                    var img = views[r].GetTexture().GetImage();
                    img.Convert(Image.Format.Rgb8);
                    sheet.BlitRect(img, new Rect2I(1, 1, CellW - 2, CellH - 2), new Vector2I(column * CellW + 1, r * CellH + 1));
                }
            }
            for (int c = 0; c < columns.Length; c++)
                if (columns[c].Phase < 0f)
                {
                    for (int i = 0; i < 100; i++) model.Animate(1f / 60f, columns[c].Speed, false, false);
                    await Take(c);
                }
            await RunShots(model, seconds, async (phase, before) =>
            {
                for (int c = 0; c < columns.Length; c++)
                    if (columns[c].Phase >= 0f && Passed(before, phase, columns[c].Phase)) await Take(c);
            }, tool);
            sheet.SavePng(Path.Combine(dir, tool + "_sheet.png"));
            if (tool == "crossbow")
            {
                await BreakOff(model, Take);
                sheet.SavePng(Path.Combine(dir, "crossbow_break_sheet.png"));
            }

            var hand = FirstPersonHand49.For(model, ItemDatabase.Get(tool == "bow" ? GearRules.Bow : GearRules.Crossbow));
            var eye = new SubViewport { Size = new Vector2I(ViewW, ViewH), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X };
            AddChild(eye);
            var look = new Camera3D { Fov = 50f, Environment = sky };
            eye.AddChild(look);
            look.MakeCurrent();
            eye.AddChild(new DirectionalLight3D { Rotation = new Vector3(-0.8f, 0.5f, 0f) });
            look.AddChild(hand);
            for (int i = 0; i < 30; i++) hand.Pose(0f, false, 0f, 1f / 60f);
            int n = 0;
            async Task See()
            {
                await Wait(2);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var img = eye.GetTexture().GetImage();
                img.Convert(Image.Format.Rgb8);
                img.FillRect(new Rect2I(ViewW / 2 - 7, ViewH / 2, 15, 1), Colors.White);
                img.FillRect(new Rect2I(ViewW / 2, ViewH / 2 - 7, 1, 15), Colors.White);
                firstPerson.BlitRect(img, new Rect2I(1, 1, ViewW - 2, ViewH - 2), new Vector2I(n % 4 * ViewW + 1, (row + n / 4) * ViewH + 1));
                n++;
            }
            await See();
            float ph = tool == "bow" ? 0.98f : 0.42f;
            for (int i = 0; i < 2 * 60 * seconds && n < 12; i++)
            {
                float old = ph;
                ph = Mathf.PosMod(ph + 1f / 60f / seconds, 1f);
                hand.Pose(ph, true, 0f, 1f / 60f);
                foreach (var c in columns)
                    if (i > 60 && n < 12 && c.Phase >= 0f && Passed(old, ph, c.Phase)) await See();
            }
            row += 3;
            eye.QueueFree();
            model.QueueFree();
        }
        firstPerson.SavePng(Path.Combine(dir, "first_person_sheet.png"));
    }

    static bool Passed(float before, float now, float at) => before <= now ? before < at && at <= now : at > before || at <= now;

    /// <summary>Two shots at 60 pictures a second after coming from walking; the second one is watched and measured.</summary>
    async Task RunShots(CharacterModel model, float seconds, Func<float, float, Task> each, string tool)
    {
        float phase = tool == "bow" ? 0f : CrossbowRules.AimPhase;
        Vector3[] last = null;
        var names = new[] { "left hand", "right hand", "weapon", "nose", "butt" };
        var longArms = new List<string>();
        var worst = new float[5];
        var where = new float[5];
        float gapL = 0f, gapR = 0f, low = 1f;
        var inside = new SortedDictionary<string, (int Points, float At)>();
        int steps = (int)(2.6f * 60f * seconds);
        for (int i = 0; i < steps; i++)
        {
            float before = phase;
            phase = Mathf.PosMod(phase + 1f / 60f / seconds, 1f);
            model.Animate(1f / 60f, 0f, false, false, phase);
            var weapon = model.Ranged;
            var now = new[] { model.Hands.Left, model.Hands.Right, weapon.GlobalPosition, weapon.GlobalTransform * new Vector3(0f, 0f, -0.3f), weapon.GlobalTransform * new Vector3(0f, 0f, 0.44f) };
            if (last != null && i > 30)
                for (int k = 0; k < 5; k++)
                    if (now[k].DistanceTo(last[k]) is var d && d > worst[k]) (worst[k], where[k]) = (d, phase);
            last = now;
            if (i > 40)
            {
                if (i % 3 == 0 && model.ArmStretch > 1.1f) longArms.Add($"{phase:0.00}:{model.ArmStretch:0.00}");
                model.ArmStretch = 1f;
                gapL = Mathf.Max(gapL, model.HandGapLeft);
                gapR = Mathf.Max(gapR, model.HandGapRight);
                foreach (var m in weapon.GetChildren().OfType<MeshInstance3D>().Where(m => m.Visible)) low = Mathf.Min(low, (m.GlobalTransform * m.GetAabb()).Position.Y);
            }
            if (i < steps - 60 * seconds - 1) continue;
            if (i % 4 == 0) InsideBody52(model, weapon, phase, inside);
            await each(phase, before);
        }
        GD.Print($"[weapon] {tool}: largest step per frame {string.Join(", ", names.Select((n, k) => $"{n} {worst[k] * 100f:0.0} cm at {where[k]:0.00}"))}");
        GD.Print($"[weapon] {tool}: arms longer than built at {string.Join(" ", longArms)}");
        GD.Print($"[weapon] {tool}: hands off their places at most {gapL * 100f:0.0} / {gapR * 100f:0.0} cm, lowest box {low:0.000} m");
        foreach (var (what, (points, at)) in inside) GD.Print($"[weapon] {tool}: {points} points inside {what} at {at:0.00}");
    }

    /// <summary>He breaks off the spanning, walks for a second and goes on: the largest jump, and pictures of breaking off in the pull.</summary>
    async Task BreakOff(CharacterModel model, Func<int, Task> take)
    {
        const float dt = 1f / 60f;
        foreach (float at in new[] { 0.62f, 0.72f, 0.8f, 0.86f, 0.95f, 0.04f, 0.15f, 0.22f, 0.3f })
        {
            Vector3[] last = null;
            float worst = 0f, gap = 0f, phase = 0.42f;
            int worstAt = 0, column = 0;
            int until = (int)(Mathf.PosMod(at - phase, 1f) * 180f);
            for (int i = 0; i < until + 130; i++)
            {
                bool walks = i >= until && i < until + 60;
                if (!walks) phase = Mathf.PosMod(phase + dt / 3f, 1f);
                model.Animate(dt, walks ? 4.5f : 0f, false, false, walks ? -1f : phase);
                var now = new[] { model.Hands.Left, model.Hands.Right, model.Ranged.GlobalPosition };
                if (last != null && i >= until - 1)
                    for (int k = 0; k < 3; k++)
                        if (now[k].DistanceTo(last[k]) is var d && d > worst) (worst, worstAt) = (d, i - until);
                last = now;
                gap = Mathf.Max(gap, Mathf.Max(model.HandGapLeft, model.HandGapRight));
                if ((i - until) is 0 or 3 or 6 or 9 or 14 or 25 or 59 or 63 or 66 or 69 or 74 or 80 or 95 && at == 0.95f) await take(column++);
            }
            GD.Print($"[weapon] crossbow broken off at {at:0.00}, one second of walking and on: largest step {worst * 100f:0.0} cm in picture {worstAt}, hands {gap * 100f:0.0} cm off");
        }
    }

    /// <summary>Points of the weapon inside the body, the head, the beard and the hat.</summary>
    static void InsideBody52(CharacterModel model, Node3D weapon, float phase, SortedDictionary<string, (int, float)> found)
    {
        var all = Solids(model);
        var points = all.Where(s => s.Weapon).SelectMany(s => s.T.Distinct().Select(t => s.V[t])).ToArray();
        foreach (var body in all.Where(s => !s.Weapon && s.Name.Split('/')[0] is "Coat" or "Beard" or "Head" or "Hat" or "Hair" or "Nose" or "Moustache" or "Ear_L" or "Ear_R"))
        {
            int n = points.Count(p => Inside(p, body));
            string key = body.Name.Split('/')[0];
            if (n > 0 && (!found.TryGetValue(key, out var old) || old.Item1 < n)) found[key] = (n, phase);
        }
    }
}
