# Tests

| Was | Befehl | Dauer |
|---|---|---|
| Core-Tests | `$env:CORETESTS_SHARDS=3; dotnet run --project tools/CoreTests` | ~6 min neben anderen Läufen, in einem Stück ~12 min |
| Rundgang gezielt | `<godot> --path . -- --shots=run\shots --saves=run\saves --settings=run\settings.json --tour-only=workers,village,<key>` | 2–5 min |
| Mehrspieler gezielt | `powershell -File tools\mp_test.ps1 -RunDir <neuer Ordner> -Strict -Only <keys>` | 4–6 min |
| **Volltest parallel** (vor einem Release) | `powershell -ExecutionPolicy Bypass -File tools\test_parallel.ps1 -Project <Staging-Kopie> -Tag <name>` | etwa 1 h (geschätzt, seit 0.49 mit Warteschlange) |
| **Große Stadt** (vor einem Release) | `powershell -NoProfile -ExecutionPolicy Bypass -File tools\city_bench.ps1` | ~1 min je Lauf, höchstens 3 Läufe |
| Gezielt, parallel | `powershell -ExecutionPolicy Bypass -File tools\test_parallel.ps1 -Only <tour keys> -MpOnly <mp keys>` | wie der längste Teil |

`<godot>` = `%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`.
`test_parallel.ps1` passt sich dem PC an: Es startet den nächsten Test erst, wenn CPU, RAM und GPU genug Luft haben, und lässt immer etwa 15 % frei (`-MinFree`). Laufende Tests bricht es nicht ab.

Testfenster öffnen außerhalb der Bildschirme und nehmen keinen Fokus: `test_parallel.ps1` legt dafür `tools/test_window.cfg` als `override.cfg` in
seine Kopien. Wer von Hand testet, kopiert die Datei genauso in die Testkopie, nie in den Arbeitsordner (sonst ist auch das eigene Spielfenster weg).

Heldenskins: `<godot> --headless --path . res://src/Tour/SkinSheet.tscn -- --settings=run\skin.json --skin-check=60` prüft, dass kein
Teil der Figur schwebt (alle Kostüme, jede Form mit kleinsten und größten Reglern, Zufallsskins, mehrere Posen; ~10 s);
`--skin-out=<ordner>` (ohne `--headless`) macht Bilder des Editors.
Er prüft auch Bogen und Armbrust in seinen Händen (0.52); `--weapon-sheet=run\sheets` ohne `--headless` malt beide in allen Phasen des Schusses von fünf Seiten
und in der Ich-Ansicht und nennt den größten Sprung je Bild, auch beim Abbrechen des Spannens (`--weapon-skin=N` nimmt Kostüm N).
Tour-Schlüssel: `Main.TourSteps()` (src/Main/Main.cs) plus `intro` (Laufen/Abbauen am Anfang und Speichern/Laden am Ende
des Volltests). Mehrspieler-Schlüssel: `$script:GroupKeys` in tools/mp_test.ps1.

## Wie oft testen? (0.49)

1. **Nach einer Änderung** nur die betroffenen Tests, siehe „Welche Tests braucht eine Änderung?“.
2. **Vor einem Release genau ein Volltest.** Danach laufen nur noch die Schlüssel, die rot waren oder deren Code geändert wurde.
   Ein zweiter Volltest nur nach einer größeren Änderung (`affected_tests.ps1` meldet „VOLLTEST EMPFOHLEN“).
3. **Wacklig ist ein Fehler im Test.** Allein grün heißt nicht erledigt: Ursache suchen (fremder Zustand, feste Wartezeit, Rundung,
   halb geladene Welt) und beheben. Grenzen nicht ohne Beleg lockern.
4. Regeln und Zahlen gehören in die Core-Tests. Rundgang und Mehrspieler prüfen, was nur mit Bild, Welt oder Verbindung sichtbar ist.

## Große Stadt als Grenze vor dem Release (0.51)

`tools\city_bench.ps1` baut die Stadt des Benchmarks (600 Gebäude, 1 500 Gnome, `--bench-city=near,far,top`) und vergleicht mit festen
Grenzen (`$limits` im Skript). Das Projekt muss gebaut sein, das Spiel öffnet ein Fenster außerhalb der Bildschirme. Exit 0 = alles eingehalten, 1 = eine Grenze
in jedem Lauf gerissen, 2 = kein Ergebnis.

