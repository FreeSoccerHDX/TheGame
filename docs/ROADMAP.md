# Roadmap – 50 Stufen

Feinplanung der Entwicklungs-Roadmap aus dem technischen Spielkonzept (Kapitel 18, Phasen 0–10,
siehe [konzept/Technisches_Spielkonzept_v2.0.md](konzept/Technisches_Spielkonzept_v2.0.md)).
Jede Phase ist in kleine, einzeln spielbare Stufen zerlegt. Die Datei wird mit jedem Release
aktualisiert.

**Stand: 27 / 50 Stufen erledigt** (Version 0.11.0) · als Nächstes: **Auftragsbörse für Arbeiter, Forschung und Zeitalter (Stufen 31, 37 – Version 0.12)**

Legende: ✅ erledigt · 🔨 in Arbeit · ⬜ offen · ⏭ vorgezogen erledigt

## Phase 0 – Architektur-Prototyp

| # | Stufe | Status | Version |
|---|---|---|---|
| 1 | Projektgerüst Godot 4 / .NET, Start- und Editor-Skripte | ✅ | 0.1 |
| 2 | Daten-IDs und JSON-Daten (Gegenstände, Ressourcen, Balancing) | ✅ | 0.3 |
| 3 | Deterministische Seed-Generierung | ✅ | 0.1 |
| 4 | Spielstände: Welt anlegen, laden, speichern, Backups | ✅ | 0.1 |
| 5 | Eventbus, Test-Entity, Daten-Mods aus einem Mod-Ordner laden | ✅ | 0.8 |

## Phase 1 – Weltkern

| # | Stufe | Status | Version |
|---|---|---|---|
| 6 | Endliche Welt: Höhen, Biome, Wasser, Weltgrenzen | ✅ | 0.1 |
| 7 | Gelände-Streaming mit Detailstufen und Floating Origin | ✅ | 0.1 |
| 8 | Kamera: Zoom, Drehen, Neigen, Folgen | ✅ | 0.1 |
| 9 | Spielfigur: Laufen, Rennen, Hänge, Schwimmen, Kollision, Röntgen-Umriss | ✅ | 0.2 |
| 10 | Menüs, Optionen, Tastenbelegung, Musik und Sounds, Update-Knopf, ferne Bäume | ✅ | 0.4 |
| 11 | Ebenen 0 / +1 und Ausblendung oberer Ebenen (Plattform, Treppe; Keller auf −1 kam mit 0.9 und wurde in 0.10 wieder entfernt, ebenso die Ebenen-Ansicht mit Bild↑/Bild↓) | ✅ | 0.8 |

## Phase 2 – Netzwerk-Spike (Multiplayer-Grundlage)

| # | Stufe | Status | Version |
|---|---|---|---|
| 12 | Netzwerkschicht: Listen-Server (Host spielt mit), Beitreten per Adresse, Serverliste | ✅ | 0.5 |
| 13 | Dedicated Server headless (unter Windows getestet; Ubuntu noch ungetestet) | ✅ | 0.5 |
| 14 | Zwei Spieler sehen sich: Beitreten/Verlassen, autoritative Bewegung, Glättung | ✅ | 0.5 |
| 15 | Weltzustand über das Netz: Abbau, Inventar, Item-Haufen | ✅ | 0.5 |
| 16 | Verbindungsabbruch und Wiederbeitritt, Spielstand pro Spieler | ✅ | 0.5 |

## Phase 3 – Ressourcen & Bauen

| # | Stufe | Status | Version |
|---|---|---|---|
| 17 | Abbau, Slot-Inventar, Item-Haufen, Regeneration | ⏭ | 0.3 |
| 18 | Handcrafting (Rezepte ohne Werkbank) | ✅ | 0.6 |
| 19 | Hunger und Durst, Essen und Trinken (dazu Leben) | ✅ | 0.6 |
| 20 | Gebäude-Grundriss, Platzierungsprüfung, Bauvorschau | ✅ | 0.7 |
| 21 | Erste Gebäude: Kiste, Werkbank, Lagerfeuer | ✅ | 0.7 |
| 22 | Lager-Oberfläche, Verschieben zwischen Inventaren | ✅ | 0.7 |

