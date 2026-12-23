# Server betreiben – Admin, Sicherungen, Plattformen (Version 0.19, Roadmap-Stufe 48; fertige Versionen 0.35)

Für Leute, die einen dedizierten Server oder eine Host-Welt betreuen. Technik des Netzes:
[MULTIPLAYER.md](MULTIPLAYER.md). Konzept: Kapitel 5.6 (Server ohne Spieler), 16 und 17.

## Start

0.35: Mit der fertigen Version (Release-Paket `Gnomeworks-<Version>-windows.zip` bzw. `-linux.zip`) braucht der
Server weder Godot noch .NET:

```
Server starten.cmd [--config=<server.json>] [--world=<Name>] [--port=7777] ...     (Windows, im Spielordner)
./start-server.sh  [--config=<server.json>] [--world=<Name>] [--port=7777] ...     (Linux, im Spielordner)
```

Beide Skripte starten das Spiel ohne Fenster als Server (`Gnomeworks.console.exe` bzw. `Gnomeworks.x86_64`
mit `--headless -- --server --no-restart` und den übergebenen Schaltern), starten es nach `/restore` (Exit-Code 75)
neu und laden das Spiel von GitHub, wenn es neben dem Skript fehlt (siehe „Linux / Ubuntu“). Direkt aufgerufen:

```
Gnomeworks.console.exe --headless -- --server [--config=<server.json>]                     (Windows)
./Gnomeworks.x86_64 --headless -- --server [--config=<server.json>]                        (Linux)
Godot_v4.7.2-stable_mono_win64_console.exe --headless --path <Quellordner> -- --server ...     (Quellcode)
```

* 0.42 **Datenordner `Server`**: Der Server legt alles in einem Ordner ab, die Skripte nehmen `Server` neben sich
  (`--data-dir=<Skriptordner>/Server`), das direkt gestartete Spiel `Server` neben dem Programm:

  ```
  Server/server.json      Einstellungen (fehlt sie, schreibt der Server sie mit den Standardwerten)
  Server/bans.json        gesperrte Spieler
  Server/settings.json    Spieler-Id und Name des Servers
  Server/Welten/          Welten mit ihren Sicherungen (backups/)
  Server/mods/            Mods des Servers
  Server/logs/server.log  Log des laufenden Servers; die letzten 10 als server-<Datum>.log
  ```

  `--data-dir=<Ordner>` wählt einen anderen Ordner; `--config`, `--saves`, `--settings` und `--mods` gehen für ihren
  Teil vor. Ein Update des Spielordners lässt den Ordner `Server` unberührt. Ist er nicht beschreibbar, nimmt der
  Server mit einer Warnung den Benutzerordner. Aus dem Quellcode (ohne `--data-dir`) bleibt alles im Benutzerordner
  (`%APPDATA%\Gnomeworks`, `~/.local/share/Gnomeworks`).
* Daten älterer Versionen (bis 0.41 im Benutzerordner: `server.json`, `bans.json`, `Saves/`) werden nicht
  übernommen; findet der Server sie, schreibt er beim Start einen Hinweis ins Log. Zum Weiterspielen die Dateien
  von Hand nach `Server/` kopieren (Welten nach `Server/Welten/`).
* Schalter auf der Kommandozeile gehen vor (`--world=`, `--port=`, `--bind=`, `--max-players=`), sonst
  gilt die Datei.
* Sprache der Startskripte und des Linux-Installers: Deutsch auf deutschen Systemen (`LC_ALL`, `LC_MESSAGES`, `LANG`; Windows:
  Anzeigesprache), sonst Englisch; `GW_LANG=de` oder `GW_LANG=en` geht vor.
* `--no-console`: kein Lesen von der Standardeingabe (z. B. wenn sie nicht angeschlossen ist).
* `--admin-port=<Port>` (0 = aus) und `--admin-bind=<IP>`: Web-Verwaltung (siehe „Web-Verwaltung“); sonst gilt `webAdmin` in `server.json`.
* `--no-restart`: `/restore` beendet den Server mit Exit-Code 75, statt ihn selbst neu zu starten
  (für systemd, Docker oder Skripte, die den Neustart übernehmen).
* Exit-Code 3: Die Welt ist beschädigt, und es gibt keine heile Sicherung (siehe unten).