- **Gezählte Werte** (Speicher je Bild und je Takt, Zeichenaufrufe, Dreiecke) hängen kaum an der Last des Rechners.
- **Zeiten** (Takt, FPS) werden durch andere Programme nur schlechter: Es zählt der beste von höchstens drei Läufen, und sobald alle
  Grenzen einmal eingehalten sind, ist Schluss. Die Grenzen liegen weit über einem ruhigen Lauf. Sie finden einen doppelt so langen
  Takt, keine 10 %. Dafür alt und neu abwechselnd messen (`docs/PERFORMANCE.md`).
- Gerissen: erst die Zeile `[city47] allocating` und `tick:` im Protokoll lesen, dort steht der Verursacher. `--bench-types` nennt die
  Datentypen des Speichermülls. Grenzen nur mit Messung und Begründung in `docs/PERFORMANCE.md` anheben.

## Welche Tests braucht eine Änderung? (0.49)

`powershell -NoProfile -ExecutionPolicy Bypass -File tools\affected_tests.ps1 -Base <commit>` nennt Core-Tests, Rundgang- und
Mehrspieler-Schlüssel und die fertige Befehlszeile für `test_parallel.ps1` (ohne `-Base`: seit dem letzten Tag). Es startet nichts.

- `-WorkTree` zählt nicht committete und neue Dateien mit, `-Files` zeigt die Gründe je Datei, `-Json` ist für Skripte,
  `-Base abc~1 -Head abc` prüft einen alten Commit.
- „VOLLTEST EMPFOHLEN“: Kerndatei, Helfer vieler Schritte oder über 40 % aller Schlüssel betroffen. „UNBEKANNT“: Datei in
  `tools/test_map.json` eintragen.
- Neue Funktion oder neuer Schlüssel: Dateimuster und Schlüssel in `tools/test_map.json` ergänzen, dann `-Check` (Exit 1, wenn ein
  Schlüssel fehlt oder nicht existiert; nennt auch Dateien ohne Eintrag).
- Die Auswahl ersetzt den Volltest vor einem Release nicht. Wird ein Fehler erst im Volltest gefunden, den fehlenden Schlüssel in der
  Karte nachtragen.

## tools/test_parallel.ps1 (0.34)

Ersetzt den sequenziellen Volltest (ein Rundgang-Prozess mit ~90 Schritten + `mp_test.ps1` ohne `-Only`, 1,5–2 h).

1. Baut das Projekt einmal (`dotnet build`, `--import`) und kopiert es pro Teil nach `<WorkRoot>\<Tag>\w01…w15` (je rund 400 MB).
2. **Rundgang:** die Schritte werden in Rundgang-Reihenfolge in zusammenhängende Blöcke geteilt, ausgeglichen nach den
   Sekunden je Schritt in `tools/test_times.json`. T1 ist genau der Anfang des Volltests (`intro`, alle Schritte vor
   `workers`, `workers`, `village`, …); jeder andere Teil beginnt mit `workers,village` und läuft dann seinen Block.
   Ein Schritt läuft also immer nach den Schritten, die im Volltest direkt vor ihm kamen (außer denen anderer Blöcke).
   Jeder Schritt nach `village` lädt seit 0.49 vorher eine frische Welt, siehe „Frische Welt je Schritt“.
3. **Mehrspieler:** die `-Only`-Schlüssel werden auf die Teile verteilt (längste zuerst); Schlüssel einer Prüfgruppe
   oder eines eigenen Servers bleiben zusammen (crafting+vitals, building+stations, events+clanevents,
   cavalry+siege+raids). Jeder Teil hat einen eigenen Laufordner und eigene Ports (`-PortBase`, 20 je Teil; 8765 nie).
4. Die Rundgang-Teile laufen gleichzeitig, die zehn Mehrspieler-Teile aus einer Warteschlange: zwei neben den fünf
   Rundgang-Teilen, danach vier (`-Load 9`: Rundgang zählt 1, Mehrspieler 2). Im ersten 0.49-Volltest liefen alle zugleich,
   rund 30 Spiele: Sie standen bis zu 150 s still, kein Mehrspieler-Teil wurde rechtzeitig fertig. Am Ende eine Zusammenfassung (auch in `<WorkDir>\summary.txt`): je Teil Prüfungen,
   Fehler, Minuten, dann jede `ok=False`- und `FAIL`-Zeile und Ausnahmen, Gesamtzeit. Exit-Code 0 nur ohne Fehler.

