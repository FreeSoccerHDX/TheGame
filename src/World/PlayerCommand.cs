using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// The hero's side of the mouse scheme (ClickCommands): the right click sends him – ground: walk (held: follow the
/// pointer), tree or rock: gather, sapling: pull it out, pile: pick up, enemy: attack, water: drink, building: whatever
/// fits (build, repair, work, deliver, drink, go through a portal), else he just goes there. It never opens a window.
/// The left click only looks: <see cref="InspectAt"/> picks the thing whose card (InfoCard) stays open. The hover hint
/// names both clicks and who the right one speaks to.
/// </summary>
public partial class PlayerCharacter
{
    /// <summary>Set by Main: the left click opens the building's window; false = it has none (then its card shows).</summary>
    public Func<Building, bool> OpenBuilding { get; set; }
    /// <summary>Set by Main: the hero is near enough (or the research lets him) to open the building's window.</summary>
    public Func<Building, bool> CanOpenHere { get; set; }

    /// <summary>What a right click does with the thing under the mouse (Walk on bare ground; the cursor reads it).</summary>
    public ClickCommand HoverCommand { get; private set; } = ClickCommand.Walk;
    /// <summary>The enemy or foreign unit under the mouse, or null.</summary>
    public Unit HoverFoe { get; private set; }

    /// <summary>Who a right click speaks to now.</summary>
    public Commanded Who
    {
        get
        {
            var who = _view?.Units?.Commanded ?? default;
            return who.Hero && Ship != null ? new Commanded(0, Ships: 1) : who; // aboard he commands his ship
        }
    }

    // ---------------------------------------------------------------- right click

    /// <summary>
    /// The right click for the hero at a screen position. <paramref name="walkOnly"/> (Alt): he just walks there, whatever
    /// stands there; <paramref name="repairFirst"/> (Shift): a damaged building is repaired before anything else.
    /// </summary>
    public void Command(Vector2 screen, bool walkOnly = false, bool repairFirst = false)
    {
        if (_session == null) return;
        _hoverTimer = 0;
        if (!walkOnly)
        {
            if (_view.Units?.PickClicked(screen) is { } foe && CombatRules.IsHostile(foe))
            {
                StopPullSapling();
                if (_attackId != foe.Id) StartAttack(foe.Id);
                return;
            }
            StopAttack();
            if (WorldCommand?.Invoke(screen) == true) return;
            if (PickPile(screen) is { } pile)
            {
                StopPullSapling();
                if (_pileJob != pile) StartPickup(pile);
                return;
            }
            if (PickBuilding(screen) is { } b)
            {
                if (CommandBuilding(b, repairFirst)) return;
            }
            else if (PickNode(screen) is { } node)
            {
                StopPullSapling();
                StartGathering(node);
                return;
            }
            else if (PickSapling(screen) is { } sapling)
            {
                if (_pullId == null || !_pullId.Value.Equals(sapling)) StartPullSapling(sapling);
                return;
            }
            else if (!Swimming && Thirsty && PickWater(screen, out double wx, out double wz))
            {
                StopPullSapling();
                if (!StartDrinking(wx, wz)) return;
                _clickHeld = true;
                _repick = 0.4;
                return;
            }
        }
        StopAttack();
        StopCurrentJob();
        PickTarget(screen, true);
        _clickHeld = true;
        _repick = 0.15;
    }

    void StopCurrentJob()
    {
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        StopPullSapling();
    }

    /// <summary>False: nothing to do there, the click means the ground (walls and decks to walk on, gates, paths).</summary>
    bool CommandBuilding(Building b, bool repairFirst)
    {
        var def = BuildingDatabase.Get(b.Def);
        switch (CommandAt(b, repairFirst))
        {
            case ClickCommand.Enter:
                StopCurrentJob();
                return WalkIntoPortal(b);
            case ClickCommand.Walk when !BuildingUseRules.OpensWindow(def):
                return false;
            case ClickCommand.Repair when repairFirst:
                StopPullSapling();
                StartRepair(b);
                return true;
            default:
                StopPullSapling();
                StartUsing(b);
                return true;
        }
    }

    /// <summary>What the hero does at a building now.</summary>
    public ClickCommand CommandAt(Building b, bool repairFirst = false)
    {
        var def = BuildingDatabase.Get(b?.Def);
        var c = ClickCommands.HeroAt(b, def, VillageRules.LocalTeam, Thirsty, VillageRules.IsDropOff(def) && CarriesGoods(), repairFirst);
        // Up on a wall walk the click means where to walk, not the wall under his feet.
        return c == ClickCommand.Repair && !repairFirst && OnStructure && !BuildingUseRules.OpensWindow(def) ? ClickCommand.Walk : c;
    }

