using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.46: the status lines of a Bohrturm in the building window: what it drills, how fast, why it stands still.
public partial class WorkplaceSection
{
    string DrillStatus(Building b, BuildingDef def)
    {
        var (kind, richness) = MineRules.Vein(def.Mine, 0, b, def);
        int team = VillageRules.TeamOf(b);
        double Mod(string key) => _session?.Tech?.Modifier(team, key) ?? 0;
        double rate = DrillRules.PerMinute(def.Mine, kind, richness) * UpgradeRules.WorkerSlots(b, def) * TechRules.Factor(Mod(DrillRules.KeySpeed))
            * TechRules.Factor(Mod(TechRules.KeyGather) + Mod(TechRules.KeyGather + ".rock")) * (b.Food?.Working == true ? Net.PowerRules.SpeedFactor(b.Power) : 1);
        string state = b.OreLeft <= 0 ? DrillRules.TextEmpty
            : b.Drilling ? "Bohrt" : TransportRules.FullOutput(b, def) != null ? TransportRules.TextOutputFull : "Wartet auf Arbeiter";
        string text = $"{state} – {DrillRules.SiteText(kind, richness, rate)} (voll besetzt)";
        return b.OreLeft > 0 ? $"{text}\n{DepositRules.LeftText(b.OreLeft)}" : text;
    }
}