**Nachlauf (0.49):** Rote Schlüssel laufen am Ende automatisch einmal allein. Wieder rot = echter Fehler (Exit 1). Allein grün =
„WACKELIG“ (Exit 2): kein sauberer Durchlauf, Ursache beheben; Wiederholungen zählt `%TEMP%\gw_ptest\flaky.json`. Exit 0 nur, wenn
alles sofort grün war. `-NoRetry` schaltet ab, `-RetryOf <Tag>` holt Nachläufe eines fertigen Laufs nach, mit `-DryRun` zeigt es nur
den Plan. Bei über 25 nötigen Nachläufen oder wenn die meisten Teile abbrachen, gibt es keinen Nachlauf: Dann ist etwas
Grundlegendes kaputt.

**Fremde CPU-Last (0.49):** Die Tests laufen mit Priorität BelowNormal und verhungern, wenn andere Programme die CPU füllen (Spiele
standen bis zu 515 s still). Vor dem Lauf und vor den Nachläufen wartet das Skript deshalb, bis Programme mit normaler Priorität
eine Minute lang unter 40 % der CPU belegen (`-OtherCpu 40`, 0 = nicht warten), höchstens 60 Minuten (`-OtherWaitMinutes`), dann
startet es mit Warnung. Die Zusammenfassung nennt die fremde Last während des Laufs; bei „WARNUNG“ rote Prüfungen erst bei freiem PC
wiederholen, bevor man im Code sucht.

**Verbindungsprüfungen (0.49):** Nur der erste Mehrspieler-Teil macht alle (`mp_test.ps1 -Connection full`), die anderen laufen mit
`short` und starten nur die Welten, die ihre Schlüssel brauchen. Ist eine Verbindungsprüfung rot, laufen alle Schlüssel dieses Teils
mit `full` nach. „N checks not run because …“ heißt: Ein Spiel fehlte; diese Schlüssel laufen gemeinsam nach.

Parameter: `-TourShards 5 -MpShards 10` (0 = Teil weglassen; gezielte Läufe nehmen selbst weniger), `-Load 9`, `-WorkRoot` (Standard `%TEMP%\gw_ptest`; nicht im
Projektordner, sonst übersetzt `dotnet build` die Kopien mit), `-NetTimeoutMs 60000` (ENet-Zeitlimit der
Mehrspieler-Spiele statt 12 s, Umgebungsvariable `GW_NET_TIMEOUT_MS`), `-SkipBuild` (Kopien desselben `-Tag` wieder
verwenden, z. B. um einen Teil zu wiederholen), `-SaveTimes` (gemessene Schrittzeiten nach `tools/test_times.json`;
nach jedem Lauf stehen sie in `<WorkDir>\tour_times.json`), `-TimeoutMinutes 45`, `-DryRun` (nur die Einteilung zeigen).

Einen fehlgeschlagenen Teil wiederholen: die Schlüssel aus der Zusammenfassung nehmen, z. B.
`test_parallel.ps1 -Tag rc1 -SkipBuild -Only <keys von T3> -MpShards 0`.

Kopiert wird ohne `.git`, `.claude` (alte Agenten-Worktrees, mehrere GB), `.vs`/`.vscode`/`.idea`, `.godot\editor`,
`.godot\mono\temp\obj`, `obj`, `screenshots`, Laufordner (`run*`, `mprun*`, `ptest*`) und Unterordner, die selbst ein
Worktree (`.git`-Datei) oder ein eigenes Godot-Projekt (`project.godot`) sind (0.43).

**Schrittzeiten pflegen (0.43):** `tools/test_times.json` hat zwei Teile. `tour` = gemessene Sekunden je
Rundgang-Schritt (Zeile `[auto] tour time:` am Ende jedes Rundgangs). `mp` = Sekunden je Mehrspieler-Schlüssel;
das sind Schätzungen (ein Schlüssel läuft im gemeinsamen Szenario mit anderen), seit 0.43 an den Teil-Laufzeiten des
0.42-Volltests geeicht – `-SaveTimes` ändert sie nicht, sie werden von Hand gepflegt.
- Nach einem Volltest: `-SaveTimes` beim nächsten Volltest mitgeben, oder nachträglich `<WorkDir>\tour_times.json`
  über `tools\test_times.json` kopieren (dieselbe Form).
