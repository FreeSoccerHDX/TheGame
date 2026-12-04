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
