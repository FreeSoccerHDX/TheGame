# Roadmap – 54 Stufen

Feinplanung der Entwicklungs-Roadmap aus dem technischen Spielkonzept (Kapitel 18, Phasen 0–10,
siehe [konzept/Technisches_Spielkonzept_v2.0.md](konzept/Technisches_Spielkonzept_v2.0.md)).
Jede Phase ist in kleine, einzeln spielbare Stufen zerlegt. Die Datei wird mit jedem Release
aktualisiert.

**Stand: 53 / 53 Stufen erledigt** (Version 0.55.1; Stufen 26 und 27 gestrichen, 51–54 Militär neu) · als Nächstes: **Spieltests und Feinschliff** (Release 1.0 ohne feste Stufe, kommt später von Hand)

Legende: ✅ erledigt · 🔨 in Arbeit · ⬜ offen · ⏭ vorgezogen erledigt · ✖ gestrichen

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
| 24 | Energie: Erzeuger, Leitungen, Verbraucher (0.16: Strommasten mit fester Reichweite statt Leitungen, Dampfmaschine, Industrie mit Strom) | ✅ | 0.9, 0.16 |
| 25 | Förderbänder, Greifer, Mischbänder mit Sortierern (kam mit 0.9, in 0.12 bewusst wieder entfernt: zu viel Einzelarbeit für ein Spiel im Stil von Age of Empires) | ✅ | 0.9 |
| 26 | ~~Rohre, Pumpen, Tanks~~ – gestrichen (0.20): passt nicht zum Spiel | ✖ | |
| 27 | ~~Gemeinsame Netzwerkgrundlage, Netze über Chunk-Grenzen~~ – gestrichen (0.20): passt nicht zum Spiel; Strom über Masten bleibt | ✖ | |
| 28 | Simulationsstufen S1/S2: Hintergrundsimulation und Rekonstruktion (0.12: Arbeiter fern aller Spieler laufen grob nach Zeitgebern, Rekonstruktion beim Näherkommen, siehe docs/PERFORMANCE.md; 0.30: Maschinen, Fertigungsstationen, Stromnetze und Arbeiter in Mühle/Mine fern aller Spieler einmal je Sekunde in genauen Teilschritten, gleiches Ergebnis wie nah, genauer Stand beim Näherkommen, beim Befüllen und für Gäste) | ✅ | 0.12, 0.30 |

## Phase 5 – Agenten & Kampf

| # | Stufe | Status | Version |
|---|---|---|---|
| 29 | Tag-Nacht-Zyklus, Wetter Stufe 1 (optisch) | ✅ | 0.8 |
| 30 | Navigation und Pfadfindung | ✅ | 0.11 |
| 31 | Arbeiter, Auftragsbörse, Intelligenzstufen 0–2 (0.11: Dorfwirtschaft mit Dorflager, Dorfzentrum, Lager, Haus, Baustellen, Arbeiter-Ausbildung; 0.12: Auftragsbörse, Lagerplatz je Rohstoff, Ausruhen bei vollem Lager, Arbeitsplätze, Tragen zwischen Betrieben; 0.30: Intelligenzstufen 0–2 mit Weltoption, Leiter im Skillbaum „Führung“ und „Selbstständigkeit“ je Arbeiter) | ✅ | 0.30 |
| 32 | Landwirtschaft, Tierhaltung, Forst (0.12: Nahrungskette Feld → Mühle → Brot, Fischer, Jäger, Sammler, Förster; 0.14: Weide mit Schafen, Hühnerstall) | ✅ | 0.12, 0.14 |
| 33 | Gegner und Kampf (beide Steuerungen) | ✅ | 0.14 |
| 34 | Verteidigung: Mauern, Türme | ✅ | 0.14 |

## Phase 6 – Modifier & Runen

| # | Stufe | Status | Version |
|---|---|---|---|
| 35 | Attributschema und Modifier-Pipeline (Regelvertrag 2.0) | ✅ | 0.16 |
| 36 | Runen, Stapelung, Erklärung in der Oberfläche, Prüfung auf dem Server | ✅ | 0.16 |

## Phase 7 – Forschung & RPG

| # | Stufe | Status | Version |
|---|---|---|---|
| 37 | Technologiegraph, sechs Forschungsbereiche, Meilensteine | ✅ | 0.12, 0.15 |
| 38 | Charakterprogression und Skillbäume | ✅ | 0.16 |
| 39 | Ausrüstung, Fähigkeiten, Intelligenzstufen 3–4 (0.16: Ausrüstung und Fähigkeiten; 0.17: Intelligenzstufen 3–4) | ✅ | 0.17 |

## Phase 8 – Dungeons & lebende Welt

| # | Stufe | Status | Version |
|---|---|---|---|
| 40 | Höhleninstanzen und Raumgenerator | ✅ | 0.16 |
| 41 | Bosse, Beute, Runenbelohnungen, dauerhafte Orte | ✅ | 0.16 |
| 42 | NPC-Fraktionen und Siedlungen (S3) | ✅ | 0.17 |
| 43 | Ereignissystem und Ereignisketten | ✅ | 0.17 |

## Phase 9 – Modding

| # | Stufe | Status | Version |
|---|---|---|---|
| 44 | Mod-Manager, Abhängigkeiten, Prüfung | ✅ | 0.18 |
| 45 | Asset-Pakete und Versionierung | ✅ | 0.18 |
| 46 | Sichere Skript-API mit Hooks | ✅ | 0.18 |

## Phase 10 – Skalierung & Release

| # | Stufe | Status | Version |
|---|---|---|---|
| 47 | Lasttests, Profiling, Welt 100 000 × 100 000 | ✅ | 0.19 |
| 48 | Admin-Werkzeuge, Backups, Plattformtests | ✅ | 0.19 |
| 49 | Fraktionen und Diplomatie im Multiplayer, Audio-Ausbau (0.30: Clans – alle Mitglieder steuern alles wie der Gründer) | ✅ | 0.19 |
| 50 | Wetter, Jahreszeiten, Stabilisierung (0.19: Wetter und Jahreszeiten; 0.20: Speichern im Hintergrund, Mehrspieler nur mit Nähe-Updates und kleinem Beitritt; 0.34: Wettervorhersage erst mit der Forschung „Wetterkunde“) | ✅ | 0.34 |

