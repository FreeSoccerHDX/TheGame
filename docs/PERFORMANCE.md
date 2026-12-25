# Leistung – viele Arbeiter (Version 0.12, Roadmap-Stufe 28 teilweise)

Ziel: 1000, 5000 und 10 000 aktive Arbeiter-Gnome, auch in nicht geladenen Gebieten, ohne dass
Server-Takt, Bildrate oder Netz einbrechen. Nahe Einheiten verhalten sich wie bisher.

Messrechner: AMD Ryzen 5 5600X (6 Kerne), NVIDIA RTX 3070 Ti, Windows 11, Godot 4.7.2 .NET.
Andere Prozesse liefen teils parallel (Werte sind daher eher pessimistisch).

## Messwerkzeug

```
<godot> --path . --headless -- --bench-units=N [--bench-seconds=30] [--bench-warmup=30] [--bench-seed=4242]
<godot> --path . -- --bench-units=N --bench-render [--bench-seconds=15] [--bench-warmup=10]
        --saves=DIR --settings=FILE [--bench-shot=DATEI.png]
```

- Welt 10 × 10 km. Ein Zehntel der Arbeiter (mindestens 100) arbeitet im Lager neben dem Helden
  im Wald, der Rest in Lagern zu je 50 auf Ringen ab 700 m – weit weg von jedem Spieler.
  Aufträge: 60 % Holz, 25 % Stein, 15 % Laufen; untätige Arbeiter bekommen alle 5 s neue Aufträge.
- Ein simulierter Netz-Client steht neben dem Helden; jedes Ereignis an ihn wird kodiert (NetCodec)
  und gezählt.
- Kopflos: 60 Takte/s simulierte Zeit nach einer Aufwärmzeit. Mit Bild: echte Welt, echte Bilder.
- Ausgabe: eine Zeile `[bench] units=N mode=... tick avg/p95/max ... frame avg/p95 ... fps ...
  path searches/s ... memory ... net bytes/s ... ms/s: search/active/coarse/separate/net ...
  snapshot=...`.

- `--bench-profiler` (0.15): derselbe Lauf mit eingeschaltetem In-Game-Profiler; gibt zusätzlich
  `[bench] profiler: … units.search=… units.active=…` (Ø ms je Takt) aus. 10 000 Arbeiter, kopflos:
  Profiler aus 0,805 ms, an 0,770 ms Takt Ø (Unterschied im Rauschen, Rechner unter Last).
- Im Spiel: F2 halten + F (Bild) bzw. + T (Server-Takt) zeigt dieselbe Aufteilung live
  (`src/Game/Profiler.cs`, `src/UI/ProfilerOverlay.cs`).

## Ergebnisse

### Kopflos (Server-Takt; Takt = ein 60-Hz-Schritt der Authority)

| Arbeiter | vorher Takt avg / p95 / max | nachher Takt avg / p95 / max | Einheiten-ms pro Sekunde | Netz B/s (1 Client) vorher → nachher | Lieferungen/s vorher → nachher | Snapshot vorher → nachher |
|---|---|---|---|---|---|---|
| 1 000 | 3,13 / 10,7 / 81 ms | 0,13 / 0,51 / 2,8 ms | 7 | 242 k → 21 k | 6,3 → 15,7 | 109 KB / 15 ms → 170 KB / 21 ms |
| 5 000 | 9,14 / 24,0 / 112 ms | 0,61 / 2,19 / 4,7 ms | 35 | 370 k → 93 k | 4,6 → 66,3 | 343 KB / 28 ms → 795 KB / 49 ms |
| 10 000 | 12,6 / 35,3 / 307 ms | 0,90 / 2,62 / 6,0 ms | 53 | 380 k → 152 k | 2,2 → 133 | 592 KB / 33 ms → 1,57 MB / 79 ms |

Die Einheiten laufen in festen Schritten mit 30 Hz: bei 10 000 Arbeitern sind das 53 ms je Sekunde,
also im Mittel **≈ 1,8 ms je 30-Hz-Schritt** (Ziel: deutlich unter 4 ms; p95 eines 60-Hz-Takts
2,6 ms, Maximum 6 ms). Aufteilung bei 10 000 (ms/s): Pfadsuche 18,7 (89 Suchen/s) · nahe
Einheiten 12,6 · grobe Einheiten 11,0 · Abstoßung 7,4 · Netz 2,4 · Einteilung 0,7.
Speicher: 68 MB verwaltet, 249 MB Arbeitsspeicher.

Vorher waren Arbeiter teils blockiert (Pfadsuchen über das Limit, verstopfte Wege), daher die
niedrigen Lieferraten; nachher arbeiten alle Arbeiter, und der Snapshot wächst mit den Haufen
(10 000: ~7 700 Haufen) und den abgebauten Knoten.

### Mit Bild (Host, Kamera beim Lager des Helden)

| Arbeiter (davon nah) | vorher FPS / Bild avg / p95 | nachher FPS / Bild avg / p95 | Einheiten-Takt avg | Gnom-Ansicht je Bild | Arbeitsspeicher vorher → nachher |
|---|---|---|---|---|---|
| 1 (Leerlauf) | – | 141 / 7,1 / 11,2 ms | 0,07 ms | 0,06 ms | 848 MB |
| 1 000 (100) | 17,7 / 56,5 / 72,1 ms | 163 / 6,1 / 6,8 ms | 0,18 ms | 0,7 ms | 1274 → 877 MB |
| 5 000 (500) | 4,0 / 253 / 314 ms | 135 / 7,4 / 11,3 ms | 0,51 ms | 1,8 ms | 3050 → 920 MB |
| 10 000 (1000) | lief nicht (Godot „Element limit reached“, RID-Grenze) | 128 / 7,8 / 12,1 ms | 0,76 ms | 2,6 ms | → 990 MB |

Bei 10 000 sind 1000 Arbeiter im Sichtbereich: 64 als volle Modelle, 936 als Instanzen
(MultiMesh); 854 Zeichenaufrufe, ~11 000 Knoten im Szenenbaum. Ziel „60 FPS mit ~1000 sichtbaren
Einheiten“ ist erfüllt. (Mit Bild ohne Aufwärmen der groben Simulation sind die ersten Sekunden
teurer; die Messung beginnt nach 10 s.)

Rundgang-Schritt „many gnomes“ (500 Arbeiter bekommen gleichzeitig Befehle im dichten Wald):
153 FPS, 407 Pfadsuchen in 6 s, 398 der 500 Arbeiter laufen oder arbeiten nach 6 s.

### Auf dem zusammengeführten Stand 0.12 (Auftragsbörse, Lagergrenzen, Träger, Rasten, Nahrung)

Gleiche Messungen nach dem Einbau in den Stand mit der Auftragsbörse (Agent A), Forschung (D) und
Nahrung (B). Andere Agenten liefen parallel; die Bild-Werte schwanken daher stark (10 000 mit Bild:
116 FPS in einem ersten, 79 FPS in einem zweiten Lauf unter Last).

Kopflos, Takt avg / p95 / max (60 Hz), Einheiten-ms je Sekunde (inkl. Auftragsbörse):

| Arbeiter | mit Befehlen (wie oben) | ms/s | Auftragsbörse aktiv (`--bench-jobs`) | ms/s | Börse ms/s |
|---|---|---|---|---|---|
| 1 000 | 0,17 / 0,29 / 4,7 ms | 10 | 0,15 / 0,56 / 3,1 ms | 8 | 3,0 |
| 5 000 | 0,50 / 2,39 / 5,6 ms | 30 | 0,73 / 2,57 / 9,8 ms | 43 | 13,2 |
| 10 000 | 0,74 / 2,52 / 6,1 ms | 41 | 1,12 / 3,32 / 8,1 ms | 66 | 17,9 |

`--bench-jobs`: keine Befehle, Standard-Prioritäten; Dorfzentrum im Lager des Helden, ein Lager
(Storehouse) in jedem fernen Lager, in jedem vierten eine Sammlerhütte; echte Lagergrenzen. Nach
60 s bei 10 000: 3 163 sammeln, 756 tragen Haufen, 45 arbeiten in Sammlerhütten, 6 036 warten noch
auf die Börse (64 Arbeiter je 0,5 s). Bei 1 000/5 000 ist das Lager voll: 663 bzw. 2 402 Arbeiter
rasten (kosten fast nichts). Bei 10 000 Einheiten also ≈ 2,2 ms je 30-Hz-Schritt mit Börse.