## server.json

Kommentare (`//`) und ein Komma am Ende sind erlaubt. Bei einem Fehler in der Datei startet der Server
mit den Standardwerten und meldet den Fehler im Log.

| Feld | Standard | Bedeutung |
|---|---|---|
| `name` | „Gnomeworks Server“ | Name des Servers (Log, Begrüßung) |
| `world` | `Server` | Weltname; gibt es sie noch nicht, wird sie angelegt |
| `mapType` | `continent` | Kartentyp einer **neu angelegten** Welt: `continent` (Kontinent), `inland_sea` (Mittelmeer), `big_islands` (Große Inseln), `small_islands` (Kleine Inseln), `rivers` (Flussland), `mountain_valleys` (Gebirgstäler), `two_continents` (Zwei Kontinente) oder `four_continents` (Vier Kontinente); auch als Schalter `--map=`. Vorhandene Welten behalten ihren Typ; eine zu kleine Welt wächst auf die Mindestgröße des Typs |
| `landBridges` | `true` | Nur für neue Welten der Typen `two_continents` und `four_continents`: Landbrücken verbinden die Kontinente; `false` = nur mit Booten erreichbar. Auch als Schalter `--land-bridges=on` oder `off` |
| `aiVillages` | `world` | Schwierigkeit der KI-Dörfer, neuer und bestehender: `easy` (Leicht), `normal` (Mittel), `hard` (Schwer); `world` = die Einstellung der Welt aus „Neue Welt“ (vom Server angelegte Welten: Mittel). Im Web-Panel unter „Einstellungen“, gilt dort sofort |
| `port` | 7777 | UDP-Port |
| `bind` | leer (alle) | IP-Adresse, z. B. `127.0.0.1` nur lokal |
| `maxPlayers` | 8 | Höchstzahl gleichzeitiger Spieler |
| `access` | `open` | 0.49, wer beitreten darf: `open` jeder, `ask` Neue erst nach Bestätigung (`/zulassen`, `/abweisen` oder Knopf im Spiel), `list` nur bereits Zugelassene |
| `allowed` | `[]` | 0.49: Spieler-Ids, die bei `ask` und `list` ohne Frage hereinkommen (Admins immer) |
| `newPlayers` | leer | 0.49: `guests` = neue Spieler sind Gäste im gemeinsamen Dorf, `members` = Mitglieder; leer = wie bis 0.48 darf dort jeder alles |
| `password` | leer | Passwort zum Beitreten. 0.42: Der Server fragt beim Beitreten danach (60 s, höchstens 5 Versuche, ein falsches wird neu erfragt); Spieler können es je Server speichern |
| `admins` | `[]` | Spieler-Ids (32 Hex-Zeichen, `/players` oder Web-Verwaltung; einfacher: `/op <Name>`) – Gruppe `admin` |
| `permissions` | Standardgruppen | 0.31: Gruppen und Rechte je Spieler (siehe „Rollen, Rechte und Befehle“) |
| `motd` | leer | Begrüßung im Chat bei jedem Beitritt |
| `backupMinutes` | 30 | Sicherung alle N Minuten (0 = aus; Kommazahlen erlaubt) |
| `backupsKept` | 10 | so viele automatische Sicherungen bleiben, die ältesten fallen weg |
| `pauseWhenEmpty` | false | ohne Spieler die Simulation anhalten (sonst läuft die Welt weiter) |
| `statusLogSeconds` | 300 | Statuszeile im Log alle N Sekunden (0 = aus) |
| `restoreCorrupt` | true | beschädigte Welt beim Start durch die neueste heile Sicherung ersetzen |
| `mods` | fehlt | Liste der Mod-Ids, die der Server aktiviert; fehlt = Auswahl bleibt wie sie ist |
| `webAdmin` | siehe unten | 0.42: Web-Verwaltung: `enabled` (true), `port` (7780, 0 = aus), `bind` (`127.0.0.1`), `token` (beim ersten Start erzeugt), `password` (von Hand eingetragen, wird beim Start zu `passwordHash`), `sessionMinutes` (60) |

