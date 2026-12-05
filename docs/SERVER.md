# Server betreiben – Admin, Sicherungen, Plattformen (Version 0.19, Roadmap-Stufe 48)

Für Leute, die einen dedizierten Server oder eine Host-Welt betreuen. Technik des Netzes:
[MULTIPLAYER.md](MULTIPLAYER.md). Konzept: Kapitel 5.6 (Server ohne Spieler), 16 und 17.

## Start

```
Godot_v4.7.2-stable_mono_win64_console.exe --headless --path <Spielordner> -- --server [--config=<server.json>]
```

* Ohne `--config` liegt `server.json` neben dem Ordner `Saves`, also unter Windows in
  `%APPDATA%\ModularSandbox\server.json`, unter Linux in
  `~/.local/share/godot/app_userdata/ModularSandbox/server.json`. Fehlt die Datei, schreibt der Server
  sie beim ersten Start mit den Standardwerten.
* Schalter auf der Kommandozeile gehen vor (`--world=`, `--port=`, `--bind=`, `--max-players=`), sonst
  gilt die Datei.
* `--no-console`: kein Lesen von der Standardeingabe (z. B. wenn sie nicht angeschlossen ist).
* `--no-restart`: `/restore` beendet den Server mit Exit-Code 75, statt ihn selbst neu zu starten
  (für systemd, Docker oder Skripte, die den Neustart übernehmen).
* Exit-Code 3: Die Welt ist beschädigt, und es gibt keine heile Sicherung (siehe unten).

## server.json

Kommentare (`//`) und ein Komma am Ende sind erlaubt. Bei einem Fehler in der Datei startet der Server
mit den Standardwerten und meldet den Fehler im Log.

| Feld | Standard | Bedeutung |
|---|---|---|
| `name` | „Modulare Sandbox Server“ | Name des Servers (Log, Begrüßung) |
| `world` | `Server` | Weltname; gibt es sie noch nicht, wird sie angelegt |
| `port` | 7777 | UDP-Port |
| `bind` | leer (alle) | IP-Adresse, z. B. `127.0.0.1` nur lokal |
| `maxPlayers` | 8 | Höchstzahl gleichzeitiger Spieler |
| `password` | leer | Passwort zum Beitreten; Spieler tragen es im Mehrspieler-Dialog ein |
| `admins` | `[]` | Spieler-Ids (32 Hex-Zeichen, im Spiel unter Optionen bzw. in `settings.json`) |
| `motd` | leer | Begrüßung im Chat bei jedem Beitritt |
| `backupMinutes` | 30 | Sicherung alle N Minuten (0 = aus; Kommazahlen erlaubt) |
| `backupsKept` | 10 | so viele automatische Sicherungen bleiben, die ältesten fallen weg |
| `pauseWhenEmpty` | false | ohne Spieler die Simulation anhalten (sonst läuft die Welt weiter) |
| `statusLogSeconds` | 300 | Statuszeile im Log alle N Sekunden (0 = aus) |
| `restoreCorrupt` | true | beschädigte Welt beim Start durch die neueste heile Sicherung ersetzen |
| `mods` | fehlt | Liste der Mod-Ids, die der Server aktiviert; fehlt = Auswahl bleibt wie sie ist |

Gesperrte Spieler stehen in `bans.json` neben `server.json` (Spieler-Id, Name, Grund, wer, wann).
`/op` und `/deop` schreiben die Admin-Liste in `server.json` zurück.

## Rollen und Befehle

Rollen: **Admin** und **Spieler**. Admin ist, wer in `admins` steht, beim Spiel mit „Für Mitspieler
öffnen“ der Host selbst, und immer die Server-Konsole. Jeder Befehl wird auf dem Server geprüft; ohne
Rechte kommt eine Meldung im Chat („Dazu fehlen dir die Rechte …“) und eine Zeile
`[admin] refused …` im Log.

Im Spiel öffnet **Enter** den Chat (Belegung unter Optionen → Steuerung → „Chat / Befehle“). Text ohne
`/` geht an alle. In der Spielerliste (**Tab** halten) sehen Admins „Kick“ und „Bann“ neben jedem
Mitspieler (Bann braucht einen zweiten Klick).