Vor den Anpassungen kostete die Auftragsbörse bei 10 000 (6 000 untätige Arbeiter) 115 ms/s mit
Spitzen von 93 ms alle 0,5 s; jetzt 18 ms/s, Spitze 8 ms (siehe unten).

Mit Bild (15 s nach 10 s Aufwärmen; zweiter Lauf, Rechner unter Last):

| Arbeiter (nah) | FPS | Bild avg / p95 | Einheiten-Takt avg | Gnom-Ansicht |
|---|---|---|---|---|
| 1 000 (100) | 116 | 8,6 / 11,9 ms | 0,24 ms | 1,4 ms |
| 5 000 (500) | 90 | 11,2 / 15,7 ms | 0,89 ms | 2,5 ms |
| 10 000 (1000) | 79 (erster Lauf 116) | 12,7 / 21,0 ms | 1,76 ms | 3,6 ms |
| 10 000 mit Börse | 103 | 9,7 / 23,3 ms | 0,75 ms | 3,0 ms |

Rundgang „many gnomes“ (500 Arbeiter, dichter Wald): 108–161 FPS, ~430 Pfadsuchen in 6 s, 405–439
der 500 arbeiten nach 6 s.

Weniger Lieferungen je Sekunde als oben, weil Sammler jetzt (Agent A) im Umkreis von 14 m um ihren
Sammelpunkt bleiben und danach untätig werden; das Messwerkzeug gibt ihnen nur Laufbefehle.

## Was optimiert wurde

**Simulation (GameAuthority.UnitSim.cs, GameAuthority.Units.cs)**
- Feste Schritte mit 30 Hz (höchstens 6 je Bild) statt eines Schritts je Bild.
- Simulationsstufen (Stufe 28): Arbeiter innerhalb 200 m eines Spielers laufen voll (Pfade,
  Abstoßung, jeder Schritt), jenseits 230 m grob: ein Schritt je Sekunde (nach Id versetzt),
  gerade Linie mit 85 % Tempo, eine ganze Last auf einmal abbauen (ohne Effekte), nächster Knoten
  per Ringsuche im Knotenraster. Beim Näherkommen **Rekonstruktion**: freier Platz (nicht in
  Gebäuden oder Bäumen) und neuer Pfad.
- Pfadsuche in Scheiben (128 Zustände je Scheibe, 1 ms je Schritt; warten Arbeiter auf eine
  Suche, bis 2,5 ms, solange der ganze Schritt unter ~3 ms bleibt; höchstens 6 laufende Suchen),
  gewichtetes A* für Arbeiter (Gewicht 1,3: im Wald ~7× weniger Zustände bei gleich langem Weg,
  `NavSearch.HeuristicWeight`, Spielerfigur unverändert) und Pfad-Zwischenspeicher
  (2-m-Startzelle, 1-m-Ziel, 60 s, verworfen bei Gebäudeänderung).
- Zwischenspeicher: Bodenhöhen (0,5-m-Gitter, bilinear), Hindernis-Kacheln (16 m, 15 s, verworfen
  beim Fällen), Knotendaten je Arbeiter, Knotensuche je Mittelpunkt, Belegung der Knoten (alle
  0,25 s gezählt), Abladestellen (jede Sekunde, je Arbeiter gemerkt).
- Abstoßung über ein flaches 1-m-Raster statt Hash-Tabelle; Haufen mit Raumindex (PileStore);
  ResourceField-Cache der Authority größer (512 k Einträge).
- Einstiegspunkte für die Auftragsbörse: `UnitIdle(unit, dt)` (je untätigem Arbeiter und Schritt),
  `UnitSpeedFactor`, `UnitGatherFactor`, `RemoveUnit(id)`, `UnitStats`.

**Netz (UnitSync.cs, ClientMirror.cs)**
- Interessenbereich je Spieler: Zustände (UnitUpsertEvent) nur für Arbeiter innerhalb 190 m,
  beim Betreten des Bereichs nachgeholt (Revisionszähler je Arbeiter).
- Positionen gepackt (`UnitPosesEvent`, Binärformat: Id-Delta, Zentimeter, Richtung in 1/256,
  Tempo, Tätigkeit; ~10 statt ~110 Bytes), innerhalb 64 m 5× je Sekunde, weiter weg 1×.
- 0.47.1: friedliche Einheiten bis 400 m, Zustand und Position 1× je Sekunde. Gemessen für einen Gast 300 m vor
  1500 Gnomen, alle 2 s 300 neue Befehle: 37 KB/s Zustände (JSON ohne Kompression) und 3 KB/s Positionen.
- Der Host liest die Arbeiter direkt aus der Authority (keine Positionen an sich selbst).
- Kleinere Snapshots: Standardwerte der Arbeiter werden nicht geschrieben.

**Darstellung (UnitView.cs, WorkerModel.cs, ItemPileView.cs)**
- Höchstens 64 volle Modelle (nächste und ausgewählte, bis 45 m, wiederverwendet), der Rest als
  MultiMesh (vereinfachter Körper + Mütze in Teamfarbe), über 180 m nichts.
- Gemeinsame Meshes und Materialien statt Kopien je Gnom; Bodenhöhe je Gnom gemerkt.
- Haufen: Knoten nur noch für Haufen bis 190 m um die Kamera, Bodenhöhe einmal je Haufen statt
  jedes Bild (vorher fraßen 4000+ Haufen ~12 ms je Bild).

**Auftragsbörse bei vielen Arbeitern (GameAuthority.Jobs.cs, 0.12-Zusammenführung)**
- Die Arbeiter einer Prüfung (bis 64 je 0,5 s) werden auf die Takte bis zur nächsten Prüfung
  verteilt (eine Tafel je Prüfung wie bisher): keine Spitzen mehr.
- Je Auftrag einmal je Tafel vorberechnet: belegte Plätze, Lager voll, nächste Abladestelle
  (`Prepare`); Abladestellen mit gemerkten Grundflächen und einem 64-m-Raster für Haufen;
  Rohstoff-Listen um Abladestellen aus dem gemeinsamen Zwischenspeicher (`NodesAround`);
  Belegung der Knoten gemeinsam mit der Simulation (viermal je Sekunde gezählt).
- Rasten: ein rastender Arbeiter vergleicht je Schritt nur seine Rastzeit (kein Laufen, keine Suche).
- Ferne Arbeitsplätze und Träger laufen in der groben Simulation weiter (ein Schritt je Sekunde mit
  der gesammelten Zeit; WorkplaceTick bekommt dt ≈ 1 s), CoreTest „jobs: far from every player“.

## Tests

- CoreTests (tools/CoreTests/UnitSimTests.cs): ferner Arbeiter sammelt und liefert grob (ohne
  Pfadsuche), Rekonstruktion auf freiem Platz, Interessenfilter mit Nachholen beim Näherkommen,
  Pfad-Zwischenspeicher, Positionsformat.
- Rundgang: Schritt „many gnomes“ (500 Arbeiter am Helden, Bild `many_gnomes`).

## Grenzen / offen

- Haufen- und Knotenereignisse (NodeChangedEvent, Pile*) gehen weiterhin an alle Clients, auch
  aus fernen Lagern; der Snapshot enthält alle Arbeiter und Haufen (10 000: 1,57 MB, 79 ms).
  Nächster Schritt: Interessenbereich auch für Haufen/Knoten und ein gestaffelter Snapshot.
- Pfadsuche bleibt der größte Posten; jetzt kostet vor allem das Glätten des Wegs
  (Linienprüfungen in NavSearch.Finish, ~0,5 ms je Suche). Ideen: gröberes Wegraster für lange
  Wege, gemeinsame Wege für Gruppen.
- Grobe Arbeiter brauchen beim ersten Mal Knotendaten aus dem ResourceField (kalter Cache nach
  dem Laden: die ersten Sekunden kosten mehr).
- Grobe Arbeiter laufen geradeaus (durch Hindernisse); erst die Rekonstruktion setzt sie auf
  freien Platz. Ein ferner Spieler-Client sieht sie nie dort.
- Neues Ereignis `UnitPosesEvent` → Protokollversion sollte beim Zusammenführen erhöht werden.
- Maschinen und Netze (Stufen 26/27) haben noch keine Hintergrundsimulation. (0.30: erledigt, siehe „0.30 – Simulationsstufen S1/S2“.)

### Stand 0.13 (Werkzeuge, Mine, Brunnen, Feldpflege, Förster, Heldenarbeit)

Gleicher Lauf wie oben (`--headless -- --bench-units=N --bench-seconds=20 --bench-jobs`), Server-Takt avg / p95 / max:

| Arbeiter | Takt avg / p95 / max | Netz B/s | Schnappschuss |
|---|---|---|---|
| 1 000 | 0,17 / 0,72 / 2,7 ms | 17 k | 135 KB / 15 ms |
| 5 000 | 0,80 / 2,74 / 10,5 ms | 57 k | 622 KB / 56 ms |
| 10 000 | 0,92 / 2,62 / 7,3 ms | 70 k | 900 KB / 40 ms |

### Stand 0.14 (Gegner, Wachtürme, Herden)

| Arbeiter | Takt avg / p95 / max |
|---|---|
| 1 000 | 0,19 / 0,77 / 2,1 ms |
| 5 000 | 0,90 / 3,12 / 10,6 ms |
| 10 000 | 1,05 / 3,10 / 9,9 ms |

## 0.19 – load tests, profiling, 100 000 × 100 000 world (roadmap stage 47)

### Tools

Headless load test (authority only, real world generation and ResourceField, no rendering):

```
<godot> --headless --path . -- --bench-load=small|large|huge [--bench-seconds=20] [--bench-warmup=15]
        [--bench-workers=N] [--bench-world=M] [--bench-buildings=N] [--bench-enemies=N] [--bench-seed=S]
        [--bench-out=FILE.json] [--no-events] [--no-factions] [--bench-keep-save]
powershell -ExecutionPolicy Bypass -File tools\load_bench.ps1 -Presets small,large,huge -Runs 3   # medians, summary.csv
```

| Preset | Workers | World | Buildings | Enemies |
|---|---|---|---|---|
| small | 1 000 | 10 000² | 120 | 40 |
| large | 10 000 | 25 000² | 1 000 | 200 |
| huge | 30 000 | 100 000² | 3 000 | 400 |

Workers live in camps of ~50 spread over the whole world (home camp 10 %), each camp has a storehouse;
player 1 stands at home, player 2 at the farthest camp, so most units run coarse. Random events fire every 15 s.
Output: `[bench-load]` lines, a German/English summary line, JSON (`src/Net/LoadBench.cs` `LoadBenchResult`)
and CSV next to it (default `user://bench`). Per profiler section: avg, median, p95, p99, max; the 5 slowest
ticks with their top section; memory (managed / working set); world generation, population, save and load
time (load is verified against the saved counts), save size, Welcome snapshot size, net bytes/s of one client.

Multiplayer load test (optional, not part of `tools/mp_test.ps1`):

```
powershell -ExecutionPolicy Bypass -File tools\mp_load.ps1 -Clients 16 -Preset large -Seconds 30
```

Starts a dedicated server (`--server-stats=5 --bench-populate=PRESET`, temporary saves, free port on 127.0.0.1)
and one headless process with N bot clients (`--bench-clients=N --join=HOST:PORT`, `src/Tour/BenchBots.cs`:
walk circles at 20 Hz, ping, order 10 workers every 5 s). Server prints `[server] load:` (tick median/p95/p99,
bytes and packets per guest and second, Welcome size), the bots print bytes per client by event type.

### Results (headless, medians of 3 runs, 20 s measured after 15–20 s warm-up)

Machine: RTX 3070 Ti PC; during all runs 6–7 other Godot processes of parallel agents were running
(two of them at 1+ GB), so absolute numbers are noisy; the "after" runs had more background load than "before".

| Preset | | Tick median / p95 / p99 | Units avg | Populate | Save | Load | Snapshot | Memory managed / WS |
|---|---|---|---|---|---|---|---|---|
| small | before | 0.179 / 0.476 / 1.512 ms | 0.182 ms | – | 214 ms, 0.42 MB | 20 ms | 81 KB | 12 / 213 MB |
| small | after | 0.168 / 0.679 / 2.010 ms | 0.223 ms | 118 ms | 222 ms, 0.42 MB | 28 ms | 81 KB | 12 / 217 MB |
| large | before | 1.396 / 2.826 / 4.083 ms | – | 1 476 ms | 453 ms, 3.48 MB | 61 ms | 655 KB | – |
| large | after | 1.650 / 4.827 / 6.396 ms | 1.838 ms | 514 ms | 718 ms, 3.85 MB | 101 ms | 744 KB | 39 / 234 MB |
| huge | before | 3.682 / 6.390 / 8.334 ms | 2.517 ms | 10 594 ms | 373 ms, 8.48 MB | 122 ms | 1 713 KB | 76 / 266 MB |
| huge | after | 5.528 / 12.813 / 17.728 ms | 5.032 ms | 1 525 ms | 1 187 ms, 10.96 MB | 260 ms | 2 006 KB | 81 / 272 MB |

The tick got more expensive after the fixes because the colony actually works now: in "huge" before,
28 851 of 30 000 workers stayed idle (auto-employed 1 149); after, ~5 900 are employed (Gather ~5 760),
which means more moving units (active and coarse movement, separation, net) and bigger saves (more changed regions).

### Hot spots found and fixed

1. **Job board scan starved large colonies** (`JobRules.ScanBudgetFor`, `GameAuthority.Jobs.TickJobs`). The scan looked at
   64 idle workers per 0.5 s, so with 28 000 idle workers each one was looked at every ~4 min. Now the budget is
   1/16 of the queue (64..4096 per interval) with a 0.6 ms time box per tick. Huge: board checks 128/s → ~420/s,
   employed workers 1 149 → ~5 900; `--bench-units=10000 --bench-jobs` A/B (old budget vs new): auto 1 940 → 2 060,
   wood in the stockpile after 20 s 2 625 → 6 188, tick avg 1.19–1.66 → 1.65–1.72 ms. Only queues over 1 024 workers change.
2. **Spawning next to many buildings was O(buildings)** (`GameAuthority.FreeSpot`). `BuildingStore` has a lazy 64 m
   cell index (`Near`). Huge population: 10 594 ms → 1 525 ms; large 1 476 → 514 ms. Same as in-game spawning of workers
   at a town centre in a big city.
3. **Save of many changed regions was serial** (`WorldChanges.Save`): ~250 region files, each gzip + atomic write +
   flush + read-back validate, on the main thread (huge after fix 1: 2 904 ms). Regions are now written in parallel
   (max 8 threads, same files, same atomic write): 1 140–1 223 ms for 206–213 files.
4. Separation (`SeparateUnits`): the tuple dictionary is now an open-addressing hash with compact arrays (identical
   results, Core test). One single-run A/B in huge: 92 → 62 ms/s; in the final runs with 5× more moving workers and
   a busier machine it is 88–98 ms/s, so the gain is not clear under this noise. The cost is crowd density (50 workers
   per camp in 1 m cells), not the hash.

### Multiplayer load (server and bots on the same machine, plus the other agents' processes)

| Run | Server tick median / p95 / p99 (idle median) | Out per guest | Welcome | RTT |
|---|---|---|---|---|
| small, 8 clients | 0.185 / 2.9 / 3.8 ms (0.092) | ~20 KB/s | 69 KB | 14 ms |
| large, 16 clients | 1.57 / 8.3 / 12.3 ms (0.6) | ~67 KB/s | 646 KB (~2.4 s to join) | – |

Per client by type (large): MovesMsg 20 KB/s, NodeChangedEvent 13.6 KB/s (59/s), UnitUpsertEvent 8.3 KB/s,
PileUpsertEvent 7 KB/s, UnitPosesEvent 5 KB/s (interest-filtered), VillageEvent 2.5 KB/s.

### 100 000 × 100 000 checks (tour step `scaling`, `--tour-only=scaling`)

- Generation of a new 100 000² world: 1.7–1.9 s.
- Teleport to the four corners (first dry land on the diagonal; the outer 4 km are ocean): terrain settles in 0.7–0.9 s, hero on the ground.
- Float precision: at ±49 000 m a float step is 3.9 mm; the existing floating origin (WorldView.Rebase) keeps the
  local position under 600 m (step 0.008 mm). Hero walk: largest per-frame step 0.03 m, no jitter.
- Hero WalkTo and worker Move paths at the corner work; 161–165 FPS; map (M) of the corner draws 178 chunks in 4.1 s.
- Save of the visited 100k world: 4 KB (only changed regions are stored).

### Open

- Node/pile/village events and MovesMsg are broadcast to every guest without interest filtering (~45 KB/s per guest in "large"). Done in 0.20 (see below).
- Welcome snapshot is 0.65 MB (large) to 2 MB (huge); joining a huge server takes several seconds. Done in 0.20 (92 KB / 275 KB, ~1.1 s).
- Dense crowds (50 workers in one camp) dominate unit simulation time (separation ~90 ms/s in huge).
- ~~Save still runs on the main thread~~ – 0.20: asynchronous save, see below.