Eine Sperre gilt der Kennung: Wer das Spiel neu einrichtet, bekommt eine neue. Sicher schützt nur ein Passwort oder
`access` = `ask` bzw. `list`. Gesperrte Spieler stehen in `bans.json` neben `server.json` (Spieler-Id, Name, Grund, wer, wann). 0.43: `identities.json`
daneben bindet jede Spieler-Id an den geheimen Schlüssel ihres Spielers (nur Hashes, siehe MULTIPLAYER.md
„Spieler-Identität“) – nicht löschen: ohne sie gehört jede Id wieder dem ersten Schlüssel, der sie nennt.
`/op`, `/deop`, `/grant` und `/revoke` schreiben `admins` bzw. `permissions` in `server.json` zurück.

## Rollen, Rechte und Befehle (0.31)

Jeder Befehl braucht ein **Recht** (Permission-Knoten), z. B. `game.command.kick`. Muster mit `*` decken
mehrere ab: `game.command.*` (alle Befehle des Spiels), `game.*`, `*` (alles). Ein `-` davor verbietet:
`-game.command.op`. Mods haben eigene Knoten `<modid>.command.<name>` (z. B. `tanzmod.*`).

Rechte kommen aus **Gruppen** mit Vererbung und aus Einträgen je Spieler, beide in `server.json` unter
`permissions`. Fehlen die Standardgruppen, legt der Server sie an:

| Gruppe | erbt von | Rechte |
|---|---|---|
| `default` (jeder) | – | `game.command.help`, `game.command.players`, `game.command.perms` |
| `moderator` | default | dazu `kick`, `time`, `weather`, `say`, `status` |
| `admin` | moderator | `*` |

```json
"permissions": {
  "groups": {
    "builder": { "title": "Baumeister", "inherits": ["moderator"], "permissions": ["game.command.give", "-game.command.kick"] }
  },
  "players": {
    "<Spieler-Id>": { "name": "Udo", "groups": ["builder"], "permissions": ["game.command.backup"] }
  }
}
```

Geprüft wird in dieser Reihenfolge: die eigenen Rechte des Spielers, dann seine Gruppen (jeweils erst die
eigenen Knoten der Gruppe, dann die geerbten), zuletzt `default`. Die erste Stelle, an der ein Muster passt,
entscheidet; dort gewinnt das genauere Muster, bei Gleichstand das Verbot. Was nirgends passt, ist verboten.
Wer in `admins` steht, ist in der Gruppe `admin` (`/op` trägt dort ein). Im Einzelspieler und beim Host darf
der Besitzer der Welt alles (`*`), die Server-Konsole ebenso. Ohne `server.json` gelten für Mitspieler die
Standardgruppen.

0.32: `/wegpunkt liste` (alle Wegpunkte, die man sehen darf, mit Entfernung und Richtung) und `/wegpunkt hier [Name]`
(setzt am Standort einen privaten Wegpunkt) darf jeder Spieler (`game.command.waypoint`, öffentlich; verbieten mit
`-game.command.waypoint`).

Jeder Befehl wird auf dem Server geprüft; ohne Recht kommt „Dazu fehlen dir die Rechte …“ im Chat und
`[admin] refused …` im Log. Jeder Spieler bekommt vom Server nur die Befehle, die er benutzen darf: Andere
tauchen weder in `/hilfe` noch in der Vervollständigung auf. Ändern sich Rechte (`/grant`, `/op`, …), gilt
das sofort.

Im Spiel öffnet **Eingabe** den Chat (Belegung unter Optionen → Maus & Tasten → „Chat / Befehle“). Text ohne
`/` geht an alle. Mit `/` erscheinen Vorschläge über der Chatzeile: erst Befehle, dann je nach Argument
Spielernamen, Gegenstände, Wetter, Uhrzeiten, Gruppen und Rechte. **Tab** übernimmt den nächsten Vorschlag,
**Umschalt+Tab** den vorigen; ein Klick auf einen Vorschlag geht auch. In der Spielerliste (**Tab** halten,
Chat geschlossen) sehen Admins „Kick“ und „Bann“ neben jedem Mitspieler (Bann braucht einen zweiten Klick).

