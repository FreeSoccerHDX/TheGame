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
- Maschinen und Netze (Stufen 26/27) haben noch keine Hintergrundsimulation.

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
