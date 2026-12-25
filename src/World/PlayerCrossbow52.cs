using System;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.52 the hero's crossbow has to be spanned after every shot (CrossbowRules). In a fight this is the rest of the swing's
// cycle; if the fight ends or he walks before it is done, he goes on as soon as he stands without another task. The
// share left is kept, so breaking off and starting again is never faster.
public partial class PlayerCharacter
{
    float _reloadShare;
    bool _spanning;

    /// <summary>What is left of spanning the crossbow: 1 = just shot, 0 = ready (or no crossbow in the weapon slot).</summary>
    public float ReloadShare => GearRules.Reloads(SlotWeapon52) ? _reloadShare : 0f;
    /// <summary>He spans it standing, outside of a fight (tests, HUD).</summary>
    public bool Spanning => _spanning;
    /// <summary>Text above the work bar while the crossbow is not ready, or null.</summary>
    public string ReloadLabel => ReloadShare <= 0f ? null : _spanning || _working && _attackId != 0 ? CrossbowRules.TextSpanning : CrossbowRules.TextStand;

    ItemDef SlotWeapon52 => _session?.Inventory?.Gear(GearRules.Weapon) is { IsEmpty: false } s ? ItemDatabase.Get(s.Item) : null;

    static bool Reloads52(HeroWeapon weapon) => weapon.Slot == GearRules.Weapon && GearRules.Reloads(ItemDatabase.Get(weapon.Item));

    float StartPhase52(HeroWeapon weapon) => Reloads52(weapon) ? CrossbowRules.PhaseAt(_reloadShare) : 0f;

    void TrackReload52(HeroWeapon weapon)
    {
        if (Reloads52(weapon)) _reloadShare = CrossbowRules.Share(_phase);
    }

    void UpdateReload52(float dt, bool moveInput)
    {
        var def = _reloadShare > 0f || _spanning ? SlotWeapon52 : null;
        bool may = _reloadShare > 0f && GearRules.Reloads(def) && !moveInput && !HasTarget && !Swimming && !Downed && !Rolling && !Airborne && Ship == null
                   && _attackId == 0 && _job == null && _pileJob == null && _buildSite == 0 && _heroWorkId == 0 && _useId == 0 && !_drinking && WellDrinkId == 0 && PullTarget == null;
        if (!may)
        {
            if (!_spanning) return;
            _spanning = false;
            if (_job == null && _buildSite == 0 && _heroWorkId == 0) _working = false;
            return;
        }
        _spanning = _working = true;
        ShowTool(def.ToolClass);
        _reloadShare = Math.Max(0f, _reloadShare - dt / (Math.Max(0.3f, def.AttackSeconds / HeroAttackFactor) * CrossbowRules.ReloadPart));
        _phase = CrossbowRules.PhaseAt(_reloadShare);
        if (_reloadShare > 0f) return;
        _spanning = _working = false;
    }
}