Chatzeilen können farbig und anklickbar sein (Server, Mods): Beim Überfahren mit der Maus (Chat offen)
leuchtet der Teil auf und zeigt einen Hinweis; ein Klick führt einen Befehl aus (mit den Rechten des
Klickenden), trägt ihn in die Chatzeile ein, kopiert Text oder öffnet einen Link (erst nach Rückfrage).
Links „als Server ausführen“ kann nur der Server bzw. ein Spieler mit dem nötigen Recht beim Senden erzeugen;
sie gelten nur für die Empfänger und 10 Minuten.

| Befehl | Recht (Standardgruppe) | Wirkung |
|---|---|---|
| `/hilfe [Seite\|Befehl]` | `game.command.help` (alle) | Befehle seitenweise (8 je Seite, „« Zurück“/„Weiter »“ anklickbar) oder ein Befehl genau |
| `/players` | `game.command.players` (alle) | verbundene Spieler mit Gruppe |
| `/rechte [Spieler\|@Gruppe]` | `game.command.perms` (alle); fremde: `game.command.permissions` | Gruppen und Rechte |
| `/gruppen` | `game.command.permissions` (admin) | Gruppen mit Vererbung |
| `/grant <Spieler> <Recht\|@Gruppe>` | `game.command.permissions` (admin) | Recht oder Gruppe geben (in `server.json`) |
| `/revoke <Spieler> <Recht\|@Gruppe>` | `game.command.permissions` (admin) | eigens gegebenes Recht oder Gruppe nehmen |
| `/kick <Name\|#Id> [Grund]` | `game.command.kick` (moderator) | wirft hinaus; der Spieler sieht den Grund |
| `/ban <Name\|#Id\|Spieler-Id> [Grund]` | `game.command.ban` (admin) | sperrt (auch offline per Spieler-Id); Wiederbeitritt wird abgelehnt |
| `/ban <Name\|#Id> --ip [Grund]` | `game.command.ban` (admin) | 0.49: sperrt zusätzlich seine Internetadresse für 24 Stunden |
| `/zulassen <Name\|#Id>`, `/abweisen <Name\|#Id>` (`/allow`, `/deny`) | `game.command.kick` (moderator) | 0.49: lässt einen wartenden Spieler herein oder weist ihn ab; ändert auch die Liste `allowed` |
| `/zuordnen <Name> [früherer Name]` (`/identity`) | `game.command.permissions` (admin) | 0.49: gibt einem Spieler seinen früheren Helden zurück (anderer Rechner, verlorener Schlüssel) |
| `/w <Name> <Text>` | `game.command.help` (alle) | 0.49: flüstert einem Spieler |
| `/unban <Name\|Spieler-Id>` | `game.command.unban` (admin) | hebt die Sperre auf |
| `/save` | `game.command.save` (admin) | speichert die Welt sofort |
| `/backup` | `game.command.backup` (admin) | legt eine Sicherung an (Art „manuell“) |
| `/restore [Datei\|neueste]` | `game.command.restore` (admin) | nur dedizierter Server: sichert den Ist-Stand, spielt die Sicherung zurück und startet neu |
| `/time <HH:MM>` | `game.command.time` (moderator) | Uhrzeit setzen |
| `/weather <klar\|bewölkt\|nebel\|regen\|gewitter\|schnee\|auto>` | `game.command.weather` (moderator) | Wetter festlegen bzw. wieder dem Plan überlassen |
| `/say <Text>` | `game.command.say` (moderator) | Servernachricht an alle |
| `/status` | `game.command.status` (moderator) | Spieler, Tag, Uhrzeit, Einheiten, Gebäude, Laufzeit, Sicherungen |
| `/op`, `/deop <Name\|Spieler-Id>` | `game.command.op` / `.deop` (admin) | Gruppe admin geben bzw. nehmen |
| `/give <Spieler> <Gegenstand> [Menge]` | `game.command.give` (admin) | Gegenstände ins Dorflager des Spielers (bis es voll ist) |

Deutsche Namen gehen auch: `/hilfe`, `/spieler`, `/rechte`, `/gruppen`, `/erlauben`, `/entziehen`, `/kicken`,
`/sperren`, `/entsperren`, `/speichern`, `/sichern`, `/zeit`, `/wetter`, `/geben`. Namen mit Leerzeichen in
Anführungszeichen setzen. Mods können eigene Befehle anmelden (docs/MODDING.md, „Chat-Befehle“).