| Befehl | Wer | Wirkung |
|---|---|---|
| `/hilfe`, `/players` | alle | Befehlsliste, verbundene Spieler mit Rolle |
| `/kick <Name\|#Id> [Grund]` | Admin | wirft hinaus; der Spieler sieht den Grund |
| `/ban <Name\|#Id\|Spieler-Id> [Grund]` | Admin | sperrt (auch offline per Spieler-Id); Wiederbeitritt wird abgelehnt |
| `/unban <Name\|Spieler-Id>` | Admin | hebt die Sperre auf |
| `/save` | Admin | speichert die Welt sofort |
| `/backup` | Admin | legt eine Sicherung an (Art „manuell“) |
| `/restore [Datei\|neueste]` | Admin | nur dedizierter Server: sichert den Ist-Stand, spielt die Sicherung zurück und startet neu |
| `/time <HH:MM>` | Admin | Uhrzeit setzen |
| `/weather <klar\|bewölkt\|nebel\|regen\|gewitter\|auto>` | Admin | Wetter festlegen bzw. wieder dem Plan überlassen |
| `/say <Text>` | Admin | Servernachricht an alle |
| `/op`, `/deop <Name\|Spieler-Id>` | Admin | Adminrechte geben bzw. nehmen |
| `/status` | Admin | Spieler, Tag, Uhrzeit, Einheiten, Gebäude, Laufzeit, Sicherungen |

Deutsche Namen gehen auch: `/spieler`, `/kicken`, `/sperren`, `/entsperren`, `/speichern`, `/sichern`,
`/zeit`, `/wetter`. Namen mit Leerzeichen in Anführungszeichen setzen.

**Konsole:** Der dedizierte Server liest Befehle von der Standardeingabe, mit oder ohne `/`
(`players`, `say Hallo`). `stop`, `quit` oder `beenden` speichern und beenden den Server.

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
  „Jürgen“, Ordner „Spielstände“). Das Spiel schreibt nur nach `user://` (`%APPDATA%\ModularSandbox`),
  nicht nach „Dokumente“; ein von OneDrive umgeleiteter Dokumente-Ordner spielt also keine Rolle.
  Liegt der Spielordner selbst in OneDrive, „Immer auf diesem Gerät behalten“ einstellen, sonst lädt
  der erste Start alle Dateien nach.
* `tools/platform_check.ps1` prüft das automatisch: Build ohne Warnungen, dedizierter Server ohne
  Fenster, Spielstände, Mods, Einstellungen und `server.json` in Ordnern mit Leerzeichen und Umlauten,
  Sicherung beim Beenden und Selbstreparatur einer beschädigten Welt; mit `-Release` zusätzlich das
  Release-Zip, entpackt in einen Ordner mit Umlauten.

### Linux

* Godot 4.7.2 .NET (x86_64) und das .NET-8-SDK; einmal `dotnet build ModularSandbox.csproj` und
  `godot --headless --path . --import`.
* Pfade unterscheiden Groß- und Kleinschreibung: Mod-Ids und Dateinamen in `data/` müssen genau passen.
* Beispiel-Unit für systemd (`/etc/systemd/system/modsandbox.service`):

```
[Unit]
Description=Modulare Sandbox Server
After=network-online.target

[Service]
User=sandbox
WorkingDirectory=/opt/modsandbox
ExecStart=/opt/godot/godot --headless --path /opt/modsandbox -- --server --no-console --no-restart
Restart=on-failure
RestartForceExitStatus=75
KillSignal=SIGINT
TimeoutStopSec=60

[Install]
WantedBy=multi-user.target
```

  `SIGINT` (wie Strg+C) speichert und legt die Sicherung `beenden` an. Wer die Konsole braucht, startet
  den Server stattdessen in `tmux`/`screen` ohne `--no-console`. Firewall: UDP-Port freigeben
  (`ufw allow 7777/udp`).