## 0.20 – asynchronous save

Saving no longer blocks the game. `SaveSystem.Save` only **captures** on the main thread: small files are serialised
to bytes, units and item piles are cloned (`Unit.Clone`, `ItemPile.Clone`), changed regions are copied under the
`WorldChanges` lock (immutable `ResourceState` records; the region is marked saved, a failed write marks it again).
`SaveWriter` (src/Game/SaveWriter.cs, Godot-free) then writes on one background task: sorting/JSON/gzip of the copies,
all temp files written, flushed and validated, and only if every file is good they replace the old files
(metadata.json last). A failed batch replaces nothing (`Speichern fehlgeschlagen: …`, old files intact).
One writer, batches in order; a request that arrives while an earlier one for the same world still waits is merged
into it (newest file wins). Backup zips are queued jobs behind the save. Loading, deleting, restoring, the world list
and quitting wait for the writer (quit: "Speichern …" badge until done; `_ExitTree` waits as a safety net);
`/save` and `/backup` answer when the files are on disk. Guest player files waiting in the writer are read from there.

`--bench-load` measures it like the game: capture, then the authority keeps ticking while the writer works.
Medians of 3 runs (busy machine):

| Preset | Before: save on the main thread | After: main thread (capture) | After: background write | Ticks during the write (max tick) |
|---|---|---|---|---|
| small | 183 ms | 13.9 ms | 100 ms | ~700 (1.9 ms) |
| large | 721 ms | 24.8 ms | 572 ms | ~340 (10.9 ms) |
| huge | 1 117 ms | 28.2 ms | 1 051 ms | ~215 (19.5 ms) |

The rest of the capture is mostly buildings.json (serialised on the main thread, since the nested states' `Clone()`
do not carry every field) and the unit clones. In-game the log prints every save:
`[save] World_001: 14 files, … ; capture X ms (main thread), write Y ms (background)`.
- Save still runs on the main thread (parallel, but the autosave of a huge world blocks ~1.2 s).

## 0.20 – interest management (players get only what is near them)

Design and protocol: [MULTIPLAYER.md](MULTIPLAYER.md), "Interesse". Guests have an interest area of 512 m regions
(enter within 1024 m of the hero, leave beyond 1280 m); node/pile/spawn events and building detail changes go only
to guests whose area holds them, a region coming in is sent whole (`InterestEvent`), the Welcome holds only the area.

`tools/mp_load.ps1` (bots all stand at the home camp, so units near them still arrive), same machine with other
agents' Godot processes running:

| Run | | Out per guest | Client recv | Welcome | Join (connect → Welcome) | Server tick median |
|---|---|---|---|---|---|---|
| large, 16 clients | before (2 runs) | 67.1 / 67.5 KB/s | 59.7 / 62.6 KB/s | 647 KB | 2186 / 2150 ms | 1.53 / 1.58 ms |
| large, 16 clients | after (2 runs) | 35.5 / 36.6 KB/s | 34.6 / 35.1 KB/s | 92 KB | 1144 / 1081 ms | 2.17 / 1.71 ms |
| huge, 8 clients | before | 97.2 KB/s | 134 KB/s | 1741 KB | 2975 ms | 4.35 ms |
| huge, 8 clients | after | 73.8 KB/s | 74.9 KB/s | 275 KB | 1110 ms | 4.63 ms |

Per client by type, large before → after: NodeChangedEvent 13.5 → 0.28 KB/s, PileUpsertEvent 6.8 → 0.03 KB/s,
BuildingUpsertEvent 1.0 → 0.27 KB/s, MovesMsg 20.3 → 18.4 KB/s (no own echo; all 16 bots stand together),
UnitUpsertEvent 9.6–13.0 → 8.3 KB/s, UnitPosesEvent ~5 KB/s and VillageEvent ~2.2 KB/s unchanged (near / global).
Huge: NodeChangedEvent 22.6 → 0.14, PileUpsertEvent 13.0 → 0.02, UnitUpsertEvent 23.7 → 4.8 KB/s (far spawns no longer
broadcast); what is left is UnitPosesEvent (~57 KB/s, the 3 000 workers of the home camp around the bots).
Server tick: no measurable cost (within the noise of the busy machine).

Headless `--bench-load` (simulated client at the farthest camp) prints the Welcome parts now
(`[bench-load] snapshot parts` / `area snapshot parts`): units were 97 % of it. Full snapshot vs. the guest's:
large 650 KB → 28 KB (124 of 10 200 units, all 1 000 buildings = 17 KB), huge 1 894 KB → 59 KB (55 KB of it buildings).

Open: the Welcome near a big camp is still units (3 000 workers at home in huge ≈ 220 KB); sending it in parts over a
few frames was not needed (join ~1.1 s). Buildings stay global (17–55 KB in the Welcome).

## 0.30 – Simulationsstufen S1/S2 für Maschinen und Netze (Stufe 28 abgeschlossen)

Code: `src/Net/GameAuthority.FarSim.cs` (BuildingLod, BuildingSimStats), Aufrufe in GameAuthority.Machines.cs,
.StationCrafting.cs, .Power.cs, .Units.cs, .Logistics.cs, .Interest.cs.

**Wie es vorher war.** Arbeiter fern aller Spieler liefen seit 0.12 grob (S2). Dorfbetriebe (Sägewerk, Dampfmaschine,
Felder, Herden, Förster) hängen an Arbeitern oder an 1–2-s-Zeitgebern und liefen damit schon grob. Aber: Maschinen
(Ofen, Säge) und Fertigungsstationen (Werkbank, Lagerfeuer) liefen in jedem Takt für jedes Gebäude der Welt (TickMachines
ging jeden Takt über *alle* Gebäude, je Maschine LINQ-Rezeptsuche), Stromnetze wurden überall viermal je Sekunde
ausgeglichen, und Arbeiter *in* einer Mühle oder Mine zählten ihren Fortschritt auch weit weg mit 30 Hz.

**S1 (Spieler innerhalb 200 m):** unverändert, jeder Takt. **S2 (weiter als 230 m von allen Spielern, auch ganz ohne
Spieler auf einem Dedicated Server):**
- Maschinen und Stationen sammeln die Zeit und laufen einmal je Sekunde (nach Id versetzt, ohne erfundene Zeit). Die
  Spanne wird in *genauen Teilschritten* abgearbeitet, die am nächsten Ereignis enden (Stück fertig, Brennstoff
  verbraucht; eine stehende Maschine erst 1 ms, damit sie mit ihrer wahren Rate anläuft). Verbrauch, Ausstoß und
  Brennstoff stimmen daher mit S1 überein (S1 verliert sogar den Überhang des letzten Takts je Stück, S2 nicht).
- Gebäudeliste zwischengespeichert (neu bei Hinzufügen/Entfernen), Einteilung nah/fern zweimal je Sekunde.
- **Rekonstruktion:** Maschinenzustand ist reine Daten (Fortschritt, Fächer, Brennstoff). Kommt ein Spieler näher, wird
  die offene Spanne sofort abgearbeitet; ebenso bevor jemand etwas hineinlegt oder herausnimmt (Träger, `InsertInto`/
  `ExtractFrom`), bevor ein Spieler das Fenster nutzt (`MachineInReach`/`StationInReach`), vor dem Speichern und für
  jede 512-m-Region, die in den Interessenbereich eines Gastes kommt (Beitritt und `InterestEvent`) – Gäste bekommen
  also immer den genauen Stand. Fern laufende Maschinen schicken höchstens einmal je Sekunde ein Update (nur an Gäste,
  deren Bereich sie enthält).
- **Stromnetze** ohne Mitglied in Spielernähe werden einmal je Sekunde statt viermal ausgeglichen; Generatoren
  verbrennen dabei genau die seit dem letzten Ausgleich vergangene Zeit.
- **Arbeiter in Mühle/Mine** fern aller Spieler: ein Schritt je Sekunde mit genauen Teilschritten (Mahlgang fertig,
  Last voll); kommt er heraus, geht der Rest der Spanne in seinen groben Schritt. Das Sägewerk nimmt den Überhang
  eines groben Schritts in das nächste Stück mit.
- `FarSimEnabled = false` (Bench: `--no-farsim`) schaltet alles auf S1 (A/B-Vergleich).