**Konsole:** Der dedizierte Server liest Befehle von der Standardeingabe, mit oder ohne `/`
(`players`, `say Hallo`). `stop`, `quit` oder `beenden` speichern und beenden den Server.

## Web-Verwaltung (0.42)

Der dedizierte Server bringt eine Verwaltungsseite im Browser mit – ohne Zusatzprogramm, ohne Internet-Dateien.
Beim Start steht im Log `[webadmin] listening on http://127.0.0.1:7780/`; diese Adresse im Browser **auf dem
Server-Rechner** öffnen.

**Anmelden:** Beim ersten Start erzeugt der Server einen zufälligen **Admin-Token** (32 Zeichen), schreibt ihn in
`server.json` unter `webAdmin.token` und gibt ihn **einmal** im Log aus (`[webadmin] Neuer Admin-Token …`). Mit diesem
Token oder einem **Admin-Passwort** meldet man sich an. Das Passwort setzt man auf der Seite unter „Zugang“ oder trägt es
als `"password": "…"` in `webAdmin` ein; der Server ersetzt es beim nächsten Start durch einen Hash (`passwordHash`,
PBKDF2). „Neuen Token erzeugen“ macht den alten sofort ungültig.

**Sprache (0.49):** Die Seite spricht Deutsch und Englisch: zuerst die Sprache des Browsers, oben rechts umschaltbar
(die Wahl bleibt in diesem Browser gespeichert). Antworten des Servers kommen in derselben Sprache; Konsole, Server-Log
und `webadmin.log` bleiben deutsch. Texte: `src/Net/WebAdminTexts49.cs`.

**Was die Seite kann:**

| Bereich | Inhalt |
|---|---|
| Übersicht | Name, Version, Laufzeit, Welt (Kartentyp, Größe, Seed, Tag/Uhrzeit), Spielerzahl, Tick-Last (ms im Mittel/höchstens), Ticks/s, Bilder/s, Mods; Nachricht an alle, Speichern, Sicherung, Neustart, Stopp |
| Spieler | Verbundene mit Spieler-Id, Ping und Rolle; Kicken (mit Grund), Bannen, Admin geben/nehmen |
| Rechte & Sperren | Admins und Spieler mit Gruppen/Rechten, Recht oder `@Gruppe` geben/nehmen, Gruppen ansehen, Sperrliste mit Entsperren, Sperren per Spieler-Id |
| Einstellungen | `server.json`: Name, Begrüßung, Beitritts-Passwort, Höchstzahl, Port, Adresse, Sicherungs-Takt, behaltene Sicherungen, Statuszeile, Pause ohne Spieler, Selbstreparatur; PvP der laufenden Welt |
| Welten | Alle Welten; neue Welt anlegen (Name, Seed, Größe wie im Spiel, Kartentyp, Landbrücken, Gegner, Ereignisse, Arbeiterstufe); aktive Welt wählen (gilt nach einem Neustart) |
| Sicherungen | Liste der Sicherungen der laufenden Welt, neue anlegen, eine wiederherstellen (startet neu) |
| Protokoll | Die letzten Zeilen des Server-Logs, eine Befehlszeile wie die Konsole, das Logbuch der Web-Verwaltung |
| Zugang | Adresse, offene Sitzungen, Admin-Passwort setzen/entfernen, neuen Token erzeugen |

Alle Aktionen laufen wie Konsolenbefehle über die Regeln des Servers (im Log als `[admin] Server (#0): …`). Name,
Begrüßung, Beitritts-Passwort, Sicherungen, Pause, PvP und die Schwierigkeit der KI-Dörfer gelten sofort; Port, Adresse, Spielerzahl und die gewählte
Welt nach einem Neustart. „Neustart“ speichert und beendet den Server mit Code 75 (die Startskripte und systemd starten
ihn wieder); ohne `--no-restart` startet er sich selbst neu und lädt dabei die gewählte Welt. Wurde das Startskript mit
`--world=` aufgerufen, gilt nach dem Neustart dieser Schalter.

**Sicherheit:**