- Neuer Schritt: einmal gezielt messen, z. B. `test_parallel.ps1 -Only <key> -MpShards 0 -SkipCore -SaveTimes`
  (nur die gemessenen Schlüssel werden ersetzt, alle anderen bleiben). Bis dahin zählt er mit `tourDefault` (20 s).
- Mehrspieler-Schlüssel ohne Eintrag zählen mit `mpDefault`; neue Schlüssel bekommen eine Schätzung in `mp`.

## Englische Fassung (0.49)

Im Code und in `data/` stehen die Texte auf Deutsch; `data/lang/en/*.json` enthält die Übersetzung, die das Spiel beim Anzeigen einsetzt
(`src/Game/Lang49.cs`). Touren und Mehrspieler-Tests laufen immer auf Deutsch, außer mit `--lang=en`.

- Neuer oder geänderter Text: `dotnet run --project tools/LangTool -- update`, dann den leeren Eintrag füllen (`list` zeigt die offenen,
  `show "<Text>"` das Ergebnis). `update --prune` entfernt Einträge, deren Text es nicht mehr gibt.
- Der Core-Test „language 0.49“ prüft Platzhalter, verwaiste Einträge und die Zahl der offenen Texte (`openAllowed` in `tools/LangTool/areas.json`).
- `--lang=en --lang-report=<datei>` schreibt bei jedem Bild einer Tour auf, wo noch Deutsch steht oder ein englischer Text abgeschnitten ist.
- Selbst gezeichneter oder gemessener Text braucht `L.T(…)`, ein Control mit einem Spielernamen `.Raw()`.

## Frische Welt je Schritt (0.49)

Vor jedem Rundgang-Schritt werden Fenster, Dialoge, Baumodus, Tasten, Einstellungen, Fenstergröße, Tempo und Testschalter
zurückgesetzt (`src/Tour/TourReset49.cs`). Was ein Schritt offen ließ, steht als `[auto] leak: <Schritt> left …` im Protokoll.
Jeder Schritt nach `village` lädt außerdem den Spielstand, der direkt nach `village` entstand (3–5 s, unter Last bis 11 s).

`--tour-fresh=all` (Standard) | `none` (nur aufräumen) | `<keys>` | `off` (wie vor 0.49; zeigt, ob ein Schritt nur wegen seines
Vorgängers scheitert).

## Regeln für neue Schritte

- Ein Tour-Schritt muss mit `--tour-only=workers,village,<key>` allein laufen **und** nach allen anderen Schritten.
  Was er braucht (Platz in der Tasche, Zutaten, Lager, freie Baufläche, Arbeiter), stellt er selbst her: Von Schritten nach
  `village` bleibt nichts übrig. `$TourNeeds` in tools/test_parallel.ps1 wirkt deshalb nur für Schritte bis `village`.
- Fehlt eine Voraussetzung, meldet die Prüfung `ok=False` mit Grund. Nie still überspringen, nie eine Ergebniszeile ohne `ok=`.
- Auf Ereignisse und Zustände warten, nicht auf Sekunden; Dauern in Spieltakten vergleichen (`(now + 180) - now` ist nicht immer 180).
- Neue Schritte erscheinen automatisch in der Einteilung (geschätzt mit 20 s, bis `-SaveTimes` echte Zeiten speichert;
  siehe „Schrittzeiten pflegen“).
- Ein Mehrspieler-Schritt muss mit `-Only <key>` allein laufen (auch mit
  `-Connection short`).
- Wartezeiten in Prüfungen großzügig wählen: im Volltest laufen ~25 Godot-Prozesse gleichzeitig.
- Mehrspieler-Starts enden bei Bereitschaft, Prozessende oder 180 s ohne Lebenszeichen, nicht nach fester Zeit. Jeder Testserver hat
  einen eigenen Config-Ordner. Kann eine Gruppe nicht starten, steht dort `FAIL [x] N checks not run because …`.