**Messung** (`tools/load_bench.ps1 -Presets large,huge -Runs 2`, je Lauf mit und ohne `--no-farsim`; die Bench hat
jetzt Maschinenplätze: Ofen mit Stein und Holzkohle, Säge mit Holz, Holzgenerator + Mast + Lampe, je Lager im Wechsel,
large 40, huge 120 Plätze; `--bench-machines=N`). Medians von 2 Läufen, Rechner mit vielen parallelen Godot-Prozessen:

| Preset | | Abschnitt „machines“ Ø / p99 | „power“ Ø | Maschinenschritte/s | Stück in 20 s | Generator-Brennstoff |
|---|---|---|---|---|---|---|
| large | S1 überall | 0,166 / 0,32 ms | 0,009 ms | 4 800 | 280 | 40 |
| large | S1/S2 | 0,016 / 0,21 ms | 0,006 ms | 276 (2 nah, 78 fern) | 280 | 40 |
| huge | S1 überall | 0,369 / 1,27 ms | 0,019 ms | 14 400 | 840 | 120 |
| huge | S1/S2 | 0,035 / 0,39 ms | 0,017 ms | 712 (4 nah, 236 fern) | 840 | 120 |

Ferne Maschinen kosten damit etwa ein Zehntel, das wirtschaftliche Ergebnis ist gleich (Stück und Brennstoff exakt).
Der ganze Takt schwankte zwischen den Läufen stärker als dieser Gewinn (andere Prozesse; large Median 1,27 → 1,17 ms,
huge 4,14 → 4,41 ms bei Einheiten 3,7 → 4,8 ms, die von S2 nicht berührt werden). „S1 überall“ ist schon schneller als
vor 0.30 (Gebäudeliste statt Durchlauf über alle Gebäude je Takt).

**Tests.** CoreTests `farsim:` (tools/CoreTests/FarSimTests.cs): Ofen und Säge 10 min nah gegen fern mit Trägern alle
30 s (150/150 Ziegel, 360/360 Bretter, 36 000 gegen ~2 500 Schritte), Werkbank-Aufträge, Stromnetz (gleich viel
Brennstoff, Ausgleiche fern übersprungen), Rekonstruktion beim Näherkommen (gleiche Stückzahl, Fortschritt, Brennstoff),
Region kommt in den Interessenbereich eines Gastes (gesendeter Ofen genau), Müller drinnen (46/46 Mahlgänge in 240 s),
Schalter aus. `load 0.30: bench machines` vergleicht die kleine Bench mit und ohne S2 (gleiche Stück und Brennstoff,
fern höchstens 6 statt 60 Schritte je Sekunde). Rundgang `--tour-only=farsim`, Mehrspieler `-Only farsim`.

**Grenzen.** Die offene Spanne (unter 1 s) wird beim Speichern abgearbeitet, aber nicht beim automatischen Beenden
durch einen Absturz. Ausbildung (Dorfzentrum), Forschung und Feld/Herden-Zeitgeber laufen fern wie nah (sie sind schon
billig oder zeitgesteuert). Die Stromnetz-Topologie wird weiter alle 0,25 s über alle Gebäude gehasht (billig).

## 0.31 – Bild-Profiler mit Unterbereichen, „Held“-Spitzen, Rendern bei weitem Zoom

**Drill-down.** Im Bild- und im Takt-Profiler (F2+F, F2+T) ist jede Zeile mit „▸“ anklickbar: die Tabelle zeigt dann
die Unterbereiche dieses Bereichs mit denselben Spalten (letzt, Ø, max, ms/s, ×, %) und die „eigene Zeit (ohne
Unterbereiche)“; die Brotkrumen-Zeile („◂ Bild › Held › Zeiger-Ziel“) führt zurück. Verschachtelte `Profiler.Scope`
bilden einen Baum (src/Game/Profiler.cs: `Parent`, `Children`, `Path`, `SelfAvgMs`; derselbe Name unter zwei Eltern
sind zwei Bereiche). Takt-Bereiche, die während einer Runde gemessen werden, hängen unter dieser Runde (`units ›
units.step › units.search` …). Spitzen nennen den Unterbereich, der den Großteil hielt („Held 11,7 ms › Gebäude unter
Zeiger 10,9 ms“). Neue Unterbereiche: Held (Eingabe, Bewegung/Kollision, Höhe/Schwimmen, Animation, Zielring,
Niederlage, Zeiger-Ziel mit Haufen/Gebäude/Baum/Wasser/Boden unter Zeiger, Haufen in Reichweite, Abbau/Bau/Kampf,
Hervorhebung), Gelände (einbauen, planen, verteilen, Sichtbarkeit), Hauptschleife (HUD, Tooltip, Bauarbeit).
Kopfzeilen: Rendern CPU/GPU (gemessene Renderzeit des Viewports), Draw Calls gesamt (Bild · Schatten), Objekte,
Dreiecke (src/UI/RenderStats.cs).

**Warum „Held“ teuer war.** Gemessen in einer Kopie der Spielerwelt (80 Gebäude, 40 Arbeiter, Sichtweite „Sehr hoch“,
Schatten an): 99 % der Held-Zeit war die Zeiger-Abfrage (15× je Sekunde), davon fast alles „Gebäude unter Zeiger“:
für jedes Gebäude wurde die Sockelhöhe neu berechnet (Geländehöhe über die ganze Grundfläche, Fundamente) – 10–11 ms
je Abfrage. Jetzt wird die beim Platzieren berechnete Höhe wiederverwendet (BuildingViewLevels.cs). Der Boden-Strahl
(bis zu 3× je Abfrage) wird je Bild nur einmal gerechnet und macht hoch über dem Boden lange, sichere Schritte
(WorldView.PickGround; die Rundfahrt vergleicht 165 Strahlen mit dem alten feinen Verfahren: gleiche Punkte, 3–5× schneller).

| Held (Ø / max ms) | vorher | nachher |
|---|---|---|
| Zoom 30 m | 1,13 / 10,75 | 0,16 / 0,51 |
| Zoom 170 m | 1,72 / 13,04 | 0,18 / 1,10 |

**Rendern bei weitem Zoom.** Nicht die gemessenen Bereiche, sondern der Render-Thread (CPU) war der Engpass: jedes
Gebäude bestand aus 20–40 Einzelteilen, jedes ein Draw Call im Tiefen-Vorpass, im Farbpass und in jeder Schatten-Kaskade
(2 200 Mesh-Knoten bei 80 Gebäuden, davon 950 Fundament-Bretter). Neu: `StaticBatch` (src/World/StaticBatch.cs) fügt die
schlichten Teile eines Gebäudemodells, seines Fundaments und der Höhleneingänge zu einem Mesh je Oberflächen-Art
zusammen (Farbe als Vertexfarbe, wie schon bei den Palisaden). Benannte Teile (Türen, Flügel, Lichter, Felder,
Gerüste, Ausbau-Marken), Mod-Modelle und Materialien mit Textur, Leuchten oder Transparenz bleiben einzeln. Das Bild
bleibt gleich (Pixelvergleich Dorf mit/ohne: 0,17 % der Pixel weichen sichtbar ab – laufende Arbeiter, Mühlenflügel).

Spielerwelt-Kopie, 1600×900, VSync aus, „Sehr hoch“, Schatten an (vorher = 0.30, nachher = 0.31):

| Zoom | FPS vorher → nachher | Bild Ø ms | Draw Calls (Bild/Schatten) | Objekte | Render-CPU ms |
|---|---|---|---|---|---|
| nah 20 m | 76 → 192 | 13,1 → 5,2 | 2 702 (1 105/1 524) → 947 (301/573) | 4 535 → 2 816 | 4,7 → 1,6 |
| mittel 85 m | 57 → 183 | 17,4 → 5,5 | 5 564 (2 091/3 397) → 1 517 (566/875) | 7 556 → 3 562 | 7,8 → 1,5 |
| fern 170 m | 60 → 169 | 16,8 → 5,9 | 5 186 (2 487/2 626) → 1 551 (748/730) | 6 719 → 2 995 | 6,9 → 2,8 |
| max 250 m | 60 → 206 | 16,9 → 4,9 | 5 169 (2 552/2 544) → 1 622 (781/768) | 6 641 → 3 155 | 5,1 → 1,7 |

Neue Welt ohne Dorf (Testwelt 4242): Draw Calls nah/mittel/fern/max 538/559/700/778 → 404/431/596/662 (Höhleneingänge).
GPU-Zeit liegt in allen Fällen bei 1–3 ms; die Dreiecke bei weitem Zoom (2,4–4,6 Mio, davon gut die Hälfte Schatten der
nahen Bäume) sind auf diesem Rechner kein Engpass.

