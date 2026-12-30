# Modding

Mit Mods veränderst du Gnomeworks, ohne es neu zu bauen. Es gibt drei Arten, und eine Mod kann alle drei mischen:

| Art | Was sie kann | Dateien |
|---|---|---|
| **Daten-Mod** | Gegenstände, Rezepte, Gebäude, Rohstoffe, Zeitalter, Forschungen, Truppen, Ereignisse und Hilfetexte hinzufügen oder ersetzen | `data/*.json`, `icons/*.png` |
| **Asset-Paket** | Symbole, Texturen, Geräusche, Musik und Gebäudemodelle austauschen oder mitbringen | `assets/…` |
| **Skript-Mod** | Auf Ereignisse im Spiel reagieren, Chat-Befehle anbieten | `scripts/*.lua` |

Stand: Version 0.49. Was du mit Mods machen darfst, steht in [LICENSE.txt](../LICENSE.txt): Mods machen und weitergeben ist erlaubt.

## Deine erste Mod in 5 Minuten

Du brauchst nur einen Texteditor (zum Beispiel den Editor von Windows). Diese Mod stellt ein Ortsschild ins Baumenü.

1. **Ordner öffnen.** Starte das Spiel, klicke im Hauptmenü auf **Mods** und dann auf **Mod-Ordner öffnen**. Unter Windows ist
   das `%APPDATA%\Gnomeworks\mods`, unter Linux `~/.local/share/Gnomeworks/mods`.
2. **Mod anlegen.** Lege dort einen Ordner `meine_erste_mod` an und darin die Datei `mod.json`:

   ```json
   {
     "id": "meine_erste_mod",
     "name": "Meine erste Mod",
     "version": "1.0",
     "description": "Bringt ein Ortsschild ins Spiel."
   }
   ```

3. **Gebäude hinzufügen.** Lege im Ordner `meine_erste_mod` den Ordner `data` an und darin die Datei `buildings.json`:

   ```json
   {
     "buildings": [
       {
         "id": "building.mein_ortsschild",
         "name": "Ortsschild",
         "description": "Hier beginnt mein Dorf.",
         "category": "Deko",
         "sizeX": 1,
         "sizeZ": 1,
         "height": 2.0,
         "model": "building.deco_signpost",
         "icon": "deco_signpost.png",
         "cost": [ { "item": "item.wood", "amount": 2 } ],
         "buildSeconds": 3
       }
     ]
   }
   ```

4. **Spiel neu starten** und im Hauptmenü auf **Mods** klicken. Die Mod steht als „aktiv“ in der Liste. Steht dort
   „Fehler“, zeigt ein Klick darauf Datei und Zeile, meist fehlt ein Komma oder eine Klammer.
5. **Neue Welt anlegen** und das Baumenü öffnen: Das Ortsschild steht im Reiter „Deko“. In einer Welt, die es schon gab, bleibt eine neue Mod
   ausgeschaltet, bis du sie im Mod-Manager unter „Gilt für“ für diese Welt einschaltest.

So geht es weiter: Ändere Name, Preis oder Beschreibung, speichere und starte das Spiel neu. Ein Rezept kommt genauso dazu, als
`data/recipes.json`:

```json
{
  "recipes": [
    {
      "id": "recipe.mein_feuerstein",
      "name": "Feuerstein suchen",
      "inputs": [ { "item": "item.stone", "count": 5 } ],
      "outputs": [ { "item": "item.flint", "count": 1 } ],
      "duration": 2.0,
      "handcraft": true
    }
  ]
}
```