- `mp_test.ps1 -Connection short` lässt Verbindungsprüfungen weg, die die `-Only`-Schlüssel nicht brauchen (Standard `full`).
- Keine Prüfung darf an echter Zeit oder FPS hängen: Dauer mit `TestClock`/`TestTick` messen, Raten je Tick oder je Bildzeit,
  Rechenkosten als CPU-Zeit (Core-Tests) oder als billigster von mehreren Messwerten. FPS nur ins Log schreiben.
- Arbeiterstufe: neue Welten beginnen auf Stufe 0. `--shots`, `--mp-test` und eine nackte `GameAuthority` (Core-Tests, Benchmarks)
  laufen auf Stufe 2; `--worker-level=<0..2>` oder `authority.WorkerStart` setzt eine andere.
- Feierabend (0.44): in `--shots`, `--mp-test`, `--village-sites-only` und einer nackten `GameAuthority` aus – Arbeiter
  arbeiten auch nachts wie bisher. Wer ihn prüft, setzt `authority.NightRestEnabled = true` (Schritt `night44`, Core-Tests `night44`).
  Das Spieltempo startet immer mit 1×.
- Ware bewegt sich nur durch Träger: Wer Erzeugnisse im Lager erwartet, schaltet `transport` ein **und** sorgt für einen
  zweiten freien Arbeiter und einen vollen Ausgang (`TransportRules.OutputCap`), oder schickt einen mit `TransportCommand`.
  Schritt `transport` prüft Hinweis, Knopf und Trägerzahl; `[transport]`-Zeilen im Protokoll zeigen Warnungen und Träger.

## Absturzbericht und Laden (0.39)

- Testläufe (`--shots`, `--mp-test`, `--server`, Benchmarks, ohne Fenster) legen keine Sitzungsdatei an. `--crash-dir=<Ordner>`
  schaltet den Absturzbericht für einen Lauf ein, `--crash-logs=<Ordner>` nennt den Ordner der Protokolle (mit `--log-file`).
- Echter Absturz: `<godot> --path . --log-file <o>\logs\a.log -- --saves=<o>\saves --settings=<datei> --crash-dir=<o>\crashes
  --crash-logs=<o>\logs --simulate-crash=overflow` (auch `native`, `exception`, `kill`), danach derselbe Aufruf mit
  `--crash-wait` statt `--simulate-crash`: `[crash] check done: 1 report(s), dialog open True`. Aus Git Bash gestartet
  schreibt Windows kein Ereignis; PowerShell `Start-Process` benutzen.
- `--load-probe=<Welt,…>` lädt Welten aus `--saves` und schreibt je Welt die Zeit bis zum Ladebildschirm und den längsten
  Stillstand (`[loadprobe]`, nur Messwerte).

## Fertige Versionen prüfen (0.35)

Installer: `tools\build_installers.ps1 -OutDir <Ordner von build_release.ps1>` baut beide aus den exportierten Ordnern
(Windows braucht Inno Setup 7). Prüfen: neu installieren, in `build_info.txt` eine kleinere Version eintragen und nochmal
installieren (Upgrade), eine größere (muss ablehnen), entfernen (0.49: der Deinstaller löscht den Ordner `update` und fragt nach den Welten; ohne Rückfrage bleiben sie). Windows: `/VERYSILENT /SUPPRESSMSGBOXES /LOG=<datei>`.
Linux: `HOME=<Testordner> sh …-linux-install.sh`, geht auch mit `dash` in der Git Bash (ohne das Spiel zu starten).