**Tests.** CoreTests `profiler 0.31: …` (Baum, eigene Zeit, Spitzen-Unterbereich, Takt-Runden, AddTicks mit Eltern).
Rundgang `--tour-only=perf` (Klick auf „Held“, zweite Ebene, zurück; Zoomstufen mit FPS/Draw-Call-Zeilen; Boden-Strahl-
Vergleich); mit `--perf-world=<Name>` in einer gespeicherten Welt, `--no-batch` schaltet das Zusammenfassen für einen
A/B-Vergleich ab.

**Grenzen.** Arbeiter-Werkzeuge (≈150 Knoten bei 40 Arbeitern), Geländekacheln (je Kachel Gelände + Baum-MultiMeshes) und
Fern-Bäume (3 MultiMeshes je Kachel) sind nicht zusammengefasst. Bäume haben keine LOD-Stufen; bei schwacher GPU wären
LODs für die nahen Baum-Meshes und kürzere Schatten bei weitem Zoom der nächste Schritt.

## 0.32 – Regen und Schnee vor der Kamera, Jahreszeit auf den Fern-Bäumen, Z-Fighting

**Regen/Schnee.** Das Partikel-Volumen (Regen 48 × 28 × 48 m, Schnee 44 × 24 × 44 m) sitzt nicht mehr über dem
Kamera-Fokus, sondern 9–22 m vor der Kamera (src/World/Precipitation.cs); bei nahem Zoom reicht es bis zum Helden und
zum Boden, bei weitem Zoom fällt der Regen zwischen Kamera und Land – es regnet im ganzen Bild. Die Partikel leben in
Weltkoordinaten, nur der Emitter wird je Bild versetzt (keine Allokation). Regen: 4 000 statt 3 000 Partikel, eigener
Shader (Streifen entlang der Geschwindigkeit, also auch schräg im Sturm, mindestens ~1,3 px breit, nah an der Linse
ausgeblendet, nachts gedimmt). Schnee: 3 000 statt 1 800 Flocken. Bei weitem Zoom verdichten Regen/Schnee den Dunst
etwas. In Höhlen (Held unter Tage) fällt nichts, der Regen ist dort nur leise zu hören.

Kosten (Testwelt, 1600×900, Rundgang `--tour-only=rainview`, Mittel über 2 s; GPU / Bildzeit / Draw Calls):

| Zoom | ohne Regen | Regen 0.31-Platzierung | Regen 0.32 |
|---|---|---|---|
| 85 m | 3,34 ms / 6,79 ms / 647 | 3,40 ms / 7,03 ms / 652 | 3,21 ms / 7,04 ms / 652 |
| 250 m | 3,54 ms / 7,66 ms / 640 | 3,42 ms / 7,74 ms / 644 | 3,46 ms / 7,50 ms / 644 |

Der Unterschied liegt im Messrauschen (ein Draw Call mehr je Emitter wie bisher).

**Jahreszeit fern.** Die Fern-Bäume (FarDecor, jenseits der nahen Kacheln) hatten einen eigenen Shader ohne
Jahreszeit: bei weitem Zoom blieb der Wald hinter der Nähe grün. Jetzt lesen sie dieselben globalen Parameter wie die
nahen Kronen (`season_leaf`, `season_leaf_shift`: Herbstfarben, Winterbraun, Schnee oben); Felsen bleiben wie nah
unverändert. Das Gelände (auch die groben Kacheln) nutzte schon den Jahreszeit-Shader. Messung im Rundgang: mittlere
Farbe des fernen Bildteils (Rot − Grün) Sommer −0,170 → Herbst −0,045 (ohne Fern-Jahreszeit −0,103); Helligkeit Winter
0,822 (ohne 0,762). Keine Mehrkosten (eine Verzweigung im Fragment-Shader).

**Z-Fighting.** Der Brunnen flackerte aus zwei Gründen: (1) Der Steinsockel (Fundament am Hang) hatte die Oberseite der
Mauer und der dunklen Deckschicht in derselben Ebene (y = 0) – betraf alle Gebäude mit Steinsockel (Brunnen, Ofen,
Steinmauer/-tor/-turm); die Mauer endet jetzt 1 cm tiefer. (2) Der Kontaktschatten (0.16) wird zur Kamera gezogen, um
nicht mit dem Gelände zu flackern – um 0,2 % der Entfernung, ab ~40 m also mehr als die 8 cm hohe Bodenplatte; er
malte dann flackernd über die Platte. Der Zug ist jetzt auf 3 cm + 0,02 % der Entfernung begrenzt. Ein Prüfer
(src/World/ZFightScan.cs) sucht in allen 38 Gebäudemodellen samt Sockel deckungsgleiche, gleich ausgerichtete Flächen
verschiedener Farbe, die nicht verdeckt sind: gefunden und behoben außerdem Truhe (Plankenfugen 3 mm → 8 mm vorstehend),
Schießstand (Zaunlatten bündig mit dem Pfosten) und Werkzeugmacher (Rechen bündig mit dem Stiel); jetzt 0 Treffer.

**Tests.** Rundgang `--tour-only=rainview`: Regen bei 20/85/170/250 m (Volumen < 25 m vor der Kamera, im Bild),
`rain_250m_before` (0.31-Platzierung), Sturm, Nacht, kein Regen in der Höhle, Fernsicht Sommer/Herbst/Winter mit
`_before`-Bildern, Schnee bei 170 m, Z-Fighting-Prüfer, Brunnen bei 12–140 m (Bodenplatte nie vom Kontaktschatten
übermalt: vorher 20 von 144 Punkten, jetzt 0). Dazu `daynight`, `seasons`, `stormramp`, `cavefp`, `grounding`.

**Grenzen.** Der Prüfer kennt nur Quader und Zylinderdeckel in achsparallelen Lagen (Dächer, schräge Teile, Mod-Modelle
nicht). Weit entfernte Gebäude auf groben Geländekacheln können einen Teil ihres Kontaktschattens verlieren (dort ist er
1–2 px groß).

## 0.40 – Bauvorschau, Mauerlinien, viele Haufen

Messung: `--bench-perf40[=preview,wall,piles] [--bench-buildings=150] [--bench-shots=ORDNER]` (mit Fenster, V-Sync aus, Welt
4242, 150 Gebäude und 6 Minen; druckt `[perf40] …` mit Mittel/p95/Maximum je Profiler-Bereich, Speicherbereinigung (GC)
und dem langsamsten Bild). Zahlen vorher/nachher nur vom selben Rechner unter gleicher Last vergleichen.

**Bauvorschau.** Ursachen: jede Prüfung eines Platzes sah alle Gebäude an und lief in jedem Bild neu (Mauerlinie: je
Feld, Mine: je möglicher Wandplatz); die Kostentexte aller Baukarten wurden bei jeder Lageränderung neu gebaut (~57 ms,
auch bei geschlossenem Menü). Jetzt: `PlacementCache` merkt sich Antworten, bis Gelände, Gebäude (`BuildingStore.LayoutVersion`)
oder ein Baum/Fels in der Nähe sich ändern; Klick und Server prüfen weiterhin echt. Kostentexte nur bei offenem Menü,
eine Karte je Bild. Der Mauszeiger wird aus dem Hauptspeicher gesetzt (ein Texturwechsel las das Bild von der
Grafikkarte zurück: 5–12 ms je Wechsel, auch über Bäumen).

**Mauerlinien.** Ein Lagerabgleich je Linie statt je Segment, Höhen und Knoten teilen sich Vorschau und Server,
Baustellen sind Kopien eines Modells, höchstens `BuildingView.AddsPerFrame` neue Modelle je Bild.

**Haufen.** `ItemPileView` zeichnet je 32-m-Feld ein MultiMesh (nah Bündel mit Schatten, ab 70 m einfache Form, ab
`DrawRadius` nichts), Symbole nur für die 40 nächsten und den Haufen unter dem Zeiger. `PileStore` sucht über ein Gitter.
Zusammenlegen (`ItemPilesMerge.cs`, nur der Server): gleiche Dinge bis 2,5 m, bei 16 und mehr Haufen in 8 m Umkreis bis
5 m; nie über Klippen, Mauern, Ufer oder Stämme; nichts geht verloren, nichts verschwindet. 5 Haufen je Takt.

**Offen.** Einzelne Bilder von 15–50 ms fallen auf die Speicherbereinigung von .NET (Spalte `pauses`), nicht auf einen
Spielbereich. Mine und Bauauftrag: siehe 0.49.

## 0.47 – Dichte Stadt: Detailstufen, Grafikstufe, Allokationen