* Standardmäßig hört die Seite nur auf `127.0.0.1` – erreichbar nur vom Server-Rechner selbst. Von einem anderen
  Rechner aus am besten per **SSH-Tunnel**: `ssh -L 7780:127.0.0.1:7780 benutzer@server`, dann `http://127.0.0.1:7780/`
  im eigenen Browser.
* Zugriff aus dem Netz nur ausdrücklich: `webAdmin.bind` bzw. `--admin-bind=0.0.0.0`. Der Server warnt dann im Log. Die
  Seite selbst spricht nur HTTP – also nur hinter einem **Reverse-Proxy mit HTTPS** (z. B. Caddy oder nginx) betreiben
  und den Port 7780 in der Firewall geschlossen lassen.
* Sitzung als Cookie `HttpOnly` und `SameSite=Strict`; jede Änderung (POST) braucht zusätzlich das CSRF-Token der
  Sitzung und darf nicht von einer fremden Seite kommen (`Origin`). Auf `127.0.0.1` antwortet die Seite nur unter den
  Namen `127.0.0.1`, `localhost` und `[::1]` (Schutz gegen DNS-Rebinding). Token und Passwort stehen nie in einer URL.
* Nach 5 Fehlversuchen innerhalb von 10 Minuten ist die Anmeldung von dieser Adresse 1 Minute gesperrt, jede weitere
  Sperre doppelt so lang (höchstens 30 Minuten). Eine Sitzung endet nach `sessionMinutes` ohne Nutzung, spätestens nach 12 h.
* **Logbuch:** Jede Anmeldung (auch fehlgeschlagene), jede Ablehnung und jede Aktion steht mit Zeit und Adresse in
  `webadmin.log` neben `server.json` und als `[webadmin] audit …` im Server-Log.
* Abschalten: `"webAdmin": { "enabled": false }` oder `--admin-port=0`.

## Schutz des Servers (0.43)

* **Paketgröße:** Vor der Anmeldung nimmt der Server nur Pakete bis 64 KB an, danach bis 4 MB (auch entpackt); ein
  größeres Paket trennt die Verbindung. Vor der Anmeldung sind höchstens 40 Pakete erlaubt.
* **Anmelden:** Wer sich nicht binnen 10 s meldet, wird getrennt (Passwortdialog: 60 s je Frage). Je Adresse dürfen
  höchstens 3 Verbindungen gleichzeitig beim Anmelden sein, jede weitere wird sofort getrennt (lokale Adressen sind
  frei; Tests: `--guard-loopback`).
* **Passwort raten:** 5 falsche Beitritts-Passwörter je Adresse (über alle Verbindungen) sind frei, danach sperrt jedes
  weitere die Adresse 30 s, jede Sperre doppelt so lang (höchstens 1 h). Das richtige Passwort hebt die Zählung auf.
* **Spam (Stufe „mittel“):** Chat 8 Zeilen auf einmal, danach 1 je Sekunde; Befehle (auch „/…“) 300 auf einmal, danach
  60 je Sekunde. Darüber wird verworfen und gewarnt („Du schreibst zu schnell …“), bei anhaltender Flut fliegt der
  Spieler („Zu viele Nachrichten (Spam).“). Server-Log: `[guard] …`.

## Sicherungen

* Eine Sicherung ist eine Zip-Datei der ganzen Welt in `Saves/World_###/backups/`, Name
  `JJJJMMTT-HHMMSS-mmm_<Art>.zip`. Sie wird erst als `.tmp` geschrieben, geprüft und dann umbenannt.
* Arten: `auto` (Zeitplan) und `beenden` (sauberes Beenden) wechseln sich ab, davon bleiben
  `backupsKept`; `manuell`, `vor-update` (eine Welt aus einer älteren Spielversion wird geladen) und
  `vor-wiederherstellung` (Ist-Stand vor einem Zurückspielen) behalten je die letzten 5.
* Einzelspieler und Host: Optionen → „Sicherungen der Welt“ (aus, 10, 15, 30, 60 min) und
  „Sicherungen behalten“ (3, 5, 10, 20). Beim Verlassen der Welt kommt eine Sicherung `beenden` dazu.