    bool Thirsty => _session?.NeedsEnabled != false && VitalsRules.HasRoom(_session?.Vitals?.Water ?? PlayerVitals.Max);

    /// <summary>Something "Alles einlagern" would take.</summary>
    bool CarriesGoods()
    {
        var inv = _session?.Inventory;
        for (int i = 0; inv != null && i < inv.SlotCount; i++)
            if (!inv[i].IsEmpty && (VillageRules.CanDeposit(inv[i].Item) || VillageRules.IsSpareTool(inv, i))) return true;
        return false;
    }

    // ---------------------------------------------------------------- left click: look at a thing

    Func<(string Title, string Facts, double X, double Z, float Height)?> _inspect;

    /// <summary>The thing whose card is open ("node:…", "unit:5"), or null.</summary>
    public string InspectKey { get; private set; }

    /// <summary>Title, facts and place of the inspected thing; null when there is none or it is gone (that closes it).</summary>
    public (string Title, string Facts, double X, double Z, float Height)? Inspected()
    {
        if (_inspect == null) return null;
        var now = _inspect();
        if (now == null) StopInspecting();
        return now;
    }

    public void StopInspecting()
    {
        _inspect = null;
        InspectKey = null;
    }

    /// <summary>Left click: opens the card of what is under the pointer. False = bare ground.</summary>
    public bool InspectAt(Vector2 screen)
    {
        StopInspecting();
        if (_session == null) return false;
        if (_view.Units?.PickClicked(screen) is { } unit)
        {
            long id = unit.Id;
            InspectKey = $"unit:{id}";
            _inspect = () => _session.Units.Get(id) is { } u ? (UnitTitle(u), UnitFacts(u), u.X, u.Z, 2.2f) : null;
        }
        else if (PickPile(screen) is { } pile)
        {
            InspectKey = $"pile:{pile.Id}";
            _inspect = () => _session.Piles.Get(pile.Id) is { } p ? (PileTitle(p, 12), "", p.X, p.Z, 1.2f) : null;
        }
        else if (RuinPick?.Invoke(screen) is { } ruin)
        {
            RuinUse?.Invoke(ruin); // its own window: rebuild or clear
            return true;
        }
        else if (PickBuilding(screen) is { } b)
        {
            if (WayRules.IsStrip(BuildingDatabase.Get(b.Def)) && b.Construction == null) return false; // paths and piers are ground
            long id = b.Id;
            InspectKey = $"building:{id}";
            _inspect = () =>
            {
                if (_session.Buildings.Get(id) is not { } now) return null;
                var f = now.GetFootprint();
                var (title, facts) = BuildingInfo(now);
                return (title, facts, f.CenterX, f.CenterZ, (BuildingDatabase.Get(now.Def)?.Height ?? 2f) + 0.4f);
            };
        }
        else if (PickNode(screen) is { } node)
        {
            InspectKey = NodeKey(node);
            _inspect = () => _field.IsPresent(node.Id) ? (node.Def.Name, NodeFacts(node), node.X, node.Z, 2.4f) : null;
        }
        else if (PickSapling(screen) is { } sapling)
        {
            InspectKey = $"sapling:{sapling}";
            _inspect = () => SaplingAt(sapling) is { } at ? (SaplingTitle(sapling), SaplingFacts(sapling), at.X, at.Z, at.H + 0.6f) : null;
        }
        return _inspect != null;
    }

    void DescribeRuin(Ruin ruin) => Describe($"ruin:{ruin.Id}", $"Ruine: {BuildingDatabase.Get(ruin.Of.Def)?.Name}", "",
        $"{RuinRules.TextRebuild} oder {RuinRules.TextClear.ToLowerInvariant()}", ClickCommand.Walk);

    static string NodeKey(ResourceNode node) => $"node:{node.Id}";

    // ---------------------------------------------------------------- hover hint

    /// <summary>
    /// The hint at the mouse: <paramref name="reason"/> why it does not work (then no right click line), what the left and
    /// the right click do, then the facts (left out while the card of the same thing is open).
    /// </summary>
    void Describe(string key, string title, string facts, string left, ClickCommand command, string verb = null, string reason = null)
    {
        var who = Who;
        if (who.ShipsOnly && command != ClickCommand.Board) command = ClickCommand.Sail;
        HoverTitle = title;
        HoverBlocked = reason != null;
        HoverCommand = command;
        if (_view?.Units?.HoverUnit is { } own && own.Team == _view.Units.LocalTeam && !InCave) left = "Figur auswählen"; // the figure stands in front
        var parts = new List<string>();
        if (reason != null) parts.Add(reason);
        if (!string.IsNullOrEmpty(left)) parts.Add($"{BindingLabel("select")}: {left}");
        if (reason == null && !InCave && command != ClickCommand.None && !(command == ClickCommand.Sail && !HoverWater))
            parts.Add(ClickCommands.Line(BindingLabel("command"), verb ?? ClickCommands.Verb(command, who.Hero), who));
        if (!string.IsNullOrEmpty(facts) && (key == null || key != InspectKey)) parts.Add(facts);
        HoverDetail = string.Join(" · ", parts.Where(p => p.Length > 0));
    }