Alle Gegenstände, Gebäude und Felder findest du im Quellpaket `Gnomeworks-<Version>.zip` der
[Download-Seite](https://github.com/FreeSoccerHDX/TheGame/releases): Im Ordner `data/` steht am Anfang jeder Datei, was die Felder
bedeuten. Dort liegen auch zwei fertige Beispiele, siehe [Beispiele](#beispiele).

## Wo Mods liegen

| Ort | Bedeutung |
|---|---|
| `%APPDATA%\Gnomeworks\mods\<mod-id>\`, Linux `~/.local/share/Gnomeworks/mods/<mod-id>/` | Deine Mods |
| `Server/mods/<mod-id>/` neben dem Serverskript | Mods eines eigenen Servers, siehe [SERVER.md](SERVER.md) |
| `mods/<mod-id>/` im Quellpaket | Beispiele, nur im Quellpaket und dort ausgeschaltet |
| `--mods=<Ordner>` | Ersetzt deinen Mod-Ordner, etwa für mehrere Zusammenstellungen |
| `--mods-extra=<Ordner>` | Ein weiterer Ordner mit Mods, nur im Quellpaket (Tests) |

Gibt es dieselbe Mod-Id mehrfach, gilt die Fassung aus deinem Mod-Ordner. Neue und geänderte Dateien findet das Spiel beim Start.
Ein- und Ausschalten und die Reihenfolge gehen im Mod-Manager und gelten, sobald eine Welt startet.

## Aufbau einer Mod

```text
meine_mod/
  mod.json               Pflicht: Id, Name, Version …
  data/items.json        Gegenstände
  data/resources.json    Rohstoffe in der Welt (Bäume, Felsen …)
  data/recipes.json      Rezepte
  data/buildings.json    Gebäude
  data/entities.json     Objekte in der Welt
  data/ages.json         Zeitalter
  data/techs.json        Forschungen
  data/troops.json       Truppen
  data/events.json       Ereignisse
  data/wiki.json         Hilfe-Einträge; Gebäude und Gegenstände der Mod bekommen ihren Eintrag von selbst
  icons/*.png            Symbole (128×128) für Gegenstände und Gebäude
  assets/…               Asset-Paket
  scripts/*.lua          Skripte
```

Alles außer `mod.json` ist freiwillig. Andere Dateien aus `data/` (zum Beispiel `balancing.json`, `runes.json`, `equipment.json`,
`skills.json` und `enemies.json`) kann eine Mod nicht ändern.

### mod.json

```json
{
  "id": "test.chain.addon",
  "name": "Kette: Erweiterung",
  "version": "1.0.0",
  "description": "Braucht die Grund-Mod und baut aus deren Zahnrad ein Getriebe.",
  "enabled": true,

  "author": "Testteam",
  "gameVersion": ">=0.49",
  "dependencies": { "test.chain.base": "^1.2" },
  "optionalDependencies": { "example": ">=1.0" },
  "conflicts": { "test.rival": "*" },
  "loadBefore": [ "some.other.mod" ],
  "loadAfter": [ "example" ]
}
```

| Feld | Bedeutung |
|---|---|
| `id` | Pflicht. Buchstaben ohne Umlaute, Ziffern, `.`, `_`, `-`, höchstens 64 Zeichen. Nie umbenennen: Welten und Server merken sie sich. |
| `name` | Anzeigename; ohne Angabe die Id. |
| `version` | Version in der Form `1.2.3` (`1.0` = `1.0.0`, `1.2.0-beta` ist eine Vorabversion). Anderer Text lädt auch, dann schlagen aber Versionsprüfungen gegen diese Mod fehl (Warnung). Ohne Angabe `1.0`. |
| `description` | Kurze Beschreibung für den Mod-Manager. |
| `enabled` | Anfangszustand: Mit `false` bleibt die Mod aus, bis man sie im Mod-Manager einschaltet. Ohne Angabe `true`. |
| `author` | Steht im Mod-Manager. |
| `gameVersion` | Spielversionen, mit denen die Mod läuft, zum Beispiel `">=0.49"`. Passt sie nicht, lädt die Mod nicht. |
| `dependencies` | Mods, die installiert, eingeschaltet und in der passenden Version da sein müssen. Sie laden immer zuerst. |
| `optionalDependencies` | Mods, die zuerst laden, *falls* sie eingeschaltet sind. Eine unpassende Version ist nur eine Warnung. |
| `conflicts` | Mods, mit denen sich diese nicht verträgt (`"*"` = jede Version). Sind beide an, lädt die Mod nicht, die den Konflikt nennt. |
| `loadBefore`, `loadAfter` | Wünsche zur Reihenfolge (Listen von Mod-Ids). Widersprechen sie einer Abhängigkeit, werden sie mit einer Warnung übergangen. |
| `scripts`, `assets` | Siehe [Skript-Mods](#skript-mods) und [Asset-Pakete](#asset-pakete). |

`dependencies`, `optionalDependencies` und `conflicts` dürfen ein Objekt `{"mod-id": "Bereich"}` sein, eine Liste von Texten
(`"mod-id"`, `"mod-id@>=1.0"`, `"mod-id >=1.0"`) oder eine Liste von Objekten `{"id": …, "version": …}`.

**Versionsbereiche:** `*` oder leer = jede Version; `>=1.2`, `>1.2`, `<=2`, `<2`, `=1.2.3`; `^1.2` = gleiche Hauptversion
(bei `0.x`: gleiche zweite Zahl), `~1.2` = gleiche zweite Zahl; eine bloße Version `1.2` heißt *mindestens 1.2*. Mehrere
Bedingungen mit Leerzeichen oder Komma gelten zusammen (`>=1.0 <2.0`), `||` trennt Alternativen.

### Reihenfolge und Prüfung

Beim Laden prüft das Spiel jede eingeschaltete Mod:

1. `mod.json` muss gültiges JSON mit gültiger Id sein. Sonst steht im Mod-Manager **Fehler** mit der Zeile, etwa „mod.json ist
   kein gültiges JSON (Zeile 4, Zeichen 3)“.
2. `gameVersion` muss zur laufenden Version passen.
3. Jede Abhängigkeit muss installiert sein („Fehlende Abhängigkeit“), in der richtigen Version („Falsche Version: … ist 1.0.0,
   benötigt wird ^2.0“), eingeschaltet („… ist deaktiviert“) und selbst fehlerfrei („… hat Fehler“).
4. Es darf keinen Konflikt geben („Konflikt: verträgt sich nicht mit …“) und keinen Kreis („Abhängigkeitskreis: a → b → a“).
5. Abhängigkeiten laden zuerst, dann gelten freiwillige Abhängigkeiten und `loadBefore`/`loadAfter`, danach die Reihenfolge aus dem
   Mod-Manager und zuletzt die Id. Ändern zwei Mods denselben Eintrag, gewinnt die spätere.

Ein Problem hält das Spiel nie an: Eine Mod mit Fehler wird nicht geladen.

**Datenprüfung.** Die Datendateien werden mit den Formaten des Spiels verglichen. Kaputtes JSON ist ein Fehler, die Datei wird
übersprungen; ein Eintrag ohne `id` ebenso. Fehlende Pflichtfelder (`name`, bei Rezepten `outputs`, bei Ereignissen `title`) und
Verweise auf unbekannte Ids sind Warnungen mit Datei und Zeile. Ids mit `village.` am Anfang (Güter des Dorflagers wie
`village.food`) sind immer bekannt. Eine Mod mit Warnungen bleibt aktiv, der Mod-Manager zeigt „aktiv · 2 Warnungen“. Ein Gebäude,
dessen Kosten einen unbekannten Gegenstand nennen, wird ausgelassen.

**Mehrzahl.** Gegenstände haben neben `name` („Steinaxt“) ein Feld `plural` („Steinäxte“); ist der Name selbst schon eine Mehrzahl
(„Bretter“), nennt `one` das einzelne Stück („Brett“). Ohne diese Felder steht bei jeder Anzahl der Name.

**Platz im Lager:** `storeFactor` an einem Gegenstand ändert, wie viel davon ins Lager passt (1 = normal, 1.67 = zwei Drittel mehr).
**Funde für Arbeiter:** `workerChance` neben `chance` in `resources.json` gilt nur für Arbeiter; ohne das Feld gilt `chance` für alle.

**Waffen des Helden** haben `damage`, `attackSeconds` und `reach`. `toolClass` legt Haltung und Verhalten fest: `sword`, `spear`, `bow` (schießt
mit Pfeilen) oder `crossbow` (schießt mit Pfeilen und wird nach jedem Schuss gespannt, `attackSeconds` ist der ganze Ablauf).
`armourPierce` zieht so viel von der Rüstung des Ziels ab.

### Der Mod-Manager

Hauptmenü → **Mods** (oder „Neue Welt“ → **Mods wählen …**) zeigt alle installierten Mods mit Version, Herkunft und Zustand (**aktiv**,
**deaktiviert**, **Fehler**), einen Schalter, ▲/▼ für die Reihenfolge und zur gewählten Mod Beschreibung, Abhängigkeiten und alle
Meldungen. „Gilt für“ legt fest, was du gerade änderst:

- **Standard** gilt für neue Welten, für Welten ohne eigene Auswahl und beim Beitritt zu einem Server (Datei
  `settings.mods.json` neben `settings.json`).
- **Welt: …** ist die eigene Auswahl eines Spielstands (`mods.json` im Ordner der Welt). Später installierte Mods bleiben dort aus,
  bis du sie einschaltest.

Gegenstände und Gebäude einer ausgeschalteten Mod bleiben im Spielstand, sind aber so lange nicht zu sehen.

## Datendateien

Die Dateien haben genau das Format der gleichnamigen Dateien in `data/`: JSON mit erlaubten Kommentaren und Kommas am Ende, Feldnamen
in camelCase. Erlaubt ist ein Objekt mit der Liste (`{"items": [...]}`) oder die Liste allein.

- **Neue Id:** Der Eintrag kommt dazu.
- **Vorhandene Id:** Der Eintrag der Mod ersetzt den des Spiels **vollständig**. Gib also alle Felder an.
- `icon` sucht das Spiel erst im Ordner `icons/` der Mod, dann in `assets/icons/` des Spiels.
- `model` eines Gebäudes: die Id eines Gebäudes im Spiel (`"building.well"`), ein Modell aus einem Asset-Paket oder weglassen. Ohne
  bekanntes Modell erscheint ein schlichter Quader.
- Weitere Felder auf oberster Ebene (zum Beispiel `handcraftMultiplier` in `recipes.json`) lassen sich nicht ändern.

### Zeitalter und Forschung

`ages.json` legt die Zeitalter in ihrer Reihenfolge fest: Siedlung, Dorf, Handwerk, Eisenzeit, Ritterzeit, Gildenzeit, Mechanik,
Dampfzeit, Elektrozeit, Gnomen-Hochtechnik. Jeder Clan beginnt im ersten. Der Aufstieg kostet Güter aus dem Dorflager (`cost`,
`village.food` = Nahrung), dauert `seconds` Sekunden im Dorfzentrum (oder im Gebäude `building`) und kann Forschungen (`requires`)
und fertige Gebäude (`buildings`: alle, `buildingsAny`: eines davon) voraussetzen. Er läuft in einer eigenen Warteschlange neben den Forschungen des Gebäudes.

`techs.json` beschreibt die Forschungen: Bereich (`area`: automation, logistics, combat, agriculture, exploration, magic), Zeitalter
(`age`), Gebäude (`building`, ohne Angabe das Dorfzentrum), Kosten, Dauer, Voraussetzungen (`requires`; Kreise werden beim Laden
verworfen) und Wirkungen (`effects`). Jede Forschung gehört zu genau einem Gebäude und erscheint nur in dessen Forschungsfenster. Die Kosten
zahlt zuerst das Dorflager, den Rest das Inventar der Person, die forscht (Nahrung nur aus dem Lager). Beim Abbrechen geht
alles ins Dorflager zurück.

Ein Gebäude nennt sein Zeitalter mit `"age": "age.village"` (ohne Angabe: das erste) und nötige Forschungen mit
`"requires": ["tech.…"]`. Eine Forschung schaltet mit `"unlocks": ["building.…", "recipe.…", "item.…"]` Gebäude, Rezepte oder
Hämmer des Werkzeugmachers (`toolClass` „hammer“) frei. Gesperrte Gebäude sind im Baumenü grau; auch der Server lehnt sie ab.

Wirkungen sind Einträge `{"modifier": "<Schlüssel>", "value": <Zahl>}`. Alle Werte eines Schlüssels werden je Clan addiert, aus
erforschten Forschungen und erreichten Zeitaltern. Schlüssel des Spiels:

| Schlüssel | Einheit | Wirkung |
|---|---|---|
| `worker.carry` | + Gegenstände | Tragekraft der Arbeiter (Grundwert 10) |
| `worker.gatherSpeed` | + % | Sammeltempo der Arbeiter |
| `worker.gatherSpeed.tree`, `worker.gatherSpeed.rock` | + % | zusätzlich nur beim Holzfällen bzw. Steinabbau |
| `worker.moveSpeed` | + % | Lauftempo der Arbeiter |
| `build.speed` | + % | Bautempo auf Baustellen (Arbeiter und Held) |
| `storage.capacity` | + % | Lagerkapazität aller Lager (Dorfzentrum und jedes Lager, je Rohstoff und Nahrung) |
| `storage.levels` | + Stufen | Schaltet Ausbaustufen „Lagerplatz“ frei (jedes Lager einzeln, +50 % je Stufe, höchstens 4); die Lagerforschungen des Grundspiels geben je +1 |
| `research.speed` | + % | Forschungs- und Aufstiegsgeschwindigkeit |
| `worker.trainSpeed` | + % | Ausbildungstempo neuer Arbeiter im Dorfzentrum |
| `production.speed` | + % | Arbeitstempo von Mühle, Säge, Ofen und anderen Maschinen |
| `field.yield` | + % | Getreide je Ernte eines Feldes (Grundwert 20) |
| `tool.durability` | + % | Haltbarkeit der Werkzeuge von Arbeitern und Held |
| `tower.range`, `tower.damage` | + % | Reichweite bzw. Pfeilschaden der Wachtürme |
| `wall.health` | + % | Haltbarkeit von Palisaden, Toren und Türmen (Schaden ÷ Faktor) |
| `hero.damage` | + % | Waffenschaden des Helden |
| `drone.carry`, `drone.build`, `drone.net` | Schalter (> 0) | Drohnen tragen, bauen und reparieren, geben Waren an andere Häfen weiter |
| `drill.speed` | + % | Tempo der Bohrtürme |
| `drill.survey`, `drill.gold` | Schalter (> 0) | Bohrtürme abseits von Felswänden (nur erkundet) bzw. an Goldvorkommen |
| `deposit.refresh` | % je Stunde | Angegriffene Vorkommen im erkundeten Gebiet wachsen nach |
| `transport.cart` | + % | Mehrladung eines Trägers mit Handkarren (200 = dreifach, höchstens zehnfach); erst ab > 0 werden Karren gebaut und genommen |
| `portal.fee`, `portal.range` | ± % | Reisekosten der Portale (negativ = billiger, höchstens bis 20 %) bzw. ihre Reichweite (Grund 400 m) |

### Mauern und begehbare Teile

`"defense": { "kind": "wall", "tier": 1 }` macht ein Gebäude zur Mauer, die man als Linie zieht; höhere Stufen ersetzen niedrigere.
`"way": { "kind": "walkway" }` macht die Oberseite begehbar, `"way": { "kind": "passage" }` lässt den Weg auf der Mauer über ein Tor
oder durch einen Turm weiterlaufen. `"replacedBy": "building.…"` nimmt einen Typ aus dem Baumenü: Die Id bleibt gültig, gebaut wird der
Nachfolger.

## Asset-Pakete

Eine Mod kann eigene Bilder, Geräusche, Musik und einfache 3D-Modelle mitbringen. Das sind normale Dateien, die das Spiel beim Start
lädt; du brauchst Godot dafür nicht.

```text
meine_mod/
  mod.json
  data/buildings.json          freiwillig, darf Modelle und Symbole des Pakets nennen
  assets/                      aufgebaut wie der Ordner assets/ des Spiels
    icons/flint.png            ersetzt assets/icons/flint.png des Spiels (gleicher Pfad)
    icons/my_hut.png           ein neues Symbol ("icon": "my_hut.png" in den Datendateien)
    textures/ground_00_gras.png  ersetzt eine Bodentextur
    textures/buildings/building.workbench.png  legt sich über das Modell der Werkbank
    audio/sfx/chop_wood.ogg    ersetzt alle chop_wood-Geräusche (Varianten: chop_wood_1.ogg, _2 …)
    audio/music/explore.ogg    ersetzt das Titelstück; die anderen ruhigen Stücke: music_day_1..3, music_night_1..2, music_late_1..2
    models/my_hut.glb          Modell für ein Gebäude mit "model": "my_hut" (oder der Id building.my_hut)
```

| Art | Formate | Verwendung |
|---|---|---|
| Bilder | `.png`, `.jpg`, `.jpeg`, `.webp` | Symbole (128×128), Bodentexturen, Gebäudetexturen |
| Töne | `.ogg`, `.wav` (16 Bit PCM) | Geräusche (`audio/sfx/<id>`), Musik und Umgebung (`audio/music/…`; ruhige Stücke laufen einmal mit Pausen dazwischen, `music_danger` und `music_cave` in Schleife) |
| Modelle | `.glb`, `.gltf` (Puffer eingebettet oder daneben) | Gebäude |

Eine Datei ersetzt die Datei des Spiels mit demselben Pfad; die Endung darf innerhalb derselben Art abweichen (`.ogg` ersetzt
`.wav`, `.jpg` ersetzt `.png`). Die Namen der Geräusche sind die Dateinamen in `assets/audio/sfx/` (zum Beispiel `chop_wood`, `mine_rock`,
`build_place`). Die Lautstärke jedes Geräuschs stellt das Spiel selbst ein (`src/Game/AudioMix49.cs`); es erwartet Dateien mit
etwa -22 dB(A) in den lautesten 125 ms. `tools/check_audio.py <Audio-Ordner>` misst WAV-Dateien. Bei Modellen liegt der Ursprung in der Mitte der Grundfläche auf dem Boden, 1 Einheit = 1 m, die Tür zeigt nach −Z.

Statt über den Pfad kannst du auch über die Id ersetzen, mit dem Abschnitt `assets` in `mod.json`:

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

| Feld | Bedeutung |
|---|---|
| `assets.version` | Version des Pakets (ohne Angabe: `version` der Mod) |
| `assets.icons` | Id eines Gegenstands oder Gebäudes → Bild |
| `assets.sounds` | Name des Geräuschs → Tondatei (ersetzt alle Varianten) |
| `assets.models` | Id oder `model` eines Gebäudes → `.glb`/`.gltf` |
| `assets.textures` | Id eines Gebäudes → Bild, das über das Modell gelegt wird |

Die Pfade gelten ab dem Ordner `assets/` der Mod. Innerhalb eines Pakets geht ein Eintrag mit Id vor. Spätere Mods gewinnen gegen
frühere, die Datei des Spiels kommt zuletzt. Eine fehlende oder kaputte Datei ist nie schlimm: Das Spiel warnt und nimmt die nächste
passende. Dateien über 32 MB werden übergangen.

## Skript-Mods

Skripte reagieren auf Ereignisse im Spiel und dürfen einige geprüfte Dinge tun. Sie laufen abgeschottet in einer kleinen
Teilmenge von Lua, die nur für dieses Spiel gemacht ist: ohne Zugriff auf Dateien, Netz oder andere Programme.

```text
meine_mod/
  mod.json
  scripts/*.lua          Skripte (UTF-8)
```

Mit `"scripts": ["dawn.lua"]` in `mod.json` legst du fest, welche Dateien in welcher Reihenfolge laufen. Ohne das Feld laufen alle
nach Namen sortiert.

**Wer Skripte ausführt:** nur das Einzelspieler-Spiel, der Gastgeber oder der Server. Mitspieler sehen die Ergebnisse, führen aber
nie selbst Skripte aus. Jedes Skript arbeitet mit dem Dorf des ersten Clans.

### Ein Beispiel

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

### Sprache

- Werte: `nil`, Wahrheitswerte, Zahlen (immer mit Nachkommastellen), Texte, Tabellen, Funktionen;
- `local`, Zuweisungen (auch `a, b = b, a`), `if/elseif/else`, `while`, `repeat … until`, `for` mit Zahlen,
  `for k, v in pairs(t)` / `ipairs(t)`, `break`, `return` (mehrere Werte), `function t.a.b()` und `function t:m()`;
- Zeichen `+ - * / // % ^ ..`, `== ~= < <= > >=`, `and or not`, `#`; Kommentare `--` und `--[[ ]]`; lange Texte `[[ ]]`;
- Funktionen: `print`, `type`, `tostring`, `tonumber`, `pairs`, `ipairs`, `next`, `select`, `unpack`, `error`, `assert`, `pcall`,
  `rawget`, `rawequal`, `rawlen`; `math.floor/ceil/abs/sqrt/fmod/min/max/random/pi/huge`;
  `string.len/sub/upper/lower/rep/find/format/byte/char` (auch als `s:upper()`); `table.insert/remove/concat/sort/unpack`.

Es fehlen: `...`, `goto`, Metatabellen, Koroutinen, `load`/`require`/`dofile`, `io`, `os`, `debug`. `string.find` sucht nur einfachen
Text; `string.format` kennt `%d %i %f %g %s %x %%`.

### Ereignisse

Ein Skript definiert Funktionen mit diesen Namen. Das Spiel ruft sie beim nächsten Takt auf, nie mitten in einer anderen Regel.

| Funktion | Angaben | Wann |
|---|---|---|
| `on_building_finished(b)` | `{id, def, x, z, team}` | Eine Baustelle ist fertig. |
| `on_unit_spawned(u)` | `{id, kind, team, enemy, x, z}` | Ein Arbeiter ist ausgebildet oder ein Gegner erscheint. |
| `on_day_start(day)` | Nummer des Tages | Morgens um 6 Uhr Spielzeit |
| `on_item_crafted(c)` | `{recipe, item, count, player}` | Ein Rezept ist fertig. |
| `on_enemy_killed(e)` | `{id, kind, by_unit, by_player}` | Ein Gegner ist besiegt. |
| `on_event_fired(e)` | `{id, event, title}` | Ein Ereignis aus `data/events.json` ist eingetreten. |
| `on_tick(seconds)` | Sekunden seit dem letzten Aufruf (etwa 1) | Einmal je Sekunde Spielzeit |

Der Rest der Datei läuft einmal beim Laden. Globale Werte eines Skripts werden **nicht gespeichert**; nach dem Laden einer Welt
beginnt es von vorn.

### Die Tabelle `game`

Gegenstände dürfen mit ganzer Id (`"item.bread"`) oder kurz (`"bread"`) stehen; `"food"` ist die Nahrung, `"water"` das Wasser.

Lesen:

| Funktion | Ergebnis |
|---|---|
| `game.stock(item)` | Menge im Dorflager |
| `game.population()` | Zahl der Arbeiter |
| `game.day()` | Spieltag |
| `game.time()` | `{day, hour, minute, hours, night}` |
| `game.season()` | `"spring"`, `"summer"`, `"autumn"` oder `"winter"` |
| `game.weather()` | Wetter, zum Beispiel `"clear"`, `"cloudy"`, `"fog"`, `"rain"`, `"storm"` oder `"snow"` |
| `game.buildings([def])` | Liste von `{id, def, x, z, team, finished, level}`, auf Wunsch nur ein Typ; höchstens 500 |
| `game.enemies_on()` | `true`, außer wenn die Welt keine Gegner hat |
| `game.item_name(item)` | Name eines Gegenstands |
| `game.log(...)`, `print(...)` | Eine Zeile im Protokoll |

Handeln (jede Aktion wird geprüft; eine falsche Angabe ist ein Fehler und schaltet das Skript ab):

| Funktion | Prüfung | Ergebnis |
|---|---|---|
| `game.give(item, n)` | darf ins Dorflager, `n` ganze Zahl 1–1000, Lagerplatz | hinzugefügte Menge |
| `game.take(item, n)` | bekannter Gegenstand, `n` 1–1000 | entnommene Menge |
| `game.notify(text [, warnung])` | Text für alle, 1–200 Zeichen | `true` |
| `game.spawn_enemy(art [, anzahl [, abstand]])` | Art aus `data/enemies.json`, 1–5 Stück, 15–150 m vom Dorfzentrum | Zahl der Gegner (0, wenn Gegner aus sind) |
| `game.set_job_priority(arbeit, stufe)` | `wood`, `stone`, `food`, `build`, `transport`; Stufe 0 (aus) bis 5 | `true` |
| `game.fire_event(id)` | Ereignis aus `data/events.json`, Abklingzeit vorbei, keine offene Frage | `true`, wenn es eintrat |
| `game.register_command(angaben, funktion)` | Name aus a–z, 0–9, `_`, `-` (höchstens 24 Zeichen), noch frei; Recht beginnt mit `<modid>.`; höchstens 16 je Mod | `true` |
| `game.chat(teile [, spieler])` | ein Text oder eine Liste von Teilen; ohne Spieler an alle | `true`, wenn gesendet |

### Chat-Befehle

Befehle eines Skripts erscheinen in `/help` und in der Tab-Vervollständigung aller, die sie benutzen dürfen. Der Server prüft das
Recht, bevor die Funktion läuft:

```lua
game.register_command({
  name = "dance", aliases = { "jig" },
  usage = "/dance [style]", description = "Lässt dich tanzen",
  permission = "dancemod.command.dance", -- ohne Angabe: <modid>.command.<name>
  public = true,                       -- alle dürfen (außer eine Gruppe verbietet es); false = nur mit dem Recht
  args = { { name = "style", options = { "wild", "calm" }, optional = true } },
  -- statt options auch completer: "player", "item", "weather", "time", "command"
}, function(player, args)              -- player = { id = <net id>, name = "Udo" }, args = Liste der Wörter
  game.chat({ { text = player.name .. " tanzt ", color = "gold" },
              { text = args[1] or "normal", bold = true, hover = "Stil", click = "suggest", value = "/dance wild" } })
  return "Du tanzt."                   -- Antwort; return text, true = Fehlermeldung
end)
```

Teile einer Chatzeile: `text`, `color` (`#rrggbb` oder gold, rot, grün, blau, gelb, orange, grau, weiß, türkis, lila), `bold`, `italic`,
`hover` (Text beim Zeigen) und `click` mit `value`: `"url"` (nur http/https; vor dem Öffnen wird gefragt), `"run"` (führt `/…` mit den
Rechten der klickenden Person aus), `"suggest"` (schreibt den Text in die Chatzeile), `"copy"` (Zwischenablage). Rechte
vergibt `server.json` wie die des Spiels (`dancemod.*`, siehe [SERVER.md](SERVER.md)).

### Grenzen und Fehler

| Grenze | Wert |
|---|---|
| Rechenschritte je Aufruf | 100 000 (beim Laden 200 000) |
| Verschachtelte Aufrufe | 60 |
| Neuer Speicher je Aufruf | etwa 4 MB |
| Speicher, den ein Skript behält | etwa 1 MB |
| Echte Zeit je Aufruf (nur als Sicherheitsnetz) | 500 ms |
| Aktionen je Aufruf (`give`, `notify` …) | 20 |
| Größe einer Datei | 64 KB, Schachtelung 120 |

Ein Fehler, `error()` oder eine überschrittene Grenze schaltet dieses Skript ab, alle anderen laufen weiter. Alle Spieler sehen dann
eine Meldung wie „Skript „…“ (datei.lua) abgeschaltet: Zeile 6: Rechenbudget … überschritten (Endlosschleife?)“. `pcall` fängt gewöhnliche
Fehler ab, aber keine Grenze. Der Ablauf ist wiederholbar: Tabellen behalten ihre Reihenfolge, `math.random` hängt vom Seed der Welt ab.

## Übersetzen

Das Spiel gibt es auf Deutsch und Englisch. Die Texte deiner Mod stehen in ihren Dateien so, wie du sie schreibst. Für die andere
Sprache legst du `lang/en.json` in den Ordner der Mod: links der Text genau wie in deinen Dateien, rechts die Übersetzung.

```json
{
  "Steinbank": "Stone Bench",
  "Eine Bank aus Stein.": "A bench made of stone.",
  "{0} Bänke gebaut": "{0} {0|bench|benches} built",
  "{0} hat die Bank benutzt": "{0!} used the bench"
}
```

- `{0}`, `{1}` … stehen für Werte, die ein Skript in den Text einsetzt; `{0|bench|benches}` wählt nach der Zahl Einzahl oder Mehrzahl,
  `{0!}` übernimmt den Wert unverändert (Namen von Spielern).
- Fehlt eine Übersetzung, erscheint der Text aus deiner Mod. Schreibst du deine Mod gleich auf Englisch, brauchst du die Datei nicht.
- Ein Eintrag für einen Text des Spiels ersetzt dessen Übersetzung.
- Im Mehrspieler sieht jeder die Mod in seiner Sprache; alle brauchen dafür dieselbe Mod.

## Fehler finden

- Der Mod-Manager zeigt zu jeder Mod alle Meldungen mit Datei und Zeile.
- Im Hauptmenü steht unten rechts, wie viele deiner Mods geladen sind; der Hinweis beim Daraufzeigen nennt die ersten Warnungen.
- **F2** öffnet das Debug-Fenster. Es listet Mods, Warnungen und Skripte.
- Das Protokoll liegt in `%APPDATA%\Gnomeworks\logs`; Zeilen mit `[mods]`, `[data]` und `[scripts]` gehören zu Mods.

## Mods im Mehrspieler

Beim Beitritt vergleicht das Spiel Id, Version, Inhalt und Reihenfolge der Mods mit dem Server. Passt etwas nicht, nennt die Meldung die
Mod und beide Versionen, zum Beispiel „Mods passen nicht zum Server: „Beispiel-Mod“ (example): Server braucht Version 1.0, bei dir ist
Version 0.9 aktiv.“ Zum Beitritt zählt deine Auswahl unter „Standard“, beim Server die seiner Welt. Symbole im Ordner `icons/` werden
nicht verglichen, Asset-Pakete dagegen Datei für Datei: Beide Seiten brauchen dieselben.

## Beispiele

Das Quellpaket `Gnomeworks-<Version>.zip` enthält im Ordner `mods/` zwei Beispiele. Beide sind ausgeschaltet; zum Ausprobieren kopierst du
den Ordner in deinen Mod-Ordner und schaltest die Mod im Mod-Manager ein.

- `example` („Beispiel-Mod“): der Gegenstand **Zierplatte** mit eigenem Symbol, ein Rezept von Hand und das Gebäude **Zierbank**.
- `script_example` („Morgenbrot“): das Skript von oben.

Für Entwickler liegen im Quellpaket weitere Mods für die Tests: `tools/testmods/` (Abhängigkeiten, Konflikt, kaputte Daten),
`tools/testmods_assets/asset_example/` (Asset-Paket mit der Moos-Hütte) und `tools/testmods_scripts/script_runaway/` (ein Skript mit
Endlosschleife, das die Sandbox abschaltet).