*Stand 0.30 (Stufe 49, Clans):* Spieler-Fraktionen heißen im Spiel **Clans**. Wer in einem Clan ist, steuert alles
des Clans genau wie der Gründer: Gebäude und ihre Fenster, Dorffenster, Berufe-Vorrang, Arbeiterregeln, Forschung,
Lager, Bauen, Abreißen und Ausbauen, Handel und Diplomatie (später auch Truppen). Entschieden wird nur über die
Clan-Zugehörigkeit (`TeamRules.CanControl` in `src/Game/Diplomacy.cs`); der Besitzer eines Gebäudes ist nur noch
Information. Einladen aus der Spielerliste (Tab) und dem Clan-Fenster (P), Einladung mit Annehmen/Ablehnen als
Hinweisfenster, **Beitritt anfragen** (jedes Mitglied kann aufnehmen), Verlassen, Entfernen. Ränge Anführer/Mitglied
mit der Clan-Einstellung „Mitglieder dürfen alles“ (Standard an); aus: Mitglieder spielen und bauen weiter, verwalten
(Abriss, Forschung, Berufe, Lager, Handel, Diplomatie, Einladungen) darf nur der Anführer. Der Anführer kann die
Führung übergeben; verlässt er den Clan, geht sie an das nächste Mitglied. Beim Beitritt reist der Held zum
Dorfzentrum des Clans (oder bleibt auf Wunsch stehen; später „Zum Clan reisen“). War der Beitretende das letzte
Mitglied eines eigenen Clans, geht dessen ganzer Besitz (Gebäude, Arbeiter, Lager) im neuen Clan auf; seine Forschung
verfällt. Clan-Name und -Farbe stehen über den Helden und auf der Karte (auch an jedem Clan-Dorfzentrum).
Serverrechte (Sicherungen, Kicken, Sperren) bleiben getrennt beim Admin. Alte `teams.json` (0.19/0.20) laden
unverändert (alle Mitglieder dürfen alles).
## Phase 11 – Militär

| # | Stufe | Status | Version |
|---|---|---|---|
| 51 | Truppen ausbilden: Kaserne (Krieger, Speerträger), Schießstand (Bogenschützen), Kosten aus dem Dorflager, Wohnraum, Warteschlange, Sammelpunkt, Unterhalt | ✅ | 0.30 |
| 52 | Soldaten mit Leben, Schaden, Reichweite und Rüstung, Kampf-KI gegen Banditen, Wölfe und Fraktionen im Krieg (nur mit PvP), Ränge durch Erfahrung, Truppenforschung an der Kaserne | ✅ | 0.30 |
| 53 | Truppenbefehle: Auswahl, Bewegen, Angreifen, Patrouille, Stellung halten, Haltung, Gruppen Strg+1–9 – nur nach Team | ✅ | 0.30 |
| 54 | Stall und Reiter, Rammbock gegen Gebäude, Soldatentrupps von Banditen und Fraktionen | ✅ | 0.33: Stall mit Reitern (Anritt), Rammbock, Kriegstrupps der Banditen und Fraktionen, Freischaltung je Truppenart |

**0.30 – Militär (Stufen 51–53).** Die **Kaserne** bildet Krieger (Schwert und Schild, viel Rüstung) und
Speerträger (lange Reichweite, stark gegen Wölfe) aus, der neue **Schießstand** (Reiter Verteidigung)
Bogenschützen, die wie ein Wachturm Pfeile verschießen. Ein Klick auf das Gebäude öffnet das
Truppenfenster: Karten je Truppenart mit Werten und Kosten (Nahrung, Holz, Stein aus dem Dorflager),
„Ausbilden“ ×1/×5, Warteschlange mit Fortschritt und „Letzten abbrechen“ (Erstattung), „Sammelpunkt
setzen“ (dann Rechtsklick auf den Boden), an der Kaserne „Forschung“. Soldaten zählen zur Bevölkerung
(Wohnraum der Häuser), kosten 1 Nahrung pro Minute Unterhalt; fehlt Nahrung, schlagen sie schwächer zu.
Soldaten wählt man wie Arbeiter (Klick, Umschalt-Klick, Rahmen); Rechtsklick bewegt oder greift an,
**T** + Rechtsklick lässt patrouillieren, **G** hält die Stellung, **V** wechselt die Haltung
(angriffslustig: verfolgt bis 30 m; defensiv: nur 8 m um den Posten; Stellung halten: nur was in
Reichweite ist), **Strg+1–9** speichert eine Gruppe, **1–9** wählt sie. Wer befehlen darf, entscheidet
allein das Team (Mitglieder derselben Fraktion befehlen dieselben Truppen; fremde Fraktionen werden
abgewiesen). Kills geben Erfahrung: Rekrut → Soldat → Veteran → Elite (+10 % Schaden und Leben je Rang,
Elite +1 Rüstung). Forschung an der Kaserne: Exerzieren, Lederpanzer, Befiederte Pfeile (Dorf),
Geschmiedete Waffen, Kettenhemden (Handwerk). Weit entfernte Truppen (grobe Simulation) laufen nur,
kämpfen erst in Spielernähe. Soldaten greifen keine Helden an.

**0.33 – Stall, Reiter, Rammbock, feindliche Trupps (Stufe 54).**
- **Freischaltung je Truppenart:** Krieger sind frei; Speerträger (Forschung „Speerträger“) und Rammbock
  („Belagerungsbau“, Handwerk) werden an der Kaserne erforscht, Bogenschützen (Forschung „Bogenschützen“) am
  Schießstand, Reiter („Reiterei“, Handwerk) am Stall. Gesperrte Karten im Truppenfenster zeigen rot
  „Benötigt: Forschung …“, der Knopf ist aus; der Server lehnt die Ausbildung ebenso ab. Schießstand und
  Stall haben dafür einen eigenen Reiter im Forschungsfenster. **Alte Spielstände** behalten, was sie
  ausbilden konnten: Wer eine Kaserne hat, bekommt die Speerträger, wer einen Schießstand hat
  die Bogenschützen (einmalig beim Laden; Soldaten bleiben immer). Neue Welten folgen den Regeln sofort.
- **Stall** (Handwerk, 5×4, Holz und Stein) bildet **Reiter** aus: schnell (Tempo ×1,75), 110 Leben, der
  erste Hieb nach einem Anritt von mindestens 6 m trifft doppelt; Speerträger richten gegen Reiter
  doppelten Schaden an; Unterhalt 2 Nahrung pro Minute. Eigenes Modell (Pferd mit Reiter in Teamfarbe).
- **Rammbock** (Kaserne): langsam (×0,55), 300 Leben, greift nur Gebäude an (50 Schaden alle 3 s, mit
  Ausholen). Rechtsklick auf ein Gebäude einer Fraktion, mit der Krieg herrscht (nur mit PvP), setzt ihn
  an; sonst lehnt der Server mit Hinweis ab. Von selbst greift er Gebäude von Kriegsgegnern in der Nähe an,
  Mauern, Tore und Türme zuerst (nicht in „Stellung halten“). Pfeile und Turmbolzen prallen ab (×0,35),
  Klingen treffen ihn hart (×1,5).