## Phase 4 – Produktion

| # | Stufe | Status | Version |
|---|---|---|---|
| 23 | Rezepte und erste Maschinen (Ofen, Säge) | ✅ | 0.9 |
| 24 | Energie: Erzeuger, Leitungen, Verbraucher | ✅ | 0.9 |
| 25 | Förderbänder, Greifer, Mischbänder mit Sortierern | ✅ | 0.9 |
| 26 | Rohre, Pumpen, Tanks | ⬜ | |
| 27 | Gemeinsame Netzwerkgrundlage, Netze über Chunk-Grenzen | ⬜ | |
| 28 | Simulationsstufen S1/S2: Hintergrundsimulation und Rekonstruktion | ⬜ | |

## Phase 5 – Agenten & Kampf

| # | Stufe | Status | Version |
|---|---|---|---|
| 29 | Tag-Nacht-Zyklus, Wetter Stufe 1 (optisch) | ✅ | 0.8 |
| 30 | Navigation und Pfadfindung | ✅ | 0.11 |
| 31 | Arbeiter, Auftragsbörse, Intelligenzstufen 0–2 (0.11: Dorfwirtschaft mit Dorflager, Dorfzentrum, Lager, Haus, Baustellen, Arbeiter-Ausbildung) | 🔨 | 0.11 |
| 32 | Landwirtschaft, Tierhaltung, Forst | ⬜ | |
| 33 | Gegner und Kampf (beide Steuerungen) | ⬜ | |
| 34 | Verteidigung: Mauern, Türme | ⬜ | |

## Phase 6 – Modifier & Runen

| # | Stufe | Status | Version |
|---|---|---|---|
| 35 | Attributschema und Modifier-Pipeline (Regelvertrag 2.0) | ⬜ | |
| 36 | Runen, Stapelung, Erklärung in der Oberfläche, Prüfung auf dem Server | ⬜ | |

## Phase 7 – Forschung & RPG

| # | Stufe | Status | Version |
|---|---|---|---|
| 37 | Technologiegraph, sechs Forschungsbereiche, Meilensteine | ⬜ | |
| 38 | Charakterprogression und Skillbäume | ⬜ | |
| 39 | Ausrüstung, Fähigkeiten, Intelligenzstufen 3–4 | ⬜ | |

## Phase 8 – Dungeons & lebende Welt

| # | Stufe | Status | Version |
|---|---|---|---|
| 40 | Höhleninstanzen und Raumgenerator | ⬜ | |
| 41 | Bosse, Beute, Runenbelohnungen, dauerhafte Orte | ⬜ | |
| 42 | NPC-Fraktionen und Siedlungen (S3) | ⬜ | |
| 43 | Ereignissystem und Ereignisketten | ⬜ | |

## Phase 9 – Modding

| # | Stufe | Status | Version |
|---|---|---|---|
| 44 | Mod-Manager, Abhängigkeiten, Prüfung | ⬜ | |
| 45 | Asset-Pakete und Versionierung | ⬜ | |
| 46 | Sichere Skript-API mit Hooks | ⬜ | |

## Phase 10 – Skalierung & Release

| # | Stufe | Status | Version |
|---|---|---|---|
| 47 | Lasttests, Profiling, Welt 100 000 × 100 000 | ⬜ | |
| 48 | Admin-Werkzeuge, Backups, Plattformtests | ⬜ | |
| 49 | Fraktionen und Diplomatie im Multiplayer, Audio-Ausbau | ⬜ | |
| 50 | Wetter Stufe 2, Jahreszeiten, Stabilisierung, Release | ⬜ | |

## Reihenfolge der nächsten Schritte

