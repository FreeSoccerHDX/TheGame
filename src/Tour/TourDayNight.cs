using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks;

// Automated check of the day/night cycle and weather stage 1 (roadmap stage 29).
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after TourStations: sets dawn, noon, dusk and night
    /// and the weather states, takes the screenshots "time_dawn", "time_noon", "time_dusk",
    /// "time_night", "weather_rain", "weather_fog", "weather_storm", checks that the light falls
    /// at night but stays usable, that the clock runs, that the HUD shows it and that the time is
    /// saved. Prints "[auto] daynight: …" lines and restores 10:00 with clear sky.
    /// </summary>
    async Task TourDayNight(string dir)
    {
        var clock = _session?.Clock;
        if (clock == null || _dayNight == null)
        {
            GD.Print("[auto] daynight: no clock ok=False");
            return;
        }
        try
        {
            var p = _world.Player;
            var spot = FindPlace(h => h > 1.5f && h < 20f, near: (p.WorldX, p.WorldZ)) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(spot.X, spot.Z);
            _world.Rig.ZoomTo(30f, 50f);
            await Wait(0.8);

            float Light(double hour, WeatherKind w = WeatherKind.Clear)
            {
                SetTourTime(hour, w);
                var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
                // Effective brightness: direct light plus the ambient share.
                return _dayNight.SunEnergy + (env?.AmbientLightEnergy ?? 0f) * 0.25f * (1f - _dayNight.NightFactor * 0.6f);
            }

            float dawn = Light(6.4);
            await Wait(0.5);
            await Shot(dir, "time_dawn");
            float seenDawn = await OpticsBrightness();
            float noon = Light(12.5);
            await Wait(0.5);
            await Shot(dir, "time_noon");
            float seenNoon = await OpticsBrightness();
            float dusk = Light(18.1);
            await Wait(0.5);
            await Shot(dir, "time_dusk");
            float seenDusk = await OpticsBrightness();
            float night = Light(23.5);
            float nightSun = _dayNight.SunEnergy;
            await Wait(0.5);
            await Shot(dir, "time_night");
            string hud = _hud.Clock.Text;
            // 0.49: at dawn and dusk the sky gives more light (they were darker than midnight), but the sun stands low: what
            // counts is the picture, not the sum of the energies.
            bool lightOk = night < noon * 0.5f && seenDawn < seenNoon * 0.9f && seenDusk < seenNoon * 0.9f && nightSun > 0.05f && _dayNight.NightFactor > 0.9f;
            GD.Print(Inv($"[auto] daynight: light dawn={dawn:0.00} noon={noon:0.00} dusk={dusk:0.00} night={night:0.00} (moon {nightSun:0.00}), picture {seenDawn:0}/{seenNoon:0}/{seenDusk:0} ok={lightOk}"));
            GD.Print($"[auto] daynight: hud '{hud}' ok={hud.Contains("23:30") && hud.StartsWith("Tag ") && hud.Contains("Klar")}");

            Light(8.0, WeatherKind.Fog);
            var envF = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
            float fogEnd = envF?.Get("fog_depth_end").AsSingle() ?? -1f;
            await Wait(0.5);
            await Shot(dir, "weather_fog");
            GD.Print(Inv($"[auto] daynight: fog depth end {fogEnd:0} m ok={fogEnd > 0 && fogEnd < 400}"));

            float clearNoon = Light(11.0);
            float rain = Light(11.0, WeatherKind.Rain);
            await Wait(1.2);
            bool emitting = _dayNight.GetNodeOrNull<GpuParticles3D>("Rain")?.Emitting == true;
            await Shot(dir, "weather_rain");
            GD.Print(Inv($"[auto] daynight: rain darker {rain:0.00} < {clearNoon:0.00}, particles {emitting}, hud '{_hud.Clock.Text}' ok={rain < clearNoon && emitting && _hud.Clock.Text.Contains("Regen")}"));

            Light(16.0, WeatherKind.Storm);
            await Wait(0.6);
            await Shot(dir, "weather_storm");

            // The clock runs (unfrozen, schedule weather) and the weather schedule is the same for everybody.
            SetTourTime(10.0, WeatherKind.Clear);
            clock.Frozen = false;
            double h0 = clock.TotalHours;
            await Wait(1.0);
            double ran = (clock.TotalHours - h0) / clock.HoursPerSecond;
            clock.WeatherOverride = null;
            var w = clock.Weather;
            var same = WeatherSchedule.Sample(clock.Seed, clock.TotalHours, clock.TransitionHours);
            GD.Print(Inv($"[auto] daynight: clock runs {ran:0.00} s in 1 s real, weather {WeatherSchedule.Name(w.Current)} ok={ran > 0.5 && ran < 2.0 && w == same}"));

            // Saved with the world.
            SetTourTime(15.25);
            SaveNow(quiet: true);
            await WaitSaved(); // 0.20: written in the background
            double? saved = null;
            if (_save != null)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(_save.FolderPath, "metadata.json")));
                foreach (var prop in doc.RootElement.EnumerateObject())
                    if (string.Equals(prop.Name, "WorldHours", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.Number) saved = prop.Value.GetDouble();
            }
            GD.Print(Inv($"[auto] daynight: saved WorldHours={saved} clock={clock.TotalHours:0.000} ok={saved.HasValue && Math.Abs(saved.Value - clock.TotalHours) < 0.01}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] daynight failed: {e}");
            GD.Print($"[auto] daynight: exception ok=False {e.Message}");
        }
        finally
        {
            SetTourTime(10.0, WeatherKind.Clear);
        }
    }
}
