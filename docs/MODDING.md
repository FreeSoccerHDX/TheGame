# Modding – Daten-Mods

Stand: Version 0.8 (Roadmap-Stufe 5). Umgesetzt ist die erste Ebene aus Konzept 13.2: **Daten-Mods**.
Sie ändern nur Daten (JSON und Icons), keinen Programmcode.

## Wo Mods liegen

| Ort | Bedeutung |
|---|---|
| `%APPDATA%\ModularSandbox\mods\<mod-id>\` | Eigene Mods (derselbe Ordner wie `settings.json` und `Saves`) |
| `mods/<mod-id>/` im Spielordner | Mitgelieferte Mods (z. B. `mods/example/`) |
| `--mods=<Ordner>` | Ersetzt den eigenen Mod-Ordner (für Tests oder mehrere Mod-Sets) |

Gibt es dieselbe Mod-Id in beiden Ordnern, gilt die Fassung aus dem eigenen Ordner.
Mods werden einmal beim Spielstart geladen; nach Änderungen das Spiel neu starten.

## Aufbau einer Mod

```text
mods/example/
  mod.json               Pflicht: Id, Name, Version …
  data/items.json        optional, Format wie data/items.json
  data/resources.json    optional, Format wie data/resources.json
  data/recipes.json      optional, Format wie data/recipes.json (nur die Liste "recipes")
  data/buildings.json    optional, Format wie data/buildings.json
  data/entities.json     optional, Format wie data/entities.json
  data/ages.json         optional, Format wie data/ages.json (Zeitalter, 0.12)
  data/techs.json        optional, Format wie data/techs.json (Forschung, 0.12)
  icons/*.png            optional, Icons (128×128) für Gegenstände und Gebäude
```

### mod.json

```json
{
  "id": "example",
  "name": "Beispiel-Mod",
  "version": "1.0",
  "description": "Was die Mod macht.",
  "enabled": true
}
```

| Feld | Bedeutung |
|---|---|
| `id` | Pflicht. Buchstaben, Ziffern, `.`, `_`, `-` (höchstens 64 Zeichen). Bestimmt die Ladereihenfolge. |
| `name` | Anzeigename (Standard: die Id) |
| `version` | Versionstext (Standard `1.0`) |
| `description` | Kurzbeschreibung (Tooltip im Hauptmenü) |
| `enabled` | `false` schaltet die Mod aus, ohne sie zu löschen (Standard `true`) |

### Datendateien

Die Dateien haben genau das Format der gleichnamigen Dateien in `data/` (JSON mit Kommentaren und
nachgestellten Kommas, Feldnamen in camelCase; die Felder sind dort im Kopf jeder Datei beschrieben).
Erlaubt ist ein Objekt mit der Liste (`{"items": [...]}`) oder die Liste allein.

Regeln:

- **Neue Id** → der Eintrag kommt dazu.
- **Vorhandene Id** → der Eintrag der Mod ersetzt den des Spiels **vollständig** (alle Felder angeben).
- Mehrere Mods werden **nach Id sortiert** geladen; bei gleicher Eintrags-Id gewinnt die spätere Mod.
- Weitere Felder auf oberster Ebene (z. B. `handcraftMultiplier` in `recipes.json`) und `balancing.json`
  lassen sich (noch) nicht ändern.
- `icon`: Liegt die Datei im `icons/`-Ordner der Mod, wird sie von dort geladen; sonst wird sie wie
  bisher in `assets/icons/` des Spiels gesucht (so kann eine Mod auch vorhandene Icons nutzen).
- Gebäude mit unbekanntem `model` erscheinen als schlichter Quader in ihrer Grundfläche.

### Forschung und Zeitalter (0.12)

`ages.json` legt die Zeitalter in ihrer Reihenfolge fest (Siedlung → Dorf → Handwerk → Industrie);
jedes Team beginnt im ersten. Der Aufstieg kostet Rohstoffe aus dem Dorflager (`cost`, `village.food`
= Nahrung), dauert `seconds` Sekunden im Dorfzentrum (oder `building`) und kann Forschungen
(`requires`) und fertige Gebäude (`buildings`) voraussetzen. `techs.json` beschreibt die Forschungen:
Bereich (`area`: automation, logistics, combat, agriculture, exploration, magic), Zeitalter (`age`),
Forschungsgebäude (`building`, Standard Dorfzentrum), Kosten, Dauer, Voraussetzungen (`requires`,
Kreise werden beim Laden verworfen) und Wirkungen. Seit 0.15 hat jedes Forschungsgebäude (jedes
Gebäude, das in einem `building` vorkommt, plus das Dorfzentrum) eine eigene Seite im Forschungsfenster
und eine eigene Warteschlange: Dorfzentrum (Zeitalter, Verwaltung, Lager), Schule (Arbeiter), Kaserne
(Krieg und Verteidigung), Labor (Betriebe). Kosten zahlt zuerst das Dorflager, den Rest das Inventar
des Spielers, der die Forschung startet (Nahrung nur aus dem Lager); beim Abbrechen geht alles ins
Dorflager zurück.

Gebäude in `buildings.json` nennen ihr Zeitalter mit `"age": "age.village"` (ohne Angabe: erstes
Zeitalter) und benötigte Forschungen mit `"requires": ["tech.…"]`; eine Forschung kann mit
`"unlocks": ["building.…", "recipe.…"]` Gebäude oder Rezepte freischalten. Gesperrte Gebäude sind im
Baumenü ausgegraut („Benötigt: Zeitalter Dorf“), der Server lehnt sie ab.

Wirkungen sind Modifikatoren `{"modifier": "<Schlüssel>", "value": <Zahl>}`. Alle Werte eines
Schlüssels werden pro Team addiert (erforschte Forschungen und erreichte Zeitalter, die auch
`effects` haben dürfen); andere Regeln fragen die Summe mit `GameAuthority.Modifier(team, key)` bzw.
den Faktor `ModifierFactor(team, key)` = 1 + Summe / 100 ab. Eigene Schlüssel sind erlaubt
(sie wirken, sobald Code sie abfragt). Schlüssel des Spiels:

| Schlüssel | Einheit | Wirkung |
|---|---|---|
| `worker.carry` | + Gegenstände | Tragekraft der Arbeiter (Grundwert 10) |
| `worker.gatherSpeed` | + % | Sammelgeschwindigkeit der Arbeiter |
| `worker.gatherSpeed.tree`, `worker.gatherSpeed.rock` | + % | zusätzlich nur beim Holzfällen bzw. Steinabbau |
| `worker.moveSpeed` | + % | Laufgeschwindigkeit der Arbeiter |
| `build.speed` | + % | Baugeschwindigkeit auf Baustellen (Arbeiter und Held) |
| `storage.capacity` | + % | Lagerkapazität aller Lager (Dorfzentrum und jedes Lager, je Rohstoff und Nahrung) |
| `research.speed` | + % | Forschungs- und Aufstiegsgeschwindigkeit |
| `worker.trainSpeed` | + % | Ausbildungstempo neuer Arbeiter im Dorfzentrum (0.15) |
| `production.speed` | + % | Arbeitstempo von Mühle, Säge, Ofen und anderen Maschinen (0.15) |
| `tool.durability` | + % | Haltbarkeit der Werkzeuge von Arbeitern und Held (0.15) |
| `tower.range`, `tower.damage` | + % | Reichweite bzw. Pfeilschaden der Wachtürme (0.15) |
| `wall.health` | + % | Haltbarkeit von Palisaden, Toren und Türmen (Schaden ÷ Faktor) (0.15) |
| `hero.damage` | + % | Waffenschaden des Helden (0.15) |

### Attribute, Modifikatoren und Runen (0.16)

`attributes.json` beschreibt die Werte des Helden (und zur Erklärung die Forschungswerte des Dorfs):
`id`, deutscher `name`, `description`, `target` (`hero`/`worker`), `unit`, `base`, `min`/`max`, `integer`,
`decimals` und optional `techKey` (ein Forschungsschlüssel wie `hero.damage`, der als Quelle mitzählt). Jeder
Endwert entsteht in derselben Pipeline (Regelvertrag 2.0, Konzept 11.2): (Grundwert + feste Boni) ×
(1 + Prozentsumme, mindestens −90 %) × Sonderfaktoren → Grenzen → Extras → Override → Rundung. Das
Heldenfenster (Taste K) zeigt zu jedem Wert die Rechnung mit allen Quellen.

Runen sind Gegenstände mit `"category": "rune"` in `items.json`; ihre Wirkung steht in `runes.json`:
`{"item": …, "rarity": "common|rare|epic", "tier": 1, "stacking": {…}, "modifiers": [{"attribute": "hero.damage",
"op": "percent", "value": 15}]}`. Operationen: `flat`, `percent`, `multiply`, `override_base`, `extra`,
`extra_free`, `override_final`. Stapelung (`mode`): `unlimited`, `limited` (`count`), `diminishing` (`factor`,
z. B. 0,5 → 100 %, 50 %, 25 %), `highest`; `group` lässt verschiedene Runen eine Gruppe teilen (ohne Angabe
gilt `limited` mit 1 pro Rune). `slots` legt die Runenplätze des Helden fest, `drops` die Fundchance bei
Gegnern (`{"wolf": {"chance": 0.04, "tier": 1}}`). Der Server prüft das Einsetzen; Werte schickt nie ein Client.

### Erfahrung, Skillbäume, Ausrüstung und Fähigkeiten (0.16)

`skills.json` legt die Stufen (`levels`: `maxLevel`, `firstLevelXp`, `growth`, `pointsPerLevel`), die Erfahrung
(`xp`: `kill` je Gegnerart, `killDefault`, `buildStrike`, `buildFinished`, `heroWork`, `research`), die Kosten von
„Skills zurücksetzen" (`resetCost`, aus dem Dorflager, `village.food` = Nahrung), die Skillbäume (`trees`) und die
Fähigkeiten (`abilities`) fest. Ein Knoten hat `id`, `name`, `description`, `row`, `cost`, `requires` (Knoten-Ids),
`minLevel`, `modifiers` (wie bei Runen) und optional `ability`. Fähigkeiten: `id` (`warcry` = Kampfschrei, `whirl` =
Wirbelschlag), `key` (1 oder 2), `icon`, `cooldown`, `duration`, `radius`, `value`.

Ausrüstung sind Gegenstände mit `"category": "equipment"` in `items.json`; Platz und Wirkung stehen in
`equipment.json`: `slots` (`head` Kopf, `body` Körper, `amulet` Amulett) und `items`
(`{"item": …, "slot": "head", "modifiers": [ … ]}`). Die Waffe ist kein Platz: Der Held kämpft immer mit der besten
Waffe im Inventar. Skills und Ausrüstung wirken als eigene Quellen in derselben Pipeline wie Forschung und Runen;
der Server prüft Lernen, Anlegen und Abklingzeiten.

### Fehler und Warnungen

Fehler stoppen das Spiel nicht: Eine Mod ohne gültige `mod.json` wird übersprungen, eine kaputte
Datendatei ebenso, einzelne Einträge ohne Id werden ausgelassen. Unbekannte Gegenstände in Rezepten,
Drops oder Baukosten meldet das Spiel wie bei den eigenen Daten (ein Gebäude mit unbekannten Kosten
wird ausgelassen). Alle Warnungen stehen im Log (`[mods] …`, `[data] …`), ihre Anzahl im
Debug-Fenster (F2) und die ersten im Tooltip der Mod-Zeile im Hauptmenü.

## Mehrspieler

Der Server schickt beim Beitreten seine Mod-Liste mit (Id, Version und Prüfsumme des Inhalts der
Datendateien). Weicht die Liste des Clients ab, bricht der Client den Beitritt mit einer Meldung ab,
z. B. „Mods passen nicht zum Server: dir fehlt „Beispiel-Mod 1.0““. Icons gehören nicht zur Prüfsumme.

## Beispiel-Mod

`mods/example/` liegt dem Spiel bei und zeigt alle Teile:

- `item.stone_slab` **Steinplatte** mit eigenem Icon,
- `recipe.stone_slab`: 2 Stein → 1 Steinplatte, von Hand,
- `building.stone_bench` **Steinbank** (2 Steinplatten) im Baumenü.

Zum Ausschalten in `mods/example/mod.json` `"enabled": false` setzen.

## Ausblick

Asset-Mods (Modelle, Sounds), Regel-Mods und Skript-Mods mit Hooks folgen in späteren Phasen
(Konzept 13.2/13.3). Der Eventbus (`GameEvents.Bus`), über den die Regeln schon heute Ereignisse wie
„Baum gefällt“, „Gegenstand hergestellt“ oder „Gebäude gebaut“ melden, ist die Grundlage dafür.