* Hauptmenü → Welt laden → **Sicherungen**: Liste mit Zeit, Art, Version und Größe; „Wiederherstellen“
  fragt nach und sichert vorher den aktuellen Stand, damit sich das Zurückspielen rückgängig machen lässt.
  0.43: Die Sicherung wird neben der Welt (`World_###.restore-neu`) entpackt und geprüft, dann tauschen die Ordner per
  Umbenennen; ein abgebrochener Tausch wird beim nächsten Öffnen der Weltliste fertiggestellt oder zurückgenommen.
* Beschädigter Spielstand (unlesbares JSON, kaputtes Archiv, fehlende `metadata.json` oder
  `world_config.json`): Das Spiel zeigt die Fehler und bietet die neueste heile Sicherung an, statt
  abzustürzen. Der Server ersetzt die Welt mit `restoreCorrupt` selbst und behält den kaputten Stand als
  Sicherung `vor-wiederherstellung`.
* Daneben gibt es wie bisher die leichte Ordnerkopie `backup/` beim Speichern (eine Stufe zurück).

## Leerer Server und Status (Konzept 5.6)

Mit `pauseWhenEmpty: true` hält der Server die Simulation an, sobald niemand verbunden ist
(`[server] no players connected: simulation paused`), und lässt sie beim nächsten Beitritt weiterlaufen.
In der Pause fallen die Zeitplan-Sicherungen weg (der Stand ändert sich nicht). Alle `statusLogSeconds` schreibt er eine Zeile
`[server] status: players=… paused=… day=… time=… units=… buildings=… uptime=… backups=… fps=…`.

## Plattformen und Pfade

* Alle Pfade gehen durch .NET bzw. Godot und vertragen Leerzeichen und Umlaute (Benutzername
  „Jürgen“, Ordner „Spielstände“). Das Spiel schreibt nur nach `user://` (`%APPDATA%\Gnomeworks`),
  nicht nach „Dokumente“; ein von OneDrive umgeleiteter Dokumente-Ordner spielt also keine Rolle.
  Liegt der Spielordner selbst in OneDrive, „Immer auf diesem Gerät behalten“ einstellen, sonst lädt
  der erste Start alle Dateien nach.
* `tools/platform_check.ps1` prüft das automatisch: Build ohne Warnungen, dedizierter Server ohne
  Fenster, Spielstände, Mods, Einstellungen und `server.json` in Ordnern mit Leerzeichen und Umlauten,
  Sicherung beim Beenden und Selbstreparatur einer beschädigten Welt; mit `-Release` zusätzlich das
  Release-Zip, entpackt in einen Ordner mit Umlauten.

### Linux / Ubuntu (0.35: fertige Version)

Das Linux-Paket ist für x86_64 (64-Bit-PC/Server). Godot und die .NET-Laufzeit stecken im Paket; das Spiel
braucht nur glibc ab 2.28 (Ubuntu 20.04 und neuer, Debian 10 und neuer). Seit 0.42 läuft .NET ohne ICU
(`InvariantGlobalization`), libicu ist also nicht mehr nötig:

```sh
sudo apt install curl unzip python3         # python3 (oder jq) liest die Antwort von GitHub
sudo useradd -m -s /bin/bash gnomeworks        # eigener Benutzer für den Server (empfohlen)
sudo -u gnomeworks mkdir -p /home/gnomeworks/server && cd /home/gnomeworks/server
sudo -u gnomeworks wget https://github.com/FreeSoccerHDX/TheGame/releases/latest/download/start-server.sh
sudo -u gnomeworks chmod +x start-server.sh
sudo -u gnomeworks ./start-server.sh --world=Server --port=7777
```

* `start-server.sh` lädt beim ersten Start `Gnomeworks-<Version>-linux.zip` der neuesten Version (curl oder
  wget), prüft sie gegen die SHA-256-Prüfsumme, die GitHub zum Paket nennt (`"digest"`, sonst das Release-Asset
  `SHA256SUMS`; bei Abweichung oder ohne Prüfsumme Abbruch), entfernt die Dateien einer früheren Version laut deren
  `release_manifest.txt`, entpackt sie (unzip, python3 oder bsdtar) neben sich und startet den Server. Eine bestimmte
  Version: `GW_VERSION=0.35.0 ./start-server.sh`; ein Paket von der Platte oder einem Spiegel: `GW_ZIP=/pfad/zum.zip`
  (ungeprüft, mit `GW_SHA256=<Prüfsumme>` geprüft). Alle Assets eines Release: `sha256sum -c SHA256SUMS`
  (nicht signiert).
  Solange das Repository privat ist, braucht der Download `GITHUB_TOKEN=<Token> ./start-server.sh` (mit curl).