- **Kriegstrupps:** Startet ein Banditenlager seinen Überfall und hat die Kolonie das Dorf-Zeitalter oder
  12 Bewohner erreicht, kommt ein **Kriegstrupp** von der Seite des Lagers (Hinweis „Ein Kriegstrupp der
  Banditen greift an …“): Banditenkrieger, ab dem Dorf Banditenschützen (schießen aus 14 m), gegen ummauerte
  Dörfer ein Rammbock (ab dem 4. Zeitalter zwei). Die Größe wächst mit Zeitalter und Bewohnern
  (höchstens 14; „Stark“ einer mehr). Feindliche Fraktionen überfallen ebenfalls mit so einem Trupp
  (mindestens ihre bisherige Stärke; nur wenn sie feindlich gesinnt sind). Trupps greifen Mauern und
  Tore an, Türme und Soldaten wehren sie ab; nach 4 Minuten ziehen sie heim und verschwinden.
  Kleine Siedlungen erleben den Lagerüberfall wie bisher.
- Fern aller Spieler (grobe Simulation) laufen Reiter, Rammböcke und Trupps nur; Pfeile und Hiebe gehen
  wie bisher nur an Spieler in der Nähe (Interessenbereich). Gespeichert wird nur Bekanntes: die
  Trupp-Markierung der Einheiten (`want`) und `troopRules` in `tech.json`; Spielstände 0.18–0.32 laden.

**0.35 – Gelände-Ebenen.**
- **Neues Gelände** (Generator 3): breite, fast ebene Hochflächen, dazwischen kurze, steile Felskanten
  (Stufen 7–15 m). Hänge über 40° sind für Held, Arbeiter, Truppen und Gegner nicht begehbar (Bewegung,
  Wegsuche, Platzieren); Fels liegt genau dort. Zwischen zwei Ebenen gibt es immer natürliche Durchgänge
  (Hohlwege); Rampen der Spieler gehen weiter. Start und Siedlungen stehen auf eingeebneten Flächen, ihre
  Orte (und alte Höhleneingänge) kommen weiter aus dem alten Gelände.
- **Minen an der Felswand:** Die Vorschau rastet an einer Felskante in der Nähe ein (Eingang von der Wand weg),
  die fertige Mine sitzt mit Felsplatten und Stützbalken in der Wand.
- **Alte Welten** werden beim ersten Laden einmal umgestellt: Sicherung „…_vor-gelaende-035.zip“ und Hinweis;
  Bäume und Felsen wachsen nach; Boden unter jedem Gebäude eingeebnet; Rampen entfernt (Kosten zurück);
  gepflanzte Bäume bleiben, wo es passt (sonst Setzlinge ins Lager); Einheiten und Haufen von Kanten und aus
  dem Wasser gesetzt. `metadata.json` speichert `generatorVersion` 3, `terrain.json` die Flächen als `"pad"`.

**0.36 – Spieltest-Runde.**
- **Kampf:** Pfeile treffen erst beim Aufschlag, Bodenschützen schießen nicht durch Mauern (Türme schon), Speer stößt
  (Angriffsreichweite 2,5 m), sicherer Wiedereinstieg mit 5 s Schutz, Banditen-Rammböcke bleiben nicht in Mauern stecken.
- **Gebäude:** Tore in 45°-Schritten, diagonale Mauern mit Verbindungen in der Vorschau; unter 20 % Leben arbeitet ein
  Gebäude nicht mehr, Linksklick repariert; Kaserne unter „Verteidigung“; Flechtzaun und Reisigbündel aus Ästen.
- **Mehrspieler:** Zeitalter-Fortschritt mit Server-Geschwindigkeit, flüssige Gegner (5 Updates/s), keine Geisterbäume,
  Brunnen im festen Takt, eine Mauerlinie = ein Paket und ein Sound.
- **Anzeige:** Kosten/Boni als farbige Tabellen, echte Forschungswerte, Fortschritt in jeder Werkstatt, fehlendes Material
  rot, Nahrung pro Stück (Fleisch 10), Lebensregeneration, Tastenleiste nur mit F2.
- **Fenster:** Inventar und Held gemeinsam auf E (K frei), Items an Arbeiter geben, „,“ springt durch alle Bewohner,
  Bewohnerliste mit „Rausholen“, Arbeitsbereich im Gebäudefenster und von oben festlegen.
- **Arbeiter:** bringen Gefälltes zuerst weg, fliehen bei Gefahr, meiden steile Hänge, Wartegründe sichtbar,
  Holzfällerhütte mit Bereich, geschützter Sammlerbereich; der Held baut von selbst in der Nähe.
- **Forschung und Ereignisse:** Arbeiter-Intelligenz als Dorfforschung in fester Reihenfolge (statt Skillbaum
  „Führung“, alte Punkte zurück), Kosten je Zeitalter mit mehr Stein/Brettern, erster Überfall nur ein Späher,
  Ereignis-Töne, „Reiche Ernte“ mit echtem Essen, Lagerbuch mit Verlauf je Ware.
- **Erz:** zusammenhängende Flecken statt Punktraster; Minen nur direkt an der Felswand, 2 m tief im Fels.

**0.36 – Wirtschaft (Einzelheiten).**
- **Priorität je Gebäude** (Niedrig/Normal/Hoch) im Gebäudefenster: die Auftragsbörse bedient „Hoch“ zuerst
  (Arbeiter und Lieferungen, z. B. Setzlinge zum Förster; „Hoch“ wird immer voll gehalten), „Niedrig“ zuletzt.
- **Erzeugnisse sperren:** Förster je Setzlingsart, Waffenschmiede je Rezept (`Building.Disabled`).
- **Herstellen von Hand:** die Zutaten verlassen das Inventar, wenn die Einheit startet; Abbrechen gibt sie zurück.
- **Ein-/Auslagern kostet Zeit:** 0,5 s je Stück am Lager; Lager-Ausbau „Lade-/Entladezeit“ (0,3 / 0,15 s),
  das Dorfzentrum wird mit jedem Zeitalter schneller.
- **Lagerplatz je Lager:** jedes Lager (auch das Dorfzentrum) wird einzeln ausgebaut (+30 % je Stufe, bis 4);
  die Lagerforschungen schalten nur noch die Stufen frei (`storage.levels`). Alte Welten bekommen beim Laden
  die Stufe, die mindestens ihren alten Forschungsbonus hält.
- **Ausbau mit reservierten Materialien:** beim Start werden sie im Lager reserviert (für nichts anderes
  nutzbar), Träger bringen sie zum Gebäude (oder der Held im Inventar); „Fehlt: …“ bis alles da ist.