1. **0.4 abschließen** (Stufe 10): Optionen, Sounds, Hervorhebung, Kronen ausblenden, ferne Bäume, Updater.
2. **Multiplayer** (Stufen 12–16, Version 0.5) – erledigt. Jede weitere Mechanik wird von Anfang an im
   Multiplayer mitgetestet (`tools/mp_test.ps1`).
3. **Handcrafting, Hunger/Durst und Leben** (Stufen 18–19, Version 0.6) – erledigt.
4. **Bauen** (Stufen 20–22, Version 0.7) – erledigt.
5. **Eventbus/Daten-Mods, Ebenen, Tag und Nacht mit Wetter** (Stufen 5, 11, 29, Version 0.8) – erledigt.
6. **Keller, Maschinen, Energie, Förderbänder** (Stufen 23–25 und Keller zu Stufe 11, Version 0.9) – erledigt.
   Der Keller wurde in 0.10 wieder entfernt (zu viele Probleme auf schrägem Gelände); alte Spielstände
   laden weiter (der Kellerzugang entfällt, Gebäude von Ebene −1 stehen danach auf Ebene 0).
7. **Überarbeitung nach Spieltest** (Version 0.10) – erledigt: Stationsfenster, Baumenü mit Reitern, Fundamente, Springen, UI-Skalierung.
8. **Neuausrichtung (Dezember 2026):** Das Spiel soll sich wie Age of Empires (plus Factorio) mit eigener
   Heldenfigur anfühlen, nicht wie ein Survival-Spiel mit viel Handarbeit. Deshalb vorgezogen:
   - **0.11 – Dorf und Arbeiter** (Stufen 30–31): Wegfindung, Dorfzentrum bildet Arbeiter aus, Auswahl per
     Rahmen und Befehle per Rechtsklick (fällen, abbauen, bauen, ernten), Arbeiter liefern an Dorfzentrum
     oder Lager, gemeinsames Dorflager mit Rohstoffleiste, Gebäude werden aus dem Dorflager bezahlt.
     Die Figur wird zum Helden, der mithelfen kann, aber für die Wirtschaft nicht nötig ist. Hunger und
     Durst werden eine Einstellung pro Spielstand.
   - **Stufe 31, Stand 0.11 (Arbeiter):** Arbeiter-Gnomen als Einheiten beim Host/Server (gespeichert,
     Mehrspieler-Abgleich mit Snapshot, Positionen 5×/s mit Glättung beim Client), Rahmen- und Klickauswahl,
     Befehle per Rechtsklick (fällen/abbauen mit Tragen bis 10 und Abliefern am Lager, bauen an Baustellen,
     Beutel tragen, laufen in Formation), Anzeige untätiger Arbeiter (Taste „.“). Noch offen:
     Auftragsbörse (Arbeiter suchen sich Arbeit selbst) und Intelligenzstufen.
     *Stand 0.11 (Dorfwirtschaft):* gemeinsames Dorflager pro Team (gespeichert, im Mehrspieler
     synchron) mit Rohstoffleiste oben und Arbeiterzahl; Essbares wird beim Einlagern zu „Nahrung“.
     Jede Welt (auch ein alter Spielstand) bekommt ein Dorfzentrum am Startpunkt: Fenster mit Dorflager,
     „Alles einlagern“ und Arbeiter-Ausbildung (50 Nahrung, 12 s, Wohnraum 5 je Dorfzentrum und Haus).
     Neue Gebäude Lager (Abgabestelle) und Haus (+5 Wohnraum). Gebäude werden zu Baustellen, bezahlt
     zuerst aus dem Dorflager, und erst durch Arbeit fertig (Held per Linksklick oder Arbeiter);
     Abreißen einer Baustelle erstattet ins Dorflager. Hunger und Durst sind eine Einstellung in
     „Neue Welt“ (Standard aus, alte Welten an).
   - **0.12 – Forschung und Zeitalter** (Stufe 37, vorgezogen): Technologiebaum, Zeitalter schalten Gebäude
     und Einheiten frei, Forschung läuft in Gebäuden.
   - **Danach:** Landwirtschaft, Tierhaltung, Forst (32), Gegner und Kampf (33), Verteidigung (34),
     Höhlen/Dungeons mit Bossen und Runen (40–41, 35–36).
   - **Später:** Rohre, Pumpen, Tanks, Netze über Chunk-Grenzen, Hintergrundsimulation (26–28).