* Update des Servers: Server beenden, die Programmdateien löschen (`Gnomeworks.x86_64`, `Gnomeworks.pck`,
  `data_Gnomeworks_linuxbsd_x86_64/`) und `start-server.sh` wieder starten – oder das neue Zip darüber entpacken.
  Welt, `server.json`, Sicherungen und Logs liegen im Ordner `Server` neben dem Skript und bleiben (0.42).
* Konsole: Befehle über die Standardeingabe (`players`, `say Hallo`, `stop`). Im Hintergrund mit Konsole:
  `tmux new -s gnomeworks ./start-server.sh`, später `tmux attach -t gnomeworks`. **Strg+C** speichert und beendet,
  ebenso SIGTERM und SIGHUP (0.42).
* Pfade unterscheiden Groß- und Kleinschreibung: Mod-Ids und Dateinamen in `data/` müssen genau passen.
* Ohne Bildschirm und Grafikkarte: `--headless` braucht weder X11 noch Wayland noch Vulkan.
* Firewall: den UDP-Port freigeben, z. B. `sudo ufw allow 7777/udp` (bei einem Cloud-Server auch in dessen
  Firewall/Sicherheitsgruppe), und am Router UDP 7777 an den Server weiterleiten.

**systemd** (Neustart nach Absturz und nach `/restore`, Start beim Hochfahren). Das Paket enthält die Vorlage
`gnomeworks.service`:

```
[Unit]
Description=Gnomeworks Server
After=network-online.target
Wants=network-online.target

[Service]
User=gnomeworks
WorkingDirectory=/home/gnomeworks/server
ExecStart=/home/gnomeworks/server/Gnomeworks.x86_64 --headless -- --server --no-console --no-restart
Restart=on-failure
RestartForceExitStatus=75
KillSignal=SIGINT
TimeoutStopSec=60

[Install]
WantedBy=multi-user.target
```

```sh
sudo cp gnomeworks.service /etc/systemd/system/      # Pfade und Benutzer darin anpassen
sudo systemctl daemon-reload && sudo systemctl enable --now gnomeworks
journalctl -u gnomeworks -f                          # Log
```

Die Daten liegen dann in `Server/` neben dem Programm (der Ordner muss dem Benutzer `User` gehören; 0.42).
`SIGINT` (wie Strg+C) speichert und legt die Sicherung `beenden` an; Exit-Code 75 nach `/restore` startet den
Dienst mit der zurückgespielten Welt neu. Unter systemd gibt es keine Konsole (`--no-console`); Befehle dann im
Spiel als Admin.

### Linux aus dem Quellcode

* Godot 4.7.2 .NET (x86_64) und das .NET-10-SDK; einmal `dotnet build Gnomeworks.csproj` und
  `godot --headless --path . --import`, dann `godot --headless --path . -- --server ...`; der systemd-Dienst
  startet dann `ExecStart=/opt/godot/godot --headless --path /opt/gnomeworks -- --server --no-console --no-restart`.

### Windows

* `Server starten.cmd` im entpackten Windows-Paket (oder allein in einem leeren Ordner: es lädt das Spiel dann
  selbst, mit PowerShell). Schalter wie oben, z. B. `"Server starten.cmd" --world=Server --port=7777`.
* Windows fragt beim ersten Start nach der Firewall: „Private Netzwerke“ erlauben (bzw. UDP 7777 freigeben).

### Release-Pakete bauen (für Entwickler)

`powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_release.ps1 [-Platforms windows,linux]` exportiert
beide Versionen mit Godot (`--export-release`, Exportvorlagen 4.7.2 .NET), packt sie und das Quell-Zip und nennt
den Befehl zum Hochladen. Der .NET-Teil wird eigenständig veröffentlicht und braucht die Laufzeitpakete
`Microsoft.NETCore.App.Runtime.win-x64` bzw. `.linux-x64` im NuGet-Cache; `-AllowNuGetDownload` lädt fehlende
einmal von nuget.org.