- *Offen (TODO):* höchstens N Arbeiter gleichzeitig an einem Lager beim Ein-/Auslagern (Warteschlange).
**0.37 – Portale, Größe und Wege.**
- **Portale:** Gebäude „Portal“ (Dorf, 3×3); Reise zu eigenen und verbündeten Portalen bis 400 m für 100 Nahrung,
  10 Stein, 50 Holz aus dem Dorflager; Heimportal ohne Reichweitengrenze; drei Forschungen senken die Gebühr und
  erhöhen die Reichweite; Arbeiter und Soldaten reisen per Rechtsklick zum Heimportal (je ein Viertel der Gebühr);
  nicht näher als 75 m an fremden Dörfern und Banditenlagern, Banditen greifen Portale an.
- **Größere Gebäude:** Häuser und Lager 4×4, übrige Dorfgebäude 3×3 bis 7×6; Mauern, Tore, Zäune, Türme und Felder
  bleiben. Alte Welten werden beim ersten Laden umgestellt (Sicherung „vor-groesse-037“), Gebäude rücken bei
  Platzmangel zum nächsten freien Platz derselben Ebene. Kosten, Lagerplatz und Arbeitsplätze bleiben gleich.
- **Wege und Ebenen:** eigener Bau-Reiter mit Plattform, Holz- und Steintreppe, Erd- und Steinrampe, Wegen
  (+25 % Tempo) und Planieren; Vorschauen mit Höhen und Steigung. Steinmauer mit Wehrgang: begehbar, Bogenschützen
  schießen von oben über Mauern.
- **Kriegsakademie** (Verteidigung, Dorf): alle Kriegsforschung als Baum; Kaserne, Schießstand und Stall bilden nur
  noch aus. Laufende Kriegsforschung alter Spielstände zieht um oder läuft zu Ende.
- **Kamera:** genaue Simulation auch um den Kamerapunkt (auch freie Kamera); im Mehrspieler nimmt der Server den
  Kamerapunkt nur nahe am eigenen Helden, an eigenen Gebäuden oder Einheiten an. Protokoll 24.

**0.38 – Höhlen, Minen und Feinschliff.**
- **Höhlen:** geschlossene Decke (4–7 m), unebene Wände mit Überhängen, fast ebener Boden; 14 Deko-Arten nach Seed; eigene Wegsuche mit Wandabstand und Ausweichschritt.
- **Minen:** neues Äußeres (Holzportal im Fels, Stollen, Schienen, Lore, Halden), Felsübergang aus dem Gelände; der Fels hinter der Mine ist fest und nicht bebaubar.
- **Wege und Ebenen:** Wegbreite 1–4, Bodenfeld-Vorschau, abgeschrägte Ecken, weiche Ränder; Treppen im Mehrspieler zuverlässig, unfertige Treppen nicht begehbar, Planieren-Abbruch bei allen.
- **Arbeitsbereiche:** Radius-Regler (ab 6 m) für Förster, Jäger, Sammler, Holzfällerhütte; Stufe 2/3 +25 %/+50 %; Setzlinge nur auf ebenem Boden.
- **Gebäude:** alle am ganzen Modell anklickbar, Holzfällerhütte mit Tür und Ausbaustufen, Schmied arbeitet in der Waffenschmiede.
- **Portale:** Reisen werden gespeichert, feindliche Fraktionen und Wölfe greifen an, klare Meldungen.
- **Oberfläche:** Inventar immer an derselben Stelle rechts, lange Dialoge scrollen, ein gemeinsamer Hinweis nach Welt-Umstellungen.

**0.39 – Schmelze, Abreißen und Arbeit.** Schmelze und Köhlerei, Werkzeugmacher nach Bedarf, feste Eingänge, Bezahlen aus Lager und Rucksack, Abreißen mit Entf und Markierungen, sofortiger Ladebildschirm, Absturzbericht, Reiter „Arbeit“ im Dorfzentrum.
- **Gebäude:** Kriegsakademie 6×6, Holzfällerhütte 4×4 (alte Welten werden einmal umgestellt, Sicherung „vor-groesse-039“); Rohholzkosten aller Gebäude verdoppelt, Altbauten geben den alten Preis zurück; Förster und Werkzeugmacher im Reiter „Produktion“.

**0.40 – Gnomeworks, Wasser und Held.** Das Spiel heißt Gnomeworks. Schiffe, Häfen, Stege und Fischerboote, neue Kartentypen, bessere Wege und Kämpfe des Helden, Portale zum Hindurchgehen, flüssige Bauvorschau.
- **Wasser:** Hafen, Segelboot und großes Segelschiff, Stege, Fahrten über große Meere mit Held, Arbeitern und Soldaten an Bord; eigener Baumenü-Reiter „Wasser“.
- **Fischer:** fahren mit Booten hinaus; Fischgründe hängen von der Tiefe ab und erholen sich.
- **Karten:** Kontinent, Mittelmeer und Inselwelt mit Vorschau im Fenster „Neue Welt“.
- **Held:** lange Wege ohne Stocken, baut von außen, klickt Höhlen an, trifft fliehende Gegner, springt von Mauern.
- **Höhlen:** Bosse mit zwei klar angekündigten Spezialangriffen, Schritte, Gegner am ganzen Körper treffbar.
- **Dorf:** Minen-Ausbau „Fokus“, gemeinsame Ausbauten im Dorfzentrum, Abrissmaterial für den, der arbeitet, Brennstoff-Menü der Dampfmaschine.
- **Mauern und Portale:** eine begehbare Steinmauer, Wehrgang über Tore und durch Türme, Portale 6×3 mit Aufladen und Lichtstrahl.

**0.41 – Neue Welten, Arbeiter und Steuerung.** Ein großer Schnitt: neues Gelände für alle Welten, überall der Name Gnomeworks, kein Code mehr für Spielstände vor 0.40.
- **Steuerung:** links auswählen und öffnen, rechts befehlen; Infokarten und Hinweise nennen Befehl und Ausführende.
- **Welt:** sechs Biome mit eigenem Wachstum, acht Kartentypen, Flüsse mit Furten, Gebirgsketten mit Pässen.
- **Arbeiter:** Stufen 0–4 neu geschnitten (Befehle, Wiederholen, Dorf koordiniert, Selbstständig, Programmierbar), Träger als eigene Aufgabe, Gründe für jede Untätigkeit, Holzfällerhütte mit Arbeitern, Bau vom nächsten Stück aus.
- **Wege:** grobe Wegsuche über die ganze Welt für Einheiten, Gegner und Held.
- **Gegner:** Überfälle nach Größe der Kolonie mit Vorwarnung, Ruinen, wachsende und eroberbare Siedlungen.
- **Oberfläche und Modelle:** Fenster passen auf kleine Bildschirme, Bezahlquelle beim Bauen, Arbeitsbereiche als Kreis, Turmeingänge, ruhige Schatten.
- **Tests:** melden nur „ALLES OK“ oder die gescheiterten Prüfungen. Protokoll 28.

