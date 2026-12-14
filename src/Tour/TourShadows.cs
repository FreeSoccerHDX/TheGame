using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static System.FormattableString;

namespace Gnomeworks;

// Tour step "shadows": shadows at rest. A still camera over a row of buildings while the clock runs: the pixels of many
// frames are compared; a shadow that travels changes a pixel in one direction, a flickering one back and forth.
public partial class Main
{
    /// <summary>Places finished buildings directly in the store (no cost, no rules), for pictures.</summary>
    Building PutForPicture(string def, int x, int z, int rotation = 0)
    {
        var b = new Building { Def = def, X = x, Z = z, Rotation = rotation, Owner = Core.GameSettings.Current.PlayerId, Team = VillageRules.DefaultTeam };
        if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
        b = _session.Buildings.Add(b);
        _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        return b;
    }

    void RemovePictures(List<Building> placed)
    {
        foreach (var b in placed)
        {
            _session.Buildings.Remove(b.Id);
            _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
        }
        placed.Clear();
    }

    async Task TourShadows(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Clock == null)
        {
            GD.Print("[auto] shadows: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var placed = new List<Building>();
        bool hud = _hud.Visible;
        try
        {
            var o = OpenGround(BuildingDatabase.Get("building.house"), hx, hz, 14, 300) ?? (hx, hz);
            int cx = (int)o.Item1, cz = (int)o.Item2;
            placed.Add(PutForPicture("building.house", cx - 8, cz - 3));
            placed.Add(PutForPicture("building.storehouse", cx - 2, cz - 3));
            placed.Add(PutForPicture(WeaponRules.Smith, cx + 4, cz - 3));
            placed.Add(PutForPicture("building.watchtower", cx - 1, cz + 5));
            for (int i = 0; i < 6; i++) placed.Add(PutForPicture("building.palisade", cx + 3 + i, cz + 5));
            _world.TeleportPlayer(cx, cz + 2.5);
            _world.Rig.RotateTo(0f);
            await Wait(0.5);
            _hud.Visible = false;
            p.AimOverride = new Vector2(-1000, -1000); // the real pointer must not outline a tree in the picture
            _world.Units.Visible = false; // a worker walking through with his long shadow is no flicker

            async Task Look(string name, double hour, float distance, double seconds = 12)
            {
                SetTourTime(hour);
                _world.Rig.ZoomTo(distance, 52f);
                _world.Rig.SnapToTarget();
                await Wait(1.5);
                await WaitUntil(() => _world.Terrain.IsSettled, 20); // a far view still loads tiles and trees
                await Wait(1.5);
                await Shot(dir, "shadows_" + name);
                var still = await ShadowRun(3, null); // what moves with a stopped clock (figures, grass) does not count
                _session.Clock.Frozen = false;
                double h0 = _session.Clock.HourOfDay;
                var run = await ShadowRun(seconds, still.Moving);
                double h1 = _session.Clock.HourOfDay;
                _session.Clock.Frozen = true;
                run.Heat.SavePng(System.IO.Path.Combine(dir, "shadows_" + name + "_heat.png"));
                bool low = hour is > 5 and < 8 or > 16 and < 20; // a low sun: long shadows cross each other
                bool ok = run.Flicker < (low ? 0.006 : 0.0004) && run.Jump < 0.0005;
                GD.Print(Inv($"[auto] shadows {name}: {h0:0.00}-{h1:0.00} h, {run.Frames} frames, back and forth {run.Flicker * 100:0.000} % of the pixels (mean {run.Mean:0.000}), biggest jump {run.Jump * 100:0.000} %, travelled {run.Travelled * 100:0.00} %, masked {run.Masked * 100:0.0} % ok={ok}"));
            }

            await Look("noon_near", 12.0, 30f);
            await Look("noon_mid", 12.0, 85f);
            await Look("noon_far", 12.0, 200f);
            await Look("morning_mid", 7.2, 85f);
            await Look("evening_mid", 17.0, 85f);
            await Look("night_mid", 23.0, 85f);
        }
        finally
        {
            _hud.Visible = hud;
            p.AimOverride = null;
            _world.Units.Visible = true;
            RemovePictures(placed);
            SetTourTime(10.0);
            _world.TeleportPlayer(hx, hz);
            _world.Rig.ZoomTo(30f, 50f);
            await Frames(3);
        }
    }

    sealed record ShadowPixels(int Frames, double Flicker, double Mean, double Jump, double Travelled, double Masked, bool[] Moving, Image Heat);

    /// <summary>Watches the middle of the picture for some seconds: per pixel the way its brightness went back and forth.</summary>
    async Task<ShadowPixels> ShadowRun(double seconds, bool[] skip)
    {
        byte[] first = null, last = null, low = null, high = null;
        float[] way = null;
        bool[] moving = null;
        int w = 0, h = 0, frames = 0, n = 0;
        double jump = 0;
        double until = TestClock + seconds;
        while (TestClock < until)
        {
            await Frames(4);
            var img = GetViewport().GetTexture().GetImage();
            w = img.GetWidth() * 3 / 4;
            h = img.GetHeight() * 3 / 4;
            img = img.GetRegion(new Rect2I(img.GetWidth() / 8, img.GetHeight() / 8, w, h));
            img.Convert(Image.Format.L8);
            var px = img.GetData();
            n = w * h;
            frames++;
            if (last == null)
            {
                (first, last, way, moving, low, high) = (px, px, new float[n], new bool[n], (byte[])px.Clone(), (byte[])px.Clone());
                continue;
            }
            int big = 0;
            for (int i = 0; i < n; i++)
            {
                int d = Math.Abs(px[i] - last[i]);
                way[i] += d;
                if (px[i] < low[i]) low[i] = px[i];
                if (px[i] > high[i]) high[i] = px[i];
                if (d >= 10 && skip?[i] != true) big++;
            }
            jump = Math.Max(jump, big / (double)n);
            last = px;
        }
        // Mask: a moving pixel hides its neighbourhood of 3 pixels too.
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            if (way[y * w + x] >= 4)
                for (int yy = Math.Max(0, y - 3); yy <= Math.Min(h - 1, y + 3); yy++)
                for (int xx = Math.Max(0, x - 3); xx <= Math.Min(w - 1, x + 3); xx++) moving[yy * w + xx] = true;
        int flicker = 0, travelled = 0, masked = 0;
        double sum = 0;
        var heat = new byte[n];
        for (int i = 0; i < n; i++)
        {
            if (skip?[i] == true) { masked++; continue; }
            float net = Math.Abs(last[i] - first[i]), back = Math.Max(0f, way[i] - 2 * (high[i] - low[i])); // a narrow shadow may pass once
            sum += back;
            if (back >= 16) flicker++;
            if (net >= 16) travelled++;
            heat[i] = (byte)Math.Min(255, back * 4);
        }
        return new ShadowPixels(frames, flicker / (double)n, sum / n, jump, travelled / (double)n, masked / (double)n, moving,
            Image.CreateFromData(w, h, false, Image.Format.L8, heat));
    }
}
