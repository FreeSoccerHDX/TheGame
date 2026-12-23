# Modding – Daten-Mods

Stand: Version 0.8 (Roadmap-Stufe 5). Umgesetzt ist die erste Ebene aus Konzept 13.2: **Daten-Mods**.
Sie ändern nur Daten (JSON und Icons), keinen Programmcode.

## Wo Mods liegen

| Ort | Bedeutung |
|---|---|
| `%APPDATA%\Gnomeworks\mods\<mod-id>\` | Eigene Mods (derselbe Ordner wie `settings.json` und `Saves`) |
| `mods/<mod-id>/` im Spielordner | Mitgelieferte Mods (z. B. `mods/example/`) |
| `--mods=<Ordner>` | Ersetzt den eigenen Mod-Ordner (für Tests oder mehrere Mod-Sets) |

Gibt es dieselbe Mod-Id in beiden Ordnern, gilt die Fassung aus dem eigenen Ordner.
Mods werden einmal beim Spielstart geladen; nach Änderungen das Spiel neu starten. *(0.18: new or changed mod folders are found at game start; switching mods on/off and their order is done in the mod manager and applies when a world starts.)*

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
  data/wiki.json         optional, Hilfe-Einträge (Liste "wiki", Ersetzen per id; 0.42) – Gebäude und Gegenstände
                         der Mod bekommen ihren Eintrag von selbst
  icons/*.png            optional, Icons (128×128) für Gegenstände und Gebäude
```

### mod.json

*(0.18: this section is in English.)* Only `id` is required. Every field added in 0.18 is optional, so
mods written for older versions load unchanged.

```json
{
  "id": "test.chain.addon",
  "name": "Kette: Erweiterung",
  "version": "1.0.0",
  "description": "Needs the base mod and builds a test gearbox from its gear.",
  "enabled": true,

  "author": "Testteam",
  "gameVersion": ">=0.18",
  "dependencies": { "test.chain.base": "^1.2" },
  "optionalDependencies": { "example": ">=1.0" },
  "conflicts": { "test.rival": "*" },
  "loadBefore": [ "some.other.mod" ],
  "loadAfter": [ "example" ]
}
```

| Field | Since | Meaning |
|---|---|---|
| `id` | 0.8 | Required. Letters, digits, `.`, `_`, `-` (at most 64 characters). Never rename it: worlds and servers refer to it. |
| `name` | 0.8 | Display name (default: the id). |
| `version` | 0.8 | Semantic version `major.minor.patch` (`1.0` = `1.0.0`, `1.2.0-beta` is a pre-release). Other text still loads, but version checks against this mod then fail (warning). Default `1.0`. |
| `description` | 0.8 | Short German description (mod manager, menu tooltip). |
| `enabled` | 0.8 | Default state: `false` keeps a newly installed mod off until the player switches it on in the mod manager. Default `true`. |
| `author` | 0.18 | Shown in the mod manager. |
| `gameVersion` | 0.18 | Version range of the game the mod works with, e.g. `">=0.18"`. A mismatch is an error (the mod is not loaded). |
| `dependencies` | 0.18 | Mods that must be installed, switched on and in the given version range. They always load first. |
| `optionalDependencies` | 0.18 | Mods that load first *if* they are switched on; a version outside the range is only a warning. |
| `conflicts` | 0.18 | Mods (with a range, `"*"` = any version) this mod cannot run with. If both are on, the mod that declares the conflict is not loaded. |
| `loadBefore`, `loadAfter` | 0.18 | Load order hints (lists of mod ids). Ignored, with a warning, when they contradict a dependency. |

`dependencies`, `optionalDependencies` and `conflicts` accept an object `{"mod-id": "range"}`, a list of
strings (`"mod-id"`, `"mod-id@>=1.0"`, `"mod-id >=1.0"`) or a list of objects `{"id": ..., "version": ...}`.