**0.42 – Spieltest-Runde.** Viele Wünsche aus dem 0.41-Spieltest, Protokoll 29.
- **Welt:** Büsche geben 0–2 Holz (Reisigbündel entfernt), Höhleneingänge frei von Baumkronen, Planieren bis 32 × 32 m, Regen seltener, Gegner erscheinen außer Sicht (90 m von Gebäuden, 110 m vom Helden).
- **Portale:** Namen, Entfernungen schon beim Platzieren, Reichweite ausbaubar (400/650/900 m).
- **Oberfläche:** Linksklick läuft hin und öffnet, Rechtsklick auf Lager öffnet nur, Ziehen in Gebäude, kürzeres Baumenü, Tooltips nach 0,1 s, Untätige-Arbeiter-Symbol, Sägewerk mit Holz-Mindestbestand, Hilfe-Wiki (? oben links, F1).
- **Karte und Bild:** Karte mit Sitzungs- und Datei-Cache, Rechtsklick auf der Karte schickt Held oder Einheiten, ruhigere Schatten beim Zoomen, Bogenanimation, neue Turmleiter.
- **Signale und Höhlen:** Ping-Rad auf Q mit Ton und Kartenmarke; Höhlen betreten/verlassen durch kurzes Stehenbleiben, auch in der Ich-Ansicht.
- **Mehrspieler und Server:** Passwort erst beim Beitreten (speicherbar), Serverdaten im Ordner `Server/` neben dem Startskript, Clanfarben und Fahnen über Dorfzentren, Web-Verwaltung auf 127.0.0.1:7780.
- **Linux:** Wayland als Standard (X11 wählbar), Prüfsummen für Downloads (`SHA256SUMS`), Speichern bei SIGTERM/Strg+C, Menüeintrag mit Icons und AppStream-Daten, kleinere Laufzeit.

**0.43 – Sicherheit und Fehler.** Erstes Update des Plans 0.43–0.47 (zehn Zeitalter, Drohnen, große Städte), Protokoll 30.
- **Spieler-Identität:** geheimer Schlüssel pro Server statt der öffentlichen Id; gespeicherte Passwörter verschlüsselt (Windows: DPAPI).
- **Server-Schutz:** kleine Pakete vor dem Login, Passwort-Sperre pro IP, Grenze für halboffene Verbindungen, Spam-Bremse (mittel), Updater prüft Prüfsummen, Wiederherstellen atomar.
- **Clans:** Startlager nur für den ersten Clan, 1 Spieltag Wartezeit beim Gründen, verlassene Clans ruhen für frühere Mitglieder (später KI-Dorf).
- **Kampf:** keine Überfälle auf Clans ohne Spieler online, Türme schießen auf Kriegsgegner, Kampfmeldungen nur an den Clan, Soldaten greifen fremde Helden an (halber Schaden), Anzeige „Bedrohung“, Ruinen verlieren nur eine Ausbaustufe.
- **Arbeiter:** Trägerzahl nach echter Traglast, „kein Weg“-Sperre für alle Aufträge, neue Kategorie „Handwerk“, Träger-Auslastung im Dorfzentrum.
- **Texte und Tests:** Tasten in Wiki, Ladetipps und Tooltips folgen der Belegung, „Umschalt“ statt „Shift“; Testlauf ohne alte Worktrees und mit 75 % CPU.

**0.44 – Fundament und Einstieg.** Zweites Update des Plans 0.43–0.47, Protokoll 31.
- **Zeitalter:** Bedrohung, Bogenschützen bei Überfällen, Lagerzeit und Ausbaustufen 2/3 kommen aus `ages.json`; Zeile „Bedrohung“ im Dorfzentrum; nächstes Zeitalter im Baumenü ausgegraut.
- **Truppen:** Werte in `troops.json`; ausdrücklicher Angriffsbefehl auf fremde Helden.
- **Einstieg:** Aufgabenliste mit Tipps (`tasks.json`), Tastenleiste, Warnspalte links, die unter die Aufgabenliste rutscht.
- **Bedienung:** Ziffern wählen in Höhlen Waffen, im Baumenü Reiter, sonst Truppengruppen; Baumenü mit Gruppen; Forschungsfenster mit Reitern und Baum.
- **Tempo und Feierabend:** Spieltempo (F5/F6/F7) und Feierabend bei Nacht, beides im Dialog „Neue Welt“ einstellbar; Wegkosten in der Wegsuche, freie Arbeiter in der Nähe werden zuverlässiger gefunden.
- **Fehler:** Minen-Fels auf Client und Server mit derselben Höhe; Tempoleiste nicht mehr über Fenstertiteln; Testlauf meldet hängende Clients sofort (`[hang]`).

**0.45 – Zeitalter 1–6 und Wohnen.** Drittes Update des Plans 0.43–0.47, Protokoll 32, **neue Welt nötig** (alte Welten bleiben unverändert liegen).
- **Zeitalter:** Siedlung, Dorf, Handwerk, Eisenzeit, Ritterzeit, Gildenzeit und vorerst Industrie; Gebäude und Forschungen neu verteilt, Bevölkerungsgrenze pro Zeitalter und pro Welt (Standard 2000).
- **Wohnen:** Hütte → Haus → großes Haus (5/7/9 Plätze), Langhaus (14), Steinhaus (18), Hausbonus +10 % Arbeit, Bedürfnisse großer Häuser (Nahrungsvielfalt, Brunnen).
- **Wirtschaft:** Ziegelei, Weberei (Tuch, Tuchweste), Hämmer für Arbeiter in Betrieben, Handkarren (dreifache Last).
- **Militär:** Armbrustschütze, Ritter, Katapult, Burg; Held als Anführer mit Aura und den Befehlen Sammeln, Angriff, Halten.
- **Welt:** Höhlen in sechs Stufen nach Entfernung, mehr Höhlen auf großen Welten; Erz-Karte mit Kohle und Eisen, Gold erst nach Erkundung (gespeichert je Clan).
- **Sonst:** Held folgt dem Spieltempo, `troops.json` für Mods, Dialog „Neue Welt“ passt auch bei 125 % Oberfläche.

**0.46 – Zeitalter 7–10, Strom und Drohnen.** Viertes Update des Plans 0.43–0.47, Protokoll 33, **neue Welt nötig**.
- **Zeitalter:** Mechanik, Dampfzeit, Elektrozeit, Gnomen-Hochtechnik; Aufstiege und späte Forschungen kosten Zahnräder, Stahl und Leuchtspulen.
- **Wirtschaft:** Mechanikwerkstatt, Hochofen, Fabrik mit wählbarer Serie.
- **Strom:** späte Gebäude stehen ohne Strom still (Symbol, Warnung, Ursache); Kraftwerk; Reiter „Strom“ im Dorfzentrum; Dampfmaschine und Kraftwerk laufen nachts mit Vorrat.
- **Bergbau:** Bohrturm (Stein, Kohle, Eisen, spät Gold), endliche, einstellbare Vorkommen je Gebiet, Auffrischung im letzten Zeitalter.
- **Wohnen:** Mietshaus (30/40/50), Wohnblock (60/80/100), Strom als Bedürfnis; niemand geht mehr weiter als 200 m zum Schlafen.
- **Drohnen:** Drohnenhafen (4/6/8 Drohnen, 60/80/100 m) trägt, baut und repariert, Häfen geben Ware weiter; Arbeiterstufe 5 „Vernetzt“.
- **Militär:** Kanonenturm, Teslaturm, Kampfdrohne; Überfälle mit Panzerbanditen und Räuberdrohnen.
- **Endziel:** die Weltenuhr in fünf Abschnitten mit Feier, Statistik und dauerhaftem Bonus.

