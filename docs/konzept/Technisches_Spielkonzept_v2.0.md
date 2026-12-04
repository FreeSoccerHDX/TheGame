# Technisches Spielkonzept – Modularer 3D-Top-Down-Aufbau- und Automatisierungs-Sandbox

**Konzeptstand 2.0** · Architektur- und Entwicklungsgrundlage · Stand 03.12.2026

![Titelbild](img/titel.jpeg)

Fantasy, Magie, Technologie und Industrie in einer großen prozeduralen Welt – mit frei steuerbarem Charakter, Aufbau, Erkundung, Forschung, Automatisierung, Dungeons und vollständigem Netzwerk-Multiplayer.

> **Leitprinzip:** Ein modularer Simulationskern. Spielinhalte werden überwiegend datengetrieben definiert; Darstellung, Simulation, Netzwerk und Modding bleiben sauber getrennt.

Zielplattformen: Windows und Linux · macOS als nachgelagerte Kompatibilitätsoption · Spieler-Host und Dedicated Server (z. B. Ubuntu Server)

## Inhaltsverzeichnis

<!-- TOC -->

- [0. Dokumenthinweise](#0-dokumenthinweise)
  - [0.1 Statuskennzeichnung](#01-statuskennzeichnung)
  - [0.2 Grundregeln dieser Fassung](#02-grundregeln-dieser-fassung)
  - [0.3 Änderungen gegenüber Konzeptstand 1.0](#03-änderungen-gegenüber-konzeptstand-10)
- [1. Zielbild und verbindliche Entscheidungen](#1-zielbild-und-verbindliche-entscheidungen)
  - [1.1 Festlegungen im Überblick](#11-festlegungen-im-überblick)
  - [1.2 Spielprinzip – gleichberechtigte Säulen](#12-spielprinzip--gleichberechtigte-säulen)
  - [1.3 Kernspielschleife](#13-kernspielschleife)
  - [1.4 Nicht-Ziele für den ersten Prototyp](#14-nicht-ziele-für-den-ersten-prototyp)
- [2. Visuelle Richtung und Spielwelt](#2-visuelle-richtung-und-spielwelt)
  - [2.1 Erkundung und Dungeons](#21-erkundung-und-dungeons)
  - [2.2 Biome und große Welt](#22-biome-und-große-welt)
- [3. Weltmaßstab, Koordinaten und Grid](#3-weltmaßstab-koordinaten-und-grid)
  - [3.1 Mehrere logische Layer](#31-mehrere-logische-layer)
  - [3.2 Floating Origin und Präzision](#32-floating-origin-und-präzision)
  - [3.3 Höhen- und Ebenensystem](#33-höhen--und-ebenensystem)
- [4. Prozedurale Generierung und persistente Welt](#4-prozedurale-generierung-und-persistente-welt)
  - [4.1 Generator-Pipeline](#41-generator-pipeline)
  - [4.2 Inhalte der Generierung](#42-inhalte-der-generierung)
  - [4.3 Persistenzstrategie](#43-persistenzstrategie)
- [5. Simulation, Chunks und Hintergrundsimulation](#5-simulation-chunks-und-hintergrundsimulation)
  - [5.1 Grundsatz: nahtlose Welt](#51-grundsatz-nahtlose-welt)
  - [5.2 Simulationsstufen](#52-simulationsstufen)
  - [5.3 Netzwerke über Chunk-Grenzen](#53-netzwerke-über-chunk-grenzen)
  - [5.4 Entladen, Fortschreiben und Rekonstruktion](#54-entladen-fortschreiben-und-rekonstruktion)
  - [5.5 Simulationstakt](#55-simulationstakt)
  - [5.6 Server ohne verbundene Spieler](#56-server-ohne-verbundene-spieler)
- [6. Wirtschaft: Bau, Produktion, Logistik und Ressourcen](#6-wirtschaft-bau-produktion-logistik-und-ressourcen)
  - [6.1 Gebäude, Bau und Produktion](#61-gebäude-bau-und-produktion)
  - [6.2 Crafting und Herstellung](#62-crafting-und-herstellung)
  - [6.3 Gemeinsame Netzwerkgrundlage der Transportsysteme](#63-gemeinsame-netzwerkgrundlage-der-transportsysteme)
  - [6.4 Förderbänder und Gegenstandstransport](#64-förderbänder-und-gegenstandstransport)
  - [6.5 Rohrleitungen und Flüssigkeiten](#65-rohrleitungen-und-flüssigkeiten)
  - [6.6 Energie](#66-energie)
  - [6.7 Inventar und Lager](#67-inventar-und-lager)
  - [6.8 Ressourcen, Regeneration und Forstwirtschaft](#68-ressourcen-regeneration-und-forstwirtschaft)
  - [6.9 Landwirtschaft](#69-landwirtschaft)
- [7. Umwelt und Survival](#7-umwelt-und-survival)
  - [7.1 Wetter und Klima](#71-wetter-und-klima)
  - [7.2 Tag-Nacht-Zyklus](#72-tag-nacht-zyklus)
  - [7.3 Survival-Werte des Spielers](#73-survival-werte-des-spielers)
  - [7.4 Tod und Scheitern](#74-tod-und-scheitern)
- [8. Charakter, Einheiten und KI](#8-charakter-einheiten-und-ki)
  - [8.1 Spielercharakter und Progression](#81-spielercharakter-und-progression)
  - [8.2 Herkunft und Versorgung der Einheiten](#82-herkunft-und-versorgung-der-einheiten)
  - [8.3 Steuerung und Aufgabenverteilung](#83-steuerung-und-aufgabenverteilung)
  - [8.4 Einheitenintelligenz](#84-einheitenintelligenz)
  - [8.5 KI-Infrastruktur](#85-ki-infrastruktur)
- [9. Kampf](#9-kampf)
  - [9.1 Kampfmodi](#91-kampfmodi)
  - [9.2 Spielersteuerung im Kampf](#92-spielersteuerung-im-kampf)
  - [9.3 Taktische Faktoren](#93-taktische-faktoren)
  - [9.4 Technische Regeln](#94-technische-regeln)
- [10. Forschung und Technologie](#10-forschung-und-technologie)
  - [10.1 Grundsätze](#101-grundsätze)
  - [10.2 Forschungsbereiche](#102-forschungsbereiche)
  - [10.3 Abgrenzung Forschung und Skillbaum](#103-abgrenzung-forschung-und-skillbaum)
  - [10.4 Forschung im Multiplayer](#104-forschung-im-multiplayer)
- [11. Universelles Runen- und Modifier-System](#11-universelles-runen--und-modifier-system)
  - [11.1 Modifikator-Typen](#111-modifikator-typen)
  - [11.2 Verbindliche Berechnungsreihenfolge](#112-verbindliche-berechnungsreihenfolge)
  - [11.3 Rechenbeispiele](#113-rechenbeispiele)
  - [11.4 Stapelung](#114-stapelung)
  - [11.5 Beispiel einer Rune](#115-beispiel-einer-rune)
  - [11.6 Weitere Regeln](#116-weitere-regeln)
- [12. Dynamische Welt, Fraktionen und Ereignisse](#12-dynamische-welt-fraktionen-und-ereignisse)
  - [12.1 Grundsatz](#121-grundsatz)
  - [12.2 NPC-Fraktionen und Siedlungen](#122-npc-fraktionen-und-siedlungen)
  - [12.3 Ereignissystem und Ereignisketten](#123-ereignissystem-und-ereignisketten)
  - [12.4 Ökosysteme](#124-ökosysteme)
  - [12.5 Dungeons und besondere Orte](#125-dungeons-und-besondere-orte)
- [13. Modding- und Content-Architektur](#13-modding--und-content-architektur)
  - [13.1 Mod-Struktur](#131-mod-struktur)
  - [13.2 Modding-Ebenen](#132-modding-ebenen)
  - [13.3 Tiefe Eingriffe](#133-tiefe-eingriffe)
  - [13.4 Mod-Sicherheit und Multiplayer](#134-mod-sicherheit-und-multiplayer)
  - [13.5 Mod-Verteilung](#135-mod-verteilung)
- [14. Vollständiger Netzwerk-Multiplayer](#14-vollständiger-netzwerk-multiplayer)
  - [14.1 Zwei Betriebsarten, eine Server-Implementierung](#141-zwei-betriebsarten-eine-server-implementierung)
  - [14.2 Autoritative Architektur](#142-autoritative-architektur)
  - [14.3 Netzwerk-Designregeln](#143-netzwerk-designregeln)
  - [14.4 Hosting und Verbindung](#144-hosting-und-verbindung)
  - [14.5 Spielerzahl](#145-spielerzahl)
  - [14.6 Fraktionen, Besitz, Handel und Diplomatie](#146-fraktionen-besitz-handel-und-diplomatie)
- [15. Kamera, Benutzeroberfläche und Audio](#15-kamera-benutzeroberfläche-und-audio)
  - [15.1 Kamera](#151-kamera)
  - [15.2 Benutzeroberfläche](#152-benutzeroberfläche)
  - [15.3 Fog of War](#153-fog-of-war)
  - [15.4 Audio](#154-audio)
- [16. Performance, Skalierung und Plattformen](#16-performance-skalierung-und-plattformen)
  - [16.1 Plattformstrategie](#161-plattformstrategie)
  - [16.2 Technologieempfehlung](#162-technologieempfehlung)
- [17. Spielstände, Konfiguration und Administration](#17-spielstände-konfiguration-und-administration)
- [18. Entwicklungs-Roadmap](#18-entwicklungs-roadmap)
  - [18.1 Frühe technische Abnahmetests](#181-frühe-technische-abnahmetests)
- [19. Risiken und offene Punkte](#19-risiken-und-offene-punkte)
  - [19.1 Risiken](#191-risiken)
  - [19.2 Erledigte Punkte aus Konzeptstand 1.0](#192-erledigte-punkte-aus-konzeptstand-10)
  - [19.3 Offene Punkte](#193-offene-punkte)
  - [19.4 Vorläufige Festlegungen zur Bestätigung](#194-vorläufige-festlegungen-zur-bestätigung)
  - [19.5 Abschließende Architekturentscheidung](#195-abschließende-architekturentscheidung)
- [Anhang A – Entscheidungsprotokoll (E1–E30)](#anhang-a--entscheidungsprotokoll-e1e30)
- [Anhang B – Klärungen (K1–K50)](#anhang-b--klärungen-k1k50)

<!-- /TOC -->

## 0. Dokumenthinweise

Diese Fassung 2.0 baut vollständig auf Konzeptstand 1.0 auf. Alle dort geplanten Systeme, Funktionen und technischen Festlegungen bleiben erhalten. Neu sind die Ergebnisse von zwei Klärungsrunden: 30 Grundsatzentscheidungen (E1–E30) und 50 Detailklärungen (K1–K50; K39–K50 schließen die zuvor offenen Punkte). Sie sind direkt in die passenden Kapitel eingearbeitet.

### 0.1 Statuskennzeichnung

| Status | Bedeutung |
|---|---|
| `Verbindlich` | Von uns entschieden. Gilt als Grundlage für Architektur und Umsetzung. |
| `Vorläufig` | Technische Empfehlung oder Startwert. Gilt, bis sie bestätigt oder durch Prototypen und Profiling ersetzt wird. |
| `Offen` | Entscheidung steht noch aus. |

**Verweise:** `E7` = Entscheidung 7 der Grundsatzrunde. `K12` = Klärung 12 der Detailrunden (Vorschläge am 03.12.2026 übernommen). `1.0` = unverändert aus Konzeptstand 1.0 übernommen. Vollständige Listen stehen in Anhang A und B.

**Checkboxen:** `[x]` = entschieden bzw. erledigt. `[ ]` = offen, noch zu bestätigen oder noch zu testen. In der HTML-Fassung sind die Checkboxen anklickbar; der Stand wird im Browser gespeichert.

### 0.2 Grundregeln dieser Fassung

- Nichts aus Konzeptstand 1.0 wird gestrichen. Inhalte sind unverändert übernommen, technisch präzisiert oder – wo eine Entscheidung eine frühere Empfehlung ersetzt – ausdrücklich als ersetzt gekennzeichnet.
- Zahlen wie Chunk-Größe, Tickrate, Simulationstakte oder Stufenanzahlen bleiben Startwerte und müssen durch Prototypen und Profiling bestätigt werden.
- Wo Entscheidungen einander berühren, ist die Abhängigkeit im Text benannt (z. B. Ressourcen ↔ Hintergrundsimulation ↔ Einheitenintelligenz).

### 0.3 Änderungen gegenüber Konzeptstand 1.0

| Bereich | Konzeptstand 1.0 | Konzeptstand 2.0 |
|---|---|---|
| Kapitelstruktur | 12 Kapitel | 19 Kapitel und 2 Anhänge. Zuordnung: 1.0-Kap. 5 → Kap. 6, 8, 10 · Kap. 6 → 11 · Kap. 7 → 13 · Kap. 8 → 14 · Kap. 9 → 16 · Kap. 10 → 17 · Kap. 11 → 18 · Kap. 12 → 19 |
| Gameplay-Schwerpunkt | „Ausgewogener Mix“ | Gleichberechtigte Säulen; der Spieler bestimmt durch sein Handeln den Schwerpunkt (E1) |
| Höhenlogik | Offen; Empfehlung ohne begehbare Höhlen | Drei Ebenen; Keller und Tunnel als Ebene, große Höhlen als Instanz; Sondergebiete komplexer (E2, K1, K13) |
| Ferne Regionen | „Ruhender Zustand“, nur ausgewählte Prozesse | Nichts ruht vollständig; abstrakte Simulation in Stufen; Natur und Fraktionen im groben Takt (E3, E4, K2) |
| Modifier-Reihenfolge | Startvorschlag | Verbindlicher Regelvertrag mit Additiv-Extra, Override-Basis/-Final und Sonder-Multiplikatoren (E9, E10, K3–K5, K14) |
| Beispiel-Rune | `production_speed ×1,5` | `production_speed +50 %` (prozentual; bei einer einzelnen Rune gleicher Effekt) |
| Forschungsbereiche | 12 Bereiche in einem Graph | 6 Oberbereiche, die 12 Bereiche als Unterzweige; Querabhängigkeiten erlaubt (E22, K6, K7) |
| Offene Punkte aus 1.0 | 6 offen | Alle 6 entschieden (siehe 19.2) |
| Neue Inhalte | – | Kap. 5, 6.2–6.9, 7, 8.2–8.4, 9, 12, 15 sowie Anhänge A und B |

## 1. Zielbild und verbindliche Entscheidungen

Das Spiel kombiniert die strategische Lesbarkeit klassischer RTS-Spiele mit der persönlichen Charaktersteuerung, der Tiefe von Produktions- und Logistikketten sowie Erkundung, Survival-Elementen und Boss-Dungeons. Die Welt ist eine endliche, sehr große 2D-Spielsimulation, die vollständig in 3D dargestellt wird. Eine begrenzte Höhenmechanik mit drei Ebenen erweitert diese Simulation (siehe 3.3).

### 1.1 Festlegungen im Überblick

| Bereich | Festlegung | Status |
|---|---|---|
| Grafikstil | Stylized 3D, leicht cartoonartig, klare Silhouetten und gut lesbare Materialien. | `Verbindlich · 1.0` |
| Kamera | Klassische Top-Down-Kamera: drehbar um die Hochachse, zoombar, Neigung in übersichtlichen Grenzen konfigurierbar. | `Verbindlich · 1.0, E27` |
| Welt | Groß, endlich, prozedural und geografisch logisch; Breite und Höhe getrennt einstellbar, Standard quadratisch. | `Verbindlich · E25, K36` |
| Gameplay | Gleichberechtigte Säulen: Aufbau, Automatisierung, Survival, Erkundung und RPG-Progression. Der Spieler bestimmt den Schwerpunkt. | `Verbindlich · E1` |
| Höhe | Begrenzte Höhenmechanik mit drei Ebenen; komplexere Vertikalität nur in Sondergebieten. | `Verbindlich · E2, K13` |
| Simulation | Nahtlose Welt über Chunk-Grenzen; Systeme laufen auch ungeladen weiter (abstrakt, in Detailstufen). | `Verbindlich · E3, E4` |
| Multiplayer | Vollständiger Netzwerk-Multiplayer; kein Split-Screen als Zielanforderung. Flexibel: gemeinsames Bauen, private Bereiche, Fraktionen, Handel, Diplomatie, optional PvP. | `Verbindlich · 1.0, E23` |
| Hosting | Listen-Server: ein Spieler hostet und spielt zugleich. Optional Dedicated Server ohne Grafik auf Linux/Ubuntu. | `Verbindlich · 1.0` |
| Modding | Von Anfang an vorgesehen; Datenpakete, Assets, Abhängigkeiten, Skript-API mit Hooks und Native Plugins für vertrauenswürdige Erweiterungen. | `Verbindlich · 1.0, E12, K28` |
| Grid | Logisches 1×1-Zellraster als Referenz; freie Bewegung für Akteure; separate Layer für Bau, Navigation und Logistik. | `Verbindlich · 1.0` |
| Chunk | Startwert 32×32 Zellen; als technische Konfiguration/Profil testen, nicht als unumstößliche Konstante. | `Vorläufig · 1.0` |
| Rune-System | Universelles, datengetriebenes Modifier-System für Charaktere, Einheiten, Gebäude, Maschinen und Ausrüstung mit verbindlichem Berechnungsvertrag. | `Verbindlich · 1.0, E9–E11` |
| Plattform | PC: Windows und Linux, macOS optional; Dedicated Server auf Linux. | `Verbindlich · E30` |
| Benutzeroberfläche | Klassisches RTS-Interface. | `Verbindlich · E28` |
| Audio | Räumliches, atmosphärisches Weltsystem; Musik ergänzend. | `Verbindlich · E29` |

### 1.2 Spielprinzip – gleichberechtigte Säulen

`Verbindlich · E1`

Alle geplanten Bereiche – Aufbau, Automatisierung, Survival, Erkundung und RPG-Progression – sind feste Bestandteile des Spielprozesses. Keine Säule dominiert das Spiel grundsätzlich.

- Jede Säule kommt im normalen Spielverlauf vor; kein Bereich ist optionaler Zusatz.
- Der Spieler entscheidet durch sein Handeln selbst, worauf er sich konzentriert.
- Die tatsächlich gespielte Mischung und damit die dominante Säule ergibt sich dynamisch aus seinen Entscheidungen und seinem Spielstil.
- Konsequenz für die Architektur: Kein System darf als „Nebensystem“ mit geringerer technischer Sorgfalt behandelt werden. Jede Säule braucht eigene Fortschrittswege, die mit den anderen verknüpft sind.

### 1.3 Kernspielschleife

`Vorläufig`

Die Säulen sind über Ressourcen, Freischaltungen und Bedrohungen miteinander verzahnt:

1. **Erkunden** liefert Rohstoffe, Orte, Dungeons, Runen und Wissen über Fraktionen.
2. **Aufbauen und Automatisieren** verarbeitet Rohstoffe zu Gütern, Ausrüstung und Infrastruktur.
3. **Forschen** schaltet Rezepte, Gebäude, Maschinen und Einheitentypen frei.
4. **Survival** (Hunger, Durst, Wetter, Tag und Nacht, Tod) erzeugt Druck und Versorgungsbedarf.
5. **Kämpfen** schützt die Siedlung, öffnet Dungeons und verändert das Verhältnis zu Fraktionen.
6. **RPG-Progression** stärkt den Charakter und macht Einheiten selbstständiger; das erweitert wiederum Aufbau, Erkundung und Kampf.

### 1.4 Nicht-Ziele für den ersten Prototyp

`Verbindlich · 1.0`

Nicht-Ziel für den ersten Prototyp: unendliche Welt, vollwertiger MMO-Betrieb, Split-Screen, vollständige Flüssigkeitsphysik oder beliebig programmierbare Mods. Die Architektur soll spätere Erweiterungen erlauben, aber der erste Umfang bleibt kontrolliert.

Hinweis 2.0: Das tief erweiterbare Modding aus E12 ist ein Langfristziel. Für den ersten Prototyp bleibt es bei Daten-Mods; die Hook-API folgt in Roadmap-Phase 9.

## 2. Visuelle Richtung und Spielwelt

`Verbindlich · 1.0`

Die folgenden Bilder sind generierte Konzeptreferenzen zur Stil- und Funktionsrichtung. Sie sind keine finalen Assets und legen weder konkrete Modellqualität noch endgültige Art Direction fest.

![Abb. 1 – Siedlung, Landwirtschaft, Verteidigung und begehbare Oberwelt.](img/abb1.jpeg)

*Abb. 1 – Siedlung, Landwirtschaft, Verteidigung und begehbare Oberwelt.*

![Abb. 2 – Industrie, Maschinen, Fördertechnik und Energieproduktion.](img/abb2.jpeg)

*Abb. 2 – Industrie, Maschinen, Fördertechnik und Energieproduktion.*

### 2.1 Erkundung und Dungeons

![Abb. 3 – Dungeon-Instanz mit Räumen, Fallen, Gegnern, Boss und besonderem Loot.](img/abb3.jpeg)

*Abb. 3 – Dungeon-Instanz mit Räumen, Fallen, Gegnern, Boss und besonderem Loot.*

Dungeons werden als eigenständige Karteninstanzen behandelt. Ein Eingang in der Oberwelt referenziert eine persistente Dungeon-ID. Beim Betreten wird die Instanz geladen; beim Verlassen bleibt ihr Zustand erhalten. Dungeon-Typ, Raumregeln, Gegnerpools, Boss, Loot und Belohnungen kommen aus Datenpaketen.

Erweiterung 2.0: Dungeons und besondere Orte entwickeln sich dynamisch (Plünderung, Besetzung, Neubesiedlung) – siehe 12.5. Große Höhlensysteme werden ebenfalls als Instanzen umgesetzt (K1, siehe 3.3).

### 2.2 Biome und große Welt

![Abb. 4 – Beispielhafte Biome und Landmarken: Wälder, Flüsse, Wüste, Schnee, Ruinen und Vulkanregionen.](img/abb4.jpeg)

*Abb. 4 – Beispielhafte Biome und Landmarken: Wälder, Flüsse, Wüste, Schnee, Ruinen und Vulkanregionen.*

Die Verteilung der Biome folgt ab 2.0 einer geografisch logischen Generierung mit Klimazonen (siehe 4.1).

## 3. Weltmaßstab, Koordinaten und Grid

Eine Welt von 100.000 × 100.000 logischen Zellen umfasst 10.000.000.000 mögliche Zellen.

> Diese Zahl ist ein Koordinatenraum, kein Speicher- oder Simulationsziel. Es darf niemals ein Array mit allen Zellen angelegt werden.

**Empfohlene Weltparameter**

| Parameter | Empfehlung / Erläuterung | Status |
|---|---|---|
| Weltgröße | Einstellbar, z. B. 10.000², 25.000², 50.000² oder 100.000² Zellen. Welt ist endlich. Breite und Höhe sind getrennt einstellbar; Standard ist quadratisch. | `Verbindlich · 1.0, K36` |
| Koordinaten | 64-Bit-Integer für globale Zell-/Chunk-Koordinaten; lokale Float-Koordinaten für Bewegung und Rendering. | `Verbindlich · 1.0` |
| Weltgrenze | Bei 100.000² z. B. X/Z von −50.000 bis +49.999; Randregeln und Wrap-around ausdrücklich festlegen (Standard: kein Wrap-around). Der Weltrand ist Ozean: Die Landmassen enden am Meer, das Meer endet an einer unsichtbaren Grenze. | `Verbindlich · 1.0, K48` |
| Grid-Einheit | 1×1 ist eine logische Referenzeinheit. Sie muss nicht einem Meter entsprechen. | `Verbindlich · 1.0` |
| Ebenen | Drei Bau- und Bewegungsebenen: −1, 0, +1; mehr nur in Sondergebieten (siehe 3.3). | `Verbindlich · E2, K13` |
| Chunk-Größe | 32×32 Zellen als Startwert. 64×64 als Profilvergleich testen; Wahl anhand Streaming-, Save- und Simulationskosten. | `Vorläufig · 1.0` |
| Region | Optional 8×8 oder 16×16 Chunks für gröbere Verwaltung, Streaming und Dateigruppierung. | `Vorläufig · 1.0` |
| Aktive Chunks | Nur Nähe von Spielern, sichtbare Bereiche und relevante Simulation detailliert aktiv halten. Nicht aktive Bereiche laufen abstrakt weiter (Kap. 5). | `Verbindlich · 1.0, E3` |
| Unbesuchte Welt | Deterministisch aus Seed generieren; persistente Änderungen separat speichern. | `Verbindlich · 1.0` |

### 3.1 Mehrere logische Layer

`Verbindlich · 1.0`

| Layer | Verantwortung |
|---|---|
| World/Terrain | Zellen, Höhen-/Bodenart, Biom, Wasser, Weltgeneration. |
| Building | Fundamente, Footprints, Rotation, Baureservierung und Kollisionsregeln. |
| Navigation | Begehbarkeit, Hindernisse, Kostenfelder und dynamische Wegfindung. |
| Logistics | Förderbänder, Rohre, Stromnetze, Anschlüsse und Transportrichtung. |
| Resource | Vorkommen, Abbauzustand, Menge, Reinheit und Regeneration. |
| Decoration | Gras, Kleindeko, Steine und Instanzen ohne vollständige Spiel-Entity. |

Gebäude und Maschinen werden in der Regel gridbasiert platziert. Charaktere, Kreaturen und Fahrzeuge bewegen sich frei innerhalb der Weltkoordinaten. Ein Gebäude besitzt einen konfigurierbaren Footprint, z. B. 3×3 oder 7×7, statt eine fest codierte Größe.

Erweiterung 2.0: Die Layer Building, Navigation, Logistics, Resource und Decoration existieren pro Ebene (siehe 3.3). Der Layer World/Terrain existiert einmal pro Zelle und liefert die natürliche Geländehöhe.

### 3.2 Floating Origin und Präzision

`Verbindlich · 1.0`

Bei sehr großen Weltkoordinaten können 32-Bit-Floats im Rendering sichtbar zittern. Deshalb globale Positionen als Integer-/64-Bit-Daten halten und die Renderposition relativ zu einem lokalen Ursprung berechnen. Der Ursprung kann bei Bedarf in der Nähe der Spielergruppe verschoben werden. Physik, Navigation und Netzwerk dürfen nicht von gerundeten Renderkoordinaten abhängen.

### 3.3 Höhen- und Ebenensystem

`Verbindlich · E2, K1, K13`

Die Spielwelt besitzt eine begrenzte Höhenmechanik. Sie soll Bau, Navigation und Automatisierung sinnvoll erweitern, ohne die gesamte Welt unnötig kompliziert zu machen. Einzelne besondere Gebiete und Bauwerke dürfen komplexere vertikale Strukturen besitzen.

**Zwei getrennte Konzepte:**

- **Geländehöhe:** natürlicher Höhenwert jeder Zelle (Hügel, Täler, Gebirge). Beeinflusst Darstellung, Bewegungskosten, Sicht und Taktik, erzeugt aber keine zusätzlichen Bauebenen.
- **Ebenen:** diskrete Bau- und Bewegungsebenen über bzw. unter der Oberfläche.

| Ebene | Inhalt | Status |
|---|---|---|
| −1 Untergrund | Keller, Tunnel, Minenschächte, unterirdische Förderwege und Leitungen. | `Verbindlich · K1, K13` |
| 0 Oberfläche | Normale Oberwelt auf Geländehöhe. | `Verbindlich · K13` |
| +1 Obere Ebene | Brücken, Stege, Obergeschosse, erhöhte Förderbänder und Leitungen. | `Verbindlich · K13` |

**Regeln:**

- Übergänge zwischen Ebenen nur über definierte Verbinder: Rampen, Treppen, Leitern, Aufzüge und Schächte. Sie sind Kanten im Navigationsgraphen und Anschlüsse im Logistiknetz.
- Förderbänder und Rohre wechseln die Ebene nur über passende Verbinder (z. B. Rampenband, Steigrohr).
- **Sondergebiete:** Gebiets- oder Gebäudedefinitionen können per Datenfeld zusätzliche Ebenen freigeben (z. B. −3 bis +3 in einer Festung oder Mine). Die Obergrenze ist eine Datenregel, keine Konstante im Code.
- **Große Höhlensysteme** sind keine Oberwelt-Ebene, sondern eigene Karteninstanzen mit Eingang in der Oberwelt – technisch wie Dungeons (K1).
- Höhe ist ein taktischer Faktor im Kampf (siehe 9.3); die Kamera blendet verdeckende Ebenen aus (siehe 15.1).

**Datenstruktur** `Vorläufig`

```text
CellKey        { chunk_x: i64, chunk_z: i64, local_x: u8, local_z: u8, level: i8 }
ChunkData      { terrain: TerrainLayer, levels: Map<i8, LevelLayerSet> }   // nur belegte Ebenen speichern
LevelLayerSet  { building, navigation, logistics, resource, decoration }
LevelConnector { from: CellKey, to: CellKey, kind: ramp | stairs | ladder | lift | shaft }
```

## 4. Prozedurale Generierung und persistente Welt

Die Weltgenerierung muss reproduzierbar sein: gleicher Seed, gleiche Generatorversion und gleiche Konfiguration ergeben dieselbe Grundwelt. Änderungen durch Spieler werden als persistente Abweichungen gespeichert.

### 4.1 Generator-Pipeline

`Verbindlich · 1.0, E25, K11`

Die Pipeline aus 1.0 (Kontinente/Regionen → Höhen- und Wasserverteilung → Biome → Ressourcenfelder → Vegetation → Landmarken/Strukturen → Spawn- und Dungeon-Standorte) bleibt erhalten und wird geografisch präzisiert:

1. **Kontinente und Landmassen:** zusammenhängende Landflächen unterschiedlicher Größe und Form. Zum Weltrand hin fällt das Land ins Meer ab (K48).
2. **Höhenstruktur:** Gebirge, Hügel, Täler, Ebenen und tiefer gelegene Gebiete.
3. **Hydrologie:** Flüsse folgen dem Gefälle von Quellen zu Seen und Küsten; Seen entstehen in Senken; Küsten an den Rändern der Landmassen.
4. **Klimazonen:** Temperatur (aus geografischer Lage und Höhe) und Feuchtigkeit (aus Wassernähe und Gebirgsabschattung).
5. **Biome:** abgeleitet aus Klima und Höhe, mit natürlichen Übergängen.
6. **Ressourcenfelder:** inklusive seedbasiertem Regenerationsfaktor je Vorkommen (siehe 6.8).
7. **Vegetation:** natürlicher Wildbestand; Bäume wachsen nicht von selbst nach (K18).
8. **Landmarken und Strukturen:** handgebaute modulare Vorlagen, passend zu Biom, Seed und Weltregeln platziert.
9. **Startfraktionen und erste Siedlungen:** eigener Generierungsschritt nach der Geografie; weitere Siedlungen entstehen im laufenden Spiel (K11, siehe 12.2).
10. **Spawn- und Dungeon-Standorte.**

Seed-Konsistenz: Derselbe Welt-Seed erzeugt bei gleicher Generierungsversion dieselbe grundlegende Weltstruktur. Schritte 8–10 sind getrennte Generierungssysteme und können unabhängig erweitert werden (E25).

### 4.2 Inhalte der Generierung

`Verbindlich · 1.0`

- **Biome als Datenpakete:** Bodenmaterialien, Vegetation, Ressourcenwahrscheinlichkeiten, Wetterprofile, Kreaturenpools, Musik-/Audiozonen und Generierungsregeln. Neu: Klimabereich (Temperatur, Feuchtigkeit) als Auswahlkriterium.
- **Ressourcen:** getrennte Definitionen für Ressourcentyp, Vorkommen, abbaubare Menge, Reinheit, Werkzeuganforderung und Verarbeitungsrezepte. Neu: Regenerationsfaktor (siehe 6.8).
- **Wasser:** zunächst vereinfachtes Zell-/Flussmodell und definierte Durchflussregeln; keine vollständige Fluid-Simulation im ersten Release.
- **Landmarken:** handgebaute modulare Vorlagen, die der Generator passend zu Biom, Seed und Weltregeln platziert.

### 4.3 Persistenzstrategie

`Verbindlich · 1.0` · Erweiterungen `Vorläufig`

| Datenart | Speicherstrategie |
|---|---|
| Grundterrain | Seed + Generatorversion + Parameter; nicht jede unveränderte Zelle speichern. |
| Spieleränderungen | Sparse Deltas: abgebaute Ressourcen, platzierte Gebäude, veränderte Zellen. |
| Entities | Persistente Entity-IDs und serialisierte Komponenten. |
| Chunks | Dateien oder Datenbankeinträge pro Chunk/Region; komprimiert und versioniert. |
| Dungeons | Instanz-ID, Seed, Fortschritt, getötete Gegner, geöffnete Truhen, Bosszustand. Neu: Ortszustand (siehe 12.5). |
| Backups | Atomare Saves, Rotations-Backups und Recovery nach Prozessabbruch. |
| Netzwerke (neu) | Netzgraphen chunk-unabhängig; pro Netz die zusammengefasste Bilanz für die Hintergrundsimulation (siehe 5.4). |
| Ressourcenbestände (neu) | Nur veränderte Vorkommen: aktueller Bestand, Status, letzter Simulationszeitpunkt. |
| Weltzustand (neu) | Fraktionen, Ökosystemwerte, laufende Ereignisse und Ereignisketten. |

> Eine 100.000²-Welt hat bei 32×32 Zellen 3.125 × 3.125 = 9.765.625 mögliche Chunk-Positionen. Auch diese Chunk-Liste darf nicht vorab materialisiert werden. Chunk-Verzeichnisse/Indexe müssen sparse und hierarchisch organisiert sein.

## 5. Simulation, Chunks und Hintergrundsimulation

### 5.1 Grundsatz: nahtlose Welt

`Verbindlich · E3`

Chunk-Grenzen sind ausschließlich technische Lade- und Speichergrenzen. Für den Spieler existieren sie nicht als spielmechanische Grenzen.

- Förderbänder, Stromnetze, Rohrleitungen, Produktionsketten, Gebäude und andere zusammenhängende Systeme funktionieren nahtlos über Chunk-Grenzen hinweg.
- Systeme arbeiten auch dann weiter, wenn die betreffenden Chunks nicht sichtbar oder nicht geladen sind.
- Produktionsketten und Netzwerke dürfen nicht allein dadurch unterbrochen werden, dass der Spieler sich weit entfernt.
- Die technische Umsetzung ermöglicht eine Simulation im Hintergrund, ohne sämtliche Chunks dauerhaft vollständig laden zu müssen.

### 5.2 Simulationsstufen

`Verbindlich · E4, K2` · Takte und Stufenanzahl `Vorläufig`

Die Hintergrundsimulation ist grundsätzlich abstrakt. Ihre Genauigkeit richtet sich nach Entfernung, Bedeutung und Aktivität eines Bereichs. Kein Bereich ruht vollständig (K2); das ersetzt den „ruhenden Zustand für irrelevante Regionen“ aus 1.0.

| Stufe | Wo | Was wird simuliert | Takt (Startwert) |
|---|---|---|---|
| S0 Detail | Sichtbare und aktive Bereiche um Spieler | Einzelne Objekte, Agenten, Kampf, Animation und Darstellung | Voller Servertick (20–30 Hz) |
| S1 Nah-abstrakt | Geladene, nicht sichtbare Bereiche; wichtige Bereiche unabhängig von der Entfernung | Maschinen analytisch, Netze als Bilanz, Agenten vereinfacht | 1–5 Hz |
| S2 Fern-abstrakt | Ungeladene Bereiche mit Spieler-Infrastruktur | Produktion, Verbrauch, Transport und Ressourcenabbau als Raten fortgeschrieben | 0,1–1 Hz bzw. ereignisgesteuert |
| S3 Grob | Natur, Ökosysteme und NPC-Fraktionen außerhalb der Spielernähe | Populationen, Wachstum, Fraktionsstrategie | Minutenbereich |

**Wechsel zwischen den Stufen** hängt ab von:

- **Entfernung und Sichtbarkeit** zu Spielern.
- **Bedeutung:** Kampf, laufende Ereignisse, Belagerungen.
- **Aktivität:** hoher Durchsatz oder häufige Zustandsänderungen.

Bestimmung „wichtiger Bereiche“: automatisch nach Aktivität und Bedeutung, zusätzlich optional über ein vom Spieler gebautes Ankergebäude `Vorläufig`.

### 5.3 Netzwerke über Chunk-Grenzen

`Verbindlich · E3, E5` · Umsetzung `Vorläufig`

- Netze (Förderband, Rohr, Strom und von Mods definierte Typen) sind globale Objekte in einer **NetworkRegistry**. Sie gehören keinem Chunk.
- Ein Chunk speichert nur die Geometrie seiner Segmente und deren Zugehörigkeit zu einer Netz-ID.
- Das Netzobjekt hält den zusammengefassten Zustand: Kapazitäten, Durchsätze, Puffer, angeschlossene Erzeuger und Verbraucher.
- Bauen und Abreißen verbindet oder teilt Netze inkrementell; ein vollständiger Neuaufbau ist nur bei Reparatur nötig.
- Maschinen sind Netzteilnehmer mit Ein- und Ausgaberaten. So kann ein Netz in S1/S2 ohne geladene Chunks bilanziert werden.

### 5.4 Entladen, Fortschreiben und Rekonstruktion

`Verbindlich · E4` · Ablauf `Vorläufig`

1. **Beim Entladen** berechnet jedes betroffene Netz seine stationären Raten (Zufluss, Abfluss und Füllstände pro Zeiteinheit) und speichert eine `NetworkSummary`.
2. **Im ungeladenen Zustand** schreibt S2 Lager, Puffer und Ressourcenbestände mit Rate × Δt fort und beachtet dabei Kapazitätsgrenzen.
3. **Ereignisgesteuerte Neuberechnung:** Wenn ein Grenzzustand erreicht wird (Lager voll, Vorkommen erschöpft, Strommangel), werden die Raten neu berechnet. Bis dahin genügt eine einzige Rechnung.
4. **Beim Laden** wird der Detailzustand rekonstruiert: Puffer gefüllt, Bandinhalte als Mengenpakete verteilt, Maschinenfortschritt gesetzt.
5. **Erhaltungsregel:** Fortschreiben und Rekonstruktion dürfen keine Güter erzeugen oder vernichten. Die Summe aus Beständen und Transportinhalten bleibt bilanziell gleich.
6. **Determinismus:** Gleiche Ausgangslage und gleiches Δt ergeben auf jedem System dasselbe Ergebnis (Festkomma-Arithmetik, siehe 11.2).

```text
on_chunk_unload(chunk):
    for net in networks_touching(chunk):
        net.summary = net.summarize()          // Raten, Puffer, Teilnehmer
        net.level   = S2

tick_S2(net, dt):
    t = 0
    while t < dt:
        dt_next = time_until_limit(net)        // Lager voll, Bestand 0, Strommangel
        step    = min(dt - t, dt_next)
        apply_rates(net, step)
        if step == dt_next: net.recompute_rates()
        t += step

on_chunk_load(chunk):
    for net in networks_touching(chunk):
        net.reconstruct(net.summary)           // Mengenpakete, Puffer, Fortschritt
        net.level = S0 or S1
```

### 5.5 Simulationstakt

`Verbindlich · 1.0` · Zahlen `Vorläufig`

Rendering läuft mit variabler Bildrate. Die autoritative Simulation verwendet einen festen Tick (Startwert z. B. 20–30 Hz), der durch Profiling angepasst wird. Physik, KI, Produktion und Netzwerkreplikation müssen nicht alle dieselbe Frequenz verwenden. Langsame Systeme wie Landwirtschaft oder Fernsimulation können deutlich seltener aktualisiert werden (siehe Stufen S1–S3 in 5.2).

### 5.6 Server ohne verbundene Spieler

`Verbindlich · K37`

- Einstellbar pro Welt bzw. Server. **Standard: Die Simulation läuft weiter**, auch wenn kein Spieler verbunden ist (entspricht der Empfehlung aus 1.0 für Dedicated Server).
- Alternative Einstellung: Server pausiert, sobald niemand verbunden ist.
- Listen-Server: Beendet der Host das Spiel, endet die Sitzung, sofern kein Dedicated Server läuft (1.0).

## 6. Wirtschaft: Bau, Produktion, Logistik und Ressourcen

### 6.1 Gebäude, Bau und Produktion

`Verbindlich · 1.0` · Ergänzungen `Vorläufig`

- Gebäudekategorien: Verwaltung, Lager, Produktion, Industrie, Landwirtschaft, Militär, Verteidigung, Forschung, Energie und Logistik.
- Jede Gebäudedefinition setzt sich aus wiederverwendbaren Komponenten zusammen: Storage, Production, Power, Defense, Research, Worker, Inventory, Transport, Upgrade und RuneSockets. Neu: **Tank** (Flüssigkeiten, 6.5), **Housing** (Unterkunft, 8.2), **Influence** (Einflussradius, 14.6).
- Bauablauf: Platzierungsprüfung → Ressourcen reservieren/abziehen → Baufortschritt → Aktivierung → Reparatur/Upgrade/Zerstörung. Neu: Die Platzierungsprüfung berücksichtigt Ebene und Besitzrechte.
- Gebäude-Footprints, Anschlüsse, Rotationen, Baukosten, Modell, Texturen, Sounds und UI-Ansichten sind Datenparameter.
- Rezepte definieren Input, Output, Dauer, Maschinenanforderung, Energie, Nebenprodukte und optionale Bedingungen.

### 6.2 Crafting und Herstellung

`Verbindlich · E21, K34`

- Gegenstände, Gebäude, Maschinen und Ausrüstung werden über fest definierte Rezepte hergestellt.
- Jedes Rezept benötigt bestimmte Materialien und gegebenenfalls bestimmte Produktionsanlagen.
- Rezepte und Herstellungsverfahren werden teilweise erst durch Forschung freigeschaltet (Kap. 10).
- Produktionsanlagen führen Rezepte automatisiert aus, sofern Materialien und Voraussetzungen vorhanden sind.
- **Handcrafting (K34):** Grundrezepte ohne Maschinenanforderung kann der Spieler von Hand herstellen – langsamer als an Werkbank oder Maschine. Damit ist der Spielstart ohne Infrastruktur möglich, Automatisierung bleibt aber effizienter.
- Rezepte sind Daten; Mods ergänzen eigene Rezepte, Materialien und Produktionsketten.

**Rezeptdefinition (Beispiel)** `Vorläufig`

```json
{
  "id": "recipe.iron_plate",
  "inputs":  [{ "item": "item.iron_ore", "amount": 2 }],
  "outputs": [{ "item": "item.iron_plate", "amount": 1 }],
  "duration_s": 3.2,
  "machines": ["machine.smelter"],
  "handcraft": { "allowed": false },
  "energy_kw": 90,
  "byproducts": [],
  "unlock": "tech.automation.basic_smelting",
  "conditions": []
}
```

### 6.3 Gemeinsame Netzwerkgrundlage der Transportsysteme

`Verbindlich · E5` · Schnittstelle `Vorläufig`

- Förderbänder, Rohrleitungen und Stromnetze bleiben eigenständige Systeme mit eigenen Bauteilen, Eigenschaften und Regeln.
- Sie verwenden eine gemeinsame technische Grundlage für Netzwerke, Verbindungen und Simulation.
- Netzwerkverwaltung, Chunk-übergreifende Verbindungen (5.3) und Hintergrundsimulation (5.4) werden dadurch einheitlich behandelt.
- Die Eigenheiten bleiben erhalten: Ein Stromnetz funktioniert nicht nach denselben Transportregeln wie ein Förderband oder eine Rohrleitung.

```text
NetworkGraph
  id, type (belt | pipe | power | mod-defined), nodes, edges, ports
  rebuild_incremental(change)     // Bauen/Abreißen: Netze verbinden oder teilen
  simulate_detail(dt)             // Stufe S0
  simulate_abstract(dt)           // Stufen S1/S2: Raten und Bilanzen
  summarize() -> NetworkSummary   // beim Entladen
  reconstruct(summary)            // beim Laden
```

**Logistikbausteine aus 1.0** `Verbindlich · 1.0`

- Förderbänder, Sortierer, Greifarme, Lager, Rohre, Pumpen, Fahrzeuge, Loren und später Drohnen.
- Logistiknetzwerke mit Ports/Anschlüssen und expliziten Flussregeln, statt jedes Segment als eigenständige teure Simulation zu behandeln.
- Automatisierungsregeln: Wenn-Dann-Bedingungen, Schwellenwerte, Alarme und Produktionsprioritäten als spätere Ausbaustufe. Für Einheiten werden solche Regeln über die Intelligenzstufen freigeschaltet (8.4).

### 6.4 Förderbänder und Gegenstandstransport

`Verbindlich · E6, K10` · Modell `Vorläufig`

- Gegenstände werden auf Förderbändern rechnerisch als **Mengen** transportiert, nicht als einzelne Objekte.
- Transportleistung, Durchsatz, Kapazität und verfügbare Mengen werden logisch berechnet.
- Die sichtbare Darstellung ist von der Transportsimulation getrennt.
- **Mischbänder (K10):** Ein Band führt eine Mengenliste mehrerer Gegenstandsarten.
- **Sortierer** filtern nach Gegenstandsart und leiten passende Mengen auf ihre Ausgänge.
- **Greifarme** bewegen pro Arbeitstakt eine definierte Menge zwischen Band und Inventar.

**Modell:** Ein Bandstrang ist eine FIFO-Warteschlange von Mengenpaketen mit Ankunftszeit. Das erhält Reihenfolge und Laufzeit, ohne einzelne Gegenstände zu simulieren.

```text
BeltLine
  network_id, length_cells, speed_cells_per_s, capacity_per_cell
  packets: Queue<{ item_id, amount, arrival_time }>
  throughput_max = speed_cells_per_s × capacity_per_cell
  push(item_id, amount)      // abgelehnt oder Stau, wenn Kapazität erschöpft
  pop_ready(now)             // alle Pakete mit arrival_time ≤ now
```

**Darstellung:** vereinfachte Bandanimation; in der Nähe kosmetische Gegenstandsmodelle, die aus der Mengenliste abgeleitet werden. Sie haben keinen Einfluss auf die Simulation `Vorläufig`.

### 6.5 Rohrleitungen und Flüssigkeiten

`Verbindlich · K9` · Detailregeln `Vorläufig`

- Rohrnetze transportieren Flüssigkeiten und Gase als vereinfachte Volumenströme. Eine vollständige Fluidphysik bleibt Nicht-Ziel (1.0).
- **Tanks** speichern Volumen im Netz; sie belegen keine Inventarplätze.
- **Behälter** (Fass, Eimer, Kanister) sind Gegenstände im Slot-Inventar. Abfüllstationen und Pumpen setzen zwischen Tank und Behälter um.
- Ein zusammenhängendes Rohrnetz führt zur gleichen Zeit genau eine Flüssigkeit `Vorläufig`. Mischen ist nur über Maschinen möglich.
- Pumpen bestimmen die Förderrate; Rohrklassen begrenzen den Durchsatz.
- Wasser dient Produktion, Bewässerung (6.9) und Survival (Durst, 7.3).

### 6.6 Energie

`Verbindlich · 1.0` · Bilanzmodell `Vorläufig`

- Stromnetze mit Erzeugern, Verbrauchern, Speichern, Prioritäten und Lastabwurf.
- Maschinen können bei Unterversorgung langsamer laufen oder pausieren; diese Regeln müssen pro Maschine konfigurierbar sein.
- Pro Tick bzw. in S1/S2 pro Rechenschritt: Erzeugung + Speicherentnahme gegen Verbrauch nach Priorität. Bei Mangel greift der Lastabwurf von der niedrigsten Priorität aufwärts.
- Stromnetze laufen wie alle Netze Chunk-übergreifend und im Hintergrund weiter (5.3).

### 6.7 Inventar und Lager

`Verbindlich · E20`

- Spieler, Einheiten, Maschinen und Lagergebäude besitzen Inventare mit einer festen Anzahl an Plätzen (Slots).
- Jeder Slot fasst einen Stapel einer Gegenstandsart bis zu deren Stapelgröße. Größere Mengen belegen entsprechend mehrere Slots.
- Tragbare Inventare und Lagerkapazitäten sind begrenzt.
- Lagergebäude dienen als zentrale Bestandspunkte für Produktions- und Logistiksysteme.
- Förderbänder, Lager und Maschinen greifen über die gemeinsame Netzwerkgrundlage auf ihre Bestände zu.
- Größere Lager, zusätzliche Plätze und spezialisierte Lagergebäude kommen über Spielfortschritt und Mods hinzu.
- **Schnittstelle Menge ↔ Slot:** Maschinen besitzen Eingangs- und Ausgangsslots. Ein Band liefert Mengen, die in passende Stapel einsortiert werden. Sind keine passenden Plätze frei, staut sich das Band.
- Flüssigkeiten liegen nur in Behältern im Slot-Inventar, sonst in Tanks (6.5).

### 6.8 Ressourcen, Regeneration und Forstwirtschaft

`Verbindlich · E17, K17, K18` · Formeln und Zahlen `Vorläufig`

Das Ressourcensystem kombiniert dauerhafte Verfügbarkeit unter bestimmten Bedingungen mit tatsächlich erschöpfbaren Lagerstätten.

- **Seedbasierte Eigenschaften:** Jede Lagerstätte erhält abhängig von Welt-Seed und Position einen eigenen Regenerationsfaktor.
- **Abbaugeschwindigkeit entscheidet:** Wird langsamer abgebaut, als die Lagerstätte regeneriert, bleibt sie dauerhaft erhalten. Bei dauerhaft höherem Abbau wird sie erschöpft.
- **Bestand 0 (K17):** Eine erschöpfte Lagerstätte ist endgültig verschwunden.
- **Einstellbar:** Regeneration, Erschöpfung und Verfügbarkeit über Welt- und Servereinstellungen. Der Modus **„unbegrenzt“** lässt Vorkommen nie versiegen.
- **Unterschiedliche Ressourcenarten** erhalten passende Regeln (Tabelle unten).
- **Hintergrundsimulation:** Regeneration und Abbau werden rechnerisch fortgeschrieben, nicht pro Objekt simuliert (5.4).

```text
Vorkommen
  id, typ, max_menge, bestand, status (aktiv | erschöpft)
  regen_rate = f(hash(seed, position, typ)) × welt.regen_multiplikator   // Einheiten pro Spielstunde

schritt(dt, abbau):
  if welt.ressourcen_modus == "unbegrenzt": return abbau
  bestand = min(max_menge, bestand + regen_rate × dt − abbau)
  if bestand ≤ 0: bestand = 0; status = erschöpft            // endgültig (K17)
```

Kurzzeitiger Überabbau ist möglich, solange Bestand vorhanden ist. Gleichgewicht: Abbau ≤ Regeneration bedeutet dauerhaft nutzbar.

| Ressourcenart | Regel |
|---|---|
| Geologisch (Erz, Stein, Kohle …) | Seedbasierter Regenerationsfaktor; Erschöpfung bei dauerhaftem Überabbau. |
| Bäume | Kein natürliches Nachwachsen (K18). Nur durch Anpflanzen (Förster oder Spieler). |
| Kulturpflanzen | Landwirtschaft (6.9). |
| Wildtiere | Population regeneriert abhängig von Bejagung und Lebensraum (Ökosystem, 12.4). |
| Wasser | Natürliche Gewässer unerschöpflich; Förderrate durch Pumpen begrenzt `Vorläufig`. |

**Forstwirtschaft als Produktionskreislauf:**

- Wilde Bäume sind ein endlicher Startbestand aus der Generierung.
- Ein **Förster** pflanzt Setzlinge in seinem Arbeitsbereich und pflegt den Bestand. Die Wachstumszeit hängt von Baumart und Biom ab.
- Ein **Holzfäller** erntet nur ausgewachsene Bäume.
- Ohne ausreichende Neubepflanzung verschwindet der Bestand langfristig.
- Förster und Holzfäller arbeiten über die Auftragsbörse zusammen (8.3); ihre Selbstständigkeit hängt von der Einheitenintelligenz ab (8.4).
- In S2/S3 wird ein Forstgebiet als Anzahl Bäume pro Wachstumsstufe fortgeschrieben.

### 6.9 Landwirtschaft

`Verbindlich · E19`

Klassischer Anbau, erweiterte Landwirtschaft und Automatisierung sind von Anfang an Teil des Spiels. Sie schließen sich nicht aus, sondern unterscheiden sich in Aufwand, Effizienz und Automatisierungsgrad.

- **Klassischer Anbau:** Felder anlegen, säen, wachsen lassen, pflegen und ernten.
- **Erweiterte Landwirtschaft:** Bodenqualität, Bewässerung, Dünger und Pflanzenbedingungen bestimmen Wachstum und Ertrag.
- **Automatisierte Landwirtschaft:** Arbeiter und Maschinen übernehmen Säen, Bewässern, Düngen, Ernten und Transportieren.
- **Einheitenentwicklung:** Die Selbstständigkeit der Arbeiter folgt den Freischaltungen im Skillbaum (8.4).
- **Erweiterbarkeit:** Pflanzen, Anbaumethoden, Maschinen und Produktionsketten über Mods.

| Methode | Aufwand | Ertrag und Tempo | Voraussetzung |
|---|---|---|---|
| Manuell (Spieler) | Hoch | Grundertrag | Werkzeug, Saatgut |
| Teilautomatisiert (Arbeiter) | Mittel | Grundertrag + Bodenfaktoren | Fähigkeit „Farmen“ (8.4) |
| Vollautomatisiert (Maschinen) | Gering | Hoch, energie- und wasserabhängig | Forschung Landwirtschaft (10.2) |

Einflussfaktoren wie Bodenqualität, Bewässerung und Dünger werden als Modifikatoren über das universelle Modifier-System verrechnet (Kap. 11). So gelten dieselben Rechen- und Stapelregeln wie bei Runen. Jahreszeiten folgen später (K12, 7.1).

**Bodenqualität** `Verbindlich · K45`

- Startwert seedbasiert pro Zelle.
- Einstellbar pro Welt. **Standard:** Anbau senkt die Bodenqualität; Dünger, Fruchtwechsel und Brache stellen sie wieder her.
- Alternative Einstellung: Bodenqualität bleibt fest, Dünger wirkt nur als Bonus.

**Tierhaltung** `Verbindlich · K49`

- Tierhaltung ist Teil der Landwirtschaft: Ställe, Weiden, Futter, Produkte (z. B. Fleisch, Milch, Wolle, Leder).
- Futter kommt aus dem Ackerbau; damit ist Tierhaltung in dieselben Produktionsketten eingebunden.
- Arbeiter übernehmen Füttern und Versorgen über die Fähigkeit „Farmen“ (8.4).
- Umsetzung ab Roadmap-Phase 5.

## 7. Umwelt und Survival

### 7.1 Wetter und Klima

`Verbindlich · E18, K12`

Das Wettersystem startet bewusst einfach und wird stufenweise erweitert.

| Stufe | Umfang | Zeitpunkt |
|---|---|---|
| Stufe 1 | Regen, Schnee, Nebel, Wind und Gewitter. Überwiegend optisch: Atmosphäre, Sicht, Darstellung. | Startumfang |
| Stufe 2 | Gameplay-Auswirkungen auf Bewegung, Landwirtschaft, Produktion und Kampf. | Später |
| Jahreszeiten | Werden zusammen mit Stufe 2 eingeführt (K12). | Später |

- Wetter wird pro Region aus den Wetterprofilen der Biome bestimmt (1.0).
- Ein komplexes Klima- und Jahreszeitensystem gehört nicht zum notwendigen Startumfang.
- **Modulare Architektur:** Wettereffekte sind Modifikatoren (z. B. Sichtweite −30 % bei Nebel). Stufe 2 fügt nur neue Modifikatoren und Bedingungen hinzu und braucht keinen Umbau.

### 7.2 Tag-Nacht-Zyklus

`Verbindlich · K32` · Dauer `Vorläufig`

- Tag und Nacht wechseln mit spielmechanischer Wirkung: Sichtweite, Gegneraktivität und -stärke, Bedarf an Beleuchtung.
- Bedingte Modifikatoren können sich auf die Tageszeit beziehen (z. B. „+30 % Schaden nachts“, 11.1).
- Beleuchtung ist ein Bauelement und Teil der Verteidigung.
- Tageslänge einstellbar; Startwert 20–30 Minuten Echtzeit pro Spieltag `Vorläufig`.

### 7.3 Survival-Werte des Spielers

`Verbindlich · K31`

- **Hunger** und **Durst** sind die Grundwerte. Nahrung kommt aus Landwirtschaft, Jagd und Verarbeitung; Wasser aus Gewässern, Brunnen und Rohrnetzen.
- Werden die Werte zu niedrig, sinken Regeneration und Leistungsfähigkeit, bis hin zu Schaden.
- Krankheiten und Temperatur bleiben als spätere, einstellbare Erweiterung vorgesehen (Survival-Einstellungen aus 1.0).
- Die Versorgung von Einheiten ist in 8.2 geregelt.

### 7.4 Tod und Scheitern

`Verbindlich · E15, E24, K25` · Profilnamen `Vorläufig`

- Tod hat spürbare spielmechanische Konsequenzen.
- Die konkreten Folgen sind über Schwierigkeitsgrad und Servereinstellungen anpassbar.
- Mögliche Folgen: Verlust von Ressourcen oder Gegenständen, Rückholung am Todesort, Reparaturkosten, zeitweilige Einschränkungen.
- Dauerhafter Charakterverlust ist keine Standardregel. Er kann nur als ausdrückliche Welt- oder Serveroption angeboten werden.
- **Standard (K25):** Das Inventar bleibt am Todesort zurück und muss zurückgeholt werden; die angelegte Ausrüstung bleibt beim Spieler.
- **Multiplayer (E24):** Die Todesregeln werden vollständig vom Serverbetreiber festgelegt – unabhängig von den Einzelspieler-Einstellungen. Der Server setzt sie verbindlich durch.

| Profil | Regel |
|---|---|
| Leicht | Kein Verlust, Respawn am Bett bzw. Startpunkt. |
| Normal (Standard) | Inventar am Todesort, Ausrüstung bleibt (K25). |
| Hart | Inventar und Ausrüstung am Todesort, zusätzlich Haltbarkeitsschaden. |
| Benutzerdefiniert | Alle Parameter einzeln einstellbar. |

**Inventar am Todesort** `Verbindlich · K46` · Zeiten `Vorläufig`

- Das zurückgelassene Inventar ist eine persistente Entity im Chunk.
- Bis Zeit X kann nur der Besitzer es aufnehmen, danach alle Spieler; nach Zeit Y verfällt es.
- X und Y sind einstellbar. Startwerte: X = 15 Minuten, Y = 60 Minuten Echtzeit `Vorläufig`.
- Im Einzelspieler entfällt die Sperrfrist X.

## 8. Charakter, Einheiten und KI

### 8.1 Spielercharakter und Progression

`Verbindlich · 1.0, E14, K23, K24` · Zweige `Vorläufig`

- Spielbarer Charakter mit Inventar, Ausrüstung, Werkzeugen, Fähigkeiten, Erfahrung und Runen-Slots (1.0).
- Entwicklung über Attribute, Fähigkeiten und Skillbäume. Es gibt **keine** zwingende, dauerhaft festgelegte Klasse.
- Entwicklungsrichtungen lassen sich kombinieren. Spezialisierungen und klassenähnliche Spielweisen entstehen aus gewählten Fähigkeiten und tatsächlichem Spielstil.
- Die Progression ist mit Einheitensteuerung, Automatisierung, Kampf, Herstellung und weiteren Systemen verknüpft.
- **Erfahrung (K23):** Beide Wege gelten. Globale Erfahrungspunkte führen zu Stufen, die Attribut- und Skillpunkte geben. Zusätzlich steigen Nutzungsfertigkeiten durch Anwendung (z. B. Bergbau durch Abbauen).
- **Umverteilen (K24):** Skillpunkte können gegen Kosten oder einen besonderen Gegenstand neu verteilt werden.

| Skillbaum-Zweig | Schwerpunkt |
|---|---|
| Kampf | Waffen, Fähigkeiten, Überleben im Gefecht |
| Handwerk und Produktion | Handcrafting, Maschinenbedienung, Effizienz |
| Führung | Einheitenintelligenz, Befehle, Spezialisierungen der Einheiten (8.4) |
| Erkundung und Überleben | Bewegung, Sammeln, Survival-Werte |
| Runenkunde | Runen-Slots, Runenwirkung, magische Fähigkeiten |

Emergente Spezialisierung: Ab bestimmten Schwellen in einem Zweig erhält der Charakter einen Spezialisierungstitel mit kleinen Boni. Andere Entwicklung kann ihn jederzeit ablösen `Vorläufig`.

### 8.2 Herkunft und Versorgung der Einheiten

`Verbindlich · K29, K30` · Details `Vorläufig`

- **Arbeiter** stammen aus der Bevölkerung. Sie wächst durch Wohnraum und Versorgung.
- **Militäreinheiten und Roboter** werden in Gebäuden (z. B. Kaserne, Fabrik) gegen Ressourcen hergestellt.
- **Versorgung biologischer Einheiten:** Nahrung und Unterkunft (K30). Unterversorgung senkt die Effizienz und kann später zu Abwanderung führen.
- **Mechanische Einheiten:** Energie und Wartung statt Nahrung `Vorläufig`.
- Dadurch sind Landwirtschaft, Logistik und Wohnungsbau direkt mit Automatisierung und Kampf verbunden.

### 8.3 Steuerung und Aufgabenverteilung

`Verbindlich · E7` · Umsetzung `Vorläufig`

- Zu Beginn sind Einheiten in ihrer Eigenständigkeit stark eingeschränkt („dumm“) und brauchen konkrete Anweisungen.
- Durch Skillbaum und Spielerentwicklung werden schrittweise intelligentere Steuerungs- und Automatisierungsfunktionen freigeschaltet.
- Der Spieler kann jederzeit einzelne Einheiten und Aufgaben direkt steuern.
- Mit fortschreitender Entwicklung kommen automatische Aufgabenverteilung, Prioritäten und Verhaltensregeln hinzu.
- Freischaltbare Verhaltensweisen sind z. B. selbstständiges Angreifen, Verteidigen, Bauen, Farmen und Transportieren.
- Aufträge und Prioritäten aus 1.0: Sammeln, Abbauen, Bauen, Transportieren, Bewachen, Heilen, Erkunden und Kämpfen.

**Auftragsbörse:** Pro Besitzer gibt es eine Auftragsbörse.

- Aufträge haben Typ, Ort, Priorität, Anforderungen und Besitzer.
- Quellen: Spielerbefehle, Gebäude (Lieferbedarf, Reparatur), Regeln (8.4).
- Zuweisung direkt durch den Spieler, oder die Einheit holt sich passende Aufträge – je nach Intelligenzstufe.
- Ein direkter Befehl hat immer Vorrang vor automatischen Aufträgen.

### 8.4 Einheitenintelligenz

`Verbindlich · E8, K8, K16` · Stufen `Vorläufig`

Die Selbstständigkeit der Einheiten entwickelt sich über drei Bausteine:

- **Allgemeine Intelligenzstufen** schalten grundlegende Eigenständigkeit und bessere Entscheidungen frei.
- **Einzelne Fähigkeiten** wie automatisches Bauen, Farmen, Angreifen, Verteidigen und Transportieren werden separat freigeschaltet.
- **Spezialisierungen** verbessern Aufgabenbereiche und Einheitentypen.
- **Manuelle Kontrolle bleibt erhalten:** Auch weit entwickelte Einheiten können direkt angewiesen werden.
- **Ort der Freischaltung (K8):** im Skillbaum des Spielers, Zweig „Führung“. Forschung schaltet Einheitentypen und Maschinen frei, nicht die Intelligenz (10.3).
- **Geltungsbereich (K16):** Die Intelligenzstufe gilt für alle Einheiten des Spielers. Zusätzlich sammeln einzelne Einheiten Erfahrung und erhalten Veteranenboni.
- **Fraktionseinheiten im Multiplayer (K47):** Maßgeblich ist immer die Stufe des Spielers, dem die Einheit gehört. Fraktionsmitglieder können Einheiten Aufträge geben, aber nicht deren Intelligenzstufe anheben.

| Stufe | Bezeichnung | Verhalten |
|---|---|---|
| 0 | Befehlsempfänger | Führt nur direkte Einzelbefehle aus und wartet danach. |
| 1 | Wiederholung | Wiederholt eine zugewiesene Aufgabe in einem Arbeitsbereich. |
| 2 | Aufgabenwahl | Wählt offene Aufträge aus seinen freigeschalteten Fähigkeiten nach Priorität. |
| 3 | Regeln | Befolgt Wenn-Dann-Regeln und Schwellenwerte, z. B. „Lager < 50 → Nachschub holen“. |
| 4 | Koordination | Stimmt sich mit anderen Einheiten ab: Gruppen, Transportketten, Verteidigungsformationen. |

Fähigkeiten (einzeln freischaltbar): Bauen, Farmen, Forsten, Abbauen, Transportieren, Angreifen, Verteidigen, Patrouillieren, Heilen, Erkunden. Spezialisierungen: Logistik, Kampf, Bauwesen, Landwirtschaft.

### 8.5 KI-Infrastruktur

`Verbindlich · 1.0` · Ergänzung `Vorläufig`

- Agentenrollen entstehen aus Fähigkeiten/Komponenten, nicht aus separaten, fest verdrahteten Klassen.
- KI-Updatefrequenz abhängig von Relevanz/Entfernung; Wegfindung über Navigation-Layer und hierarchische Pfadplanung. Neu: inklusive Ebenenübergängen (3.3).
- Bots und Kreaturen verwenden dieselbe grundlegende Agenten-Infrastruktur, aber unterschiedliche Verhaltensprofile.
- Neu: Die Intelligenzstufe begrenzt, welche Entscheidungsmodule ein Verhaltensprofil nutzen darf.

## 9. Kampf

### 9.1 Kampfmodi

`Verbindlich · E13`

- **Direkter Kampf:** Der Spieler kämpft selbst und setzt seine Charakterfähigkeiten ein.
- **Einheitensteuerung:** Eigene Einheiten erhalten gezielte Befehle – angreifen, verteidigen, patrouillieren, Position halten, folgen, Rückzug.
- **Automatisierte Kampfabläufe:** Über Skillbaum und Entwicklung werden selbstständige Kampfentscheidungen freigeschaltet (8.4).
- **Taktische Mechaniken:** Positionierung, Reichweite, Gelände, Höhenunterschiede, Verteidigungsanlagen und Einheitenzusammenstellung beeinflussen den Kampf.
- **Verknüpfung mit der Progression:** Kampfeffektivität und Selbstständigkeit der Einheiten wachsen mit dem Spielfortschritt.

### 9.2 Spielersteuerung im Kampf

`Verbindlich · K22`

Zwei Steuerungsmodi, jederzeit umschaltbar:

- **Zielklick:** Ziel anklicken; der Charakter läuft hin und greift automatisch an (RTS- bzw. Action-RPG-Stil).
- **Direktsteuerung:** Bewegung mit WASD, Zielen mit der Maus.

Beide Modi erzeugen dieselben Kommandos an den Server (14.3).

### 9.3 Taktische Faktoren

`Verbindlich · E13` · Werte `Vorläufig`

- **Höhe:** Einheiten auf höherer Geländehöhe oder Ebene +1 erhalten Reichweiten- und Sichtboni.
- **Gelände:** Deckung, Engstellen und Bewegungskosten aus dem Navigation-Layer.
- **Tageszeit und Wetter:** Sicht und Gegnerstärke (7.1, 7.2).
- **Verteidigungsanlagen:** Mauern, Türme, Fallen; sie werden über Gebäudekomponenten (Defense) definiert.
- Alle Effekte laufen als Modifikatoren über das universelle Modifier-System (Kap. 11).

### 9.4 Technische Regeln

`Verbindlich · 1.0`

- Der Server entscheidet über Treffer, Schaden und Tod (Serverautorität, Kap. 14).
- Friendly Fire ist eine Multiplayer-Einstellung (Kap. 17).
- Angriffe auf die Basis entstehen aus dem Ereignis- und Fraktionssystem (Kap. 12).
- **Trefferlogik (K42):** gemischt. Ein Spieler in Direktsteuerung trifft über Hitboxen und Projektile; Ausweichen und Zielen zählen. Einheiten im Automatikmodus und Zielklick-Angriffe rechnen wertebasiert (Trefferchance aus Werten). Das hält große Gefechte günstig.

## 10. Forschung und Technologie

### 10.1 Grundsätze

`Verbindlich · 1.0`

- Forschungsgraph statt linearer Liste; Voraussetzungen über IDs und Bedingungen.
- Technologien schalten Rezepte, Komponenten, Gebäude, Einheiten, Runen oder Weltinteraktionen frei.
- Forschungskosten, Dauer, Voraussetzungen und Effekte sind vollständig datengetrieben.

### 10.2 Forschungsbereiche

`Verbindlich · E22, K6, K7` · Zuordnung der Unterzweige `Vorläufig`

Die Forschung ist in sechs eigenständige Oberbereiche mit eigenen Entwicklungszweigen gegliedert. Die zwölf Bereiche aus 1.0 bleiben vollständig erhalten und werden als Unterzweige eingeordnet (K6).

| Oberbereich | Inhalte | Unterzweige aus 1.0 |
|---|---|---|
| Automation | Maschinen, Produktionsautomatisierung, Robotereinheiten | Maschinenbau, Metallurgie, Energie, Robotik |
| Logistik | Förderbänder, Lager, Transportnetzwerke, effizientere Warenverteilung | Logistik |
| Kampf | Waffen, Rüstungen, Verteidigungsanlagen, Kampftechnologien | Militär, Verteidigung, Medizin |
| Landwirtschaft | Pflanzen, Anbaumethoden, Bewässerung, landwirtschaftliche Maschinen | Landwirtschaft |
| Erkundung | Werkzeuge, Fortbewegung, Kartografie, Entdeckung neuer Gebiete | Erkundung, Bergbau |
| Runen und Magie | Runen, Modifikatoren und ihre Anwendung auf Gebäude, Einheiten und Ausrüstung | Magie |

- **Querabhängigkeiten (K7):** Einzelne Technologien dürfen Voraussetzungen aus anderen Bereichen haben (z. B. Robotik benötigt Grundlagen der Logistik).
- **Stufenstruktur (K43):** Jeder Bereich hat eigene Stufen. Zusätzlich gibt es globale Meilensteine, die mehrere Bereiche voraussetzen (z. B. Meilenstein 3 erfordert zwei Bereiche auf Stufe 3). Die genaue Stufenzahl pro Bereich steht in der Balancing-Datei (K50) `Vorläufig`.

### 10.3 Abgrenzung Forschung und Skillbaum

`Verbindlich · K8`

| | Forschung | Skillbaum |
|---|---|---|
| Gehört zu | Spieler oder Fraktion (10.4) | Einzelnem Spielercharakter |
| Schaltet frei | Rezepte, Gebäude, Maschinen, Einheitentypen, Runen | Charakterfähigkeiten, Attribute, Einheitenintelligenz, Spezialisierungen |
| Fortschritt durch | Forschungsgebäude, Kosten und Dauer | Erfahrung, Stufen, Nutzung |

Die frühere Formulierung „intelligente Einheiten“ im Bereich Automation bedeutet: Die Forschung liefert Robotertypen und Maschinen. Wie selbstständig diese handeln, bestimmt der Skillbaum.

### 10.4 Forschung im Multiplayer

`Verbindlich · K27`

- Der Serverbetreiber legt fest, ob Forschung pro Spieler oder pro Fraktion gilt.
- **Standard:** pro Fraktion geteilt. Ein Spieler ohne Fraktion bildet eine Ein-Personen-Fraktion.
- Skillbäume bleiben immer persönlich.

## 11. Universelles Runen- und Modifier-System

> Runen sind kein Sonderfall pro Gebäude oder Einheit. Sie sind Datenobjekte, die über ein gemeinsames Modifier-System Eigenschaften eines beliebigen Ziels beeinflussen. Das Ziel stellt Attribute bereit; Runen liefern Modifikatoren auf diese Attribute.

Neu in 2.0: Dasselbe System verrechnet auch Wetter-, Gelände-, Landwirtschafts- und Fähigkeitseffekte (6.9, 7.1, 9.3).

### 11.1 Modifikator-Typen

`Verbindlich · 1.0, E9, E10, K3, K4, K5`

| Typ | Beispiel | Bedeutung | Schritt |
|---|---|---|---|
| Additiv | +20 Angriff | Wert um einen festen Betrag erhöhen; wirkt auf den Basiswert. | 4 |
| Subtraktiv | −4 Arbeiterplätze | Wert um einen festen Betrag reduzieren; wirkt auf den Basiswert. | 4 |
| Prozentual | +60 % Lebenspunkte | Geht in die gemeinsame Prozentsumme ein. | 5 |
| Negativ prozentual | −20 % Energiebedarf | Geht mit negativem Vorzeichen in die Prozentsumme ein. | 5 |
| Multiplikativ (Sonder) | ×1,5 Produktion | Nur für ausdrücklich so gekennzeichnete Sonderinhalte; wirkt nach der Prozentsumme (K3). | 6 |
| Additiv-Extra | +10 auf das Endergebnis | Optional; wirkt erst nach allen regulären Berechnungen (E10). | 8 |
| Override-Basis | Basis = 100 | Ersetzt den Basiswert; Boni wirken danach weiter (K4). | 2 |
| Override-Final | Limit = 100 | Ersetzt den Endwert; nur mit klarer Priorität zulassen (K4). | 9 |
| Bedingt | +30 % Schaden nachts | Bedingung ist ein Filter; der aktive Wert läuft im Schritt seines Typs mit (K5). | 3 |
| Set/Unlock | Zusätzlicher Slot | Feature, Fähigkeit oder Kapazität freischalten. | – |

### 11.2 Verbindliche Berechnungsreihenfolge

`Verbindlich · E9, E10, K3, K4, K5, K14` · Festkomma `Vorläufig`

1. Basiswert aus Entity-/Gebäudedefinition laden.
2. **Override-Basis** nach Priorität anwenden (ersetzt den Basiswert).
3. **Bedingungen prüfen:** Nur Modifikatoren mit erfüllter Bedingung gehen weiter.
4. **Feste Werte:** Alle additiven und subtraktiven Werte addieren und auf den Basiswert anwenden.
5. **Prozentwerte:** Alle prozentualen Modifikatoren (positiv und negativ) addieren und gemeinsam anwenden (E9).
6. **Sonder-Multiplikatoren** in stabiler, definierter Reihenfolge (nach Modifikator-ID) anwenden (K3).
7. **Caps/Floors** auf das reguläre Ergebnis anwenden.
8. **Additiv-Extra:** Zuerst Extras, die die Grenze beachten (Standard), danach erneut begrenzen; dann Extras mit Freigabe `ignore_cap` (K14).
9. **Override-Final** nach Priorität anwenden.
10. Rundung und Typregeln (z. B. ganzzahlige Arbeiterplätze) anwenden.

```text
W1 = B' + ΣA                          // B' = Basis nach Override-Basis, ΣA = additiv − subtraktiv
W2 = W1 × (1 + ΣP)                    // ΣP = Summe aller Prozentwerte (z. B. +0,20 + 0,50 − 0,20)
W3 = W2 × ΠM                          // nur Sonder-Multiplikatoren; ohne solche ist ΠM = 1
W4 = clamp(W3, min, max)
W5 = clamp(W4 + ΣX_cap, min, max) + ΣX_frei
W  = Override-Final ?? W5  →  Rundung und Typregeln
```

- Die Reihenfolge ist ein versionierter Regelvertrag. Im Multiplayer wird sie serverseitig identisch berechnet (1.0).
- Keine zufälligen oder plattformabhängigen Gleitkommaeffekte in kritischen Berechnungen (1.0). Empfehlung: Festkomma-Arithmetik, z. B. Werte in Tausendstel `Vorläufig`.
- Die Prozentsumme hat eine Untergrenze (Startwert ΣP ≥ −0,9), damit negative Werte nicht unter null führen `Vorläufig`.
- Additiv-Extra ist kein grundsätzlich vorhandener Bonus. Es muss ausdrücklich durch Runen, Fähigkeiten oder spätere Inhalte eingeführt werden.

### 11.3 Rechenbeispiele

| Fall | Rechnung | Ergebnis |
|---|---|---|
| Zwei Prozentboni (E9) | 100 × (1 + 0,20 + 0,50) | 170 |
| Fest vor Prozent (E10) | (100 + 20) × 1,20 | 144 |
| Mit Additiv-Extra (E10) | (100 + 20) × 1,20 + 10 | 154 |
| Bonus und Malus (Vorläufig) | 100 × (1 + 0,30 − 0,20) | 110 |
| Sonder-Multiplikator (K3) | 100 × 1,20 × 2 | 240 |
| Override-Basis (K4) | Basis 100 → 50; 50 × 1,20 | 60 |
| Override-Final (K4) | regulär 240; Override-Final = 100 | 100 |

### 11.4 Stapelung

`Verbindlich · 1.0, E11, K15` · Formel für abnehmenden Nutzen `Vorläufig`

Es gibt keine pauschale Stapelregel. Jede Rune bzw. Modifikatorkategorie legt ihre Stapelungslogik selbst fest.

| Modus | Wirkung |
|---|---|
| `unbegrenzt` | Alle Instanzen wirken voll. |
| `begrenzt(n)` | Höchstens n Instanzen pro Stacking-Gruppe wirken. |
| `abnehmend(d)` | Die i-te Instanz wirkt mit dem Faktor d^(i−1), z. B. d = 0,5: 100 %, 50 %, 25 % … |
| `höchster_gewinnt` | Nur die stärkste Instanz der Gruppe wirkt. |
| `exklusiv` | Schließt andere Gruppen aus (z. B. Feuer- und Eisrune). |

- **Standard (K15):** Gibt eine Rune nichts an, gilt `begrenzt(1)` pro Stacking-Gruppe.
- Obergrenzen und Sonderregeln lassen sich gezielt pro Eigenschaft festlegen.
- Die Regeln sind zentral definiert und für Basisspiel und Mods erweiterbar.
- Stapelung wird vor der Berechnung aufgelöst und bleibt mit der Reihenfolge aus 11.2 kompatibel.

### 11.5 Beispiel einer Rune

`Verbindlich · 1.0` · Notation 2.0 angepasst

| Feld | Beispielwert |
|---|---|
| ID | rune.industrial_efficiency |
| Zieltypen | building, machine, unit |
| Modifikatoren | production_speed +50 % (in 1.0 als ×1,5 notiert); energy_consumption −20 % |
| Stacking-Gruppe | industrial_efficiency |
| Max. Stapel | 1 pro Ziel (konfigurierbar) |
| Bedingung | Nur aktiv, wenn Ziel mit Strom versorgt wird. |
| Slot-Anforderung | RuneSocket: industrial oder universal |

### 11.6 Weitere Regeln

`Verbindlich · 1.0` · Ergänzungen `Vorläufig`

- **Attributtypen und Einheiten:** Sekunden, Prozent, ganze Einheiten, Reichweite, Kapazität etc.
- **Stacking:** additiv, multiplikativ, höchster Wert gewinnt, exklusiv oder begrenzte Stapelzahl – jetzt geregelt in 11.4.
- **Widersprüchliche Overrides:** Reihenfolge nach Priorität; bei gleicher Priorität entscheidet eine stabile ID-Reihenfolge `Vorläufig`.
- **Caps/Floors:** z. B. Produktionsgeschwindigkeit nie kleiner als 0,1× oder mehr als 5×.
- **Rundung:** insbesondere bei ganzzahligen Werten wie Arbeiterplätzen oder Lagerkapazität.
- **Ausrüsten/Entfernen:** Werte müssen sauber neu berechnet werden; keine dauerhaften doppelten Änderungen.
- **Quelle/Nachvollziehbarkeit:** Die Benutzeroberfläche muss anzeigen, welche Rune welchen Endwert beeinflusst (15.2).
- **Netzwerk:** Nur der Server entscheidet über gültige Runen, Slots und resultierende Werte.

## 12. Dynamische Welt, Fraktionen und Ereignisse

### 12.1 Grundsatz

`Verbindlich · E16`

Die Spielwelt entwickelt sich unabhängig vom Spieler weiter und reagiert auf seine Handlungen.

- **Dynamische Fraktionen:** Fraktionen, Siedlungen und Gruppen entwickeln sich, expandieren, tragen Konflikte aus und reagieren auf den Spieler.
- **Lebendige Ökosysteme:** Flora, Fauna und Ressourcen verändern sich abhängig von Umwelt und Eingriffen.
- **Dynamische Gegner:** Gegner und Bedrohungen besitzen eigene Verhaltensweisen und Entwicklungsprozesse.
- **Ereignissystem:** zufällige und vorbereitete Ereignisse wie Angriffe, Katastrophen, Händlerbesuche und besondere Begegnungen.
- **Ereignisketten:** Bestimmte Handlungen und Weltzustände lösen größere Ereignisse aus.
- **Konfigurierbarkeit:** Intensität und Häufigkeit über Spiel- und Servereinstellungen.

### 12.2 NPC-Fraktionen und Siedlungen

`Verbindlich · K11, K19` · Datenmodell `Vorläufig`

- **Entstehung (K11):** Wenige Startfraktionen und erste Siedlungen werden bei der Weltgenerierung gesetzt (4.1, Schritt 9). Weitere Siedlungen gründen Fraktionen im Spielverlauf.
- **Fernsimulation (K19):** Außerhalb der Spielernähe laufen Fraktionen als abstrakte Strategieebene (Stufe S3): Stärke, Gebiet, Ressourcen, Beziehungen und Ziele als Werte – ohne einzelne Einheiten.
- **Materialisierung:** Erreicht ein Fraktionsereignis die Nähe eines Spielers (z. B. eine Angriffswelle), werden konkrete Einheiten am Rand des aktiven Bereichs erzeugt. Ihre Zahl und Stärke folgen aus den abstrakten Werten.
- Diese Regel ersetzt die Empfehlung aus 1.0 („keine vollständige KI in der Ferne“) durch ein präziseres Modell: keine Einzel-KI in der Ferne, aber eine fortlaufende Strategiesimulation.

```text
Faction
  id, archetype, territory: Set<RegionId>, strength, resources, aggression
  relations: Map<FactionId|PlayerFactionId, hostile | neutral | allied>
  goals: [expand, trade, raid, defend, ...]
  tick_S3(dt): Ressourcen, Wachstum, Zielwahl, Konflikte als Werte
  materialize(region): Einheiten aus strength und archetype erzeugen
```

### 12.3 Ereignissystem und Ereignisketten

`Verbindlich · E16` · Format `Vorläufig`

Ereignisse sind Datendefinitionen und damit auch für Mods erweiterbar.

- **Auslöser:** Zeit, Weltzustand, Spieleraktion, Fraktionszustand, Wetter.
- **Bedingungen** und **Wahrscheinlichkeit**, skaliert mit der eingestellten Intensität.
- **Effekte:** Angriffswelle, Katastrophe, Händlerkarawane, Begegnung, Wetterumschwung.
- **Folgeereignisse** bilden Ketten. **Abklingzeiten** verhindern Wiederholungen in kurzer Folge.

```json
{
  "id": "event.raid_after_expansion",
  "trigger": { "type": "player_territory_grew", "threshold_regions": 3 },
  "conditions": [{ "faction_relation": "hostile" }],
  "chance": 0.35,
  "effects": [{ "type": "raid", "faction": "nearest_hostile", "strength_scale": 1.0 }],
  "follow_up": [{ "event": "event.peace_offer", "delay_h": 24, "chance": 0.25 }],
  "cooldown_h": 12
}
```

### 12.4 Ökosysteme

`Verbindlich · E16` · Umsetzung `Vorläufig`

- Flora- und Faunapopulationen werden pro Region als Werte geführt und in Stufe S3 fortgeschrieben.
- Jagd, Abholzung und Bebauung senken Populationen; Lebensraum lässt sie regenerieren.
- In aktiven Bereichen werden Tiere als Agenten erzeugt, deren Anzahl aus der Population folgt.

### 12.5 Dungeons und besondere Orte

`Verbindlich · 1.0, E26, K1, K20`

**Grundlage aus 1.0:** Dungeons sind eigenständige Karteninstanzen mit persistenter Dungeon-ID. Ein Eingang in der Oberwelt verweist darauf; der Zustand bleibt beim Verlassen erhalten. Typ, Raumregeln, Gegnerpools, Boss, Loot und Belohnungen kommen aus Datenpaketen.

**Dynamische Generierung (E26):**

- **Welt-Seed:** grundlegende Eigenschaften und mögliche Strukturen.
- **Biome und Geografie:** Architektur, Materialien, Gegner, Vegetation, Umgebung.
- **Ressourcen:** beeinflussen Entstehung und Inhalt.
- **Fraktionen:** besetzen, verändern, bauen aus oder verteidigen Orte.
- **Spielerhandlungen:** wirken auf Zustand und Entwicklung.
- **Handgefertigte Vorlagen** sind Bausteine der Generierung.

Damit ist ein Dungeon nicht beliebig, sondern entsteht aus Weltbedingungen, Regeln und Gestaltungselementen.

**Ortszustände:** unentdeckt → entdeckt → geplündert → besetzt (durch eine Fraktion) → zurückerobert → neu besiedelt.

- **Nach dem Räumen (K20):** einstellbar. Standard ist die dynamische Neubesiedlung durch die Weltsimulation (Fraktionen oder Monster). Alternativ gilt ein fester Respawn-Timer (Einstellung „Respawn-Regeln“ aus 1.0).
- **Große Höhlensysteme (K1)** nutzen dieselbe Instanztechnik.

## 13. Modding- und Content-Architektur

Das Spiel soll neue Inhalte möglichst ohne Änderung am Spielcode aufnehmen. Ein Mod-Paket enthält Metadaten, Daten-Definitionen und Assets. Neue Mechaniken, die über vorhandene Komponenten hinausgehen, benötigen eine kontrollierte Erweiterungs-API.

### 13.1 Mod-Struktur

`Verbindlich · 1.0` · neue Ordner `Vorläufig`

```text
Mods/
  Example_Mod/
    mod.json
    Buildings/
    Creatures/
    Units/
    Items/
    Resources/
    Recipes/
    Research/
    Runes/
    Biomes/
    Dungeons/
    Events/        (neu)
    Factions/      (neu)
    Weather/       (neu)
    Networks/      (neu: eigene Transportarten)
    UI/            (neu)
    Scripts/       (neu)
    Models/
    Textures/
    Animations/
    Audio/
    Localization/
```

Mod-Metadaten enthalten ID, Version, unterstützte Spielversion, Abhängigkeiten, Konflikte, Ladepriorität, Lizenz/Autor und optionale Serveranforderungen. Neu: **API-Version** und **Berechtigungen** (z. B. UI, Simulation, Native).

### 13.2 Modding-Ebenen

`Verbindlich · 1.0, E12`

| Modding-Ebene | Umfang |
|---|---|
| Daten-Mods | Neue Gebäude, Items, Ressourcen, Rezepte, Einheiten, Runen, Forschung, Biome, Loot-Tabellen. Neu: Ereignisse, Fraktionen, Wetter. |
| Asset-Mods | Modelle, Texturen, Animationen, Sounds, Partikel und UI-Ressourcen. |
| Regel-Mods | Konfigurierbare Werte und vorhandene Regelbausteine; neue Modifikatortypen, Bedingungen und Stapelmodi. |
| Skript-Mods (ab Phase 9) | Neue Verhaltenslogik über Sandbox/API, begrenzte Laufzeit und klar definierte Berechtigungen. |
| Erweiterte Eingriffe (neu) | Tiefe Eingriffe in Spielmechanik, Simulation, KI und Benutzeroberfläche über Hooks (13.3). |
| Native Plugins | Nur für Entwickler bzw. vertrauenswürdige Erweiterungen; nicht der Standard-Modding-Weg. |

Neue Modding-Funktionen werden ergänzt, ohne bestehende Mods unnötig zu beschädigen (E12).

### 13.3 Tiefe Eingriffe

`Verbindlich · K28` · Hook-Liste `Vorläufig`

**Standardweg: Skript-API mit Hooks in einer Sandbox.**

- **Simulation:** Tick-Hooks, eigene Netztypen (6.3), eigene Simulationsstufen-Regeln.
- **KI:** Verhaltensprofile, Auftragsarten, Entscheidungsmodule.
- **Benutzeroberfläche:** eigene Panels, Overlays, Infofenster.
- **Generierung:** zusätzliche Pipeline-Schritte (4.1).
- **Modifier:** Modifikatortypen, Bedingungen, Stapelmodi.
- **Ereignisse:** Auslöser und Effekte.

**Native Plugins** (C#/GDExtension) sind für Eingriffe gedacht, die die API nicht abdeckt:

- Der Client zeigt vor dem Laden eine deutliche Warnung.
- Der Server erzwingt die Prüfung über Hash und Version.
- Native Plugins werden nie automatisch installiert.

**API-Stabilität:** semantische Versionierung der API; veraltete Funktionen werden erst markiert und später entfernt, nicht sofort gebrochen.

**Skriptsprache (K39):** Lua. Gründe: Lua lässt sich zuverlässig absichern (eingeschränkte Umgebung ohne Datei-, Netz- und Betriebssystemzugriff, Laufzeit- und Speicherlimits) und ist im Modding verbreitet. C# bleibt Sprache des Spielcodes und der Native Plugins.

### 13.4 Mod-Sicherheit und Multiplayer

`Verbindlich · 1.0`

- Server legt die verbindliche Mod-Liste und Versionen fest; Clients müssen kompatible Inhalte besitzen.
- Server prüft Mod-IDs, Hashes/Versionen und Abhängigkeiten beim Beitritt.
- Unbekannte oder nicht vertrauenswürdige Skripte laufen nicht mit Betriebssystemzugriff.
- Daten werden gegen Schema validiert; ungültige Mod-Inhalte erzeugen verständliche Fehler statt Abstürze.
- Mod-Ladeprioritäten und Konfliktregeln sind deterministisch.
- Spielstände speichern exakte Mod-IDs und Versionen; fehlende Mods werden vor dem Laden gemeldet.

### 13.5 Mod-Verteilung

`Verbindlich · K38`

- **Zunächst:** manuell installierte Mod-Pakete plus Manifest- und Hash-Prüfung (Empfehlung aus 1.0).
- **Später:** Workshop bzw. Mod-Portal.

## 14. Vollständiger Netzwerk-Multiplayer

> Es gibt keinen Split-Screen als Ziel. Mehrere Spieler verbinden sich über das Netzwerk mit einer gemeinsamen Welt. Der Server ist autoritativ: Er entscheidet über Weltzustand, Inventare, Bauaktionen, Kampf, Ressourcen, Produktion, Runen und KI.

### 14.1 Zwei Betriebsarten, eine Server-Implementierung

`Verbindlich · 1.0`

| Betriebsart | Beschreibung |
|---|---|
| Spieler-Host / Listen-Server | Ein Spieler startet eine Welt und hostet die Sitzung. Sein Spielprozess führt Server-Simulation und lokale Client-Darstellung aus. Andere Spieler verbinden sich. |
| Dedicated Server | Separater headless Prozess ohne Rendering/UI. Läuft dauerhaft auf einem Rechner oder Ubuntu Server, auch wenn kein Spieler lokal spielt. |
| Singleplayer | Gleiche Simulation lokal, ohne Netzwerkverbindung nach außen. Der lokale Prozess ist intern die Autorität. |

Wichtig: Ein Spieler-Host ist technisch ebenfalls ein Server. Wenn der Host das Spiel beendet oder sein Rechner offline geht, endet die Sitzung, sofern kein Dedicated Server läuft. Ein optionaler Server ist daher kein anderes Spielsystem, sondern dieselbe Server-Simulation in einem anderen Betriebsmodus.

### 14.2 Autoritative Architektur

`Verbindlich · 1.0`

| Komponente | Verantwortung |
|---|---|
| Server Simulation | Einzige Instanz, die gültige Spielzustände festlegt. |
| Client | Eingaben, Darstellung, UI, lokale Vorhersage und Interpolation. |
| Replication | Überträgt relevante Zustandsänderungen und Events an Clients. |
| Persistence | Server speichert Welt, Spieler, Chunks, Dungeons und Mod-Konfiguration. Neu: Netzwerke, Fraktionen, Weltzustand. |
| Session/Identity | Spieleridentität, Rollen, Rechte, Join/Leave und Wiederverbindung. Neu: Fraktionszugehörigkeit. |
| Admin Layer | Serverregeln, Whitelist/Ban, Save/Backup, Logs und Shutdown. |

### 14.3 Netzwerk-Designregeln

`Verbindlich · 1.0`

- Clients senden Absichten/Kommandos (z. B. „Baue Gebäude an Position X“), nicht fertige Zustände.
- Server validiert Reichweite, Ressourcen, Berechtigungen, Bauplatz, Cooldowns und Mod-Regeln. Neu: Besitzrechte im Einflussradius (14.6).
- Server repliziert nur relevante Daten an den jeweiligen Client (Interest Management). Neu: Der Fog of War (15.3) bestimmt mit, was ein Client erhält – verdeckte Bereiche werden nicht übertragen.
- Häufige Bewegungsdaten können mit Snapshot/Interpolation übertragen werden; wichtige Aktionen als zuverlässige Events.
- Server-Tickrate und Netzwerk-Update-Rate getrennt konfigurieren.
- Wiederverbindung, Host-Abbruch, Save während laufender Sitzung und kontrollierter Shutdown einplanen.
- Server und Client müssen dieselbe Spiel-/Mod-Regelversion verwenden.

### 14.4 Hosting und Verbindung

`Verbindlich · 1.0`

Für den Einstieg eignet sich ein direktes IP-/Port-Hosting mit UDP-basierter Transportebene. NAT-Traversal, Relay oder ein Matchmaking-Dienst können später ergänzt werden. Ohne Relay/Portfreigabe kann nicht garantiert werden, dass jeder Spieler von überall direkt erreichbar ist. Das Spiel sollte deshalb klare Verbindungsdiagnose und optional Relay-Unterstützung vorsehen.

Ein Dedicated Server für Ubuntu sollte headless laufen, per Konfigurationsdatei gestartet werden können, Logs ausgeben, automatische Backups unterstützen und über systemd als Dienst betreibbar sein. Server-Builds müssen reproduzierbar und versionsgebunden sein.

### 14.5 Spielerzahl

`Verbindlich · K35`

- **Zielgröße:** 2–8 gleichzeitige Spieler pro Welt. Danach richten sich Netzwerk-, KI- und Serverbudget.
- Die maximale Spielerzahl bleibt eine Servereinstellung; die Architektur darf größere Zahlen nicht ausschließen, optimiert wird aber für die Zielgröße.

### 14.6 Fraktionen, Besitz, Handel und Diplomatie

`Verbindlich · E23, K26` · Details `Vorläufig`

- **Gemeinsames Bauen:** an Gebäuden, Produktionsanlagen und Infrastruktur.
- **Private Bereiche:** eigene Basen, Grundstücke und Produktionsbereiche.
- **Fraktionen:** gründen, beitreten, gemeinsame Gebiete verwalten.
- **Kooperation:** gemeinsame Ressourcen, Projekte, Verteidigung und Produktionsketten.
- **Handel und Diplomatie:** Austausch von Waren, Abkommen, Beziehungen zwischen Spielern und Fraktionen.
- **PvP:** optional; Spieler und Fraktionen können gegeneinander kämpfen.
- **Serverkonfiguration:** PvP, Besitzrechte, Handel und Fraktionsfunktionen legt der Betreiber fest.

**Besitz (K26):** Besitzbereiche entstehen über einen Einflussradius um ein Kerngebäude (z. B. Rathaus oder Banner).

- Der Radius wächst mit Ausbau und Forschung.
- Innerhalb des Radius gelten die Rechte des Besitzers bzw. der Fraktion: bauen, abreißen, Inventare öffnen, Maschinen bedienen.
- Überlappende Radien regelt der Server: Der ältere Anspruch hat Vorrang, sofern keine Diplomatieregel etwas anderes sagt `Vorläufig`.

**Diplomatiezustände:** verbündet, neutral, feindlich – zwischen Spielerfraktionen und auch gegenüber NPC-Fraktionen (12.2).

**Handel (K44):** Es gibt eine Währung für NPC- und Spielerhandel. Zusätzlich bleibt direkter Tausch zwischen Spielern möglich. Handelsposten kaufen und verkaufen gegen Währung; NPC-Händler (Ereignisse, 12.3) ebenso. Herkunft und Menge der Währung regelt die Balancing-Datei (K50).

## 15. Kamera, Benutzeroberfläche und Audio

### 15.1 Kamera

`Verbindlich · 1.0, E27, K21`

- Die Kamera bleibt grundsätzlich von oben auf das Spielgeschehen ausgerichtet.
- Drehung um die vertikale Achse und freie Zoomstufen.
- Die Neigung ist veränderbar, bleibt aber in einer übersichtlichen Top-Down-Perspektive (Neigungs- und Drehbereich konfigurierbar, 1.0).
- Gute Übersicht beim Bauen, Kämpfen, Erkunden und Automatisieren, auch bei großen Anlagen.

**Verdeckende Ebenen (K21):**

- Dächer und die obere Ebene werden automatisch ausgeblendet oder transparent, wenn Spieler oder Auswahl darunter sind.
- Zusätzlich gibt es einen manuellen Ebenen-Umschalter (z. B. Bild↑ / Bild↓) für die Ebenen −1, 0 und +1.

### 15.2 Benutzeroberfläche

`Verbindlich · E28` · Anordnung `Vorläufig`

Die Oberfläche folgt klassischen Echtzeitstrategiespielen und zeigt die wichtigsten Systeme dauerhaft.

| Bereich | Position | Inhalt |
|---|---|---|
| Ressourcenleiste | Oben | Wichtige Ressourcen und Bestände, Survival-Werte, Tageszeit |
| Minimap | Unten links | Erkundete Welt, Fog of War, Ereignismarker, Ebenenanzeige |
| Auswahl und Info | Unten Mitte | Ausgewählte Einheiten oder Gebäude, Werte mit Modifikator-Herkunft |
| Befehle und Bau | Unten rechts | Baupläne, Gebäude, Einheitenbefehle, Gruppen |
| Seitenleiste | Rechts | Produktionsübersicht, Forschungsübersicht, Benachrichtigungen |

- Kontextbezogene Detailfenster ergänzen das Grundlayout, ersetzen es aber nicht.
- **Runen-Erklärung (1.0):** Jeder Endwert lässt sich aufklappen und zeigt die Rechenschritte aus 11.2 mit ihren Quellen.
- Die Oberfläche muss auch bei vielen gleichzeitig aktiven Systemen übersichtlich bleiben.
- UI-Mods können Panels ergänzen (13.3).

### 15.3 Fog of War

`Verbindlich · K33`

- **Unerkundet:** schwarz.
- **Erkundet, aber außer Sicht:** zuletzt bekannter Zustand, abgedunkelt.
- **In Sicht:** Live-Zustand. Sicht kommt von Spielern, Einheiten, Gebäuden und Türmen.
- Sichtweite wird über Modifikatoren beeinflusst (Tageszeit, Wetter, Höhe).
- Erkundungsstand gilt pro Fraktion und wird serverseitig für das Interest Management genutzt (14.3).

### 15.4 Audio

`Verbindlich · 1.0, E29` · Technik `Vorläufig`

- **Umgebungsgeräusche:** Biome, Wälder, Höhlen und Gewässer haben eigene Geräuschkulissen (Audiozonen der Biome, 1.0).
- **Gebäude und Maschinen:** Produktionsanlagen, Förderbänder, Generatoren und Gebäude erzeugen passende Geräusche (Sounds als Datenparameter, 1.0).
- **Einheiten und Tiere:** Bewegung, Arbeit, Kommunikation und Verhalten sind hörbar.
- **Räumliche Ausgabe:** nach Position und Entfernung zu Kamera bzw. Spieler.
- **Situationen:** Kampf, Wetter, Ereignisse und besondere Interaktionen mit eigenen Effekten.
- **Musik:** ergänzt die Atmosphäre, steht aber nicht im Mittelpunkt.
- **Performance:** Gleichartige Quellen werden gebündelt (z. B. viele Förderbänder als ein Flächen-Emitter). Dazu kommen Begrenzung gleichzeitiger Stimmen, Prioritäten und Abschalten nach Entfernung.

## 16. Performance, Skalierung und Plattformen

Ziel ist nicht, alle Objekte jederzeit vollständig zu simulieren. Rendering, Simulation, Speicherung und Netzwerk werden nach Relevanz gestaffelt.

`Verbindlich · 1.0` · neue Zeilen `Vorläufig`

| Bereich | Strategie |
|---|---|
| Rendering | GPU Instancing, LOD, Frustum/Occlusion Culling, Material-/Texture-Atlases, begrenzte Schatten. |
| Chunks | Asynchrones Laden/Entladen, Hintergrundgenerierung, Priorität nach Spielerentfernung und Sichtbereich. |
| Simulation | Simulationsstufen S0–S3 (5.2): volle Simulation nahe Spielern, abstrakte Simulation in der Ferne, grober Takt für Natur und Fraktionen. Ersetzt den „ruhenden Zustand“ aus 1.0. |
| KI | Hierarchische Navigation, Wegfindungs-Caching, gestaffelte Updatefrequenzen, Agenten-Gruppierung. |
| Maschinen | Produktionsfortschritt analytisch berechnen, wenn keine Einzelanimation/Interaktion nötig ist. |
| Logistiknetze (neu) | Mengenpakete statt Einzelobjekte; Netzbilanzen; ereignisgesteuerte Neuberechnung (5.4, 6.4). |
| Fraktionen und Ökosysteme (neu) | Wertebasierte Strategiesimulation, Agenten nur bei Materialisierung (12.2). |
| Dekoration | Instancing statt vollwertiger Entities; keine unnötigen Kollisionskörper. |
| Audio (neu) | Emitter-Bündelung, Stimmenlimit, Abschalten nach Entfernung (15.4). |
| Netzwerk | Interest Management, Delta-Kompression, Ereignisreplikation und begrenzte Frequenz für unwichtige Zustände; Fog of War als Filter. |

### 16.1 Plattformstrategie

`Verbindlich · 1.0, E30`

Das Spiel wird primär für Desktop-PCs entwickelt; Optimierung für Desktop-Hardware mit skalierbaren Grafikeinstellungen.

| Plattform | Ziel |
|---|---|
| Windows | Primäre Desktop-Plattform; automatisierte Builds und Tests. |
| Linux | Gleichwertiges Ziel; verschiedene Distributionen/Wayland/X11 prüfen. |
| Ubuntu Server | Headless Dedicated Server, Start per CLI/systemd, kein Grafik-Stack nötig. |
| macOS | Optionaler Export, wenn Engine/Plugins/Abhängigkeiten ohne Sonderpfad funktionieren; separat testen. |

Für echte Plattformunabhängigkeit keine Betriebssystempfade hart codieren, Dateinamen-/Case-Sensitivity beachten, Eingabe- und Grafik-Backends abstrahieren und Drittanbieter-Plugins auf alle Zielplattformen prüfen. Plattformabhängige Komponenten werden gekapselt, damit spätere Portierungen nicht unnötig erschwert werden (E30).

### 16.2 Technologieempfehlung

`Vorläufig · 1.0` · Gameplay-Code, Netzwerk, Mod-Skripte, Balancing `Verbindlich · K39–K41, K50`

| Bereich | Empfehlung |
|---|---|
| Engine | Godot 4 als Ausgangspunkt; 3D-Rendering, Szenen, Animationen und Export. |
| Gameplay-Code | C# (K41): typisiert, schnell, gut für große Simulation und Festkomma-Arithmetik. Klare Modulgrenzen und Profiling (1.0). |
| Netzwerk | Eigenes Protokoll auf ENet/UDP (K40) mit voller Kontrolle über Interest Management und Fog of War. Im Multiplayer-Prototyp gegen Godots eingebauten High-Level-Multiplayer messen. |
| Mod-Skripte | Lua in einer Sandbox (K39). |
| Balancing | Eigene, datengetriebene Balancing-Datei mit Startwerten; Feintuning per Playtest (K50). |
| Hotspots | Gezielte C++/GDExtension-Module erst nach Messung echter Engpässe. Kandidaten: Netzsimulation, Wegfindung, Modifier-Pipeline. |
| Daten | JSON/TOML oder Engine-Ressourcen mit Schema-Validierung; stabile IDs. |
| Speicherung | Chunk-Dateien oder SQLite für Metadaten/Indizes; atomare und versionierte Saves. |
| Assets | Blender-Pipeline; glTF/GLB als Austauschformat; komprimierte Texturen nach Plattformprofil. |

> Die konkrete Engine-/Netzwerkbibliothek muss vor Produktionsbeginn in einem kleinen Multiplayer-Prototyp validiert werden: headless Linux-Server, Windows-Client, Linux-Client, Join/Leave, Reconnect, Save/Load und Lasttest.

## 17. Spielstände, Konfiguration und Administration

Jeder Spielstand besitzt eine eigene Weltkonfiguration, Seed, Spielerzustände, Weltänderungen, aktive Mods und Regelversionen. Die Konfiguration soll beim Erstellen auswählbar sein und danach – abhängig von der jeweiligen Regel – teilweise änderbar bleiben.

`Verbindlich · 1.0` · Erweiterungen aus E- und K-Entscheidungen

| Gruppe | Einstellungen |
|---|---|
| Welt | Seed, Abmessungen (Breite und Höhe getrennt, K36), Biomverteilung, Wasser, Landmarken, Startpositionen. |
| Ressourcen | Häufigkeit, Menge, Reinheit, Regeneration, Abbaugeschwindigkeit. Neu: Modus unbegrenzt/erschöpfbar, Regenerationsmultiplikator (E17). |
| Gegner | Aktivität, Stärke, Spawnregeln, Fraktionen, Angriffe auf Basis. |
| Dynamik (neu) | Ereignisintensität und -häufigkeit, Fraktionsaggression, Fraktionswachstum (E16). |
| Dungeons | Häufigkeit, Entfernung, Schwierigkeit, Belohnung, Respawn-Regeln. Neu: Neubesiedlung dynamisch oder Timer (K20). |
| Progression | Forschungstempo, XP, Baukosten, Produktionsgeschwindigkeit, Loot-Multiplikatoren. Neu: Kosten für Umverteilen (K24). |
| Survival | Hunger, Nahrung, Wetter, Jahreszeiten, Krankheiten, Tod/Respawn. Neu: Durst (K31), Todesprofil (7.4), Tageslänge (K32). |
| Automation | Energiebedarf, Logistikregeln, Maschinenlimits, Fernsimulation. Neu: Detailgrad der Simulationsstufen (5.2). |
| Multiplayer | Max. Spieler, PvP/PvE, Rechte, Friendly Fire, Join-Regeln, Pausenverhalten (Standard: weiterlaufen, K37). Neu: Besitzregeln, Handel, Diplomatie, Forschung geteilt (K27), Todesregeln (E24). |
| Mods | Modliste, Versionen, Abhängigkeiten, erlaubte Skripte und Konfigurationen. Neu: Native Plugins erlaubt ja/nein (K28). |

**Balancing-Datei (K50):** Alle Zahlenwerte (Regenerationsraten, Caps, Wachstumszeiten, Takte, Forschungsstufen, Währungsmengen, Todesfristen) stehen in einer eigenen, datengetriebenen Datei mit Startwerten. Welteinstellungen sind Multiplikatoren darauf; Mods können sie überschreiben. Feintuning erfolgt per Playtest, nicht im Code.

**Savegame-Inhalte**

```text
Saves/
  World_001/
    metadata.json
    world_config.json
    mod_manifest.json
    players/
    chunks/
    entities/
    dungeon_instances/
    networks/        (neu)
    factions/        (neu)
    world_state/     (neu: Ereignisse, Ökosysteme)
    server_state/
    backups/
```

- Jede persistente Entity erhält eine stabile ID; IDs dürfen nach Löschen nicht versehentlich wiederverwendet werden.
- Jeder Save enthält Schema-/Spielversion und Generatorversion. Neu: Version des Modifier-Regelvertrags (11.2).
- Migrationen laufen schrittweise und mit Backup vor dem ersten Upgrade.
- Autosave darf keine halbfertigen Dateien hinterlassen: temporäre Datei schreiben, validieren, atomar ersetzen.
- Dedicated Server bietet Admin-Befehle für Save, Backup, Status, Spielerrechte und Shutdown.

## 18. Entwicklungs-Roadmap

Die Reihenfolge priorisiert ein vertikales Slice und die riskantesten Architekturfragen. Multiplayer, Modding und Weltgröße dürfen nicht bis zum Schluss verschoben werden: ihre Grundverträge müssen früh getestet werden. Neu: Hintergrundsimulation und Chunk-übergreifende Netze gehören ebenfalls zu den früh zu testenden Grundverträgen.

`Verbindlich · 1.0` · Ergänzungen `Vorläufig`

| Phase | Ergebnis / Abnahmekriterium |
|---|---|
| 0 – Architektur-Prototyp | Godot-Projekt, Daten-IDs, Eventbus, Test-Entity, Mod-Daten laden, deterministische Seed-Generierung. |
| 1 – Weltkern | Grid, Koordinaten, Chunk-Streaming, Kamera, Charakterbewegung, endliche Weltgrenzen. Neu: Ebenen −1/0/+1, Ebenen-Ausblendung der Kamera. |
| 2 – Netzwerk-Spike | Listen-Server + headless Ubuntu-Server; zwei Clients, Join/Leave, autoritative Bewegung, Verbindungsabbruch testen. |
| 3 – Ressourcen & Bauen | Abbau, Inventar, Lager, Gebäude-Footprints, Platzierungsvalidierung, Save/Load. Neu: Slot-Inventar, Regenerationsmodell, Handcrafting, Hunger und Durst. |
| 4 – Produktion | Rezepte, Maschinen, Förderbänder, Energie, Logistiknetze. Neu: gemeinsame Netzwerkgrundlage, Mischbänder mit Sortierern, Rohre und Tanks, Chunk-übergreifende Netze, Simulationsstufen S1/S2. |
| 5 – Agenten & Kampf | Arbeiteraufträge, Navigation, Gegner, Kampf, Verteidigung. Neu: Auftragsbörse, Intelligenzstufen 0–2, beide Kampfsteuerungen mit gemischter Trefferlogik, Landwirtschaft, Tierhaltung und Forst, Tag-Nacht-Zyklus. |
| 6 – Modifiers & Runen | Attributschema, Modifier-Pipeline, Stacking, UI-Erklärung, serverseitige Validierung. Neu: Regelvertrag 2.0 mit Additiv-Extra, Override-Basis/-Final und Stapelmodi. |
| 7 – Forschung & RPG | Technologiegraph, Charakterprogression, Ausrüstung, Fähigkeiten. Neu: sechs Oberbereiche, Skillbäume, Erfahrung und Nutzung, Umverteilen, Intelligenzstufen 3–4. |
| 8 – Dungeons | Instanzen, Raumgenerator, Boss, Loot, Runenbelohnungen, persistenter Zustand. Neu: Höhleninstanzen, Ortszustände, Neubesiedlung, NPC-Fraktionen (S3), Ereignissystem. |
| 9 – Modding-Ausbau | Mod-Manager, Abhängigkeiten, Validierung, Asset-Pakete, Versionierung, sichere Skript-API. Neu: Hooks, Prüfung von Native Plugins, API-Versionierung. |
| 10 – Skalierung & Release | Lasttests, große Welt, Profiling, Backups, Admin-Tools, Plattformtests und Stabilisierung. Neu: Fraktionen und Diplomatie im Multiplayer, Audio-Ausbau; danach Wetter Stufe 2 und Jahreszeiten. |

Benutzeroberfläche und Audio wachsen ab Phase 1 mit jeder Phase mit.

### 18.1 Frühe technische Abnahmetests

`Verbindlich · 1.0` · neue Tests `Vorläufig`

- [ ] Eine 100.000 × 100.000 Weltkonfiguration erzeugt keine massiven Vorab-Allokationen.
- [ ] Spieler können weit auseinander reisen; Chunks streamen ohne Weltstillstand.
- [ ] Ein Host kann spielen und gleichzeitig Server sein; ein Dedicated Server läuft headless auf Ubuntu.
- [ ] Ein Client kann nach Verbindungsabbruch wieder beitreten und erhält den gültigen Zustand.
- [ ] Ein Mod fügt ohne Codeänderung ein Gebäude, ein Rezept und eine Rune hinzu.
- [ ] Rune-Modifikatoren liefern auf Client und Server nachvollziehbare, identische Ergebnisse.
- [ ] Ein Save überlebt Spielupdate/Migration und kann aus Backup wiederhergestellt werden.
- [ ] Neu: Ein Förderbandnetz über mindestens drei Chunks liefert nach Entladen und Neuladen dieselbe Bilanz wie bei durchgehender Detailsimulation (bis auf Rundung).
- [ ] Neu: Produktion läuft weiter, wenn alle Spieler weit entfernt sind; beim Betreten wird ohne sichtbaren Sprung rekonstruiert, und es entstehen oder verschwinden keine Güter.
- [ ] Neu: Die Modifier-Testsuite (11.3: 170, 144, 154, 110, 240, 60, 100) ergibt auf allen Plattformen identische Werte.
- [ ] Neu: Gleicher Seed ergibt gleiche Regenerationsraten; dauerhafter Überabbau führt deterministisch zur Erschöpfung.
- [ ] Neu: Eine Einheit mit Intelligenzstufe 0 führt nur direkte Befehle aus; nach Freischaltung wählt sie selbst Aufträge.
- [ ] Neu: Ein leerer Dedicated Server simuliert weiter (Standard) bzw. pausiert bei entsprechender Einstellung.

## 19. Risiken und offene Punkte

### 19.1 Risiken

`Verbindlich · 1.0` · neue Risiken `Vorläufig`

| Risiko | Gegenmaßnahme |
|---|---|
| Zu großer Scope | Vertical Slice; optionale Systeme erst nach Kernloop. Neu: Gleichberechtigte Säulen erhöhen den Umfang – jede Säule zuerst in Minimalform, dann gemeinsam vertiefen. |
| 100k-Welt wird als Vollkarte behandelt | Sparse Chunks, deterministische Generierung, nur Deltas speichern. |
| Multiplayer wird zu spät ergänzt | Früher Netzwerk-Spike; Serverautorität als Architekturprinzip. |
| Mods brechen Spielstände | Versionierte Mod-Manifeste, Schema-Validierung, Migration und Backups. |
| Modifier-Reihenfolge ist unklar | Zentraler Regelvertrag (jetzt verbindlich, 11.2), Tests, UI-Erklärung und serverseitige Berechnung. |
| Zu viele Entities/AI-Ticks | Profiling, gestaffelte Simulation, Instancing und abstrakte Fernsimulation. |
| Plattformunterschiede | Automatisierte Windows-/Linux-Builds; macOS erst nach Plugin-/Backend-Prüfung. |
| Mod-Skripte unsicher | Sandbox, API-Berechtigungen, Ressourcenlimits und keine OS-Zugriffe als Standard. Neu: Native Plugins nur mit Warnung und Hash-Pflicht. |
| Hintergrundsimulation wird zu teuer (neu) | Stufenmodell, ereignisgesteuerte Neuberechnung, Budget pro Tick, Profiling-Ziele je Stufe. |
| Abstrakte und detaillierte Simulation laufen auseinander (neu) | Erhaltungsregel, deterministische Festkomma-Rechnung, Abnahmetests in 18.1. |
| Mischbänder und Sortierer kosten zu viel Rechenzeit (neu) | Mengenpakete statt Einzelobjekte, Filter auf Paketebene, Profiling in Phase 4. |
| Fraktionssimulation wird unvorhersehbar (neu) | Wertebasiertes Modell mit Grenzen, konfigurierbare Intensität, Debug-Ansicht für Admins. |

### 19.2 Erledigte Punkte aus Konzeptstand 1.0

Alle sechs offenen Fragen aus 1.0 sind entschieden:

- [x] **Welt quadratisch oder rechteckig?** Empfehlung 1.0: beide Abmessungen separat, Standard quadratisch. → Übernommen (K36).
- [x] **Vertikale Höhenlogik?** Empfehlung 1.0: begrenzte Höhen-/Brückenregeln, keine frei begehbaren Höhlen auf der Oberwelt. → Ersetzt: drei Ebenen inkl. Untergrund; große Höhlen als Instanz; Sondergebiete komplexer (E2, K1, K13).
- [x] **Maximale Spielerzahl?** → Zielgröße 2–8 (K35).
- [x] **Server pausieren, wenn niemand verbunden ist?** Empfehlung 1.0: einstellbar, Dedicated Server läuft weiter. → Übernommen (K37).
- [x] **Mod-Verteilung?** Empfehlung 1.0: manuell plus Manifest/Hash, Workshop später. → Übernommen (K38).
- [x] **Simulation in unbesuchten Regionen?** Empfehlung 1.0: nur ausgewählte Prozesse, keine KI in der Ferne. → Ersetzt: alles läuft abstrakt in Stufen weiter; Fraktionen als Strategieebene (E3, E4, K2, K19).

### 19.3 Offene Punkte

Derzeit gibt es keine offenen Grundsatzpunkte. Die zwölf Punkte aus der ersten Fassung von 2.0 sind am 03.12.2026 entschieden worden (K39–K50). Neue offene Punkte werden hier als `[ ]` ergänzt.

- [x] Skriptsprache der Mod-API → Lua (K39, 13.3).
- [x] Netzwerkbibliothek → eigenes Protokoll auf ENet/UDP, im Prototyp gegen Godot High-Level messen (K40, 16.2).
- [x] Gameplay-Sprache → C# (K41, 16.2).
- [x] Trefferlogik im Kampf → gemischt (K42, 9.4).
- [x] Struktur der Forschungsstufen → Stufen pro Bereich plus globale Meilensteine (K43, 10.2).
- [x] Währung → ja, für NPC- und Spielerhandel (K44, 14.6).
- [x] Bodenqualität → einstellbar, Standard: sinkt durch Anbau (K45, 6.9).
- [x] Inventar am Todesort → Sperrfrist für Besitzer, dann frei, dann Verfall (K46, 7.4).
- [x] Einheitenintelligenz bei Fraktionseinheiten → Stufe des Besitzers (K47, 8.4).
- [x] Weltrand → Ozean (K48, 3).
- [x] Tierhaltung → Teil der Landwirtschaft, ab Phase 5 (K49, 6.9).
- [x] Balancing-Werte → eigene Balancing-Datei, Feintuning per Playtest (K50, 17).

### 19.4 Vorläufige Festlegungen zur Bestätigung

- [ ] Chunk-Größe 32×32, Regionsgröße 8×8 oder 16×16 (3).
- [ ] Servertick 20–30 Hz und Takte der Stufen S1–S3 (5.2).
- [ ] Bestimmung wichtiger Bereiche: automatisch plus optionales Ankergebäude (5.2).
- [ ] Ablauf Entladen, Fortschreiben und Rekonstruktion mit Erhaltungsregel (5.4).
- [ ] Mengenpakete mit Ankunftszeit als Bandmodell (6.4).
- [ ] Ein Rohrnetz führt nur eine Flüssigkeit zur Zeit (6.5).
- [ ] Natürliche Gewässer unerschöpflich (6.8).
- [ ] Tageslänge 20–30 Minuten Echtzeit (7.2).
- [ ] Todesprofile Leicht, Normal, Hart, Benutzerdefiniert (7.4).
- [ ] Skillbaum-Zweige und emergente Spezialisierungstitel (8.1).
- [ ] Mechanische Einheiten brauchen Energie und Wartung statt Nahrung (8.2).
- [ ] Intelligenzstufen 0–4 mit der beschriebenen Aufteilung (8.4).
- [ ] Zuordnung der zwölf 1.0-Bereiche zu den sechs Oberbereichen (10.2).
- [ ] Festkomma-Arithmetik und Untergrenze der Prozentsumme (11.2).
- [ ] Formel für abnehmenden Nutzen d^(i−1) (11.4).
- [ ] Ältere Ansprüche haben bei überlappenden Einflussradien Vorrang (14.6).
- [ ] Anordnung der UI-Bereiche (15.2).
- [ ] Godot 4 als Engine (16.2).

### 19.5 Abschließende Architekturentscheidung

> Das Projekt wird als serverautoritative, datengetriebene Simulation mit endlicher, sparse gespeicherter Chunk-Welt entwickelt. Der gleiche Simulationskern läuft im Singleplayer, als Spieler-Host und als headless Dedicated Server. Gebäude, Einheiten, Kreaturen, Maschinen, Runen und Forschungsinhalte werden aus modularen Definitionen zusammengesetzt. Das Modifier-System ist ein universeller Bestandteil des Kerns und nicht eine Sonderfunktion einzelner Gegenstände.

Ergänzung 2.0: Die Welt ist nahtlos. Netzwerke sind chunk-unabhängige Objekte, und eine gestufte, abstrakte Hintergrundsimulation hält Produktion, Natur und Fraktionen auch ohne Spieler in Bewegung. Alle Spielsäulen sind gleichberechtigt. Die Selbstständigkeit der Einheiten ist Teil der Spielerprogression.

*Dokumentstatus: Konzept- und Planungsgrundlage, Konzeptstand 2.0. Zahlen wie Chunk-Größe, Tickrate, Simulationstakte und Stufenanzahlen sind Startwerte bzw. Testparameter und müssen durch Prototypen und Profiling validiert werden.*

## Anhang A – Entscheidungsprotokoll (E1–E30)

- [x] **E1 – Gameplay-Schwerpunkt:** Gleichberechtigte Säulen; der Spieler bestimmt den Schwerpunkt durch sein Handeln. → 1.2
- [x] **E2 – Höhenebene:** Begrenzte Höhenmechanik (Rampen, Treppen, Brücken, Untergrund), Sondergebiete komplexer. → 3.3
- [x] **E3 – Chunk-Grenzen:** Vollständig nahtlos; Systeme laufen auch ungeladen weiter. → 5.1
- [x] **E4 – Ungeladene Chunks:** Abstrakte Hintergrundsimulation mit dynamischen Detailstufen. → 5.2
- [x] **E5 – Transportsysteme:** Getrennte Systeme mit gemeinsamer technischer Grundlage. → 6.3
- [x] **E6 – Gegenstände auf Bändern:** Abstrakte Mengenberechnung; Darstellung getrennt. → 6.4
- [x] **E7 – Aufgabenvergabe:** Direkt und automatisch; Selbstständigkeit wird über Skillbaum und Entwicklung freigeschaltet. → 8.3
- [x] **E8 – Freischaltung der Intelligenz:** Allgemeine Stufen, Einzelfähigkeiten und Spezialisierungen kombiniert. → 8.4
- [x] **E9 – Prozent-Boni:** Werden addiert und gemeinsam angewendet. → 11.2
- [x] **E10 – Feste und prozentuale Werte:** Feste Werte zuerst; optional Additiv-Extra auf das Endergebnis. → 11.2
- [x] **E11 – Stapelung:** Regel je Rune bzw. Modifikatortyp. → 11.4
- [x] **E12 – Modding:** Daten, kontrollierte API und tiefe Eingriffe, soweit sicher vertretbar. → 13.2
- [x] **E13 – Kampf:** Selbst kämpfen, Einheiten befehligen, automatisieren, Taktik. → 9.1
- [x] **E14 – Charakterentwicklung:** Freie Skillbäume und Attribute; Spezialisierung aus dem Spielstil, keine festen Klassen. → 8.1
- [x] **E15 – Tod:** Feste Grundregeln, Folgen über Schwierigkeit und Server einstellbar. → 7.4
- [x] **E16 – Weltreaktion:** Dynamische Welt plus Ereignisse und Ereignisketten, Intensität einstellbar. → 12.1
- [x] **E17 – Ressourcen:** Seedbasierte Regeneration pro Ort; Überabbau erschöpft; einstellbar; Holz über Förster und Holzfäller. → 6.8
- [x] **E18 – Wetter:** Zuerst einfach und optisch, später mit Gameplay-Auswirkungen. → 7.1
- [x] **E19 – Landwirtschaft:** Klassisch, erweitert und automatisiert parallel, unterschiedlich effizient. → 6.9
- [x] **E20 – Inventar:** Klassisches Slot-System mit begrenzter Kapazität. → 6.7
- [x] **E21 – Crafting:** Feste Rezepte, freigeschaltet durch Forschung. → 6.2
- [x] **E22 – Forschung:** Getrennte Forschungsbereiche. → 10.2
- [x] **E23 – Multiplayer:** Vollständig flexibel; Server legt die Regeln fest. → 14.6
- [x] **E24 – Tod im Multiplayer:** Vollständig durch den Serverbetreiber festgelegt. → 7.4
- [x] **E25 – Weltgenerierung:** Geografisch logisch (Kontinente, Gebirge, Flüsse, Klimazonen). → 4.1
- [x] **E26 – Dungeons und Orte:** Dynamisch, abhängig von Seed, Biom, Ressourcen, Fraktionen und Spielerhandlungen. → 12.5
- [x] **E27 – Kamera:** Klassische Top-Down-Kamera. → 15.1
- [x] **E28 – Benutzeroberfläche:** Klassisches RTS-Interface. → 15.2
- [x] **E29 – Audio:** Atmosphärisches, räumliches Weltsystem. → 15.4
- [x] **E30 – Plattform:** PC (Windows, Linux, macOS optional). → 16.1

## Anhang B – Klärungen (K1–K50)

Vorschläge aus den Abgleichen vom 03.12.2026, vollständig übernommen. K1–K38 aus dem Abgleich mit Konzeptstand 1.0, K39–K50 aus den danach offenen Punkten.

- [x] **K1 – Unterirdische Bereiche:** Keller und Tunnel als Ebene −1, große Höhlen als Instanz. → 3.3
- [x] **K2 – Ferne Regionen:** Nichts ruht; Natur und Fraktionen im groben Takt. → 5.2
- [x] **K3 – Typ Multiplikativ:** Eigener Schritt nach der Prozentsumme, nur für Sonderinhalte. → 11.1
- [x] **K4 – Override:** Zwei Typen: Override-Basis und Override-Final. → 11.1
- [x] **K5 – Bedingte Modifikatoren:** Bedingung ist Filter; der Wert läuft im normalen Schritt mit. → 11.1
- [x] **K6 – Forschungsbereiche:** Sechs Oberbereiche, die zwölf aus 1.0 als Unterzweige. → 10.2
- [x] **K7 – Querabhängigkeiten:** Erlaubt. → 10.2
- [x] **K8 – Ort der Einheitenintelligenz:** Skillbaum des Spielers. → 8.4
- [x] **K9 – Flüssigkeiten:** Tanks im Netz und Behälter im Inventar. → 6.5
- [x] **K10 – Mischbänder:** Mengenliste pro Band, Sortierer filtern. → 6.4
- [x] **K11 – Herkunft der NPC-Fraktionen:** Wenige generiert, der Rest wächst im Spiel. → 12.2
- [x] **K12 – Jahreszeiten:** Später, zusammen mit Wetter-Auswirkungen. → 7.1
- [x] **K13 – Anzahl Ebenen:** Drei (Untergrund, Oberfläche, obere Ebene). → 3.3
- [x] **K14 – Grenze und Additiv-Extra:** Pro Modifikator per Flag einstellbar. → 11.2
- [x] **K15 – Standard-Stapelung:** `begrenzt(1)` pro Stacking-Gruppe. → 11.4
- [x] **K16 – Geltung der Intelligenz:** Für alle Einheiten plus Veteranenboni pro Einheit. → 8.4
- [x] **K17 – Leeres Vorkommen:** Endgültig weg. → 6.8
- [x] **K18 – Wilde Bäume:** Wachsen nicht nach; nur Anpflanzung. → 6.8
- [x] **K19 – Ferne NPC-Fraktionen:** Abstrakte Strategieebene, Einheiten erst in Spielernähe. → 12.2
- [x] **K20 – Geräumter Dungeon:** Einstellbar; Standard dynamische Neubesiedlung. → 12.5
- [x] **K21 – Verdeckte Ebenen:** Automatisch ausblenden und manueller Umschalter. → 15.1
- [x] **K22 – Kampfsteuerung:** Zielklick und WASD + Maus, umschaltbar. → 9.2
- [x] **K23 – Erfahrung:** XP und Stufen plus Steigerung durch Nutzung. → 8.1
- [x] **K24 – Umverteilen:** Gegen Kosten oder Gegenstand. → 8.1
- [x] **K25 – Standard-Todesfolge:** Inventar am Todesort, Ausrüstung bleibt. → 7.4
- [x] **K26 – Besitz:** Einflussradius um ein Kerngebäude. → 14.6
- [x] **K27 – Forschung im Multiplayer:** Server entscheidet, Standard pro Fraktion. → 10.4
- [x] **K28 – Tiefe Mod-Eingriffe:** Hooks als Standard, Native Plugins nur mit Warnung und Server-Hash. → 13.3
- [x] **K29 – Herkunft der Einheiten:** Arbeiter aus Bevölkerung, Militär und Roboter aus Produktion. → 8.2
- [x] **K30 – Versorgung der Einheiten:** Nahrung und Unterkunft. → 8.2
- [x] **K31 – Survival-Werte:** Hunger und Durst. → 7.3
- [x] **K32 – Tag-Nacht-Zyklus:** Ja, mit Gameplay-Wirkung. → 7.2
- [x] **K33 – Fog of War:** Klassisch: unerkundet schwarz plus Sichtnebel. → 15.3
- [x] **K34 – Handcrafting:** Grundrezepte von Hand, langsamer. → 6.2
- [x] **K35 – Spielerzahl:** Zielgröße 2–8. → 14.5
- [x] **K36 – Weltform:** Breite und Höhe getrennt, Standard quadratisch. → 3
- [x] **K37 – Leerer Server:** Einstellbar, Standard weiterlaufen. → 5.6
- [x] **K38 – Mod-Verteilung:** Manuell mit Hash-Prüfung, Workshop später. → 13.5
- [x] **K39 – Skriptsprache der Mod-API:** Lua in einer Sandbox. → 13.3
- [x] **K40 – Netzwerkbibliothek:** Eigenes Protokoll auf ENet/UDP, im Prototyp gegen Godot High-Level gemessen. → 16.2
- [x] **K41 – Gameplay-Sprache:** C#. → 16.2
- [x] **K42 – Trefferlogik:** Gemischt: Direktsteuerung mit Hitbox, Automatik wertebasiert. → 9.4
- [x] **K43 – Forschungsstufen:** Stufen pro Bereich plus globale Meilensteine. → 10.2
- [x] **K44 – Währung:** Ja, für NPC- und Spielerhandel; Tausch bleibt möglich. → 14.6
- [x] **K45 – Bodenqualität:** Einstellbar, Standard: sinkt durch Anbau. → 6.9
- [x] **K46 – Inventar am Todesort:** Erst nur Besitzer, dann alle, dann Verfall; einstellbar. → 7.4
- [x] **K47 – Intelligenz bei Fraktionseinheiten:** Stufe des Besitzers. → 8.4
- [x] **K48 – Weltrand:** Ozean. → 3
- [x] **K49 – Tierhaltung:** Teil der Landwirtschaft, ab Phase 5. → 6.9
- [x] **K50 – Balancing-Werte:** Eigene Balancing-Datei mit Startwerten, Feintuning per Playtest. → 17