**Version ranges:** `*` or empty = any version; `>=1.2`, `>1.2`, `<=2`, `<2`, `=1.2.3`; `^1.2` = same major
version (for `0.x`: same minor), `~1.2` = same minor version; a bare version `1.2` means *at least 1.2*.
Several comparators separated by spaces or commas must all hold (`>=1.0 <2.0`), `||` separates alternatives.

### Load order and checks (0.18)

The resolver (`src/Game/ModResolver.cs`) decides which of the switched-on mods load:

1. `mod.json` must be valid JSON with a valid id; otherwise the mod shows **Fehler** with the line, e.g.
   „mod.json ist kein gültiges JSON (Zeile 4, Zeichen 3)“.
2. `gameVersion` must contain the running game version.
3. Every dependency must be installed („Fehlende Abhängigkeit“), in range („Falsche Version: … ist 1.0.0,
   benötigt wird ^2.0“), switched on („… ist deaktiviert“) and loadable itself („… hat Fehler“). This cascades:
   a mod whose dependency fails fails too.
4. Conflicts („Konflikt: verträgt sich nicht mit …“) and dependency cycles („Abhängigkeitskreis: a → b → a“).
5. The load order is topological: dependencies, then optional dependencies and `loadBefore`/`loadAfter`
   hints; ties follow the order the player set in the mod manager, then the id (so mods without hints load
   by id, as before 0.18). Later mods win when two mods change the same entry.

Messages point to the file and line (`mod.json:8`). Problems never stop the game: a mod that fails is
simply not loaded.

**Data check.** The data files of every loaded mod are checked against the known formats of the game's data
files: broken JSON (error, the file is skipped, with line and column), entries without `id` (error, entry
skipped), missing required fields (`name`; `outputs` for recipes; `title` for events; warning), and
references to ids that neither the game nor a loaded mod defines (warning, with the line), e.g. unknown items
in `cost`, `inputs`, `outputs`, `perUnit`, `onDepleted`, `workerCost`, unknown ages/techs in `age` and
`requires`, unknown buildings/recipes in `unlocks`, unknown events in `next`. Ids starting with `village.`
(stockpile goods such as `village.food`) are always known. A mod with data problems stays active; the mod
manager shows „aktiv · 2 Warnungen“.

### Mod manager (0.18)

Main menu → **Mods** (and „Neue Welt“ → **Mods wählen …**) opens the mod manager: every installed mod with
name, version, author, id, origin and status (**aktiv**, **deaktiviert**, **Fehler**), a switch, ▲/▼ to change
the load order, and for the selected mod its description, dependency tree and all messages with file and
line. „Mod-Ordner öffnen“ opens the user mods folder (created if missing).

„Gilt für“ selects what is edited:

- **Standard** – the default profile (`<settings>.mods.json` next to `settings.json`, e.g.
  `%APPDATA%\Gnomeworks\settings.mods.json`). It is used for new worlds, for worlds without their own
  selection and when joining a server. Mods not listed in it follow their `enabled` field.
- **Welt: …** – a saved world's own selection (`mods.json` in the world folder, written when the world is
  created). Mods installed later stay off in that world until switched on.

Changes take effect when a world starts: if its mods differ from the loaded ones, the game data is loaded
again. Items and buildings of a mod that is switched off stay in the save but are not shown while it is off.

### Datendateien

Die Dateien haben genau das Format der gleichnamigen Dateien in `data/` (JSON mit Kommentaren und
nachgestellten Kommas, Feldnamen in camelCase; die Felder sind dort im Kopf jeder Datei beschrieben).
Erlaubt ist ein Objekt mit der Liste (`{"items": [...]}`) oder die Liste allein.

Regeln:

- **Neue Id** → der Eintrag kommt dazu.
- **Vorhandene Id** → der Eintrag der Mod ersetzt den des Spiels **vollständig** (alle Felder angeben).
- Mehrere Mods werden in der Ladereihenfolge geladen (0.18: Abhängigkeiten zuerst, sonst die Reihenfolge aus dem Mod-Manager, dann nach Id); bei gleicher Eintrags-Id gewinnt die spätere Mod.
- Weitere Felder auf oberster Ebene (z. B. `handcraftMultiplier` in `recipes.json`) und `balancing.json`
  lassen sich (noch) nicht ändern.
- `icon`: Liegt die Datei im `icons/`-Ordner der Mod, wird sie von dort geladen; sonst wird sie wie
  bisher in `assets/icons/` des Spiels gesucht (so kann eine Mod auch vorhandene Icons nutzen).
- Gebäude mit unbekanntem `model` erscheinen als schlichter Quader in ihrer Grundfläche.

### Forschung und Zeitalter (0.12)

`ages.json` legt die Zeitalter in ihrer Reihenfolge fest (Siedlung → Dorf → Handwerk →
Eisenzeit → Ritterzeit → Gildenzeit → Industrie, 0.45);
jedes Team beginnt im ersten. Der Aufstieg kostet Rohstoffe aus dem Dorflager (`cost`, `village.food`
= Nahrung), dauert `seconds` Sekunden im Dorfzentrum (oder `building`) und kann Forschungen
(`requires`) und fertige Gebäude (`buildings`: alle, `buildingsAny`: eines davon, 0.49) voraussetzen. Er
läuft in einer eigenen Warteschlange neben den Forschungen des Gebäudes (0.49). `techs.json` beschreibt die Forschungen:
Bereich (`area`: automation, logistics, combat, agriculture, exploration, magic), Zeitalter (`age`),
Forschungsgebäude (`building`, Standard Dorfzentrum), Kosten, Dauer, Voraussetzungen (`requires`,
Kreise werden beim Laden verworfen) und Wirkungen. Seit 0.15 hat jedes Forschungsgebäude (jedes
Gebäude, das in einem `building` vorkommt, plus das Dorfzentrum) eine eigene Seite im Forschungsfenster
und eine eigene Warteschlange: Dorfzentrum (Zeitalter, Verwaltung, Lager), Schule (Arbeiter), Kaserne
(Krieg und Verteidigung), Labor (Betriebe). Kosten zahlt zuerst das Dorflager, den Rest das Inventar
des Spielers, der die Forschung startet (Nahrung nur aus dem Lager); beim Abbrechen geht alles ins
Dorflager zurück.
Seit 0.31 gehört jede Forschung genau einem Gebäude: Sie erscheint nur in dessen Forschungsfenster
(Reiter „Stufe 1“, „Stufe 2“ … je Zeitalter) und der Server lehnt einen Forschungsbefehl ab, der ein
Gebäude eines anderen Typs nennt. Ins Dorfzentrum gehören nur die Zeitalter und allgemeine
Forschungen; Mods setzen `building` für ihre Forschungen genauso.

Gebäude in `buildings.json` nennen ihr Zeitalter mit `"age": "age.village"` (ohne Angabe: erstes
Zeitalter) und benötigte Forschungen mit `"requires": ["tech.…"]`; eine Forschung kann mit
`"unlocks": ["building.…", "recipe.…", "item.…"]` Gebäude, Rezepte oder Hämmer des Werkzeugmachers (`toolClass` „hammer“) freischalten. Gesperrte Gebäude sind im
Baumenü ausgegraut („Benötigt: Zeitalter Dorf“), der Server lehnt sie ab.

