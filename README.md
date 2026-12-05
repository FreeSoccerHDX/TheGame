# Modulare Sandbox – Prototyp 0.11

Spielbarer Ausschnitt zu **Konzeptstand 2.0**: eine prozedural erzeugte Welt mit Top-Down-Kamera, durch die
eine Spielfigur läuft, rennt und schwimmt, Bäume fällt, Felsen abbaut und die Beute in einem Slot-Inventar
sammelt, daraus Werkzeuge herstellt, isst und trinkt, Kisten, Werkbank und Lagerfeuer baut – allein oder mit anderen im Netzwerk. Godot 4.7 mit C# (K41).

## Kurzabriss

**Stand: 42 / 50 Stufen** · Version 0.17.0 · ausführlich in [docs/ROADMAP.md](docs/ROADMAP.md), Konzept in
[docs/konzept/](docs/konzept/Technisches_Spielkonzept_v2.0.md)

| | |
|---|---|
| **Fertig** | Welt, Gelände-Streaming, Kamera, Spielstände (0.1) · Spielfigur (0.2) · Abbauen und Inventar (0.3) · Optionen, Tastenbelegung, Musik und Sounds, Hervorhebung, Kronen ausblenden, ferne Bäume, Update-Knopf (0.4) · Mehrspieler: Host, Dedicated Server, Serverliste, Wiederbeitritt (0.5) · Herstellen von Hand, Hunger, Durst und Leben, Debug-Fenster (0.6) · Bauen mit Vorschau, Kiste mit Lager, Werkbank, Lagerfeuer (0.7) · Eventbus und Daten-Mods, Ebenen mit Plattform und Treppe, Tag und Nacht, Wetter (0.8) · Keller, Ofen und Säge, Strom, Förderbänder und Greifer (0.9; Keller in 0.10, Förderbänder in 0.12 wieder entfernt) · Stationsfenster mit eigener Fertigung, Baumenü mit Reitern, Fundamente am Hang, Springen, UI passt sich der Fenstergröße an (0.10) · Wegfindung, Dorfzentrum mit Dorflager, Baustellen, Arbeiter-Gnome mit Befehlen (0.11) · Feld, Mühle, Fischer, Jäger, Sammler und Förster, Auftragsbörse mit Lagergrenzen, Forschung und Zeitalter (0.12) · Bauablauf mit Hammer und Baubalken, Werkzeug-Haltbarkeit, Mine, Brunnen und Wasservorrat, Förster mit Setzlingen und Arbeitsbereichen, Feldpflege, Held arbeitet mit, Ziel-Linien, Karte (M), freie Kamera (Z), Terrassen-Gebirge, eigene Mauszeiger (0.13) · Gegner, Kampf, Palisaden, Tore, Wachtürme, Tierhaltung, Rampen graben, Todesanimation (0.14) · Gebäude-Ausbau, Spieler- und Dorfgebäude, Nahrung als Gegenstände, Werkzeugmacher, Nachfrage-Logik, Forschungsgebäude, Leistungs-Profiler (0.15) · Strommasten und Industrie, Attribute und Runen, Heldenstufen, Skillbäume, Ausrüstung, Höhlen und Bosse (0.16) · Intelligenzstufen 3–4, NPC-Fraktionen und Siedlungen, Ereignisse und Ereignisketten, Kontaktschatten und Mondschatten (0.17) |
| **Als Nächstes** | Modding: Mod-Manager mit Abhängigkeiten (Stufe 44), Asset-Pakete (45), Skript-API (46). Jede Stufe wird von Anfang an im Mehrspieler getestet (`tools/mp_test.ps1`). |
| **Danach** | Modding, Skalierung und Release |
| **Später** | Agenten und Kampf · Runen · Forschung und RPG · Dungeons · Modding · Skalierung und Release |

Bilder: `docs/spielfigur.png` (Figur und Welt), `docs/abbauen.png` (Abbauen und Inventar), `docs/icons_preview.png` (Icons).

## Was schon geht

