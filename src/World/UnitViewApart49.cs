using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: figures in a fight keep the distance of their bodies. The simulation knows units only as points that walk up to
/// their target (reach well below a horse's length), so riders stood inside bandits. Only the picture moves: opponents, and
/// fighters side by side, are pushed apart by at most <see cref="MaxShift"/> m and slide back when the fight is over.
/// </summary>
public partial class UnitView
{
    /// <summary>Farthest a figure is drawn from its place (m).</summary>
    public const double MaxShift = 0.9;
    const int MaxFighters = 160;
    readonly List<Shown> _fighters = new();
    readonly HashSet<Shown> _shifted = new();

    /// <summary>Half the room a figure takes up in a fight (m).</summary>
    static double BodyRadius(Unit u) => MilitaryRules.Get(u.Kind)?.Model switch
    {
        TroopDatabase.ModelRider => 0.95,
        TroopDatabase.ModelRam or TroopDatabase.ModelCatapult => 1.25,
        TroopDatabase.ModelDrone => 0.3,
        _ when !CombatRules.IsHostile(u) => 0.34,
        _ => u.Kind == CaveDatabase.Data.Boss?.Kind ? 1.0 : u.Kind == WarbandRules.BanditRam ? 1.25 : u.Kind == CombatRules.Wolf ? 0.55 : 0.42,
    };

    static bool Fights(Unit u) => CombatRules.IsHostile(u) || MilitaryRules.IsSoldier(u) || u.Activity == UnitActivity.Work && u.Tool is "sword" or "spear";

    /// <summary>Once per frame before the units are placed, from the places of the last frame.</summary>
    void KeepApart(double delta)
    {
        _fighters.Clear();
        bool hostile = false, own = false;
        foreach (var s in _shown.Values)
        {
            if (!s.Visible || s.Fresh || !Fights(s.Unit)) continue;
            if (_fighters.Count >= MaxFighters) break;
            _fighters.Add(s);
            if (CombatRules.IsHostile(s.Unit)) hostile = true;
            else own = true;
        }
        var hero = _view.Player;
        if (!hostile || !(own || hero != null))
        {
            _fighters.Clear();
            if (_shifted.Count == 0) return;
        }
        double give = 1 - Math.Exp(-delta * 9), back = Math.Exp(-delta * 0.7);
        double hx = hero == null ? 0 : hero.Position.X + _view.OriginX, hz = hero == null ? 0 : hero.Position.Z + _view.OriginZ;
        for (int i = 0; i < _fighters.Count; i++)
        {
            var a = _fighters[i];
            double ra = BodyRadius(a.Unit);
            bool foe = CombatRules.IsHostile(a.Unit);
            for (int j = i + 1; j < _fighters.Count; j++)
            {
                var b = _fighters[j];
                double dx = b.X - a.X, dz = b.Z - a.Z, d2 = dx * dx + dz * dz;
                if (d2 > 6.5) continue;
                bool other = CombatRules.IsHostile(b.Unit);
                double need = ra + BodyRadius(b.Unit);
                if (foe == other) need *= 0.8; // comrades may stand shoulder to shoulder
                if (d2 >= need * need) continue;
                var (nx, nz, d) = Direction(dx, dz, d2, a.Unit.Id ^ b.Unit.Id);
                double push = (need - d) * 0.5 * give;
                Shift(a, -nx * push, -nz * push);
                Shift(b, nx * push, nz * push);
            }
            if (foe && hero != null)
            {
                double dx = a.X - hx, dz = a.Z - hz, d2 = dx * dx + dz * dz, need = ra + 0.32;
                if (d2 < need * need)
                {
                    var (nx, nz, d) = Direction(dx, dz, d2, a.Unit.Id);
                    Shift(a, nx * (need - d) * give, nz * (need - d) * give);
                }
            }
        }
        _shifted.RemoveWhere(s =>
        {
            s.ApartX *= back;
            s.ApartZ *= back;
            if (s.ApartX * s.ApartX + s.ApartZ * s.ApartZ > 1e-6) return false;
            s.ApartX = s.ApartZ = 0;
            return true;
        });
    }

    static (double X, double Z, double D) Direction(double dx, double dz, double d2, long seed)
    {
        double d = Math.Sqrt(d2);
        if (d > 0.02) return (dx / d, dz / d, d);
        double a = (seed * 0.618) % 1.0 * Math.Tau;
        return (Math.Cos(a), Math.Sin(a), d);
    }

    void Shift(Shown s, double x, double z)
    {
        s.ApartX += x;
        s.ApartZ += z;
        double l = Math.Sqrt(s.ApartX * s.ApartX + s.ApartZ * s.ApartZ);
        if (l > MaxShift) (s.ApartX, s.ApartZ) = (s.ApartX * MaxShift / l, s.ApartZ * MaxShift / l);
        _shifted.Add(s);
    }

    /// <summary>
    /// Smallest share of the room two opposing figures need that is really between them (1 = nobody overlaps; tests); also 1
    /// without opponents close together.
    /// </summary>
    public double ClosestFight()
    {
        double worst = 1;
        foreach (var a in _shown.Values)
        foreach (var b in _shown.Values)
        {
            if (!a.Visible || !b.Visible || !CombatRules.IsHostile(a.Unit) || !Fights(b.Unit) || CombatRules.IsHostile(b.Unit)) continue;
            double d = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
            worst = Math.Min(worst, d / (BodyRadius(a.Unit) + BodyRadius(b.Unit)));
        }
        return worst;
    }
}