**0.47 – Große Städte.** Letztes Update des Plans 0.43–0.47, Protokoll 34, Welten aus 0.46 laden weiter (Weltformat 3).
- **Freie Kamera:** Forschung „Vogelschau“ (Gildenzeit): Die Kamera fliegt über das ganze eigene Gebiet (150 m um jedes eigene Gebäude), die Welt lädt um die Kamera.
- **Darstellung:** Grafikstufen Niedrig/Mittel/Hoch/Ultra, vereinfachte Gnome bis 400 m, kleine Gebäudeteile nur in der Nähe, Benchmark `--bench-city`.
- **Simulation:** Raumindex für die Zielsuche, rund 85 % weniger Speicherzuteilung je Tick. Kein eigener Thread: zu viele Stellen lesen den Zustand der Autorität direkt.
- **KI-Dorf:** Verlassene Clans werden nach der Ruhezeit zu KI-Dörfern (Mitläufer; Leicht/Mittel/Schwer bei „Neue Welt“); Beziehung, Handel, Geschenke, Bündnisse, angekündigte Angriffe, Hilfe für Verbündete.
- **Nachtrag 0.47.1:** Schwierigkeit der KI-Dörfer in der `server.json` (`aiVillages`) und im Web-Panel, gilt sofort; Gäste sehen Gnome bis 400 m wie der Host.

**0.48 – Neuer Look.** Protokoll bleibt 34, Weltformat 3.
- **Held gestalten:** Skin-Editor im Hauptmenü mit 18 Kostümen (Zauberer, Wikinger, Pirat, Quietscheente …), Reglern für Nase, Ohren, Mund, Bart, Hände, Füße usw.; alle auf dem Server sehen den Skin.
- **Held:** der Gnom aus dem Logo als eigenes Modell, trägt das aktuelle Werkzeug in der Hand.
- **Gebäude und Bäume:** 65 Gebäude und 5 Baumarten neu modelliert, Gebäudesymbole entstehen aus den 3D-Modellen.

**0.49 – Rundum besser.** Prüfung von 0.48 mit 178 Punkten und ihre Umsetzung, Protokoll 35, Weltformat 3 (Welten aus 0.47 und 0.48 laden weiter).
- **Sprache:** Deutsch und Englisch, je Spieler, auch auf Servern; Übersetzungen für Mods; `tools/LangTool` prüft, dass kein Text fehlt.
- **Spiel:** Der Held schlägt zurück und weicht aus, Höhlen werden erst entdeckt, kürzere Nacht, schnellerer Dorfstart, Weltenuhr mit Überfällen und Belohnung.
- **Mehrspieler:** Das Dorf gehört dem Host und seinem Clan, Spieler-Identität mit geheimem Schlüssel, Spiele im selben Netz, Wiederverbinden.
- **Auslieferung:** neuer Installer für Windows, ein Installationsskript für Linux, geprüfte Updates mit Warnung vor unverträglichen Welten, Fehlerbericht ohne persönliche Angaben.

**0.50 – Aufgeräumte Spielregeln.** Umbau ohne Änderung am Spiel, Protokoll bleibt 35, Weltformat 3.
- **Eigene Klassen** statt Teilen von `GameAuthority`: `DroneFleet`, `PortalNetwork`, `VillageAi`, `ModScripts`, `ChatDesk`, `BoatFleet`, `FishingFleet`; was sie vom Rest brauchen, steht in je einer kleinen Schnittstelle (`I…Host`).
- **Bleibt drin:** Aufträge und Transport, Forschung, Diplomatie, Einheiten und Kampf, dazu Schiffsbefehle, Einsteigen und Häfen; dort wäre die Schnittstelle zu groß.
- **Vergleichstests** (`drones50`, `portals50`, `ai50`, `scripts50`, `chatcmd50`, `boats50`, `fishing50`): Prüfsumme über Nachrichten und Zustand eines festen Ablaufs, aufgenommen mit dem Code von 0.49.

**0.54 – Aufgeräumte Oberfläche.** Warmes Aussehen, weniger Text, Ereignisse oben in der Mitte, Inventar fest rechts, fertige Arbeiterregeln. Zusammen mit 0.53 veröffentlicht. Protokoll 39, Weltformat 3.

**0.53 – Soldaten räumen Höhlen.** Siegchance vorab, Verluste und Verwundete, die Schatztruhe wird zum Dorfzentrum getragen. Der Held bleibt vorerst draußen. Protokoll 39, Weltformat 3.

**0.52.1 – Fehler und Ausbaustufen.** Langhaus und Steinhaus mit drei Stufen, ein Dorfzentrum je Zeitalter, Durst der Arbeiter, viele Fehler aus dem Spieltest, Protokoll 38, Weltformat 3.

**0.52 – Armbrust und Handelsschiffe.** Der Held schießt mit der Armbrust, Schiffe fahren Handelsfahrten zu Siedlungen, Protokoll 37, Weltformat 3.