0.42 Linux-Paket: `share/` im Zip enthält Menüeintrag (`io.github.FreeSoccerHDX.Gnomeworks.desktop`,
`StartupWMClass=Gnomeworks` = Godots Wayland-App-Id/X11-Klasse), Symbole 16–512 px (`tools/generate_logo.py
--linux-icons`) und AppStream-Daten (`….metainfo.xml`); der Installer kopiert sie nach `~/.local/share` und lässt Menü
und `~/.local/bin/gnomeworks` über `start.sh` starten. Ohne `sha256sum` bricht er ab. `build_release.ps1` lässt
Laufzeit-Dateien weg (createdump, mscordbi, mscordaccore, clrgc*, LTTng-Provider, Microsoft.VisualBasic*; auch aus der
deps.json) und schreibt `SHA256SUMS` (unsigniert) für alle Assets. Anzeige: `project.godot` verlangt Wayland
(`display_server/driver.linuxbsd`), ohne Wayland-Sitzung nimmt Godot selbst X11; die Option „Anzeige-Treiber“ (nur im
exportierten Linux-Spiel, zum Testen `--display-driver-dir=<Ordner>`) schreibt `override.cfg` neben das Programm,
einmalig geht `--display-driver x11` bzw. `GNOMEWORKS_DISPLAY_DRIVER=x11 ./start.sh`. Ein Flatpak gibt es nicht; es
bräuchte ein Manifest mit der Freedesktop-Runtime, `--socket=wayland --socket=fallback-x11 --device=dri --share=network`,
und die App-Id oben (Notiz, nicht geplant).
Signale: Strg+C, SIGTERM und SIGHUP speichern und beenden wie das Schließen des Fensters (kein Absturzbericht);
`--simulate-signal=SIGTERM:20` (auch auf dem Server) spielt das nach 20 s nach.

0. `tools\city_bench.ps1` (große Stadt, siehe oben bei „Große Stadt als Grenze vor dem Release“) muss mit 0 enden.
1. `powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_release.ps1 -OutDir <Ordner außerhalb des Projekts>`
   (bricht ab, wenn der Godot-Export scheitert oder Dateien fehlen; Godot selbst endet dann trotzdem mit Code 0). Es schreibt auch
   `release_notes.md`: Der Abschnitt der Version kommt aus `docs/CHANGELOG.md`, die Zeile „Weltformat: <n>“ aus `WorldFormat.Current`.
2. `powershell -NoProfile -ExecutionPolicy Bypass -File tools\check_release.ps1 -OutDir <derselbe Ordner> -WorkDir <leerer Ordner>`
   prüft den Inhalt beider Zips (Lizenzen, Weltformat, kein Rundgang, keine Beispiel-Mods, keine Pfade des Baurechners), startet das
   Windows-Spiel aus einem Ordner mit Leerzeichen und Umlaut mit `--self-check` (Menü, Lizenzen, neue Welt, speichern, laden; Bilder in
   `<WorkDir>\pictures` ansehen) und lässt einen Client einem Server des Pakets beitreten. Profil und Einstellungen liegen dabei im
   `WorkDir`. Spielerversionen kennen `--shots`, `--mp-test` und die anderen Test-Schalter nicht (`src/Game/TestSwitches49.cs`). Wer den
   Rundgang in einer exportierten Version braucht, baut mit `build_release.ps1 -TestBuild` (nie veröffentlichen).
3. Server: `"Server starten.cmd" --world=T --port=<frei> --bind=127.0.0.1 --saves=<o> --settings=<datei> --quit-after=60`;
   `/restore` über die Konsole (Standardeingabe `restore neueste`) muss „Sicherung wiederhergestellt – starte den Server neu“ zeigen.
4. Updater: Zip kopieren, in `build_info.txt` eine höhere Version eintragen, dann
   `Gnomeworks.console.exe -- --update-auto --update-test-zip=<zip> --update-no-restart --update-dir=<o> --update-shots=<o>`
   (optional `--update-test-mbps=25` oder `--update-test-url=http://127.0.0.1:<port>/<zip>`); `update.log` zeigt den
   Download in 10-%-Schritten und das Update-Fenster (eine Kopie des Spiels in `<o>\window`), der Spielordner danach die neue `build_info.txt`. 0.43: Liegt eine
   `SHA256SUMS` neben dem Test-Zip, wird gegen sie geprüft (falsche Summe = Abbruch); ohne sie steht „Testpaket ohne
   SHA256SUMS“ im Log. 0.49: Steht in der `build_info.txt` des Test-Zips ein anderes `worldformat=` und gibt es Welten, fragt der
   Dialog nach und `--update-auto` bleibt dort stehen. Echte Releases ohne passende Prüfsumme werden nie installiert.
5. Linux (ohne WSL hier nicht automatisch): auf einem Ubuntu-Rechner `./start-server.sh --world=T` und ein Client vom
   Windows-PC; `start-server.sh` lässt sich unter Git Bash mit einem Platzhalter-Zip (`GW_ZIP=…`) auf Entpacken,
   Konsole und den Neustart nach Code 75 prüfen.
