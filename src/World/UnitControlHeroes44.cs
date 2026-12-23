using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.44 (plan43, package B): a right click with soldiers selected on the hero of a clan at war sends them against him
// (TroopCommand "attack_hero"; the authority checks war, PvP and the hero: GameAuthority.HeroAttack44.cs).
public partial class UnitView
{
    /// <summary>Net id of the foreign hero of a clan at war drawn under a screen position, or 0.</summary>
    public int PickWarHero(Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        var remotes = _view.Remotes;
        var teams = _view.Session?.Teams;
        if (cam == null || remotes == null || teams == null) return 0;
        int best = 0;
        float bestD = float.MaxValue;
        foreach (int net in remotes.NetIds.ToList())
        {
            var r = remotes.Get(net);
            if (r?.Info == null || !r.Visible) continue;
            int team = teams.TeamOfNet(r.Info.NetId, r.Info.PlayerId);
            if (team <= 0 || team == LocalTeam || teams.Stance(LocalTeam, team) != DiplomacyStance.War) continue;
            var c = r.GlobalPosition + new Vector3(0f, 0.7f, 0f);
            if (cam.IsPositionBehind(c) || !cam.IsPositionInFrustum(c)) continue;
            var sp = cam.UnprojectPosition(c);
            float radius = Mathf.Max(16f, (cam.UnprojectPosition(c + new Vector3(0f, 0.8f, 0f)) - sp).Length() * 1.1f);
            float d = (sp - screen).Length();
            if (d <= radius && d < bestD) (bestD, best) = (d, net);
        }
        return best;
    }

    /// <summary>Right click: the selected soldiers attack the foreign hero under the pointer; false = no such hero (or no soldier).</summary>
    bool OrderHeroAttack(Vector2 screen)
    {
        var ids = SelectedSoldiers();
        if (ids.Count == 0 || PickWarHero(screen) is not (> 0 and var hero)) return false;
        SendTroops(new TroopCommand(ids, HeroAttackRules.Op, Value: hero));
        if (_view.Remotes.TryGetPosition(hero, out double x, out double z)) ShowOrderMarker(x, z);
        OrderSound(UnitOrder.Attack); // 0.49
        return true;
    }
}