**0.51 – Reste der Prüfung.** Einzelabgleich der 178 Funde aus 0.48 mit dem Code, Protokoll 36, Weltformat 3.
- **Feierabend:** Nacht vorspulen, Feierabend je Dorf im laufenden Spiel; dazu Gold als Rohstoff für Leuchtspulen, Handel und Weltenuhr, eigene Klänge für Maschinen und Tiere, Rückfragen beim Clanwechsel.
- **Vom Spieler entschieden:** Rechtsklick aufs Lager öffnet weiter nur das Fenster, Erz bleibt überall in der Nähe; Schiffshandel ist zurückgestellt.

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
   Förderbänder, Greifer und Sortierer (Stufe 25) wurden in 0.12 bewusst entfernt: Von Hand verlegte
   Bänder sind zu viel Einzelarbeit für ein Spiel im Stil von Age of Empires; Waren tragen künftig die
   Arbeiter. Alte Spielstände laden weiter (die Bänder entfallen ohne Erstattung, Gegenstände darauf
   gehen verloren). Aus demselben Grund kommen Rohre und Tanks (Stufe 26) nicht als von Hand verlegte
   Netze. Strom bleibt für später: Strommasten verbinden sich selbst mit allem im Umkreis von 8 m,
   Leitungen werden nicht verlegt.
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
   - **Stufe 31, Stand 0.12 (Auftragsbörse):** Die Auftragsbörse beim Host/Server verteilt untätige
     Arbeiter (Warteschlange, alle 0,5 s höchstens 64 Arbeiter, sonst nach 4–9 s erneut) auf offene
     Aufträge: Baustellen, Arbeitsplätze („workerSlots“, Verhalten der Betriebe per `RegisterWorkplace`),
     Beutel und Ausgaben von Betrieben ins Lager, dringende Zutaten („inputs“ unter halbvoll) aus dem
     Dorflager oder aus Ausgaben anderer Betriebe (bis 80 m Weg), Holz und Stein um das nächste Lager.
     Bewertung nach Vorrang der Kategorie (im Dorfzentrum: Holz, Stein, Nahrung, Bauen, Transport je
     Aus/Niedrig/Normal/Hoch), Dringlichkeit, Entfernung und Zahl der Arbeiter in der Kategorie. Befehle
     des Spielers gehen vor (bis der Auftrag endet). Lagerplatz je Rohstoff (Dorfzentrum 200, Lager +100,
     Nahrung 1000/+500, Daten in `buildings.json`); bei vollem Lager ruhen Sammler, Träger und Betriebe und
     prüfen erst nach zufälligen 3–8 Minuten Spielzeit wieder. Sammler bleiben 14 m um ihren Sammelpunkt.
   - **Stufe 31, Stand 0.30 (Intelligenzstufen 0–2, Konzept 8.4):** Die Stufen 0–2 sind jetzt echt und bilden mit
     den Stufen 3–4 aus 0.17 eine Leiter 0–4. **Stufe 0 – Befehlsempfänger:** ein Befehl wird einmal ausgeführt (eine
     Ladung sammeln oder vom Haufen tragen, die befohlene Baustelle bauen), danach wartet der Arbeiter; die
     Auftragsbörse holt ihn nie. **Stufe 1 – Wiederholung:** Befehle werden im Arbeitsbereich wiederholt (weiter
     sammeln um den Sammelpunkt, nächste Baustelle in der Nähe, am Arbeitsplatz bleiben), aber keine Auftragsbörse.
     **Stufe 2 – Aufgabenwahl:** die Auftragsbörse von 0.12. Neue Weltoption „Arbeiter“ in „Neue Welt“ (Stufe 2
     Standard, Stufe 1 oder 0 als Herausforderung; `WorldConfig.WorkerStart`, ältere Welten = Stufe 2, nichts wird
     schlechter). Im Skillbaum „Führung“ (ab 0.36 Dorfforschung im Dorfzentrum) zwei neue Knoten **Gewohnheit** (Stufe 1) und **Selbstständige Arbeiter**
     (Stufe 2); jeder Intelligenz-Knoten braucht die Stufe darunter und ist „nicht nötig“, wenn die Welt schon so hoch
     beginnt. Fällt das Dorf unter Stufe 2 (Skills zurückgesetzt), behalten Arbeiter ihre automatische Arbeit als
     eigenen Auftrag. **„Selbstständigkeit“** in der Arbeiterleiste hält ausgewählte Arbeiter niedriger („Nur Befehle“,
     „Wiederholen“, „Selbst wählen“) oder gibt sie frei („Wie das Dorf“), z. B. als Reserve, die die Auftragsbörse nie
     wegholt; gehaltene Arbeiter kommen nicht in Trupps. Das Dorfzentrum zeigt Stufe, Bedeutung und (Tooltip) Start der
     Welt und den Weg zur nächsten Stufe; die Arbeiterleiste zeigt die Stufe des Arbeiters. Gespeichert (`Unit.Mind`
     in `units.json`, Start und Stufe mit den Regeln in `village.json`), im Mehrspieler über `WorkerMindCommand`,
     `UnitUpsertEvent` und `WorkerRulesEvent` abgeglichen, der Server prüft Team und Leiter.
   - **0.12 – Forschung und Zeitalter** (Stufe 37, vorgezogen): Technologiebaum, Zeitalter schalten Gebäude
     und Einheiten frei, Forschung läuft in Gebäuden.
     *Stand 0.12 (Stufe 37):* Zeitalter Siedlung → Dorf → Handwerk → Industrie als Meilensteine
     (`data/ages.json`: Kosten aus dem Dorflager, Dauer, nötige Forschungen und Gebäude, Aufstieg im
     Dorfzentrum) und ein Technologiegraph (`data/techs.json`: Bereich aus den sechs Forschungsbereichen,
     Zeitalter, Forschungsgebäude wie Dorfzentrum, Schule oder Ofen, Kosten, Dauer, Voraussetzungen mit
     Kreisprüfung, Wirkungen als Modifikatoren, Freischalten von Gebäuden und Rezepten), beides per Mod
     ladbar. Warteschlange pro Gebäude, Abbrechen erstattet; gespeichert, im Snapshot und per Ereignis
     im Mehrspieler abgeglichen, der Server prüft alles. Gebäude haben ein Zeitalter (gesperrt im
     Baumenü ausgegraut, vom Server abgelehnt); neue **Schule** als Forschungsgebäude. Forschungsfenster
     (Taste T), Aufstiegs-Ankündigung, Zeitalter in der Rohstoffleiste. Wirkungen: Tragekraft, Sammel-
     und Lauftempo der Arbeiter, Bautempo, Forschungstempo, Lagerkapazität
     (Schlüssel für die Lagergrenzen). Noch offen: Einheiten-Freischaltungen (es gibt nur Arbeiter),
     Forschungsstufen pro Bereich, Forschung pro Spieler statt pro Team (Konzept 10.4).
     *Stand 0.15 (Stufe 37):* Forschung auf Gebäude verteilt, jedes mit eigener Seite und Warteschlange im
     Forschungsfenster (Reiter): **Dorfzentrum** (Zeitalter, Verwaltung, Lager), **Schule** (Arbeiter: Tragen,
     Laufen, Sammeln, Bauen, Werkzeugpflege), neue **Kaserne** (Dorf: Wachtürme, Palisaden, Waffen des Helden)
     und neues **Labor** (Handwerk: Mühle, Säge, Ofen, Dampfkraft). 26 Forschungen über vier Zeitalter mit neuen
     Wirkungen (Ausbildungstempo, Arbeitstempo der Betriebe, Werkzeug-Haltbarkeit, Reichweite und Schaden der
     Türme, Haltbarkeit der Mauern, Schaden des Helden); jeder Aufstieg ist ein großer Schritt (5, 5, 10 Minuten)
     mit Meilenstein-Bonus. Kosten nur aus Rohholz, Stein und Nahrung; zuerst aus dem Dorflager, der Rest aus dem
     Inventar des Spielers (Kostenzeile „Lager … + Held …“). Fehler behoben: „+25 % Lagerkapazität“ erhöhte
     scheinbar den Inhalt statt der Grenze (die Anzeigen rechneten den Bonus nicht ein); der Text nennt jetzt alle
     Lager, der Tooltip zeigt vorher/nachher.
     *Stand 0.12 (Stufe 32, Landwirtschaft und Forst):* wenige Nahrungsarten – Äpfel, Getreide → Brot,
     Fisch, Jagdfleisch. **Feld** (4×4): der Bauer sät, das Korn wächst sichtbar in Stufen (gesät, keimt,
     wächst, reif, 4 Spielminuten), dann erntet er 10 Getreide ins Lager des Felds. **Mühle** (3×3, Flügel
     drehen sich beim Arbeiten): 2 Getreide → 1 Brot. **Fischerhütte** (muss am Wasser stehen): der Fischer
     angelt am Ufer und bringt Fisch heim; **Jagdhütte**: der Jäger streift 12–24 m umher und bringt
     Jagdfleisch; beide mit begrenztem Bestand im Umkreis, der langsam nachwächst. **Sammlerhütte**: pflückt
     Äpfel von Laubbäumen, ohne sie zu fällen (ein Baum trägt nach 5 min wieder). **Förster** (Reiter Dorf):
     pflanzt Setzlinge auf gefällte Baumstellen im Umkreis von 12 m; nach 5 Spielminuten steht dort wieder
     ein Baum (über die Weltänderungen gespeichert und synchron). Erträge landen im Lager des Gebäudes,
     Träger der Auftragsbörse bringen sie ins Dorflager (dort wird Essbares zu Nahrung). Gearbeitet wird nur
     mit angestellten Arbeitern (`workerSlots`). Kiefernsamen fallen nicht mehr.
   - **0.13 – Bauablauf und Dorfarbeit** (Ausbau der Stufen 20–22, 31, 32, 37, Gelände zu Stufe 3): Bau startet beim Platzieren,
     Held baut mit Animation, Baubalken über Baustellen, untätige Arbeiter helfen sofort, ferne Plätze: Held läuft hin;
     Baumenü nach Zeitaltern; Bretter als Baukosten; keine Gegenstände in Arbeitsgebäude; Werkzeug-Haltbarkeit mit
     Werkzeugfächern der Arbeiter; Mine mit verborgenen Arbeitern; Brunnen und Wasservorrat (Trinken am Dorfzentrum);
     Forschung nur im Dorfzentrum; Entnehmen aus dem Lager; Förster mit Setzlingen aus dem Lager, verschiebbare
     Arbeitsbereiche, Pflanzen durch den Helden, Stümpfe verschwinden; Feldpflege; Held arbeitet in Betrieben mit;
     Ziel-Linien markierter Gnome; Karte (M), freie Kamera (Z); Terrassen-Gebirge; eigene Mauszeiger. Protokoll 9.
   - **Danach:** Gegner und Kampf (33), Verteidigung (34), Tierhaltung (32),
     Höhlen/Dungeons mit Bossen und Runen (40–41, 35–36).
   - **Später:** Netze über Chunk-Grenzen, Hintergrundsimulation (27–28); Rohre, Pumpen, Tanks (26)
     höchstens als Gebäude ohne von Hand verlegte Leitungen. (0.20: 26 und 27 gestrichen; 0.30: Stufe 28 abgeschlossen –
     ferne Maschinen, Stationen, Stromnetze und Arbeiter in Mühle/Mine laufen grob mit gleichem Ergebnis, siehe
     docs/PERFORMANCE.md „0.30 – Simulationsstufen S1/S2“.)

