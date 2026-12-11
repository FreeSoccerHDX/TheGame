using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.16 attributes and runes in the game flow (roadmap stages 35-36): the authority's hero store from
// entities/heroes.json (InitRunes, called by InitVillage on every authority), the local hero's rune slots
// in the session and the character window (K) (BindRunes, called by BindGameWindows).
public partial class Main
{
    /// <summary>Authority side (single player, host, dedicated server): rune slots of every player from the save.</summary>
    void InitRunes(GameAuthority authority, World.WorldSession session, SaveInfo save)
    {
        session.Heroes = new HeroStore();
        session.Heroes.Load(SaveSystem.EntitiesFolder(save));
        if (session.Heroes.LastError != null) GD.PushWarning($"[save] {session.Heroes.LastError}");
        authority.Heroes = session.Heroes;
        authority.RunesChanged += id => GD.Print($"[runes] #{id} {RunesText(authority.RunesOf(id).Slots, authority.HeroTotals(id))}");
        GD.Print($"[runes] {RuneDatabase.All.Count} runes, {AttributeDatabase.All.Count} attributes, {session.Heroes.Players.Count()} heroes with runes; contract {ModifierPipeline.ContractVersion}");
    }

    /// <summary>"slots=item.rune_strength,-,- hero.damage=3.45 …" (logs, tools/mp_test.ps1).</summary>
    static string RunesText(IReadOnlyList<string> slots, Dictionary<string, double> totals)
    {
        string s = string.Join(",", (slots ?? new List<string>()).Select(x => x ?? "-"));
        string t = totals == null ? "" : string.Join(" ", totals.OrderBy(kv => kv.Key, System.StringComparer.Ordinal)
            .Select(kv => kv.Key + "=" + kv.Value.ToString("0.###", CultureInfo.InvariantCulture)));
        return $"slots={s} {t}".TrimEnd();
    }

    /// <summary>A game started: the session's rune slots follow the authority (host) and the character window shows them.</summary>
    void BindRunes()
    {
        if (_session == null) return;
        if (_session.Actions is { IsAuthority: true } && _authority != null)
        {
            _session.Runes = new HeroRunes();
            _session.Runes.Set(_authority.RunesOf(_session.Actions.LocalNetId).Slots);
            _session.Actions.EventReceived += e =>
            {
                if (e is HeroRunesEvent h && _session?.Actions != null && h.NetId == _session.Actions.LocalNetId) _session.Runes?.Set(h.Runes);
            };
        }
        var w = CharacterWindow.Ensure(_hud, _session);
        w.Close();
        w.CanToggle = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        w.Player = _world?.Player;
        HeroInventoryDock.Ensure(_hud, _session, w); // 0.36: hero half of the combined window on E (HeroInventoryDock.cs)
    }

    /// <summary>Totals of the local hero as this game computes them (client window) – compared with the server's in the MP step.</summary>
    Dictionary<string, double> LocalHeroTotals() =>
        HeroStats.Totals(_session?.Tech?.Of(VillageRules.LocalTeam), _session?.Runes?.Slots, CombatRules.HeroWeapon(_session?.Inventory).Damage,
            SkillRules.Sources(_session?.Progress)); // 0.16: skills and equipment
}