## Versionen

| Version | Inhalt | Stufen |
|---|---|---|
| 0.1 | Welt, Gelände-Streaming, Kamera, Spielstände | 1, 3, 4, 6, 7, 8 |
| 0.2 | Spielfigur | 9 |
| 0.3 | Abbauen und Inventar | 2, 17 |
| 0.4 | Optionen, Sounds, Hervorhebung, ferne Bäume, Updater, neue Maussteuerung | 10 |
| 0.4.1 | Leisere Startlautstärke, eigener Regler für Umgebungsgeräusche | – |
| 0.4.2 | Update-Dialog: Anmeldung bei GitHub per Knopf (privates Repository) | – |
| 0.4.3 | Suche in der Tastenbelegung (Taste oder Aktion), Inventar auf E, Kamera drehen ohne Standardtaste, Steuerungsmodus V entfällt (Figur blickt in Laufrichtung), Startlautstärken 60/10/60/30 %, Hover zeigt Schläge und Ertrag | – |
| 0.9.0 | Kellerzugang mit Kellerraum auf Ebene −1, Ofen und Säge als Maschinen, Strom mit Wasserrad, Holzgenerator, Strommasten und Lampe, Förderbänder, Greifer und Sortierer | 23, 24, 25 |
| 0.10.0 | Überarbeitung nach Spieltest: Werkbank und Lagerfeuer mit eigenem Fertigungsfenster (Zutaten und Ergebnisse liegen in der Station), Mengenwahl ±1/5/10, ½, Max, Baumenü mit Reitern, Fundamente unter Gebäuden am Hang, Springen und Überlaufen niedriger Gebäude, UI-Skalierung mit der Fenstergröße; Keller und Bild↑/↓-Ebenenansicht entfernt | – |
| 0.11.0 | Wegfindung für Klicks; Dorfzentrum mit gemeinsamem Dorflager, Rohstoffleiste, Arbeiter-Ausbildung, Lager und Haus; Gebäude als Baustellen; Arbeiter-Gnome mit Rahmenauswahl und Befehlen (fällen, abbauen, tragen, bauen); Hunger/Durst als Welteinstellung | 30 (31 teilweise) |
| 0.8.0 | Eventbus mit Weltstatistik, Wegweiser als erstes Objekt, Daten-Mods aus `mods/` (Beispiel-Mod, Prüfung im Mehrspieler), Ebenen −1/0/+1 mit Holzplattform und Holztreppe und Ausblenden oberer Ebenen, Tag-Nacht-Zyklus mit Uhr, Wetter (Klar, Bewölkt, Nebel, Regen, Gewitter) | 5, 11, 29 |
| 0.7.0 | Bauen (Taste B) mit Vorschau, Drehen und Abreißen, Kiste mit Lager-Oberfläche, Werkbank und Lagerfeuer als Stationen mit eigenen Rezepten, Bratapfel und geröstete Kiefernsamen, Lagerfeuer-Licht | 20, 21, 22 |
| 0.6.0 | Herstellen von Hand (Taste C, Warteschlange, Stein- und Feuersteinwerkzeuge, Bretter), Hunger, Durst und Leben mit Anzeige, Essen (Rechtsklick) und Trinken (Linksklick auf Wasser), Nahrung von Bäumen, Debug-Fenster (F2), Neigen ohne Standardtaste | 18, 19 |
| 0.5.0 | Mehrspieler: Hauptmenü Einzel-/Mehrspieler, Serverliste, „Für Mitspieler öffnen“, Dedicated Server, Regeln beim Host/Server (Abbau, Beutel, Inventar), andere Spieler mit Farbe, Namen und Glättung, Spielerliste (Tab), Spielstand pro Mitspieler, automatischer Mehrspieler-Test | 12–16 |