    /// <summary>The right click line for hover texts of other parts ("Rechtsklick: Höhle betreten (Held)").</summary>
    public string CommandLine(string heroVerb)
    {
        var who = Who;
        return who.ShipsOnly ? "" : ClickCommands.Line(BindingLabel("command"), who.Hero ? heroVerb : ClickCommands.Verb(ClickCommand.Walk, false), who);
    }

    const string TextInspect = "Infos";
    static string TextShiftRepair => $"Umschalt + {BindingLabel("command")}: Reparieren";

    void DescribeNode(ResourceNode node)
    {
        var who = Who;
        bool gathers = who.Hero || who.Workers > 0;
        Describe(NodeKey(node), node.Def.Name, NodeFacts(node), InCave ? Capitalize(node.Def.Verb) : TextInspect,
            gathers ? ClickCommand.Gather : ClickCommand.Walk, gathers ? Capitalize(node.Def.Verb) : null, who.Hero ? BlockReason(node) : null);
    }

    /// <summary>Strikes left (each harvests one unit) and the yield: the per-unit drops plus the bonus at the end.</summary>
    string NodeFacts(ResourceNode node)
    {
        int units = (int)Math.Floor(_field.UnitsLeft(node));
        string yield = YieldText(node.Def, units);
        return $"{units}/{node.MaxUnits} Schläge" + (yield.Length > 0 ? $" · ergibt {yield}" : "");
    }

    static string UnitTitle(Unit u) => CombatRules.IsHostile(u) ? EnemyDatabase.Get(u.Kind)?.Name ?? "Gegner"
        : MilitaryRules.Get(u.Kind)?.Name ?? "Arbeiter";

    static string UnitFacts(Unit u) =>
        $"{Math.Max(0, Math.Ceiling(CombatRules.MaxHealth(u) - u.Damage)):0} / {Math.Ceiling(CombatRules.MaxHealth(u)):0} Leben" + (CombatRules.IsHostile(u) ? "" : " · fremder Clan");

    void DescribeFoe(Unit u)
    {
        bool attack = CombatRules.IsHostile(u) ? !Who.ShipsOnly : Who.Soldiers > 0;
        Describe($"unit:{u.Id}", UnitTitle(u), UnitFacts(u), TextInspect, attack ? ClickCommand.Attack : ClickCommand.Walk);
    }

    void DescribeWater(double x, double z)
    {
        HoverWater = true;
        HoverWaterPoint = (x, z);
        bool hero = Who.Hero, drink = hero && Thirsty && !Swimming;
        Describe(null, "Wasser", drink ? $"+{Mathf.RoundToInt(Balancing.Current.DrinkAmount)} Wasser" : hero && !Thirsty ? VitalsRules.TextNotThirsty : "", null,
            drink ? ClickCommand.Drink : ClickCommand.Walk, drink ? null : hero ? "Hinschwimmen" : null);
    }

    static string PileTitle(ItemPile pile, int max)
    {
        var parts = pile.Items.Where(e => e != null && !string.IsNullOrEmpty(e.Item) && e.Count > 0).Select(e => $"{e.Count} × {ItemDatabase.NameOf(e.Item)}").ToList();
        return parts.Count == 0 ? "Gegenstände" : string.Join(", ", parts.Take(max)) + (parts.Count > max ? " …" : "");
    }

    void DescribePile(ItemPile pile)
    {
        var who = Who;
        string reason = !who.Hero ? null : !AnyFits(pile) ? "Inventar voll" : InCave && Distance(pile.X, pile.Z) > CavePickupReach ? TextCaveCloser : null;
        Describe($"pile:{pile.Id}", PileTitle(pile, 3), "", InCave ? reason == null ? "Aufheben" : null : TextInspect,
            who.Hero ? ClickCommand.PickUp : who.Workers > 0 ? ClickCommand.Haul : ClickCommand.Walk, null, reason);
    }

    void DescribeSapling(ResourceId id)
    {
        bool hero = Who.Hero;
        Describe($"sapling:{id}", SaplingTitle(id), SaplingFacts(id), TextInspect, hero ? ClickCommand.Pull : ClickCommand.Walk, null,
            hero && Swimming ? Net.GameAuthority.TextInWater : null);
    }