## Versionen

| Version | Inhalt | Stufen |
|---|---|---|
| 0.14.0 | Gegner (Weltoption Aus/Friedlich/Normal/Stark): Wolfsrudel, Banditenlager und Raubzüge, Kampf für Held und Arbeiter, Waffen (Holzkeule, Speer), Alarm; Verteidigung: Holzpalisade als gezogene Linie, Tor, Wachturm mit Schützen, Gebäude-Lebenspunkte und Reparatur; Lebensleiste über den Helden, Todesanimation mit Todessound für Arbeiter und Held; Tierhaltung (Weide, Hühnerstall, Hirte, Wolle, Eier, Fleisch); Rampen graben auf Plateaus; Protokoll 10 | 32, 33, 34 |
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
| 0.12.0 | Auftragsbörse, Lagerplatz je Rohstoff, Nahrungskette (Feld, Mühle, Fischer, Jäger, Sammler, Förster), Forschung und Zeitalter, 10.000 Gnome mit grober Fernsimulation, Förderbänder entfernt | 31, 32, 37 |
| 0.13.0 | Bauablauf mit Hammer, Baubalken und Hilfe untätiger Arbeiter, Platzieren aus der Ferne, Werkzeug-Haltbarkeit, Mine, Brunnen und Wasservorrat, Förster mit Setzlingen und Arbeitsbereichen, Feldpflege, Held arbeitet mit, Ziel-Linien, Karte, freie Kamera, Terrassen-Gebirge, eigene Mauszeiger | Ausbau 20–22, 31, 32, 37 |
| 0.8.0 | Eventbus mit Weltstatistik, Wegweiser als erstes Objekt, Daten-Mods aus `mods/` (Beispiel-Mod, Prüfung im Mehrspieler), Ebenen −1/0/+1 mit Holzplattform und Holztreppe und Ausblenden oberer Ebenen, Tag-Nacht-Zyklus mit Uhr, Wetter (Klar, Bewölkt, Nebel, Regen, Gewitter) | 5, 11, 29 |
| 0.7.0 | Bauen (Taste B) mit Vorschau, Drehen und Abreißen, Kiste mit Lager-Oberfläche, Werkbank und Lagerfeuer als Stationen mit eigenen Rezepten, Bratapfel und geröstete Kiefernsamen, Lagerfeuer-Licht | 20, 21, 22 |
| 0.6.0 | Herstellen von Hand (Taste C, Warteschlange, Stein- und Feuersteinwerkzeuge, Bretter), Hunger, Durst und Leben mit Anzeige, Essen (Rechtsklick) und Trinken (Linksklick auf Wasser), Nahrung von Bäumen, Debug-Fenster (F2), Neigen ohne Standardtaste | 18, 19 |
| 0.5.0 | Mehrspieler: Hauptmenü Einzel-/Mehrspieler, Serverliste, „Für Mitspieler öffnen“, Dedicated Server, Regeln beim Host/Server (Abbau, Beutel, Inventar), andere Spieler mit Farbe, Namen und Glättung, Spielerliste (Tab), Spielstand pro Mitspieler, automatischer Mehrspieler-Test | 12–16 |
