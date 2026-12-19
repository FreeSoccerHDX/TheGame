using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.16 hero progression in the game flow (roadmap stages 38-39): logs of the authority (InitHeroSkills, called by
// InitVillage on every authority; the progress itself is saved with the rune slots in entities/heroes.json), the
// local hero's progress in the session and the HUD's level bar with the ability buttons (BindHeroSkills, called by
// BindGameWindows after BindRunes).
public partial class Main
{
    /// <summary>Authority side: "[skills] #id …" lines whenever a hero's progress changes or an ability is used.</summary>
    void InitHeroSkills(GameAuthority authority)
    {
        authority.HeroProgressChanged += id => GD.Print($"[skills] #{id} {ProgressText(authority.ProgressOf(id))}");
        authority.AbilityUsed += (id, ability, hits) => GD.Print($"[skills] #{id} ability={ability} hits={hits}");
        authority.HeroOrderGiven += (id, order, troops) => GD.Print($"[skills] #{id} order={order} troops={troops}"); // 0.45
        GD.Print($"[skills] {SkillDatabase.Trees.Count} trees, {SkillDatabase.Nodes.Count()} skills, {SkillDatabase.Abilities.Count} abilities, " +
                 $"{EquipmentDatabase.All.Count} equipment items in {EquipmentRules.SlotCount} slots, max level {SkillRules.MaxLevel}");
    }

    /// <summary>"level=3 xp=245 points=1 skills=a,b equip=item.hide_cap,-,-" (logs, tools/mp_test.ps1).</summary>
    static string ProgressText(HeroProgress g) =>
        $"level={g.Level} xp={g.Xp} points={g.Points} skills={(g.Skills.Count == 0 ? "-" : string.Join(",", g.Skills))} equip={string.Join(",", g.Equipment.Select(e => e ?? "-"))}";

    /// <summary>A game started: the session's progress follows the authority (host); the HUD shows level and abilities.</summary>
    void BindHeroSkills()
    {
        if (_session == null) return;
        if (_session.Actions is { IsAuthority: true } && _authority != null)
        {
            _session.Progress = new HeroProgress();
            _session.Progress.Set(_authority.ProgressOf(_session.Actions.LocalNetId).ToData());
            _session.Actions.EventReceived += e =>
            {
                if (e is HeroProgressEvent h && _session?.Actions != null && h.NetId == _session.Actions.LocalNetId) _session.Progress?.Set(h.Progress);
            };
        }
        var bar = HeroBar.Ensure(_hud, _session);
        HeroLeaderView.Ensure(_world); // 0.45: ring and orders of the heroes of the clan
        bar.HeroUnderground = () => _world?.Player?.InCave == true;
        bar.CanUse = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
    }
}