Messung: `--bench-city[=near,mid,far,top] [--bench-buildings=600] [--bench-gnomes=1500] [--bench-frames=400]
[--bench-preset=0..3] [--bench-legacy] [--bench-census] [--bench-shots=ORDNER]` (mit Fenster, V-Sync aus, Welt 4747,
600 Gebäude der üblichen Arten auf Grasland, 1500 laufende Gnome). Je Kameraansicht eine Zeile `[city47] …` mit FPS,
Bildzeit Mittel/p99/Maximum, Profiler-Zeit (gesamt, Einheiten, Gebäude), Draw-Calls, Objekten, Dreiecken und den
Gnomen je Stufe, dazu Speicher (statisch, Grafik, verwaltet, Knoten), Speicherbereinigung und die Bereiche, die je
Bild Speicher anlegen (`Profiler.TrackAllocations`). `--bench-legacy` zeichnet wie 0.46 (A/B im selben Build),
`split` misst dieselbe Ansicht ohne Gebäude und ohne Einheiten, `--bench-census` zählt die gezeichneten Teile.

**Gnome.** Drei Stufen nach Abstand zur Kamera (`GraphicsQuality47.cs`, Werte je Grafikstufe): volle Modelle,
animierte Menge (MultiMesh) und ferne Figuren bis 400 m (vereinfachtes Netz, ~1/8 der Dreiecke über
`ImporterMesh.GenerateLods`, ohne Animation und Schatten; `FarMeshes47.cs`). Den Schatten der animierten Menge wirft
eine Kopie mit dem vereinfachten Netz (`ShadowsOnly`): in der Nähe 5 statt 15 Mio. Dreiecke je Bild. Nur Anwärter auf
ein volles Modell werden sortiert. Gegner und eigene Modelle (Reiter, Ramme) bleiben bei `UnitLod.DrawRadius`.

**Gebäude.** Kleine Teile (größte Seite unter 1,6 m: Lampen, Fässer, Schornsteine, ungebackene Zierteile) enden bei
der Teile-Reichweite der Grafikstufe (60/90/130/220 m) und werfen auf Niedrig/Mittel keinen Schatten; ganze Gebäude
enden auf Niedrig/Mittel bei 700/1200 m. Das macht der Renderer (`VisibilityRangeEnd`), nichts wird je Bild geprüft.
Felder und Weiden behalten alle Teile.

**Allokationen.** `TeamStore.Get` (Farbe jeder Figur in jedem Bild) suchte mit LINQ: ~90 Byte je Figur und Bild,
129 KB je Bild bei 1500 Gnomen; jetzt eine Schleife (Einheitenansicht unter 1 KB je Bild). `PowerView` sucht die
Modelle animierter Gebäude über die Tabelle der Gebäudeansicht statt über einen formatierten Pfad.

Zahlen (1600×900, Grafikstufe Hoch, je zwei Läufe A/B abwechselnd, PC mit anderen Agenten belastet):

| Ansicht | FPS 0.46 → 0.47 | p99 ms | Draw-Calls | Dreiecke | Gnome gezeichnet |
|---|---|---|---|---|---|
| nah (30 m) | 47 → 44 | 36 → 39 | 7 800 → 7 800 | 15,4 → 5,1 Mio. | 1 500 → 1 500 |
| mittel (110 m) | 33 → 31 | 46 → 67 (ein Ausreißer-Lauf; 2. Lauf 43) | 13 800 → 11 900 | 13,6 → 5,4 Mio. | 1 500 → 1 500 |
| weit (250 m, über die Stadt) | 37 → 44 | 45 → 41 | 15 000 → 7 900 | 6,1 → 4,2 Mio. | 340 → 1 500 |
| von oben (250 m) | 30 → 41 | 55 → 39 | 12 100 → 6 700 | 10,4 → 5,1 Mio. | 1 400 → 1 500 |

Speicher: statisch ~300 MB, Grafik ~465 MB, unverändert. Vor den Änderungen (ohne Allokationsfix) legte ein Bild
0,9–1,5 MB an, davon 129 KB die Einheitenansicht; jetzt 0,4–0,7 MB, fast alles im Takt der Autorität (Paket C).
Die Bildzeit ist in dieser Stadt von der Simulation begrenzt (Profiler „main“ 10–14 ms), nah bringt die Grafik daher
kaum etwas.

**Offen.** Gebäude sind weiter 4–8 Meshes je Haus (ungebackene benannte Teile, Bodenschatten); eine Fernstufe als
MultiMesh je Gebäudeart würde die Draw-Calls weiter senken. `PowerGraph.Update` (src/Net) legt noch ~12 KB je Bild an.

## Neue Gebäudemodelle und Bäume (0.48)

`--bench-city=near,mid,far --bench-buildings=300 --bench-gnomes=200 --bench-frames=250`, 1600×900, Stufe 2, Debug-Build, Mittel aus je vier Läufen (abwechselnd, Streuung ±15 %):

| Blick | alt | neu |
|---|---|---|
| nah (30 m) | 78 FPS, 5830 Draws, 1,98 Mio. Dreiecke | 91 FPS, 5430 Draws, 2,60 Mio. |
| mittel (110 m) | 59 FPS, 8960 Draws, 2,94 Mio. | 76 FPS, 7670 Draws, 4,32 Mio. |
| fern (250 m) | 80 FPS, 4850 Draws, 3,16 Mio. | 110 FPS, 3600 Draws, 4,39 Mio. |

Nach der zweiten Runde (Holzhaus, Langhaus, Sägewerk, Schmelze, Weberei, Waffenschmiede, Ziegelei, Stall, Wachturm, Palisade, Tor), Mittel aus je drei Läufen (große Streuung, andere Programme liefen mit):

| Blick | alt | neu |
|---|---|---|
| nah (30 m) | 82 FPS, 5820 Draws, 1,95 Mio. | 90 FPS, 5480 Draws, 3,32 Mio. |
| mittel (110 m) | 71 FPS, 9000 Draws, 2,98 Mio. | 80 FPS, 7720 Draws, 5,71 Mio. |
| fern (250 m) | 95 FPS, 4950 Draws, 3,22 Mio. | 103 FPS, 3620 Draws, 5,43 Mio. |

Nach der dritten Runde (alle 65 Gebäude), je ein Lauf direkt nacheinander, während Tests liefen (nur der Vergleich zählt):

| Blick | alt | neu |
|---|---|---|
| nah (30 m) | 69 FPS, 5830 Draws, 2,00 Mio. | 86 FPS, 5450 Draws, 3,90 Mio. |
| mittel (110 m) | 54 FPS, 8870 Draws, 2,90 Mio. | 76 FPS, 7630 Draws, 6,69 Mio. |
| fern (250 m) | 72 FPS, 4880 Draws, 3,17 Mio. | 103 FPS, 3560 Draws, 6,02 Mio. |

- Gleiche Gebäude teilen sich die gebackenen Meshes (`StaticBatch.Bake(model, key)`), der Renderer zeichnet sie als Instanzen.
- Schindeln, Einzelsteine und Bretter (`Look48._detail`) liegen in einem eigenen Mesh `BatchedDetail`: kein Schattenwurf, Ende
  bei `PartRange` des Presets. Darunter liegt ein glatter Körper in gleicher Farbe.
- `Look48Settle.cs` ist erzeugt (`ModelSheet.tscn -- --sheet-settle=DATEI`): Millimeter-Verschiebungen gegen flackernde Flächen.

## 0.49 – Ladezeiten, erster Gebrauch, Takt der großen Stadt

Alle Zahlen: Debug-Build, 1600×900, derselbe Rechner, während andere Tests liefen. Alt und neu liefen abwechselnd; nur der Vergleich zählt.

**Große Stadt** (`--bench-city=near,far,top --bench-frames=300`, 600 Gebäude, 1 500 Gnome, je zwei Läufe, Mittel):

| Blick | FPS alt → neu | Takt Ø alt → neu | Speicher je Bild alt → neu |
|---|---|---|---|
| nah (30 m) | 18 → 27 | 10,1 → 7,4 ms | 200 → 45 KB |
| weit (250 m, über die Stadt) | 23 → 28 | 9,4 → 7,0 ms | 222 → 103 KB |
| von oben (250 m) | 20 → 26 | 9,9 → 6,7 ms | 182 → 53 KB |

- `LandRoutes.LineClear` merkt sich Luftlinien: Wer auf seine Wegsuche wartet, fragt in jedem Schritt dieselbe. Die Proben
  werden weiter gezählt, damit alle ihre Antwort im selben Schritt bekommen wie vorher.
