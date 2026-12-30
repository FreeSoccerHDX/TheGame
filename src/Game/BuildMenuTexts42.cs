using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.42 (agent C, playtest): the build menu says only what a building is for, in one short sentence; the cost stands on
// the card and in its tooltip. The long description (buildings.json "description") stays for the help and other places.

/// <summary>One short sentence per building for the build menu.</summary>
public static class BuildMenuTexts
{
    static readonly Dictionary<string, string> Short = new()
    {
        ["building.chest"] = "Deine Kiste mit 12 Fächern.",
        ["building.workbench"] = "Werkzeuge und Bauteile herstellen.",
        ["building.campfire"] = "Licht, Wärme und Essen kochen.",
        ["building.platform"] = "Eine Ebene höher bauen.",
        ["building.stairs"] = "Hinauf auf Plattform oder Mauer.",
        ["building.furnace"] = "Ziegel, Holzkohle und Eisen brennen.",
        ["building.saw"] = "Holz zu Brettern sägen.",
        ["building.water_wheel"] = "Strom aus Wasser (20 kW).",
        ["building.burner_generator"] = "Strom aus Brennstoff (16 kW).",
        ["building.power_pole"] = "Verbindet Strom im Umkreis von 8 m.",
        ["building.power_pylon"] = "Verbindet Masten bis 20 m weit.",
        ["building.lamp"] = "Leuchtet nachts mit Strom.",
        ["building.town_center"] = "Herz des Dorfes: Arbeiter, Lager, Wohnraum.",
        ["building.storehouse"] = "Abgabestelle und mehr Lagerplatz.",
        ["building.house"] = "Platz für 5 Arbeiter, ausbaubar bis 9.",
        ["building.longhouse"] = "Wohnraum für 14 Arbeiter, ausbaubar.",
        ["building.stone_house"] = "Wohnraum für 18 Arbeiter, ausbaubar.",
        ["building.tenement"] = "Wohnraum für 30 Arbeiter, ausbaubar.", // 0.46
        ["building.apartment_block"] = "Wohnraum für 60 Arbeiter, ausbaubar.",
        ["building.school"] = "Forschung für deine Arbeiter.",
        ["building.field"] = "Ein Bauer baut Getreide an.",
        ["building.mill"] = "Getreide zu Brot.",
        ["building.fisher"] = "Fischer fangen Fisch.",
        ["building.hunter"] = "Der Jäger bringt Fleisch.",
        ["building.gatherer"] = "Der Sammler pflückt Äpfel.",
        ["building.forester"] = "Pflanzt neue Bäume.",
        ["building.woodcutter_hut"] = "Holzfäller fällen Bäume im Bereich.",
        ["building.mine"] = "Stein und Erz aus dem Berg.",
        ["building.drone_port"] = "Drohnen tragen Waren, später bauen sie auch (Strom nötig).", // 0.46
        ["building.drill"] = "Bohrt nach Erz oder Stein.", // 0.46
        ["building.well"] = "Wasser für Dorf und Held.",
        ["building.greenhouse"] = "Äpfel zu jeder Jahreszeit (40 kW Strom).", // 0.49
        ["building.pasture"] = "Schafe für Wolle und Fleisch.",
        ["building.coop"] = "Hühner legen Eier.",
        ["building.ramp"] = "Ein Weg den Hang hinauf.",
        ["building.stone_ramp"] = "Steilere Rampe aus Stein.",
        ["building.stone_stairs"] = "Kurze, steile Treppe aus Stein.",
        ["building.path"] = "25 % schneller laufen.",
        ["building.level_site"] = "Boden einebnen, heben oder senken.",
        ["building.waypoint"] = "Markiert einen Ort auf der Karte.",
        ["building.palisade"] = "Holzwall gegen Feinde.",
        ["building.wattle_fence"] = "Billiger, schwacher Zaun.",
        ["building.gate"] = "Tor in der Palisade.",
        ["building.watchtower"] = "Ein Bogenschütze verteidigt.",
        ["building.stone_wall"] = "Starke Mauer, oben begehbar.",
        ["building.stone_gate"] = "Tor in der Steinmauer.",
        ["building.stone_tower"] = "Zwei Bogenschützen verteidigen.",
        ["building.cannon_tower"] = "Langsam, sehr hart, trifft mehrere.",
        ["building.tesla_tower"] = "Blitz springt über. Braucht Strom (30 kW).",
        ["building.barracks"] = "Krieger, Speerträger und Belagerungsgeräte.",
        ["building.archery_range"] = "Bogenschützen, Armbrüste und Kampfdrohnen.",
        ["building.stable"] = "Bildet Reiter aus.",
        ["building.castle"] = "Bildet Ritter aus, sechs Schützen verteidigen.",
        ["building.war_academy"] = "Forschung für Krieg und Verteidigung.",
        ["building.laboratory"] = "Forschung für Betriebe.",
        ["building.toolmaker"] = "Werkzeug für die Arbeiter.",
        ["building.sawmill"] = "Arbeiter sägen Bretter.",
        ["building.steam_engine"] = "Viel Strom aus Brennstoff (50 kW).",
        ["building.power_plant"] = "Strom für die ganze Stadt (250 kW).",
        ["building.weapon_bench"] = "Waffen für deinen Helden.",
        ["building.weapon_smith"] = "Waffen für deine Truppen.",
        ["building.charcoal_kiln"] = "Holz zu Holzkohle.",
        ["building.smelter"] = "Eisenerz zu Eisenbarren.",
        ["building.brickworks"] = "Stein zu Steinziegeln.", // 0.45
        ["building.weaving_mill"] = "Wolle zu Tuch.",
        ["building.mechanics_workshop"] = "Eisen zu Zahnrädern.", // 0.46
        ["building.blast_furnace"] = "Eisen zu Stahl.",
        ["building.factory"] = "Fertigt in Serie.",
        ["building.portal"] = "Reisen zwischen deinen Portalen.",
        ["building.wonder"] = "Das Wunder deines Clans, in fünf Abschnitten.",
        ["building.harbour"] = "Baut Schiffe.",
        ["building.pier"] = "Steg ins Wasser, Schiffe legen an.",
    };

    /// <summary>The short line of a building: its own, a decoration "Zierde.", else the first sentence of its description.</summary>
    public static string Of(BuildingDef def)
    {
        if (def == null) return "";
        if (Short.TryGetValue(def.Id, out var s)) return s;
        if (def.Id.StartsWith("building.deco_", System.StringComparison.Ordinal)) return "Zierde.";
        return FirstSentence(def.Description);
    }

    /// <summary>Text up to the first ". ", "! " or line break (the whole text when there is none).</summary>
    public static string FirstSentence(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        text = text.Trim();
        int cut = text.Length;
        foreach (var end in new[] { ". ", "! ", "\n" })
        {
            int at = text.IndexOf(end, System.StringComparison.Ordinal);
            if (at >= 0 && at + 1 < cut) cut = at + 1;
        }
        return text[..cut].Trim();
    }
}