    /// <summary>A building under the mouse, outside the tear-down tool.</summary>
    void DescribeUse(Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        var who = Who;
        var (title, facts) = BuildingInfo(b);
        bool window = HasWindow(b, def);
        string left = null;
        if (window)
        {
            left = HeroWorkRules.CanWork(def) || DefenseRules.IsTower(def) ? "Fenster öffnen" : BuildingUseRules.Noun(def) ?? "Fenster öffnen";
            if (CanOpenHere?.Invoke(b) == false) left += " (erst näher herangehen)";
        }
        else if (!WayRules.IsStrip(def) || b.Construction != null) left = TextInspect;
        var command = who.Units ? ClickCommands.UnitsAt(b, def, VillageRules.LocalTeam, who) : CommandAt(b);
        // Something else comes first here: Shift repairs.
        if (who.Hero && DefenseRules.NeedsRepair(b) && command is not (ClickCommand.Repair or ClickCommand.Build or ClickCommand.Demolish) && CommandAt(b, repairFirst: true) == ClickCommand.Repair)
            facts = string.IsNullOrEmpty(facts) ? TextShiftRepair : $"{TextShiftRepair} · {facts}";
        bool walksHere = command == ClickCommand.Walk && !BuildingUseRules.OpensWindow(def);
        Describe($"building:{b.Id}", title, facts, left, command, null, who.Hero && Swimming && !walksHere ? Net.GameAuthority.TextInWater : null);
    }

    /// <summary>A left click opens a window here: finished, not being torn down and not too damaged to work.</summary>
    public static bool HasWindow(Building b, BuildingDef def) =>
        b != null && b.Construction == null && !DemolishRules.Running(b) && !DefenseRules.Wrecked(b) && BuildingUseRules.OpensWindow(def);

    /// <summary>Name, state and facts of a building (hover hint and card).</summary>
    (string Title, string Facts) BuildingInfo(Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        string name = def?.Name ?? b.Def;
        const string helpers = "Arbeiter helfen, wenn „Bauen“ an ist";
        bool here = _buildSite == b.Id;
        string title, health = $"{name} – {(int)DefenseRules.Health(b)} / {(int)DefenseRules.MaxHealth(b)}";
        var facts = new List<string>();
        if (DemolishRules.Running(b))
        {
            title = $"{name} – {DemolishRules.TextBar} {(int)(DemolishRules.Progress(b, def) * 100)} %";
            if (here) facts.Add("Du reißt hier mit ab");
            facts.Add(helpers);
        }
        else if (b.Construction != null)
        {
            title = $"Baustelle: {name} – {(int)(VillageRules.Progress(b, def) * 100)} %";
            if (here) facts.Add("Du baust hier mit");
            facts.Add(helpers);
        }
        else if (b.Upgrade != null && !DefenseRules.HeroRepairs(b))
        {
            title = $"{name} – {UpgradeLines.StepText(b)} – {(int)(UpgradeRules.Progress(b, def) * 100)} %";
            if (here) facts.Add("Du baust hier mit");
            facts.Add(helpers);
        }
        else if (DefenseRules.Wrecked(b))
        {
            title = $"{name} – {DefenseRules.TextWrecked} ({(int)(DefenseRules.Fraction(b) * 100)} %)";
            facts.Add(here ? "Du reparierst" : "unter 20 % arbeitet es nicht");
        }
        else if (DefenseRules.IsTower(def))
        {
            title = health;
            facts.Add($"Schützen oben: {b.Garrison}");
        }
        else if (DefenseRules.HeroRepairs(b))
        {
            title = health;
            if (here) facts.Add("Du reparierst");
        }
        else if (HeroWorkRules.CanWork(def))
        {
            title = $"{name} – {BuildingUseRules.Verb(def)}";
            if (_wellDrinkId == b.Id) facts.Add("Du trinkst hier");
            else if (_heroWorkId == b.Id) facts.Add($"Du arbeitest hier mit ({HeroWorkRules.ActivityText(def.Id)})");
            else if (VillageRules.IsWell(def)) facts.Add("Arbeiter schöpfen Wasser ins Lager");
            facts.Add(BuildingRoleRules.VillageLabel);
            if (b.Def == FoodRules.Field && _session != null) facts.Add(FieldCareRules.StatusText(b, _session.Changes.Now, _session.Units?.All));
        }
        else if (UseVerb(def) is { } verb) title = $"{name} – {verb}";
        else
        {
            title = name;
            if (def?.Description is { Length: > 0 and <= 90 } d) facts.Add(d);
        }
        facts.Add(PowerInfo.Text(b, PowerView.Store?.All));
        if (b.Construction == null && DefenseRules.NeedsRepair(b) && !DefenseRules.HeroRepairs(b)) facts.Add($"beschädigt: {(int)(DefenseRules.Fraction(b) * 100)} %");
        return (title, string.Join(" · ", facts.Where(f => !string.IsNullOrEmpty(f))));
    }
}