| Bereich | Stand |
|---|---|
| Hauptmenü | Läuft über einer Demo-Welt mit kreisender Kamera. Oben nur **Einzelspieler**, **Mehrspieler**, Optionen, Beenden; „Nach Updates suchen“ unten neben der Version. Einzelspieler: Weiterspielen (zuletzt gespielte Welt), Neue Welt, Zurück – daneben die Liste der Welten. Mehrspieler: Server hinzufügen, Direkt verbinden, Zurück – daneben die Serverliste (0.13). |
| Mehrspieler (12–16) | **Serverliste**: Server hinzufügen, bearbeiten/umbenennen, entfernen, „Direkt verbinden“; Spielername. **Für Mitspieler öffnen** im Pausemenü macht die eigene Welt zum Host (Port 7777, einstellbar; Windows fragt beim ersten Mal nach der Firewall). **Dedicated Server** ohne Bild (`--server`). Die Welt gehört dem Host/Server: Abbauen, Beutel und Inventar laufen über dessen Regeln (Reichweite, Werkzeug, Schlagtempo werden geprüft). Andere Spieler erscheinen als Figur in ihrer Farbe mit Namen, flüssig interpoliert und hinter Bäumen als Silhouette. **Tab** zeigt die Spielerliste mit Ping. Mitspieler werden im Spielstand des Hosts unter `players/<Id>.json` gespeichert und stehen beim Wiederkommen mit ihrem Inventar dort, wo sie gegangen sind. Details: [docs/MULTIPLAYER.md](docs/MULTIPLAYER.md). |
| Neue Welt | Name, Seed (Zahl oder Text, leer = zufällig), Größe Klein/Mittel/Groß/Riesig (10.000² bis 100.000² Zellen) oder Breite und Höhe getrennt (K36). **Bedürfnisse:** „Hunger und Durst“ an/aus (Standard aus; ältere Welten behalten sie an). |
| Welten und Server (0.13) | Die Spielstände stehen direkt im Einzelspieler-Menü als Liste (Name, zuletzt gespielt, Seed, Größe, Spielzeit). **Ein Klick** zeigt die Details: kleine Karte um die Spielfigur, Spieltag, Version, Speicherplatz, Ordner; **Umbenennen** (nur der Anzeigename, Spielstand bleibt ladbar), **Spielen**, **Löschen** (mit Bestätigung), **Ordner öffnen**. **Doppelklick** oder Enter spielt. Im Mehrspieler-Menü ebenso die Serverliste: Details mit Name und Adresse zum Ändern, zuletzt verbunden, Welt, Spieleranzahl und Version beim letzten Besuch; Verbinden, Entfernen; Doppelklick verbindet. |
| Welt | Kontinente, Ozean am Weltrand (K48), Seen, Hügel, Gebirge, Klima (Norden kälter) und 8 Bodenarten. Bäume (Nadel/Laub) und Felsen; in der Ferne als vereinfachte Modelle, Sichtweite einstellbar. |
| Technik | Chunks 32×32, Quadtree-LOD (1–16 m Raster, Skirts gegen Risse), Hintergrund-Threads, Floating Origin in 256-m-Schritten, Wasser mit Tiefenfarbe und Uferschaum. |
| Spielfigur | Low-Poly-Figur mit prozeduraler Animation. Gehen 4,2 m/s, Rennen 7,6 m/s, Hänge über ca. 48° sperren, Baumstämme und Felsen sind Hindernisse, ab 1,35 m Wassertiefe wird geschwommen. Unter Baumkronen werden die Kronen um die Figur herum ausgeblendet (nah gezoomt), hinter Hügeln bleibt sie als Silhouette sichtbar. |
| Steuerung (K22) | **Rechtsklick** läuft dorthin (halten = folgen), **Linksklick** auf Baum/Fels läuft hin und baut ab, bis er leer ist, Linksklick auf einen Beutel hebt ihn auf. WASD läuft und bricht ab. Die Figur blickt in Laufrichtung, beim Abbauen zum Ziel. |
| Wegfindung (30) | Jedes Klickziel (Boden, Baum, Fels, Beutel, Gebäude, Wasser) wird über einen gefundenen Weg erreicht: um Bäume, Felsen, Gebäude, tiefes Wasser und zu steile Hänge herum, über Treppen auf Plattformen (Klick auf eine Plattform läuft die Treppe hinauf). Der Weg wird geglättet; steht plötzlich etwas im Weg (z. B. ein neues Gebäude eines Mitspielers), sucht die Figur neu. Ohne Weg läuft sie so nah wie möglich heran („Kein Weg gefunden“). Kleine Punkte zeigen den Weg (Optionen → Spiel → Steuerung → „Wegpunkte anzeigen“). WASD steuert weiter direkt und bricht den Weg ab. |
| Arbeiter (31) | Kleine **Arbeiter-Gnome** (etwa 70 % der Heldengröße, Zipfelmütze in Teamfarbe, weißer Bart, Werkzeug passend zur Arbeit: Axt, Spitzhacke, Hammer, Korb; Ladung als Bündel auf dem Rücken). **Auswahl**: Linksklick auf einen Arbeiter, Rahmen ziehen auf freiem Boden (Umschalt fügt hinzu), Esc oder Klick auf freien Boden wählt ab; ausgewählte Arbeiter haben einen Ring, ein kleines Feld zeigt Anzahl, Aufgaben und Ladung. **Befehle per Rechtsklick**: Baum/Fels = fällen/abbauen (bis 10 tragen, zum nächsten Lager bringen, zum nächsten Baum/Fels der Art zurück), Baustelle = bauen, Beutel = zum Lager tragen, Boden = hinlaufen (verteilt). Untätige Arbeiter tragen ein „Zz“; Taste **.** oder der Knopf „Untätige Arbeiter“ wählt den nächsten und schwenkt die Kamera zu ihm; sobald der Held sich bewegt (oder mit Leertaste bzw. **H**), folgt sie wieder dem Helden. Ohne Auswahl steuert sich der Held wie bisher. Arbeiter laufen beim Host/Server mit der Wegfindung, werden gespeichert und im Mehrspieler bei allen gezeigt (auch nach spätem Beitritt). |
| Hervorhebung | Was unter der Maus liegt, bekommt einen hellen Umriss (rötlich, wenn das Werkzeug fehlt) und eine Info mit den verbleibenden Schlägen und dem Ertrag (z. B. „6/6 Schläge · ergibt 6–12 Holz, 2–4 Äste“). Das Ziel nach dem Klick leuchtet türkis mit Ring am Boden und kurzem Puls als Bestätigung. |
| Abbauen (6.8) | Jeder Baum und Fels ist ein Rohstoff-Knoten mit fester ID. Bäume brauchen eine Axt, Felsen eine Spitzhacke. Ein Schlag = eine Einheit. Gefällte Bäume kippen um, lassen einen Stumpf und wachsen nie nach (K18). Felsen schrumpfen, regenerieren langsam und verschwinden endgültig, wenn sie leer sind (K17). |
| Inventar (6.7, E20) | 24 Slots, Fenster mit **E**: Ziehen verschiebt/vereint/tauscht, Rechtsklick teilt, „Sortieren“, Tooltip. Aus dem Fenster ziehen legt den Stapel vor die Figur. Was nicht mehr passt, landet in einem Beutel am Boden. Beutel in 1,3 m Nähe werden automatisch aufgesammelt, weiter weg per Linksklick. |
| Herstellen (6.2, K34) | Fenster mit **C**: Rezepte für Bretter, Äste, Steinaxt, Steinspitzhacke, Feuersteinaxt und -spitzhacke (1,5-mal so schnell). Menge wählen, Warteschlange mit bis zu 8 Aufträgen, Fortschritt und Abbrechen. Von Hand dauert es doppelt so lange wie später an Maschinen. Zutaten werden erst genommen, wenn ein Stück fertig ist. Rezepte als Daten in `data/recipes.json`. |
| Hunger, Durst, Leben (7.3) | Anzeige unten links. Sättigung ist in 75 min leer, Wasser in 80 min (0.13, vorher 45). Unter 25 kein Rennen, bei 0 langsamer. Leben sinkt, wenn Essen oder Wasser leer sind, und erholt sich, wenn beides über 50 ist; noch kein Tod (Leben bleibt bei 1, „geschwächt“). **Essen** per Rechts- oder Doppelklick im Inventar (Äpfel von Laubbäumen, Trockenfleisch im Startgepäck; seit 0.12 auch Brot, Fisch und Jagdfleisch), **Trinken** per Linksklick auf Wasser (+25). Seit 0.11 eine Einstellung pro Welt: ist sie aus, bleiben Sättigung und Wasser voll und die Anzeige zeigt nur das Leben. |
| Bauen (20–22) | **B** öffnet das Baumenü mit Reitern nach Kategorien (Lager, Handwerk, Produktion, Energie, Ebenen; Mod-Gebäude ohne Kategorie unter „Sonstiges“, der zuletzt gewählte Reiter bleibt): Kiste (6 Bretter), Werkbank (8 Bretter, 4 Äste, 2 Stein), Lagerfeuer (6 Stein, 4 Äste, 2 Holz). Vorschau im 1-m-Raster, grün = frei, rot = blockiert (zu weit, Wasser, zu steil, belegt); **R** dreht, Linksklick baut und beendet den Baumodus; mit gedrückter **Umschalt**-Taste bleibt das Gebäude gewählt, so baut man mehrere hintereinander (wie in Age of Empires). Rechtsklick beendet. „Abreißen“ gibt alle Materialien zurück, der Kisteninhalt fällt als Beutel heraus. Gebäude sind Hindernisse. Linksklick auf ein Gebäude läuft hin und öffnet es: **Kiste** mit 12 Plätzen neben dem Inventar (Klick nimmt, Rechtsklick die Hälfte, Ziehen, Shift+Klick im Inventar legt hinein), **Werkbank** und **Lagerfeuer** schalten Rezepte im Herstellen-Fenster frei (Bretter und Steinwerkzeuge doppelt so schnell, Bratapfel, geröstete Kiefernsamen). Das Lagerfeuer leuchtet nachts. |
| Ebenen (11) | Ebenen 0 und +1. **Holzplattform** (2×2, 4 Bretter, 1 Holz) steht auf Ebene +1 (2,6 m), die **Holztreppe** (2 Bretter, 1 Holz) führt hinauf; auf Plattformen lassen sich weitere Gebäude bauen. Die Bau-Ebene ergibt sich von selbst: wer auf einer Plattform steht, baut auf Ebene +1, sonst auf dem Boden. Wer unter einer Plattform steht, sieht sie durchscheinend. (Keller und die Ebenen-Ansicht mit Bild↑/Bild↓ wurden in 0.10 wieder entfernt.) |
| Maschinen (23) | **Ofen** (20 Stein) brennt mit Holz, Ästen, Brettern oder Holzkohle Holzkohle und Steinziegel; **Säge** (6 Bretter, 2 Äste) schneidet 1 Holz in 6 Bretter. Maschinen arbeiten selbst weiter, auch wenn niemand daneben steht. Fenster mit Eingabe, Brennstoff, Ausgabe, Fortschritt und Rezeptwahl; Shift+Klick im Inventar legt hinein. |
| Strom (24) | **Wasserrad** (20 kW, muss ins Wasser ragen), **Holzgenerator** (30 kW, verbrennt Holz/Bretter/Äste), **Strommast** (verbindet alles im Umkreis von 8 m, Kabel sichtbar) und **Elektrische Lampe** (2 kW). Reicht der Strom nicht, bekommen alle Verbraucher anteilig weniger; der Hover zeigt „Netz: 30/2 kW (100 %)“. |
| Dorf (31, 0.11) | **Dorflager:** Jedes Team hat ein gemeinsames Lager; die **Rohstoffleiste** oben zeigt Holz, Stein, Nahrung, Bretter und „Arbeiter x / y“ („Alle ▾“ und der Tooltip listen alles). Essbares wird beim Einlagern zu **Nahrung** (so viele Punkte wie sein Sättigungswert, ein Apfel = 12). **Dorfzentrum** (4×4): steht in jeder neuen Welt (und in alten Spielständen nach dem Laden) nahe am Startpunkt; Klick öffnet sein Fenster mit dem Dorflager, „Alles einlagern“ (Rohstoffe und Essen aus dem Inventar, Werkzeuge bleiben) und „Arbeiter ausbilden“ (50 Nahrung, 12 s, Warteschlange mit Abbrechen). Wohnraum: 5 je Dorfzentrum, 5 je **Haus** (2×2, 15 Holz). **Lager** (2×2, 10 Holz) ist eine weitere Abgabestelle. **Baustellen:** Neue Gebäude kosten zuerst aus dem Dorflager, den Rest aus dem Inventar, und stehen dann als Gerüst da, das noch nicht funktioniert; Linksklick auf die Baustelle lässt die Figur daran bauen (1 Sekunde Arbeit pro Sekunde, Bauzeit je Gebäude in `data/buildings.json`, z. B. Lager 15 s), Arbeiter helfen ebenso. Abreißen einer Baustelle gibt alles ins Dorflager zurück. Gespeichert in `entities/village.json`, im Mehrspieler für alle gleich. |
| Forschung und Zeitalter (37, 0.12) | Vier **Zeitalter** – Siedlung, Dorf, Handwerk, Industrie – im Stil von Age of Empires; das aktuelle steht in der Rohstoffleiste. Der Knopf **„Forschung“** im Fenster des Dorfzentrums öffnet das **Forschungsfenster**: pro Zeitalter eine Zeile mit dem Aufstieg (Kosten aus dem Dorflager, Dauer, Voraussetzungen, „Aufsteigen“) und den Forschungen als Karten (Bereich, Wirkung, Kosten, Dauer, Forschungsgebäude, Zustand gesperrt/verfügbar/in Forschung/erforscht, „Erforschen“/„Abbrechen“ mit voller Erstattung), darunter die Warteschlange mit Fortschritt. Jedes Gebäude forscht an einer Sache, bis zu 5 warten. Gebäude brauchen ihr Zeitalter (Dorf: Werkbank, Lagerfeuer, Ebenen, **Schule**; Handwerk: Ofen, Säge; Industrie: Strom) und sind bis dahin im Baumenü ausgegraut („Benötigt: Zeitalter Dorf“). Forschungen wirken über Modifikatoren: Tragekraft, Sammel- und Laufgeschwindigkeit der Arbeiter, Baugeschwindigkeit, Lagerkapazität, Forschungsgeschwindigkeit. Ein neues Zeitalter wird groß angekündigt. Daten in `data/ages.json` und `data/techs.json` (auch per Mod), gespeichert in `entities/tech.json`, im Mehrspieler für alle gleich. |
| Auftragsbörse (31, 0.12) | **Arbeiter suchen sich selbst Arbeit:** Untätige Arbeiter (nach ein paar Sekunden, damit man sie noch selbst einteilen kann) übernehmen offene Aufträge – Baustellen bauen, Arbeitsplätze in Betrieben besetzen, Beutel und Waren zum Lager tragen, dringend gebrauchte Zutaten aus dem Lager oder direkt aus anderen Betrieben in Produktionsgebäude bringen (nur wenn der Weg nicht zu weit ist), Holz und Stein rund um das nächste Lager sammeln. Im **Dorfzentrum** stellt „Arbeitsverteilung“ für Holz, Stein, Nahrung, Bauen und Transport den Vorrang ein (Aus, Niedrig, Normal, Hoch; Klick schaltet weiter) und zeigt, wie viele Arbeiter gerade was tun. Eigene Befehle gehen vor und gelten, bis der Auftrag fertig ist. Sammler bleiben im Umkreis von 14 m um ihren Sammelpunkt (den zuerst angeklickten Baum/Fels) und bringen alles zum nächsten Lager. **Lagerplatz ist begrenzt:** je Rohstoff 200 durch das Dorfzentrum (Nahrung 1000 Punkte), jedes fertige Lager +100 (Nahrung +500), einstellbar in `data/buildings.json` (`storageCap`, `foodStorageCap`). Die Rohstoffleiste zeigt „Menge/Platz“ (gelb ab 90 %, rot wenn voll), das Fenster von Dorfzentrum und Lager ebenso. Ist das Lager für ihre Ware voll, setzen sich Sammler, Träger und Betriebe hin und **ruhen sich aus** (Sitzen mit „Zz“) und schauen erst nach zufälligen 3–8 Minuten Spielzeit wieder nach – sie laufen nicht los, sobald ein einziges Stück fehlt. Alles läuft beim Host/Server und ist im Mehrspieler für alle gleich. |
| Nahrung und Forst (32, 0.12) | Wenige Nahrungsarten: **Äpfel**, **Getreide → Brot**, **Fisch**, **Jagdfleisch** (Reiter „Nahrung“ im Baumenü). **Feld** (4×4, 10 Holz): der Bauer sät, das Korn wächst sichtbar in Stufen bis zur goldenen Ähre (4 Spielminuten), dann erntet er 10 Getreide. **Mühle** (3×3, 30 Holz, 20 Stein): der Müller macht aus 2 Getreide 1 Brot, die Flügel drehen sich dabei. **Fischerhütte** (2×2, nur am Wasser): der Fischer angelt am Ufer. **Jagdhütte**: der Jäger streift durch die Umgebung. Fische und Wild im Umkreis sind begrenzt und wachsen langsam nach. **Sammlerhütte**: pflückt Äpfel von Laubbäumen im Umkreis, ohne sie zu fällen. **Förster** (Reiter Dorf): pflanzt Setzlinge, wo im Umkreis von 12 m Bäume gefällt wurden; sie wachsen in 5 Spielminuten zu neuen Bäumen. Jedes Gebäude arbeitet nur, wenn die Jobtafel (Priorität „Nahrung“) einen freien Arbeiter dort anstellt; Erträge kommen ins Lager des Gebäudes, Träger (Priorität „Transport“) bringen Getreide in die Mühle und die Erträge ins Dorflager, wo Brot (30), Jagdfleisch (25), Fisch (15) und Äpfel (12) zu Nahrung werden. Gespeichert mit den Gebäuden, im Mehrspieler für alle gleich. |
| Bauen, Arbeit und Gelände (0.13) | **Bauen:** Platzieren startet den Bau sofort, der Held hämmert selbst (Animation, Geräusche), ein Balken über der Baustelle zeigt den Fortschritt (im Mehrspieler bei allen), untätige Arbeiter im Umkreis von 40 m helfen sofort. Ist der Platz zu weit weg, läuft der Held hin und platziert erst dort. Das Baumenü zeigt nur Gebäude des erreichten Zeitalters; Schule und Mühle kosten Bretter. In Arbeitsgebäude legt man nichts hinein (das machen die Arbeiter). **Mitarbeiten:** Klick auf Feld, Mühle, Fischer, Jäger, Sammler oder Brunnen – der Held arbeitet dort wie ein Arbeiter. **Werkzeuge** nutzen sich ab (Stein 150, Feuerstein 300); Arbeiter haben ein Axt- und ein Spitzhacken-Fach, holen Ersatz aus dem Lager und arbeiten ohne Werkzeug langsam. **Mine** (Dorf): Arbeiter verschwinden im Stollen, bauen Stein ab und tragen ihn zum Lager. **Förster** pflanzt Setzlinge aus dem Lager in seinem verschiebbaren Arbeitsbereich; der Held pflanzt per Rechtsklick; Baumstümpfe verschwinden nach 3–5 min. **Feldpflege:** Bauern gießen, jäten und lockern, das Feld wächst rund 1,6× schneller. Markierte Gnome zeigen eine Linie zu ihrem Ziel und was sie tun. **Karte** (M) mit Ebenen, **freie Kamera** (Z). **Gelände:** flacheres Tiefland, Gebirge in Terrassen mit Plateaus, Felswänden und begehbaren Rampen. Eigene Mauszeiger je nach Ziel. |
| Dorfzentrum, Wasser und Brunnen (0.13) | Das Fenster des Dorfzentrums ist die Anlaufstelle des Dorfes: **„Forschung und Zeitalter“** öffnet das Forschungsfenster (keine Taste mehr). **Entnehmen:** Ein Klick auf einen Rohstoff im Dorflager wählt ihn aus, Menge mit −10…+10/½/Max, „Entnehmen“ legt ihn ins Inventar (so viel passt; auch im Lager). Nahrung und Wasser bleiben im Lager. **Wasservorrat:** Das Dorflager hat einen Vorrat **Wasser** (Rohstoffleiste; Platz 100 im Dorfzentrum, +50 je Lager; neue Welten starten mit 60). Der **Brunnen** (8 Holz, 12 Stein, Reiter Nahrung, erstes Zeitalter) schöpft mit einem Arbeiter (Auftragsbörse, „Nahrung“) 30 Wasser pro Minute ins Lager. **Trinken** im Dorfzentrum (Bereich „Dorfbrunnen“) dauert ein paar Sekunden: der Durstbalken steigt, je 2 Punkte kosten 1 Wasser aus dem Vorrat; Weggehen oder Schließen bricht ab, bei leerem Vorrat „Kein Wasser im Lager“. Mit Hunger und Durst aus ist der Bereich ausgeblendet. |
| Tierhaltung (32, 0.14) | Reiter „Nahrung“: **Hühnerstall** (3×3, 15 Holz, erstes Zeitalter) mit Auslauf und **Weide** (8×8, 30 Holz, 10 Bretter, Zeitalter Dorf) mit Zaun und Tor. Jedes Gebäude kommt mit **2 Tieren**, die im Gehege umherlaufen und grasen bzw. picken (im Mehrspieler bei allen gleich, ab und zu ein leises Blöken oder Gackern). Solange Futter da ist, vermehren sie sich langsam bis zur Grenze (Schafe 8, alle 2:30 min; Hühner 6, alle 80 s). Die Weide wächst nach; 8 Schafe fressen sie mit der Zeit leer, dann hilft **Getreide** als Futter (Träger bringen es, der Hirte füttert). Der **Hirte** (Auftragsbörse, „Nahrung“) schert **Wolle** (1 je Schaf alle 90 s) bzw. sammelt **Eier** (1 je Huhn alle 40 s) und schlachtet mit **„Überschuss schlachten“** (Schalter im Gebäudefenster, an) das Tier über der Grenze (**Fleisch**: Schaf 3, Huhn 1). Im Gebäudefenster (zweiter Klick) stehen „Schafe 4 / 8“, Weide in %, Zeit bis zum Nachwuchs und „Tier kaufen“ (Schaf 30, Huhn 10 Nahrung). Eier (6) und Fleisch (20) werden im Dorflager zu Nahrung, Wolle bleibt ein Rohstoff (später für Stoff). Der Held kann mitarbeiten. |
| Rampen graben (0.14) | Baumenü, Reiter **„Wege“**, Karte **„Rampe“** (10 Holz): erst unten den Fuß anklicken, dann oben das Ende – ein Band zeigt die künftige Fläche (grün erlaubt, rot mit Grund in der Statuszeile: zu steil, zu lang, Gebäude, Bäume oder Felsen, Wasser). Eine Rampe ist 4 m breit, höchstens 60 m lang und 50 % steil. Sie wird zur Baustelle am Fuß, Held und Arbeiter graben sie; fertig folgt der Boden im Band der Rampe (Gelände, Kollision, Wegfindung, Gebäudeplatzierung, Karte), ausgegrabenes Gestein kommt als Stein ins Dorflager. So erreichen Held und Arbeiter Plateaus ohne natürlichen Durchgang. Gespeichert in `entities/terrain.json`, im Mehrspieler bei allen gleich. |
| Gegner und Kampf (33, 0.14) | Weltoption **„Gegner“** (Aus, Friedlich: nur scheue Wölfe, Normal, Stark). **Wolfsrudel** streifen umher, nachts mehr und mit größerer Sichtweite; **Banditenlager** entstehen abseits und schicken später Raubzüge ins Dorf. Der Held kämpft per Klick (Angriffs-Cursor, Ring um das Ziel) mit **Holzkeule** oder **Speer** (herstellbar), Arbeiter wehren sich mit ihrer Axt. Gegner zeigen Lebensleisten, besiegte lassen Beute fallen. **„Alarm“** im Dorfzentrum schickt alle Arbeiter ins Dorfzentrum (dort heilen sie schneller), nochmal = Entwarnung. Ein besiegter Held fällt um, der Bildschirm wird dunkel („Du wurdest besiegt“), nach 4 s steht er am Dorfzentrum wieder auf. Gegner auch auf der Karte (M). |
| Verteidigung (34, 0.14) | Baumenü, Reiter **„Verteidigung“**: **Holzpalisade** als Linie ziehen (Linksklick halten; jeder Abschnitt 2 Holz, eigene Baustelle, Vorschau grün/rot mit Zahl der Abschnitte), **Tor** über die Palisade setzen (eigene Arbeiter und Helden gehen hindurch, für Feinde zu), **Wachturm** (Zeitalter Dorf, 25 Holz, 10 Stein): ein Arbeiter besetzt ihn und schießt Pfeile auf Feinde in 20 m (Reichweite beim Platzieren als Kreis). Gebäude haben **Lebenspunkte** (Leiste bei Schaden); Banditen greifen Tore und Mauern an, zerstörte Palisaden, Tore und Türme verschwinden. Arbeiter („Bauen“) und Held reparieren (halber Baupreis). Das Dorfzentrum (1500 LP) und andere Gebäude fallen nie unter 1 LP. **Lebensleiste über dem Kopf** des Helden und der Mitspieler, nur nach Schaden. **Todesanimation** mit eigenem Todessound für Arbeiter (fällt, liegt, versinkt) und Held. |
| Tag und Nacht, Wetter (29) | Ein Tag dauert 24 Minuten (Start 8:00), Uhr und Wetter neben dem Kompass. Nachts dunkelblau mit Mondlicht, Lagerfeuer leuchten. Wetter nur optisch: Klar, Bewölkt, Nebel (morgens), Regen, Gewitter, mit weichen Übergängen; im Mehrspieler bei allen gleich. „Wettereffekte“ unter Optionen → Grafik abschaltbar. |
| Dorf-Ausbau (0.15) | **Spieler- und Dorfgebäude** getrennt: Werkbank, **Spielerlager** und Säge benutzt der Held selbst; Mühle, Mine, Sägewerk und Co. betreiben Arbeiter. Ein Klick auf ein Dorfgebäude öffnet sein Fenster (Arbeitsplätze, Lager, Ausbau). **Ausbau** von Gebäuden (mehr Arbeitsplätze und Lager, kostet Rohholz). **Sägewerk** (Zeitalter Dorf), größere **Mine** mit Eingang im Hang, Eingänge werden hervorgehoben und frei gehalten. Die **Mühle** braucht 8 Getreide pro Brot, die Arbeiter gehen hinein. **Nahrung als eigene Gegenstände** im Lager (Äpfel, Brot, Fisch, Jagdfleisch …), entnehmbar; Gnome essen aus ihrem Nahrungsplatz. **Werkzeugmacher**: Arbeiter stellen ihre Werkzeuge selbst her (Holz, dann Stein), Bauern bekommen einen **Rechen**. **Nachfrage statt Kahlschlag**: gesammelt wird nur, solange im Lager Platz ist; Gnome am vollen Lager nehmen sofort andere Arbeit, untätige helfen beim Bauen, sonst ruhen sie 30–60 s. Gnome fällen mit 25 %, die Säge braucht 10 s. **Forschung auf Gebäude verteilt** (Dorfzentrum, Schule, Kaserne, Labor; 26 Forschungen), Kosten zuerst aus dem Lager, der Rest vom Helden; der Aufstieg ins nächste Zeitalter (5/5/10 min) steht groß unter der Rohstoffleiste. **Steuerung:** Befehle auch ohne Z-Modus, Kompass-Klick dreht um 90° (Umschalt 45°), zu weit entfernte Bauplätze orange mit Grund. Fehler behoben: Lager über der Grenze (700/600), +25 % Lager, Dach des Lagerhauses, Hover-Schrumpfen, „1/2“. |
| Strom und Industrie (24, 0.16) | **Strommast** (Zeitalter Industrie) verbindet alles im Umkreis von 8 m von selbst: Erzeuger, Verbraucher, andere Masten; jedes Netz hat eine eigene Bilanz (Fenster: Erzeugung/Verbrauch). Leitungen werden nicht verlegt. **Dampfmaschine** (Forschung Dampfkraft): ein Heizer feuert mit Holz aus dem Lager, 50 kW. **Mühle und Sägewerk** arbeiten mit Strom doppelt so schnell, ohne Strom wie bisher. |
| Attribute und Runen (35–36, 0.16) | Heldenwerte (Leben, Rüstung, Schaden, Angriffstempo, Laufgeschwindigkeit, Abbautempo) nach dem Regelvertrag 2.0. **Heldenfenster (K)** mit Erklärung jeder Quelle. **8 Runen** in 3 Runenplätzen mit Stapelregeln (abnehmend, höchstens 2, nur 1, stärkste der Gruppe); Wölfe, Banditen und Höhlenbosse lassen Runen fallen. Der Server prüft jedes Einsetzen. |
| Heldenfortschritt (38–39, 0.16) | **Erfahrung und Stufen** (Kampf, Bauen, Mitarbeit, Forschung), Skillpunkte für drei **Skillbäume**: Kämpfer, Baumeister (Aura für Arbeiter), Sammler. **Ausrüstung** in drei Plätzen (Kopf, Körper, Amulett), an der Werkbank oder als Beute. **Fähigkeiten:** Taste 1 „Kampfschrei“, Taste 2 „Wirbelschlag“ mit Abklingzeit. |
| Höhlen und Bosse (40–41, 0.16) | 8 **Höhleneingänge** pro Welt (Karte: Ebene „Höhlen“). Drinnen ein erzeugtes Raum- und Gangsystem mit Fledermäusen, Spinnen und Skeletten, am Ende der **Höhlentroll** mit Lebensleiste und angekündigter Stampf-Attacke. Danach ist die Höhle geräumt, die Truhe enthält Erz, Gold, Kristalle und manchmal eine Rune. Nach 4 Spielstunden ziehen wieder Monster ein. |
| NPC-Fraktionen (42, 0.17) | Drei **Siedlungen** pro Welt (Bauernbund, Händlergilde, ein feindlicher Clan), auf der Karte als Ebene „Siedlungen“. Betritt der Held eine Siedlung, zeigt ein Fenster Beziehung, Ziel und Angebote; **Handel** mit dem Dorflager verbessert die Beziehung. Fraktionen wachsen im Hintergrund; ein feindlicher Clan überfällt das Dorf selten. |
| Ereignisse (43, 0.17) | Datengetriebene **Ereignisse** (`data/events.json`, moddbar) mit Bedingungen, Abklingzeit und **Ketten** (Wolfsspuren → Angriff → Beute, Dürre → schlechte Ernte → Regen, Flüchtlinge …). Fragen mit 2–3 Antworten; im Mehrspieler zählt die erste Antwort im Team. „Chronik“ und Kartenebene „Ereignisse“. |
| Debug-Fenster | **F2**: Position, Biom, Seed, Spielzeit, FPS, Draw Calls, Speicher, Netz (Ping), Leben/Sättigung/Wasser. **Leistungs-Profiler (0.15)**: F2 halten + **F** zeigt, was ein Bild kostet (FPS, Bildzeit Ø/p95/max, Logik/Physik, Draw Calls und je Bereich – Gelände, Gnome, Gebäude, Oberfläche, Kamera, Held, Netz, Audio … – letzter Wert, Ø, Maximum der letzten 2 s, ms/s, Aufrufe und Anteil in %); F2 halten + **T** dasselbe für den Server-Takt (Takte/s, 30-Hz-Einheitenschritte, Takt Ø/p95/max, aktive/grobe Einheiten, je System bis zu Pfadsuche, Abstoßung, Auftragsbörse). Als Client zeigt die Takt-Tabelle Ping, Pakete, Ereignisse und Empfangszeit (der Takt läuft auf dem Server). Teuerste 15 Zeilen, farbig nach Anteil, „Spitzen“ = Bilder/Takte über dem doppelten Durchschnitt mit ihrem teuersten Bereich. Einschalten setzt die Maxima zurück; der Zustand wird gespeichert. |
| Eventbus, Objekte, Mods (5) | Die Regeln melden Ereignisse (Baum gefällt, Gegenstand hergestellt, Gebäude gebaut …) über einen Eventbus; daraus entsteht die **Weltstatistik** (F2, gespeichert in `world_state/stats.json`). Am Startpunkt jeder neuen Welt steht ein **Wegweiser** (erstes Objekt aus `data/entities.json`, gespeichert in `entities/entities.json`, für alle Mitspieler sichtbar). **Daten-Mods** aus einem Mod-Ordner, siehe [Mods](#mods). |
| Optionen | Audio (Gesamt 60 %, Musik 10 %, Umgebung 60 %, Effekte 30 % als Startwerte) · Grafik & Leistung (Vollbild, VSync Aus/An/Adaptiv/Mailbox, Bildrate frei begrenzbar 5–1000 FPS, Schatten, Sichtweite Bäume & Felsen Niedrig ≈430 m bis Sehr hoch ≈2,4 km, Kronen ausblenden, kleine FPS-Anzeige oben rechts, Standard aus) · Spiel (Autosave aus/2/5/10/15 min) · Tastenbelegung (jede Aktion mit zwei Belegungen, Tasten oder Maustasten, Konflikte werden umgehängt, Zurücksetzen, Suche nach Taste wie „E“ oder Aktion wie „Inventar“). Gespeichert in `%APPDATA%\ModularSandbox\settings.json`. |
| Musik und Sounds | Selbst erzeugt (`tools/generate_audio.py`): ruhige Musikschleife, Naturkulisse, Axt- und Spitzhackenschläge, Baumfall, Felsbröckeln, Aufheben, Ablegen, Klicks. Geräusche in der Welt sind räumlich. |
| Updates | „Nach Updates suchen“ prüft die Releases dieses Repos, lädt die neue Version, sichert die alte als Zip und installiert über die Kopie. Solange das Repo privat ist, nur mit angemeldeter GitHub CLI (`gh auth login`). |
| Daten (K50) | Gegenstände, Rohstoffe, Rezepte und Balancing in `data/*.json`, Icons in `assets/icons/` (selbst erzeugt). |
| Spielstände | `Saves/World_###/` mit Ordnerstruktur aus Kapitel 17, atomares Schreiben, Rotations-Backups (3), Autosave. Abgebaute Knoten als Deltas je 512-m-Region in `chunks/r_X_Z.json.gz`, Beutel in `entities/item_piles.json`, Gebäude in `entities/buildings.json`, Dorflager in `entities/village.json`, Forschung in `entities/tech.json`. Spielstände aus 0.1–0.3 laden weiter. |

## Mods

Daten-Mods (Stufe 5) fügen Gegenstände, Rohstoffe, Rezepte, Gebäude und Objekte hinzu oder ersetzen
vorhandene – ohne Programmcode. Eine Mod ist ein Ordner mit `mod.json` und `data/*.json` im selben
Format wie `data/`, dazu optional PNG-Icons in `icons/`:

- eigene Mods: `%APPDATA%\ModularSandbox\mods\<mod-id>\` (ein anderer Ordner mit `--mods=<Ordner>`)
- mitgeliefert: `mods/` im Spielordner, z. B. die **Beispiel-Mod** (`mods/example/`: Steinplatte und Steinbank)

Gleiche Ids ersetzen den Eintrag des Spiels, neue Ids kommen dazu; Mods werden nach Id sortiert
geladen (die spätere gewinnt). Das Hauptmenü zeigt unten rechts „Mods: 1 geladen – Beispiel-Mod 1.0“,
das Debug-Fenster (F2) dazu die Weltstatistik. Im Mehrspieler müssen Client und Server dieselben Mods
haben (Id, Version, Inhalt), sonst wird der Beitritt abgelehnt („Mods passen nicht zum Server: …“).
Format und Regeln: [docs/MODDING.md](docs/MODDING.md).

## Steuerung

Standardbelegung, änderbar unter Optionen → Tastenbelegung.

| Taste | Aktion |
|---|---|
| Rechte Maustaste | Dorthin laufen; gedrückt halten, um dem Zeiger zu folgen |
| Linke Maustaste | Auf Baum/Fels: hinlaufen und abbauen, bis er leer ist · auf Beutel: hinlaufen und aufheben · auf Wasser: hinlaufen und trinken |
| W A S D / Pfeiltasten | Laufen (bricht Abbauen ab) |
| Shift | Rennen (im Wasser: schneller schwimmen) |
| Leertaste | Springen (ca. 1 m; über Kisten und auf niedrige Gebäude, nicht im Wasser) |
| E | Inventar öffnen/schließen |
| C | Herstellen öffnen/schließen |
| B | Baumenü öffnen/schließen (Reiter je Kategorie, gesperrte Gebäude grau mit benötigtem Zeitalter) · im Baumodus R drehen, Linksklick bauen (danach endet der Baumodus), Umschalt+Linksklick bauen und weiterbauen, Rechtsklick beenden |
| . (Punkt) | Nächsten untätigen Arbeiter wählen, Kamera schwenkt zu ihm |
| H | Kamera zurück zum Helden (auch jede Bewegung des Helden) |
| Z | Freie Kamera an/aus: W A S D bewegen die Kamera statt des Helden (bis 190 m um den Helden, so weit Arbeiter geladen sind), der Held bleibt stehen; Befehle an Arbeiter gehen weiter. Z oder H: zurück zum Helden (auf QWERTY-Tastaturen die Y-Taste) |
| M | Karte: Ebenen Biome, Ressourcen, Gebäude, Arbeiter, Spieler ein-/ausschalten; Mausrad zoomt, Ziehen verschiebt, Klick zentriert, Rechtsklick schaut mit der freien Kamera dorthin |
| Shift+Klick im Inventar | Bei offener Kiste: Stapel in die Kiste legen |
| Rechtsklick im Inventar | Essen |
| F2 | Debug-Fenster (öffnet/schließt beim Loslassen) |
| F2 halten + F | Leistungs-Profiler je Bild an/aus (feste Kombination; F2 selbst ist belegbar) |
| F2 halten + T | Leistungs-Profiler des Server-Takts an/aus |
| Tab (halten) | Spielerliste im Mehrspieler |
| – | Kamera links/rechts drehen und neigen (35°–80°): ohne Standardtaste, unter Optionen belegbar |
| Mausrad | Zoomen (8–250 m) |
| Mittlere Maustaste ziehen | Kamera drehen und neigen |
| Esc | Pausemenü (Speichern, Optionen, Hauptmenü, Beenden) |

## Bauen und starten

Voraussetzungen: Godot 4.7.2 .NET (mono) unter `%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\`
und .NET SDK 10. Die C#-Pakete von Godot kommen offline aus dem Godot-Ordner (`nuget.config`).

- **Spiel starten.cmd** – importiert beim ersten Mal die Assets, baut den C#-Code und startet das Spiel.
  Für eine Desktop-Verknüpfung diese Datei als Ziel nehmen, Fenster „Minimiert“, Symbol `assets\icon.ico`.
- **Im Editor öffnen.cmd** – öffnet das Projekt im Godot-Editor.

Von Hand:

```powershell
$godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
& $godot --headless --path . --import   # einmalig: Assets importieren
dotnet build                            # C# bauen
& $godot --path .                       # starten
```

Hinweis: Den Projektordner nicht zu tief verschachteln. Ohne aktivierte lange Pfade in Windows scheitert der
Build, wenn Pfade in `.godot\mono\temp\obj\…` länger als 260 Zeichen werden.

Optionen nach `--`:

- `--saves=<Ordner>` – anderer Spielstand-Ordner
- `--settings=<Datei>` – andere Einstellungsdatei
- `--shots=<Ordner>` – automatische Testrunde mit Screenshots: Menü → neue Welt → Figur → Gehen/Rennen →
  Rechtsklick-Laufen → Weitsicht → Floating Origin → Küste → Gebirge → Steilhang → Baumstamm und Kronen →
  Schwimmen → Baum per Klick fällen (Hover, Ziel) → Fels per Klick abbauen, mit WASD abbrechen, fertig abbauen →
  Inventar → volles Inventar (Beutel) → Beutel anklicken und aufheben → Stapel ablegen und wieder aufheben →
  Pause und Optionen → Updates → Speichern → Laden mit Vergleich. Messwerte im Log (Zeilen mit `[auto]`).
- Updater-Tests: `--update-test-zip=<zip>`, `--update-dry-run`, `--update-no-restart`, `--update-dir=<Ordner>`, `--update-no-gh`
- Dedicated Server: `& $godot --headless --path . -- --server --world=<Name> [--seed=<Seed>] [--port=7777] [--bind=<IP>] [--max-players=8]`
  (legt die Welt an, wenn es sie noch nicht gibt; speichert automatisch und beim Beenden)
- Mehrspieler-Test: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\mp_test.ps1 -Strict` startet einen Server
  und mehrere Clients nur auf `127.0.0.1` und prüft Beitreten, Bewegung, Abbau, Beutel, Korrektur und Wiederbeitritt
- Gezielt testen: `--tour-only=village,jobs,food` (Rundgang nur mit diesen Schritten, Schlüssel in `Main.TourSteps`) und
  `tools\mp_test.ps1 -Strict -Only jobs,food` (nur diese Spielschritte plus Verbindungs- und Log-Prüfungen)
- Alles parallel: `powershell -File tools\parallel_test.ps1 -Slots 5` teilt Rundgang (8 Teile) und Mehrspieler-Test (6 Teile)
  auf eigene Projektkopien auf, lässt bis zu 5 gleichzeitig laufen und listet am Ende jedes Teil mit Ergebnis (`-Parts mp-combat` wiederholt einzelne Teile).
- Leistung: `--bench-units=10000` (ohne Fenster: `--headless`), Ergebnisse in [docs/PERFORMANCE.md](docs/PERFORMANCE.md)

Spielstände liegen standardmäßig unter `%APPDATA%\ModularSandbox\Saves`.

Release bauen: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\make_release.ps1` erzeugt
`ModularSandbox-<version>.zip` (Version aus `project.godot`); hochladen als Release `v<version>`.

## Projektaufbau

```text
src/Main.cs                  Ablauf Menü → Laden → Spiel, Umgebung, Testrunde
src/Core/                    Spielstände, Einstellungen, Eingabe und Tastenbelegung, Audio, Updater, Kommandozeile
src/World/WorldGenerator.cs  Deterministischer Generator (reines C#, ohne Engine-Typen)
src/World/TileBuilder.cs     Kachel-Meshes, Skirts, Platzierungsregeln für Bäume/Felsen (Worker-Threads)
src/World/TerrainStreamer.cs Quadtree-LOD, Job-Verteilung, lückenloser Kachelwechsel, Sichtweite der Deko
src/World/FarDecor.cs        Ferne Bäume/Felsen: vereinfachte Modelle auf groben Kacheln, Ausblenden ohne Ploppen
src/World/WorldView.cs       Welt-Knoten mit Floating Origin, Wasser, Kamera, Figur, Mausstrahl auf Gelände
src/World/PlayerCharacter.cs Spielfigur: Steuerung, Bewegung, Hang, Wasser, Zielmarker
src/World/PlayerGathering.cs Abbauen und Aufheben (Zielen, Hinlaufen, Schläge, Beute)
src/World/CharacterModel.cs  Figur aus Grundkörpern, prozedurale Animation
src/World/ResourceField.cs   Bäume/Felsen als Rohstoff-Knoten, Mausstrahl-Treffer
src/World/SelectionHighlight.cs Umriss und Bodenring für Hover und Ziel
src/World/CanopyFade.cs      Kronen um die Figur ausblenden
src/World/HarvestEffects.cs  Wackeln, Späne, fallender Baum, zerbröselnder Fels, schwebende Texte
src/World/RemotePlayer*.cs   Andere Spieler: Figur in Spielerfarbe, Namensschild, Interpolation (RemoteMotion.cs)
src/Net/                     Mehrspieler: Vertrag (NetContracts.cs), Regeln (GameAuthority.cs), Client-Spiegel,
                             Protokoll (NetProtocol.cs); Transport/ mit ENet-Server und -Client
src/Game/                    Reines C#: Gegenstände, Inventar, Rohstoffe, Weltänderungen, Beutel (mit Tests)
src/UI/                      Menüs, Optionen, Update-Dialog, Ladebildschirm, HUD, Inventar (im Code gebaut)
data/                        items.json, resources.json, balancing.json (K50)
shaders/                     Gelände, Wasser, Silhouette, Kronen, Hervorhebung
assets/                      Prozedural erzeugte Texturen, Icons, Musik und Sounds
tools/                       Generatoren (Texturen, Icons, Audio), make_release.ps1, CoreTests, MapPreview
docs/                        Roadmap, Konzept, Bilder
```

Neu erzeugen: `python tools/generate_textures.py`, `python tools/generate_icons.py`, `python tools/generate_audio.py`.
Tests der Spiellogik: `dotnet run --project tools/CoreTests`.
Karte einer Welt ansehen: `dotnet run --project tools/MapPreview -- <Ausgabeordner> <Seed> <Breite> <Höhe>`.