Mauern und begehbare Teile (0.14, 0.37, 0.40): `"defense": { "kind": "wall", "tier": 1 }` macht ein Gebäude zur
Mauer (gezogene Linie; höhere Stufen ersetzen niedrigere), `"way": { "kind": "walkway" }` macht ihre Oberseite
begehbar. `"way": { "kind": "passage" }` (0.40, Steintor und Steinturm) lässt den Weg auf der Mauer über ein Tor oder
durch einen Turm weiterlaufen. `"replacedBy": "building.…"` (0.40) nimmt einen alten Typ aus dem Baumenü: Die Id
bleibt gültig, gebaut wird der Nachfolger. So ist `building.wall_walk` („Steinmauer mit Wehrgang“ bis 0.39) seit 0.40
nur noch ein anderer Name für die Steinmauer `building.stone_wall`; Mods und Skripte mit der alten Id laufen weiter.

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
| `storage.levels` | + Stufen | 0.36: schaltet Ausbaustufen „Lagerplatz“ frei (jedes Lager einzeln, +50 % je Stufe, höchstens 4); die Lagerforschungen des Grundspiels geben je +1 |
| `research.speed` | + % | Forschungs- und Aufstiegsgeschwindigkeit |
| `worker.trainSpeed` | + % | Ausbildungstempo neuer Arbeiter im Dorfzentrum (0.15) |
| `production.speed` | + % | Arbeitstempo von Mühle, Säge, Ofen und anderen Maschinen (0.15) |
| `field.yield` | + % | 0.49: Getreide je Ernte eines Feldes (Grundwert 20) |
| `tool.durability` | + % | Haltbarkeit der Werkzeuge von Arbeitern und Held (0.15) |
| `tower.range`, `tower.damage` | + % | Reichweite bzw. Pfeilschaden der Wachtürme (0.15) |
| `wall.health` | + % | Haltbarkeit von Palisaden, Toren und Türmen (Schaden ÷ Faktor) (0.15) |
| `hero.damage` | + % | Waffenschaden des Helden (0.15) |
| `drone.carry`, `drone.build`, `drone.net` | Schalter (> 0) | 0.46: Drohnen tragen, bauen und reparieren, geben Waren an andere Häfen weiter |
| `drill.speed` | + % | 0.46: Tempo der Bohrtürme |
| `drill.survey`, `drill.gold` | Schalter (> 0) | 0.46: Bohrtürme abseits von Felswänden (nur erkundet) bzw. an Goldvorkommen |
| `deposit.refresh` | % je Stunde | 0.46: angegriffene Vorkommen im erkundeten Gebiet wachsen nach |
| `transport.cart` | + % | 0.45: Mehrladung eines Trägers mit Handkarren (200 = dreifach, höchstens zehnfach); erst ab > 0 werden Karren gebaut und genommen |
| `portal.fee`, `portal.range` | ± % | 0.37: Reisekosten der Portale (negativ = billiger, höchstens bis 20 %) bzw. ihre Reichweite (Grund 400 m) |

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

*(0.18)* The list is in load order and also compared by order. The refusal names the exact mod, the
version the server needs and the version present, e.g. „Mods passen nicht zum Server: „Beispiel-Mod“
(example): Server braucht Version 1.0, bei dir ist Version 0.9 aktiv.“ Other cases: „bei dir nicht
installiert“, „installiert, aber deaktiviert – im Mod-Manager aktivieren“, „gleiche Version, aber anderer
Inhalt“, „der Server nutzt diese Mod nicht – im Mod-Manager deaktivieren“, „andere Ladereihenfolge“. A client
joins with its default profile (Standard); the server uses the selection of its world.

## Beispiel-Mod

`mods/example/` liegt dem Spiel bei und zeigt alle Teile:

- `item.stone_slab` **Steinplatte** mit eigenem Icon,
- `recipe.stone_slab`: 2 Stein → 1 Steinplatte, von Hand,
- `building.stone_bench` **Steinbank** (2 Steinplatten) im Baumenü.

Zum Ausschalten in `mods/example/mod.json` `"enabled": false` setzen.