- `NavSearch` leiht seinen Arbeitsspeicher je Thread (`Workspace`); Hindernis-Kacheln werden je Zeile einmal gesucht.
- `PowerView` bewegt nur Maschinen bis 260 m und sucht deren Teile einmal (`NodeParts`): 11,9 KB je Bild → unter der Anzeigegrenze.
- Figuren außerhalb des Bildes werden nicht gestellt und nicht gezeichnet (`UnitViewSight49.cs`, Rand 14 m für Schatten).
- Prüfung auf gleiche Ergebnisse: `--bench-load=small --bench-seconds=40 --bench-keep-save=ORDNER` alt und neu, alle 29 Dateien
  der gespeicherten Welt sind Byte für Byte gleich.

**Erster Gebrauch** (`--bench-firstuse`: jedes Gebäude und jede Truppe wird zum ersten und zum zweiten Mal gezeigt). Kein Ruckeln durch
Shader: beim Zeichnen wurde keine Pipeline übersetzt. Die Zeit ging in das Bauen der Modelle, deren Teile zum Backen von der
Grafikkarte zurückgelesen wurden. Jetzt rechnet `MeshShapes` die Formen selbst, `ModelStore` baut jede Gebäudeart einmal auf einem
Nebenthread (ab dem Hauptmenü) und gibt Kopien aus. Längstes Bild beim ersten Zeigen im Mittel 108 → 18 ms, Arten über 50 ms:
56 → 7, größter Wert 968 (Burg) → 104 ms (Mine). Der erste Hammerschlag des Helden (Werkzeug, Staub: `hero.jobs`
19–37 ms) wird im Hauptmenü oder beim Laden vorbereitet (`HeroWarmUp`), ebenso die erste Sicherung (Erfassung 15–20 ms).

**Laden.** Jeder Schritt steht mit seiner Dauer im Protokoll (`[load] …`, `LoadTrace49.cs`). Längstes stehendes Bild beim ersten
Laden 1 180–1 320 → 290–300 ms.

**Speicher über mehrere Welten** (Tourschritt `leaks49`: fünfmal hinein und hinaus): ab Runde 2 keine zusätzlichen Knoten, keine
verwaisten Knoten, +0–1 Objekte, statischer Speicher höchstens +0,3 MB.

**Offen.** Mauerlinien und Speicher je Bild weit weg: erledigt in 0.51 (unten).

## Weite Wege (Game/LandRoutes.cs)

Grobe Wege über Furten, Pässe, Rampen und Stege für Einheiten, Gegner und Held: 32-m-Stücke mit 4-m-Zellen (2 m an
Stegen und geebnetem Boden), erst gebaut, wenn jemand dort geht. Arbeit zählt in Höhenproben (`RouteWorkPerStep` = 800 je
Schritt, etwa 1 µs je Probe), nie in Zeit; wer auf seinen Weg wartet, steht ein paar Schritte.

`--bench-load=large --bench-seconds=60 --bench-seed=4242`, Assembly mit `-p:Optimize=true` gebaut (der normale Debug-Build
ist etwa dreimal so langsam), Takt Median / p95 / p99 / Ø units:

| Karte | vorher | mit weiten Wegen | Gelände angesehen |
|---|---|---|---|
| Flussland | 0,80 / 5,3 / 7,8 ms, 1,38 ms | 0,85 / 7,1 / 9,8 ms, 1,78 ms | 9 200 Stücke, 1,16 Mio. Proben |
| Kontinent | 0,84 / 5,6 / 8,6 ms, 1,45 ms | 0,74 / 6,7 / 9,4 ms, 1,61 ms | 9 900 Stücke, 1,25 Mio. Proben |

Fast alles davon ist das erste Ansehen des Geländes durch 10 000 weit verteilte Arbeiter; bekannter Boden kostet nur die
Prüfung der Luftlinie im Speicher.

## 0.50 – Umbau der Spielregeln: Tempo unverändert

`tools/load_bench.ps1 -Presets large` (10.000 Arbeiter, 1.200 Gebäude), je vier Läufe im Wechsel: Median eines Takts im Mittel 2,51 ms (0.49)
und 2,44 ms (0.50), einzelne Läufe zwischen 2,09 und 2,77 ms. Unterschiede unter etwa 0,3 ms sagen bei dieser Messung nichts.

## 0.51 – Mauerklick, erste Mine, Speicher je Bild, vorab übersetzter Code

Alles alt (0.50) und neu abwechselnd gemessen, auf einem Rechner, auf dem nebenher andere Tests liefen: Zeiten schwanken stark, der
gezählte Speicher kaum.

**Klick für 40 Mauerfelder** (`--bench-perf40=wall`; Palisade zuerst, Palisade noch einmal, Steinmauer). Ursachen: Der erste Klick
übersetzt vor allem Code (15–20 ms). Dazu suchte jedes Feld alle Gebäude in ganzen 64-m-Quadraten ab, statt nur die nahen
(`BuildingStore.Close`), und legte Listen und Mengen neu an (`DoorRules`). Die Prüfung einer Linie: 3 024 → 204 KB Speicher
(Core-Test `Perf51Tests`). Die Balken der Baustellen teilen sich ihre Bilder. Exportiertes Spiel, Mittel aus 4 Läufen:
25,2 / 4,5 / 7,8 ms → 9,6 / 3,2 / 3,9 ms; der erste Wert kommt fast ganz vom vorab übersetzten Code (ohne ihn 23 ms). Im
Debug-Build ist kein Unterschied zu sehen, der über die Streuung hinausgeht.

**Erste Mine** (`--bench-firstuse`, Debug-Build, je 3 Läufe): längstes Bild 76–93 → 56–61 ms, jede weitere 21–32 → 10–12 ms. Die
schlichte Außenansicht (50 ms) wurde für jede Mine im Hauptthread berechnet und gleich wieder versteckt; jetzt einmal je Größe im
Nebenthread, die Mine erscheint ein paar Bilder später. Exportiert (je 4 Läufe) 54–82 → 33–46 ms. Alle
Dinge im Mittel beim ersten Zeigen: im Debug-Build nicht messbar anders, exportiert 10,0 → 7,9 ms.

**Speicher je Bild** in der Stadt (`--bench-city`, je 3 Läufe): weit weg 94–98 → 35–39 KB, von oben 41–44 → 21–24 KB, nah 40–48 →
34–39 KB. Weit weg kam das meiste aus den Nebenthreads, die Geländekacheln bauen (Index-, Höhen- und Eckenfelder, Delegates der
Hangneigung, Baumlisten): jetzt wiederverwendet oder gleich in der richtigen Größe. Dazu Listen der Wegsuche und Namen der
Hervorhebung. Der Benchmark zielt seit 0.51 auf die Fenstermitte: Was unter der echten Maus lag, änderte den Wert um bis zu 40 KB.
`--bench-types` nennt die Datentypen.

**Vorab übersetzter Code** (`PublishReadyToRun`, `tools/build_release.ps1`) geht mit Godots Export für Windows und Linux. Zip Windows
103,6 → 118,5 MB, Linux 93,9 → 109,0 MB. Start bis zum Hauptmenü und Ende, Median aus 8: 6,5 → 4,9 s. Erster Mauerklick mit dem neuen Code 23 → 11,5 ms
(je 4 Läufe). Die
erste Sicherung wird dadurch **nicht** kürzer (Erfassung 3,4–7,6 ms ohne, 3,2–4,4 ms mit): Sie wird seit 0.49 beim Laden vorbereitet. Auch das
Laden einer Welt ist gleich schnell. Der Linux-Build ist nur gebaut, nicht gestartet.

**Wegsuche in Nebenthreads: nicht umgesetzt.** `units.search` ist in der Stadt der größte Teil des Takts: 2,0–3,0 von 5,1–7,7 ms, etwa
40 %. Bei 60 FPS auf ruhigem Rechner fällt nur jedes zweite Bild ein Takt an, also rund 1 ms von 16,7 ms je Bild, und der Benchmark
schickt alle 1 500 Gnome alle 4 s neu los, viel öfter als ein Spiel. Dagegen steht das Risiko: Alle Suchen eines Takts teilen sich ein
Budget, den Wegspeicher und Verzeichnisse, die erst bei Bedarf gebaut werden. Das Ergebnis hängt also von der Reihenfolge ab, und die
muss auf Server und Prüfsummen-Tests gleich bleiben. Sinnvoll erst, wenn der Takt selbst zum Engpass wird.

**Offen.** Der erste Weg (`building.path`) kostet im Debug-Build beim ersten Zeigen 85–130 ms.