*(0.18)* Test mods for the mod manager are in `tools/testmods/` (not loaded by the game; copy a folder into
the user mods folder to try one): `chain_base` + `chain_addon` (a dependency chain with a load hint),
`conflict_rival` (a conflict), `broken_json` (invalid `mod.json`) and `broken_data` (data with a missing name
and an unknown item).
## Asset packs (0.18, roadmap stage 45)

A mod can ship its own assets next to (or instead of) data files: icons, textures, sounds, music and
simple 3D models. They are plain files loaded at runtime (no Godot import step): images with
`Image.LoadFromFile`, sounds with `AudioStreamOggVorbis`/`AudioStreamWav.LoadFromFile`, models with
`GltfDocument`. Mods without assets are not affected.

### Layout

```text
mymod/
  mod.json
  data/buildings.json          optional, may reference the pack's models and icons
  assets/                      mirrors the game's res://assets/ folder
    icons/flint.png            replaces assets/icons/flint.png of the game (override by path)
    icons/my_hut.png           a new icon ("icon": "my_hut.png" in data files)
    textures/ground_00_gras.png  replaces a terrain texture
    textures/buildings/building.workbench.png  laid over the workbench model (override by id)
    audio/sfx/chop_wood.ogg    replaces the whole chop_wood sound set (also chop_wood_1.ogg, _2 … as variants)
    audio/music/explore.ogg    replaces the title piece; the other calm pieces: music_day_1..3, music_night_1..2, music_late_1..2
    models/my_hut.glb          model for a building with "model": "my_hut" (or id building.my_hut)
```

| Kind | Formats | Used for |
|---|---|---|
| Images | `.png`, `.jpg`, `.jpeg`, `.webp` | item and building icons (128×128), terrain textures, building textures |
| Sounds | `.ogg`, `.wav` (16-bit PCM) | sound effects (`audio/sfx/<id>`), music and ambience (`audio/music/…`; calm pieces play once with pauses between them, `music_danger` and `music_cave` loop) |
| Models | `.glb`, `.gltf` (with embedded or relative buffers) | building models |

A file replaces the game file with the same path; the extension may differ within the same kind (an
`.ogg` replaces a `.wav`, a `.jpg` a `.png`). Sound ids are the names in `assets/audio/sfx/` (e.g.
`chop_wood`, `mine_rock`, `build_place`). The game sets the level of every sound itself (`src/Game/AudioMix49.cs`) and
expects files of about -22 dB(A) in their loudest 125 ms; `tools/check_audio.py <audio folder>` measures WAV files. Models follow the building conventions: origin at the centre
of the footprint on the ground, 1 unit = 1 m, front (door) towards −Z. Without a pack model a building
keeps its procedural model; a new building without any model is a plain box.

### Optional "assets" section in mod.json

```json
{
  "id": "asset_example",
  "name": "Asset-Beispiel",
  "version": "1.0",
  "assets": {
    "version": "1.0",
    "icons":    { "item.flint": "icons/flint_blue.png" },
    "sounds":   { "chop_wood": "audio/chop.ogg" },
    "models":   { "building.workbench": "models/bench.glb" },
    "textures": { "building.chest": "textures/chest_wood.png" }
  }
}
```

| Field | Meaning |
|---|---|
| `assets.version` | Version of the asset pack (default: the mod's `version`) |
| `assets.icons` | Item or building id → image (override by id) |
| `assets.sounds` | Sound id → sound file (replaces the whole set of that id) |
| `assets.models` | Building id or `model` value → `.glb`/`.gltf` |
| `assets.textures` | Building id → image laid over the building's model (triplanar) |

Paths in the maps are relative to the mod's `assets/` folder. Per pack an id map entry wins over a
path match. All fields are optional; a mod with only an `assets/` folder is a pack, too.

### Load order and fallback

Packs follow the mod load order: a later mod wins over an earlier one, the game's own asset comes last.
A missing, unreadable or broken file (wrong format, no meshes, bad magic bytes) is never fatal: the
game logs a German warning such as „Asset-Paket „Asset-Beispiel“: assets/icons/flint.png (Icon
item.flint) kann nicht geladen werden – Standard wird verwendet“ and uses the next pack's file or its
own asset. Map entries that name a missing file and files of unknown kinds are warned when the mods
load. Files larger than 32 MB are ignored. Warnings appear in the log (`[mods] …`), in the debug
window (F2) and in the tooltip of the mod line in the main menu.

### Versions, hashes and multiplayer

Every pack has a version and a content hash: SHA-256 over the pack version, the id maps and every file
(path, size, bytes), first 12 hex digits (`[mods] assets: 1 packs (asset_example 1.0 [3e02fffad12b])`
in the log). The server sends its packs with the world snapshot; a client whose packs differ
(missing, extra, other version or other content) is refused with a German message that names the
pack and both versions, e.g. „Asset-Pakete passen nicht zum Server: „Asset-Beispiel“: Server Version
1.0 [3e02fffad12b], du Version 1.1 [9a0c…]“. Unlike the data hash, the asset hash includes every
file, so both sides must have byte-identical packs. Old servers send no packs; that matches a client
without packs.

### Example pack and tests

`tools/testmods_assets/asset_example/` (generated by `tools/generate_asset_example.py`) overrides the flint
icon (blue gem), adds the building **Moos-Hütte** (`building.asset_hut`, „Deko“) with a glb model and
icon, and replaces the chopping sound with an ogg through `assets.sounds`. It is not bundled with the
game: copy it to your mods folder to try it, or start the game with `--mods-extra=<folder>` (adds a
folder of mods next to the bundled and own ones). The tour step `assetpacks` loads it automatically.
Core tests: `AssetPackTests` (hashing, override order, fallback, comparison); multiplayer: group
`assets` of `tools/mp_test.ps1`.

## Ausblick

Seit 0.18 gibt es Mod-Manager, Asset-Pakete und Skript-Mods (Abschnitte oben und unten). Der Eventbus (`GameEvents.Bus`), über den die Regeln schon heute Ereignisse wie
„Baum gefällt“, „Gegenstand hergestellt“ oder „Gebäude gebaut“ melden, ist die Grundlage der Skript-Hooks.

## Script mods (0.18)

*This section is in English.* Since 0.18 a mod can contain **scripts** (concept 13.2 "Skript-Mods", 13.3 K39).
Scripts react to events of the game (hooks) and may take a few controlled actions. They run in a sandbox:
a small Lua subset written for this game (no external package, no native code).

### Where scripts live

```text
mods/<mod-id>/
  mod.json
  scripts/*.lua          script files (UTF-8)
```

`mod.json` may list the files to run, in this order (optional; without the field every `scripts/*.lua` runs,
ordered by file name). A listed file that does not exist is skipped with a warning.

```json
{ "id": "script_example", "name": "Skript-Beispiel: Morgenbrot", "version": "1.0", "scripts": ["dawn.lua"] }
```

Script files are part of the mod's content hash, so in multiplayer a client with a different script version is
refused like one with different data files.

### Who runs scripts

Only the **authority** runs scripts: the single-player game, the host of a multiplayer game, or the dedicated server.
Clients never load or run mod scripts; they see the results through the normal game events (stockpile changes,
messages, units, world events). Every script works on the shared village (team 1, co-op).

### Language

A subset of Lua 5.x:

- values: `nil`, booleans, numbers (always floating point), strings, tables, functions (closures);
- `local`, assignments (also `a, b = b, a`), `if/elseif/else`, `while`, `repeat … until`, numeric `for`,
  `for k, v in pairs(t)` / `ipairs(t)`, `break`, `return` (several values), `function t.a.b()` and `function t:m()`;
- operators `+ - * / // % ^ ..`, `== ~= < <= > >=`, `and or not`, `#`; comments `--` and `--[[ ]]`; long strings `[[ ]]`.
- library: `print`, `type`, `tostring`, `tonumber`, `pairs`, `ipairs`, `next`, `select`, `unpack`, `error`, `assert`,
  `pcall`, `rawget`, `rawequal`, `rawlen`; `math.floor/ceil/abs/sqrt/fmod/min/max/random/pi/huge`;
  `string.len/sub/upper/lower/rep/find/format/byte/char` (also as methods: `s:upper()`); `table.insert/remove/concat/sort/unpack`.

Not available: varargs (`...`), `goto`, metatables, coroutines, `load`/`require`/`dofile`, `io`, `os`, `debug`.
`string.find` searches plain text only (no patterns); `string.format` knows `%d %i %f %g %s %x %%`.

### Sandbox and limits

| Limit | Value | When exceeded |
|---|---|---|
| Instruction budget per hook call | 100 000 steps (statement, loop round, call; library functions pay for their work) | script switched off |
| Instruction budget when loading | 200 000 steps | script switched off |
| Call depth | 60 nested calls | script switched off |
| Memory per call | about 4 MB of new tables/strings | script switched off |
| Script state | about 1 MB reachable from the globals after a call | script switched off |
| Wall clock (safety net only) | 500 ms per call | script switched off |
| Actions per call | 20 (`give`, `take`, `notify`, …) | script switched off |
| Source size | 64 KB per file; nesting depth 120 | script not loaded |

There is no file, network, OS, reflection or thread access. Runs are deterministic: tables iterate in insertion
order and `math.random` is seeded from the world seed and the file. A limit cannot be caught with `pcall`
(ordinary errors can). Script state (globals) is **not saved**; after loading a world the script starts fresh.

**Errors:** a syntax error, a runtime error, `error()` or any limit switches the script off (other scripts go on).
A German message goes to the log (`[scripts] …`), to every player's message feed
("Skript „…“ (datei.lua) abgeschaltet: Zeile 6: Rechenbudget … überschritten (Endlosschleife?)") and to the
section **Skripte** of the debug window (F2), which lists every script with its state. The game never stops.

### Hooks

A script defines global functions with these names. Events are queued and handed to the scripts at the next
authority tick (never in the middle of another rule); events caused by a script arrive one tick later.

| Hook | Argument | When |
|---|---|---|
| `on_building_finished(b)` | `{id, def, x, z, team}` | a construction site is finished or a building was placed finished |
| `on_unit_spawned(u)` | `{id, kind, team, enemy, x, z}` | a worker is trained/spawned or an enemy appears |
| `on_day_start(day)` | day number | at dawn (06:00 game time) |
| `on_item_crafted(c)` | `{recipe, item, count, player}` | a player or a workshop finished a recipe |
| `on_enemy_killed(e)` | `{id, kind, by_unit, by_player}` | an enemy died (hero, worker or tower) |
| `on_event_fired(e)` | `{id, event, title}` | a world event (data/events.json, 0.17) fired |
| `on_tick(seconds)` | seconds since the last call (about 1) | once per second of game time |

The main chunk runs once when the script is loaded (define functions and constants there).

### API: the `game` table

Item names may be full ids (`"item.bread"`) or short (`"bread"` → `item.bread`; `"food"` → the Nahrung points,
`"water"` → water).

Reading:

| Function | Result |
|---|---|
| `game.stock(item)` | count in the village stockpile |
| `game.population()` | number of workers |
| `game.day()` | current day |
| `game.time()` | `{day, hour, minute, hours, night}` |
| `game.weather()` | `"clear"`, `"cloudy"`, `"fog"`, `"rain"` or `"storm"` |
| `game.buildings([def])` | list of `{id, def, x, z, team, finished, level}` (optionally only one building type; at most 500) |
| `game.enemies_on()` | `true` unless the world's enemies are off |
| `game.item_name(item)` | German name of an item |
| `game.log(...)`, `print(...)` | a line in the log |

Actions (checked like player commands; a wrong argument is an error and switches the script off):

| Function | Checks | Result |
|---|---|---|
| `game.give(item, n)` | item may go into the stockpile, `n` whole number 1–1000, storage capacity | number added |
| `game.take(item, n)` | known item, `n` 1–1000 | number taken |
| `game.notify(text [, warning])` | German text for every player, 1–200 characters (control characters removed) | `true` |
| `game.spawn_enemy(kind [, count [, distance]])` | kind from data/enemies.json, count 1–5, 15–150 m from the town centre on land | number spawned (0 when enemies are off) |
| `game.set_job_priority(job, level)` | job `wood`, `stone`, `food`, `build`, `transport`; level 0–5 (0 = off, 5 = sehr hoch; same path as the player's command) | `true` |
| `game.fire_event(id)` | event from data/events.json, cooldown over, no open question | `true` if it fired |
| `game.register_command(spec, handler)` | 0.31: name a–z/0–9/_/- (max. 24), not taken by the game or another mod; permission must start with `<modid>.`; at most 16 commands per mod | `true` |
| `game.chat(parts [, player])` | 0.31: a text or a list of parts; `player` = net id (nil = everybody); same limits as server lines | `true` if sent |

### Chat commands and rich chat (0.31)

A script registers chat commands; they appear in `/hilfe`, in the Tab completion of every player who may use
them, and the server checks the permission before the handler runs:

```lua
game.register_command({
  name = "tanz", aliases = { "dance" },
  usage = "/tanz [Stil]", description = "Lässt dich tanzen",
  permission = "tanzmod.command.tanz", -- default: <modid>.command.<name>
  public = true,                       -- everybody may (unless a group denies it); false = only with the permission
  args = { { name = "Stil", options = { "wild", "ruhig" }, optional = true } },
  -- completer instead of options: "player", "item", "weather", "time", "command"
}, function(player, args)              -- player = { id = <net id>, name = "Udo" }, args = list of words
  game.chat({ { text = player.name .. " tanzt ", color = "gold" },
              { text = args[1] or "normal", bold = true, hover = "Stil", click = "suggest", value = "/tanz wild" } })
  return "Du tanzt."                   -- reply to the player; return text, true for an error reply
end)
```

Parts: `text`, `color` (`#rrggbb` or gold, rot/red, grün/green, blau/blue, gelb/yellow, orange, grau/gray,
weiß/white, türkis/aqua, lila/purple), `bold`, `italic`, `hover` (multi-line text) and `click` with `value`:
`"url"` (http/https only; the player is asked before the browser opens), `"run"` (runs `/…` as the clicking
player, with his rights), `"suggest"` (puts the text into the chat line), `"copy"` (clipboard). Scripts cannot
make "run as server" links. The commands go away with the mod's scripts. Permission nodes of a mod are granted
in `server.json` like the game's (`tanzmod.*`, see docs/SERVER.md).

### Examples

`mods/script_example/` ("Morgenbrot", switched off by default: set `"enabled": true`):

```lua
local LOW_BREAD = 10
local APPLES = 5

function on_day_start(day)
  local bread = game.stock("bread")
  if bread < LOW_BREAD then
    local added = game.give("apple", APPLES)
    game.notify("Tag " .. day .. ": Nur noch " .. bread .. " Brot im Lager – die Nachbarn bringen " .. added .. " Äpfel.")
  end
end
```

`mods/script_runaway/` ("Endlosschleife", switched off) shows the error handling: its `on_day_start` loops forever,
the sandbox stops it after 100 000 steps and switches it off with a message.

### Tests

Core tests `scripts: …` (tools/CoreTests/ScriptTests.cs), tour step `scripts` (src/Tour/TourScripts.cs), multiplayer
group `scripts` (tools/mp_test.ps1). The test runs load the switched-off example mods with
`DebugScriptCommand("load", "<mod-id>")` (debug commands only).
