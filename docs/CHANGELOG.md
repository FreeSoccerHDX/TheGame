# Was ist neu?

Alle Versionen von Gnomeworks, die neueste oben. Herunterladen: [Releases](https://github.com/FreeSoccerHDX/TheGame/releases).
Die Texte beschreiben den Stand der jeweiligen Version; manches davon hat sich später wieder geändert.

<!-- tools/build_release.ps1 copies the section "## <version>" into the release notes. -->

## 0.55.2

**Behoben**

- Button-Texte bleiben beim Überfahren und Anklicken unverändert: Bei einigen Buttons („Über das Spiel“, „Version … verfügbar“) fehlte sonst der letzte Buchstabe, bei anderen (Kartenfilter, Abreißen) rutschte der Text.

**Mehrspieler:** Protokoll 39 wie 0.55.1. Welten laden weiter.

## 0.55.1

**Behoben**

- Selten stürzte das Spiel beim Laden einer Welt ab (Zugriffsfehler 0xC0000005): Die Speicherbereinigung konnte Modelldaten verschieben oder freigeben, während die Engine sie las. Meshes werden jetzt sicher übergeben.

**Mehrspieler:** Protokoll 39 wie 0.55.0. Welten laden weiter.

## 0.55.0

**Neu**

- **Eigenes Update-Fenster** statt der Windows-Konsole: Es zeigt Schritte, Fortschritt, Tempo und Restzeit. Dahinter baut ein KI-Dorf im Zeitraffer (30-fach) seine ersten Häuser. Am Ende startet „Spiel starten“ die neue Version, und das Fenster schließt sich.
- **Sicherer:** Die Spieldateien werden erst getauscht, wenn alle neuen da sind. Klappt etwas nicht, bleibt deine bisherige Version, und du kannst es im Fenster erneut versuchen.

**Behoben**

- Nach einem Update blieb die Konsole offen, solange das Spiel lief. Das Update auf diese Version macht noch der alte Updater; die Konsole schließt sich danach aber von selbst.

**Mehrspieler:** Protokoll 39 wie 0.54. Welten aus 0.54 laden weiter.

## 0.54.2

**Behoben**

- **Abriss-Werkzeug:** Die roten Kästen blieben manchmal stehen, wenn man das Werkzeug mit gedrückter Strg-Taste verlassen hat.
- **Esc** schließt jetzt das Ausbau-Fenster (etwa an Mine und Brunnen), statt das Pausenmenü zu öffnen.
- **Spielstände:** Kann eine Datei der Welt nicht gelesen werden (Dorf, Einheiten, Forschung, Helden und weitere), bleibt sie jetzt als Kopie mit der Endung `.unreadable` erhalten, bevor neu gespeichert wird.
- **Namen** von Clans, Portalen und Wegpunkten können keine unsichtbaren Zeichen mehr enthalten. Damit ließ sich ein anderer Clan nachahmen.
- **Mods:** `"resourceMode": "unbegrenzt"` wirkt jetzt wie `"unlimited"`.

**Mehrspieler:** Protokoll 39 wie 0.54.0 und 0.54.1. Welten aus 0.54 laden weiter.

## 0.54.1

**Geändert**

- **Deutlich mehr Bilder pro Sekunde in großen Dörfern**, bei gleichem Aussehen: In unserer Teststadt mit 600 Gebäuden und 1500 Wichteln laufen rund 90 statt 55. Minikarte, Gebäude, Schatten und Wichtel brauchen viel weniger Rechenzeit.

**Mehrspieler:** Protokoll 39 wie 0.54.0. Welten aus 0.54 laden weiter.

## 0.54.0

Enthält auch die Höhlen-Trupps, die als 0.53 geplant waren.

**Neu**

- **Soldaten räumen Höhlen:** Wähle Soldaten aus und klicke mit rechts auf eine Höhle. Ein Fenster zeigt die Siegchance und wie viele etwa zurückkommen, bevor du den Trupp losschickst. Es zählen Anzahl, Art, Rüstung und Gesundheit der Soldaten sowie die Gegner, die noch in der Höhle leben. Auch bei guter Chance fallen einige, die anderen kommen verwundet zurück und erholen sich.
- **Schatztruhe zum Mitnehmen:** Nach einem Sieg trägt ein Soldat die Truhe auf den Schultern zum Dorfzentrum. Dort öffnet sie dein Held. Bekommt der Träger einen anderen Befehl oder fällt er, übernimmt ein Kamerad. Ist keiner mehr da, bleibt sie am Boden stehen.
- **Fertige Arbeiterregeln:** Vier Schalter im Fenster „Arbeiterregeln“: Vorräte ausgleichen, Rohstoffe schonen, Wintervorrat und Alarm bei Feinden. Eigene Wenn-dann-Regeln gibt es weiter, sie sind eingeklappt und gehen vor. Wie bisher ab Arbeiter-Stufe 4 „Programmierbar“.

**Geändert**

- **Neues Aussehen:** Fenster, Knöpfe und Leisten sind in warmem Holzbraun statt Blau.
- **Ruhigerer Bildschirm:** Ereignisse erscheinen kurz oben in der Mitte unter der Leiste, gleiche werden zusammengezählt. Danach stehen sie unter dem Warnzeichen oben links. Leben, Hunger und Durst brauchen weniger Platz.
- **Warnungen mit drei Stufen:** Hinweis, Warnung und Gefahr haben eigene Zeichen und Farben.
- **Inventar immer rechts:** Fenster öffnen sich links daneben und verdecken es nicht mehr.
- **Gebäudefenster:** breiter, zweispaltig und mit viel weniger Text. Erklärungen stehen beim Fragezeichen.
- **Kaserne:** eine schmale Zeile je Truppe, gesperrte Truppen sind kleiner.
- **Forschung:** Die Karten zeigen den Preis.
- **Der Held bleibt draußen:** Er kann Höhlen vorerst nicht mehr selbst betreten.

**Behoben**

- Auf kleinen Bildschirmen mit großer Anzeige lag das Fenster eines vollen Schiffs unter der Minikarte.

## 0.52.1

**Neu**

- **Langhaus und Steinhaus ausbauen:** Beide haben jetzt drei Stufen. Aus dem Langhaus (14 Plätze) wird das Große Langhaus (17, ab der Eisenzeit) und die Festhalle (20, ab der Ritterzeit). Aus dem Steinhaus (18) wird das Große Steinhaus (22, ab der Gildenzeit) und das Herrenhaus (26, ab der Mechanikzeit).
- **Gebäude wachsen sichtbar:** Alle ausbaubaren Gebäude sind neu gezeichnet. Sie fangen klein auf ihrem Bauplatz an und werden mit jeder Stufe höher, breiter und prächtiger.
- **Jede Art von Ausbau zeigt sich anders:** Bei der Mine wächst mit „Ausbau“ das Förderwerk und mit „Fokus“ die Erzwäsche. Beim Lager wächst mit „Lagerplatz“ die Halle und mit „Laden“ kommen Rampe und Kran.
- **Ein Dorfzentrum für jedes Zeitalter:** Zehn Modelle, von der kleinen Blockhalle bis zum Gnomenturm mit Kristall. Es wechselt, sobald dein Dorf das nächste Zeitalter erreicht. Mehr Lagerplatz zeigt sich als eigener Anbau.
- **Arbeiter haben Durst:** Sie trinken ab und zu Wasser aus dem Dorflager. Fehlt es, arbeiten sie langsamer. Ein Brunnen mit Arbeiter versorgt etwa 30 von ihnen. Gilt nur, wenn Hunger und Durst in der Welt an sind.

**Geändert**

- **Äpfel** geben 7 statt 12 Nahrung, dafür passen mehr ins Lager. Arbeiter finden sie seltener, dein Held so oft wie bisher.
- **Forschung und Prioritäten** lassen sich auch aus der Ferne ansehen. Ändern geht nur beim Gebäude.
- **F2** öffnet das Debug-Fenster immer, und es liegt über allen anderen Fenstern. Der Schalter in den Einstellungen ist weg.
- Hält das Spiel im Hintergrund an, steht jetzt dabei, wo du das abschaltest.
- Tooltips zeigen Kosten mit Symbolen statt als langen Text.

**Behoben**

- Der erste Klick auf ein Gebäude im Baumenü ruckelt nicht mehr.
- Arbeiter bringen ihre Ware zum nahen Dorfzentrum, statt daran vorbei zu einem fernen Lager zu laufen.
- Beim Bauen von Zäunen läuft der Held nicht mehr ständig um den Zaun herum.
- Wölfe und Banditen sind nicht mehr sofort wieder gesund, wenn sie nicht weiterkommen.
- Gegner wehren sich sofort gegen den, der sie angreift.
- Das Warnungsfenster flackert nicht mehr, und „Zeig mir“ bei „2 Soldaten ausbilden“ funktioniert.
- Im Ping-Rad steht jeder Name in seinem eigenen Feld.
- Fehler am Start von „Wiederholen“ behoben, ebenso helle Flecken am Lagerhaus.
- Viele schwebende Teile an Gebäuden sitzen jetzt fest.

**Mods**

- Neue Felder: `storeFactor` bei Gegenständen (Platz im Lager) und `workerChance` bei Funden (Chance für Arbeiter).

**Mehrspieler:** Protokoll 38, alle Spieler brauchen dieselbe Version. Welten aus 0.52 laden weiter.

## 0.52.0

**Neu**

- **Armbrust für den Helden:** Dein Held kann mit der Armbrust schießen. Du nimmst sie aus dem Lager oder baust sie ab der Eisenzeit an der Waffenwerkbank. Sie trifft doppelt so hart wie der Bogen und durchschlägt Rüstung, muss aber nach jedem Schuss im Stehen gespannt werden. Sie verschießt normale Pfeile.
- **Schiffe handeln:** Schiff anklicken, „Handel …“ wählen, dann Siedlung, Angebot und Menge aussuchen. Das Schiff holt die Ware im Hafen, tauscht zum Preis deines Helden und bringt das Ergebnis ins Dorflager, auf Wunsch ständig. Laderaum: Segelboot 30, großes Segelschiff 120 Stück. Dein Held muss die Siedlung vorher besucht haben.

**Geändert**

- **Armbrust und Bogen neu gestaltet:** Für die Armbrust setzt der Held die Spitze auf den Boden, stellt den Fuß in den Bügel und zieht die Sehne mit beiden Händen hoch. Beide Waffen biegen sich beim Spannen, Pfeile kommen aus einem Köcher am Gürtel. Auch die Ansicht in Höhlen, Symbole und Töne sind neu.
- Der Tooltip des Bogens nennt den Schaden „je Schuss“ statt „je Schlag“.

**Mods**

- Neue Felder für Waffen: `toolClass: "crossbow"` und `armourPierce`.

**Mehrspieler:** Protokoll 37, alle Spieler brauchen dieselbe Version. Welten aus 0.51 laden weiter.

## 0.51.0

**Neu**

- **Nacht vorspulen:** Wer allein spielt, springt nachts mit „Morgen »“ neben dem Spieltempo zügig bis 5 Uhr. Bei Überfall, Treffern oder Hunger hält es sofort an.
- **Feierabend umschalten:** Im Dorfzentrum unter „Arbeit“ lässt sich der Feierabend jederzeit für das eigene Dorf an- und ausschalten.
- **Mehr Verwendung für Gold:** Leuchtspulen brauchen 1 Goldnugget je 3 Stück, die Händlergilde verkauft Zahnräder und Stahl gegen Gold, und die Himmelsringe der Weltenuhr kosten 120 Gold. **Fabriken, die Leuchtspulen herstellen, brauchen jetzt also Gold.**
- **Eigene Klänge:** Rammböcke, Katapulte und Kampfdrohnen klingen nach Holz und Metall, Wölfe, Fledermäuse und Spinnen haben eigene Treffergeräusche.

**Verbessert**

- **Lesbarkeit:** größere Schrift in Einheitenleiste, Schiffsleiste und Gegenstandsinfo, Namen auf dem Schiff werden nicht mehr abgeschnitten.
- **Clans:** Wer eine Einladung annimmt oder in einen ruhenden Clan zurückkehrt, wird vorher gefragt und sieht die Folgen. „Krieg erklären“ steht abgesetzt vom Handel.
- **Texte:** überall „Arbeiter-Stufe“ statt „Selbstständigkeit“, und Tuch nennt alle seine Verwendungen.
- **Leistung:** Das Spiel startet schneller, große Städte belasten den Speicher weniger, und die erste lange Mauer und die erste Mine ruckeln weniger. Der Download ist dafür etwa 15 MB größer.
- **Mods:** `hitSound` und `deathSound` gibt es jetzt auch in `troops.json`.

**Behoben**

- **Server:** `/ban`, `/op` und `/grant` lehnen einen vertippten Namen jetzt ab. Bisher landete er in der Sperrliste oder bekam sogar Rechte. `/unban` ohne Namen hebt keine Sperre mehr auf.
- **Mods:** `game.take("water", …)` entnimmt Wasser aus dem Dorflager.
- **Portale:** Wird ein Portal beim Aufwärmen stark beschädigt, steht das auch so in der Meldung. Eine alte Portalmeldung kommt nicht mehr ein zweites Mal, wenn Einheiten den Weg zum Schiff abbrechen.

## 0.50.0

Ein Umbau im Inneren, am Spiel selbst ändert sich nichts. Deine Welten laufen weiter.

- **Aufgeräumte Spielregeln:** Drohnen, Portale, KI-Dörfer, Boote und Fischer, Skripte von Mods sowie Chat und Befehle sind im Programm jetzt eigene, getrennte Teile. Künftige Änderungen an einem davon bringen die anderen seltener durcheinander.
- **Geprüft:** Für jeden Teil vergleicht ein Test einen festen Ablauf mit dem Verhalten von 0.49.

## 0.49.0

- **Deutsch und Englisch:** Das ganze Spiel gibt es jetzt auf Englisch, auch Hilfe, Installer und Web-Verwaltung. Beim ersten Start gilt die Sprache deines Computers, in den Optionen schaltest du sofort um. Auf einem Server liest jeder in seiner Sprache, und Mods können Übersetzungen mitbringen.
- **Befehle auf Englisch:** Chat- und Serverbefehle heißen jetzt in jeder Sprache gleich, zum Beispiel `/help`, `/time 12:00`, `/weather rain` und `/waypoint here`. Die deutschen Namen wie `/hilfe` oder `/zeit` gibt es nicht mehr. Die Erklärungen in der Hilfe erscheinen weiter in deiner Sprache.
- **Dorf:** Neue Dörfer sind schneller bei den ersten Bauten, bezahlte Baustellen starten sofort. Bauen lässt sich rückgängig machen, K übernimmt das Gebäude unter der Maus. Die Aufgabenliste führt durch alle zehn Zeitalter. Die Nacht ist kürzer (etwa 22 bis 5 Uhr), und ein Dorf erholt sich wieder von einer Hungersnot.
- **Wirtschaft:** Forschen und Aufsteigen laufen gleichzeitig, das Dorf ist schneller erreicht. Felder lohnen sich, Jagdhütten in derselben Gegend teilen sich das Wild. Neu: das Gewächshaus mit Äpfeln auch im Winter. Speere und Bögen gibt es schon im Dorf, Bohrturm und Holzgenerator lohnen sich sofort, Tuch steckt in großen Häusern und Schiffen.
- **Weltenuhr:** Ihr Bau lockt Überfälle an. Fertig bringt sie starke Boni, ein Kostüm und ein Startlager für neue Welten.
- **Kampf:** Der Held schlägt zurück und kann ausweichen. Überfälle kündigen sich mit Banner und Horn an. Umschalt reiht Befehle an Truppen aneinander, der Auswahlrahmen nimmt zuerst Soldaten (Strg: alle).
- **Höhlen:** Du musst sie erst entdecken, ein „?“ auf der Karte verrät die nächste. Eis-, Spinnen- und Kristallhöhlen und Grüfte haben eigene Wächter. Gold und Kristalle werden zu Kristallklinge, Amulett und Runen.
- **Grafik:** Dörfer leuchten nachts, Wiesen haben Gras und Blumen, viele Figuren sind neu (Troll, Banditen, Reiter, Wolf, Arbeiter, Soldaten). Ein feiner Umriss ersetzt den gelben Kasten. Dazu Kieswege, lebendige Fackeln und schöneres Schwimmen.
- **Ton:** Sieben neue Musikstücke für Tag und Nacht, Fanfare für ein neues Zeitalter, eigene Klänge für viele Gebäude, Waffen und Boote. Große Städte dröhnen nicht mehr.
- **Bedienung:** Vollbild ab dem ersten Start (F11), Bildschirmwahl, Oberfläche bis 200 %, Farben für Rot-Grün-Schwäche, Kamera per Taste, Legende auf der Karte. Im Hintergrund pausiert das Spiel und ist stumm (abschaltbar). Das Feld der ausgewählten Gnome ist flacher und übersichtlicher.
- **Mehrspieler:** Dein Dorf gehört dir: Gäste können nichts abreißen, Clan-Mitglieder schon. Spiele im selben Netz erscheinen von selbst, die Serverliste zeigt Status, Spieler und Version, und nach einem Abbruch verbindet sich das Spiel selbst neu. Neu sind Clan-Chat und Flüstern.
- **Speichern und Tempo:** Schlägt das Speichern fehl, fragt das Spiel nach, statt die Welt zu verlieren. Beschädigte Welten bleiben mit Grund und Sicherungen in der Liste. Große Städte laufen flüssiger, Laden zeigt kein Standbild mehr.
- **Updates:** Das Spiel schaut beim Start höchstens einmal am Tag nach einer neuen Version und zeigt sie im Hauptmenü an. Es installiert nichts von selbst; abschaltbar unter Optionen → Spiel.
- **Welten:** Lädt eine neue Version deine Welten nicht mehr, warnt das Spiel jetzt vor dem Update. Du entscheidest zwischen „Bei dieser Version bleiben“ und „Trotzdem aktualisieren“.
- **Fehler melden:** Neuer Knopf im Pausemenü und nach einem Absturz. Er kopiert einen Bericht ohne persönliche Angaben und öffnet das Formular auf GitHub.
- **Steinplatte und Steinbank** gehören jetzt fest zum Spiel. Die Beispiel-Mods liegen nur noch im Quellpaket.
- **Über das Spiel:** Nutzungsbedingungen und die Lizenzen aller Bestandteile stehen im Hauptmenü.
- **Aufgeräumt:** Alte Downloads und Sicherungen des Updaters verschwinden von selbst, der Deinstaller fragt nach deinen Welten, das Debug-Fenster (F2) ist aus, bis du es in den Optionen einschaltest.
- **Klarere Texte:** Mengen stimmen („1 Ast“, „3 Äste“), überall heißt dasselbe gleich, und die Hilfe zeigt deine eigenen Tasten. Fehlt eine Werkstatt, steht dabei, was du dafür brauchst.
- **Behoben:** Nach dem Wechsel in eine andere Welt baut der Held wieder selbst mit und Rückgängig geht. Der Hafen dreht sich von selbst auf eine bebaubare Seite. Lange Namen in der Tastenliste werden umgebrochen statt abgeschnitten. Die Mod-Auswahl einer Welt geht nicht mehr verloren, wenn Windows die Datei beim Speichern kurz sperrt.

## 0.48

- **Held gestalten:** Skin-Editor im Hauptmenü mit 18 Kostümen (Zauberer, Wikinger, Pirat, Quietscheente …), Reglern für Nase, Ohren, Mund, Bart, Hände, Füße usw.; alle auf dem Server sehen den Skin.
- **Held:** der Gnom aus dem Logo als eigenes Modell, trägt das aktuelle Werkzeug in der Hand.
- **Gebäude und Bäume:** 65 Gebäude und 5 Baumarten neu modelliert, Gebäudesymbole entstehen aus den 3D-Modellen.

## 0.47

- **Freie Kamera:** Forschung „Vogelschau“ (Gildenzeit): Die Kamera fliegt über das ganze eigene Gebiet (150 m um jedes eigene Gebäude), die Welt lädt um die Kamera.
- **Darstellung:** Grafikstufen Niedrig/Mittel/Hoch/Ultra, vereinfachte Gnome bis 400 m, kleine Gebäudeteile nur in der Nähe, Benchmark `--bench-city`.
- **Simulation:** Raumindex für die Zielsuche, rund 85 % weniger Speicherzuteilung je Tick. Kein eigener Thread: zu viele Stellen lesen den Zustand der Autorität direkt.
- **KI-Dorf:** Verlassene Clans werden nach der Ruhezeit zu KI-Dörfern (Mitläufer; Leicht/Mittel/Schwer bei „Neue Welt“); Beziehung, Handel, Geschenke, Bündnisse, angekündigte Angriffe, Hilfe für Verbündete.
- **Nachtrag 0.47.1:** Schwierigkeit der KI-Dörfer in der `server.json` (`aiVillages`) und im Web-Panel, gilt sofort; Gäste sehen Gnome bis 400 m wie der Host.

## 0.46

- **Zeitalter:** Mechanik, Dampfzeit, Elektrozeit, Gnomen-Hochtechnik; Aufstiege und späte Forschungen kosten Zahnräder, Stahl und Leuchtspulen.
- **Wirtschaft:** Mechanikwerkstatt, Hochofen, Fabrik mit wählbarer Serie.
- **Strom:** späte Gebäude stehen ohne Strom still (Symbol, Warnung, Ursache); Kraftwerk; Reiter „Strom“ im Dorfzentrum; Dampfmaschine und Kraftwerk laufen nachts mit Vorrat.
- **Bergbau:** Bohrturm (Stein, Kohle, Eisen, spät Gold), endliche, einstellbare Vorkommen je Gebiet, Auffrischung im letzten Zeitalter.
- **Wohnen:** Mietshaus (30/40/50), Wohnblock (60/80/100), Strom als Bedürfnis; niemand geht mehr weiter als 200 m zum Schlafen.
- **Drohnen:** Drohnenhafen (4/6/8 Drohnen, 60/80/100 m) trägt, baut und repariert, Häfen geben Ware weiter; Arbeiterstufe 5 „Vernetzt“.
- **Militär:** Kanonenturm, Teslaturm, Kampfdrohne; Überfälle mit Panzerbanditen und Räuberdrohnen.
- **Endziel:** die Weltenuhr in fünf Abschnitten mit Feier, Statistik und dauerhaftem Bonus.

## 0.45

- **Zeitalter:** Siedlung, Dorf, Handwerk, Eisenzeit, Ritterzeit, Gildenzeit und vorerst Industrie; Gebäude und Forschungen neu verteilt, Bevölkerungsgrenze pro Zeitalter und pro Welt (Standard 2000).
- **Wohnen:** Hütte → Haus → großes Haus (5/7/9 Plätze), Langhaus (14), Steinhaus (18), Hausbonus +10 % Arbeit, Bedürfnisse großer Häuser (Nahrungsvielfalt, Brunnen).
- **Wirtschaft:** Ziegelei, Weberei (Tuch, Tuchweste), Hämmer für Arbeiter in Betrieben, Handkarren (dreifache Last).
- **Militär:** Armbrustschütze, Ritter, Katapult, Burg; Held als Anführer mit Aura und den Befehlen Sammeln, Angriff, Halten.
- **Welt:** Höhlen in sechs Stufen nach Entfernung, mehr Höhlen auf großen Welten; Erz-Karte mit Kohle und Eisen, Gold erst nach Erkundung (gespeichert je Clan).
- **Sonst:** Held folgt dem Spieltempo, `troops.json` für Mods, Dialog „Neue Welt“ passt auch bei 125 % Oberfläche.

## 0.44

- **Zeitalter:** Bedrohung, Bogenschützen bei Überfällen, Lagerzeit und Ausbaustufen 2/3 kommen aus `ages.json`; Zeile „Bedrohung“ im Dorfzentrum; nächstes Zeitalter im Baumenü ausgegraut.
- **Truppen:** Werte in `troops.json`; ausdrücklicher Angriffsbefehl auf fremde Helden.
- **Einstieg:** Aufgabenliste mit Tipps (`tasks.json`), Tastenleiste, Warnspalte links, die unter die Aufgabenliste rutscht.
- **Bedienung:** Ziffern wählen in Höhlen Waffen, im Baumenü Reiter, sonst Truppengruppen; Baumenü mit Gruppen; Forschungsfenster mit Reitern und Baum.
- **Tempo und Feierabend:** Spieltempo (F5/F6/F7) und Feierabend bei Nacht, beides im Dialog „Neue Welt“ einstellbar; Wegkosten in der Wegsuche, freie Arbeiter in der Nähe werden zuverlässiger gefunden.
- **Fehler:** Minen-Fels auf Client und Server mit derselben Höhe; Tempoleiste nicht mehr über Fenstertiteln; Testlauf meldet hängende Clients sofort (`[hang]`).

## 0.43

- **Spieler-Identität:** geheimer Schlüssel pro Server statt der öffentlichen Id; gespeicherte Passwörter verschlüsselt (Windows: DPAPI).
- **Server-Schutz:** kleine Pakete vor dem Login, Passwort-Sperre pro IP, Grenze für halboffene Verbindungen, Spam-Bremse (mittel), Updater prüft Prüfsummen, Wiederherstellen atomar.
- **Clans:** Startlager nur für den ersten Clan, 1 Spieltag Wartezeit beim Gründen, verlassene Clans ruhen für frühere Mitglieder (später KI-Dorf).
- **Kampf:** keine Überfälle auf Clans ohne Spieler online, Türme schießen auf Kriegsgegner, Kampfmeldungen nur an den Clan, Soldaten greifen fremde Helden an (halber Schaden), Anzeige „Bedrohung“, Ruinen verlieren nur eine Ausbaustufe.
- **Arbeiter:** Trägerzahl nach echter Traglast, „kein Weg“-Sperre für alle Aufträge, neue Kategorie „Handwerk“, Träger-Auslastung im Dorfzentrum.
- **Texte und Tests:** Tasten in Wiki, Ladetipps und Tooltips folgen der Belegung, „Umschalt“ statt „Shift“; Testlauf ohne alte Worktrees und mit 75 % CPU.

## 0.42

- **Welt:** Büsche geben 0–2 Holz (Reisigbündel entfernt), Höhleneingänge frei von Baumkronen, Planieren bis 32 × 32 m, Regen seltener, Gegner erscheinen außer Sicht (90 m von Gebäuden, 110 m vom Helden).
- **Portale:** Namen, Entfernungen schon beim Platzieren, Reichweite ausbaubar (400/650/900 m).
- **Oberfläche:** Linksklick läuft hin und öffnet, Rechtsklick auf Lager öffnet nur, Ziehen in Gebäude, kürzeres Baumenü, Tooltips nach 0,1 s, Untätige-Arbeiter-Symbol, Sägewerk mit Holz-Mindestbestand, Hilfe-Wiki (? oben links, F1).
- **Karte und Bild:** Karte mit Sitzungs- und Datei-Cache, Rechtsklick auf der Karte schickt Held oder Einheiten, ruhigere Schatten beim Zoomen, Bogenanimation, neue Turmleiter.
- **Signale und Höhlen:** Ping-Rad auf Q mit Ton und Kartenmarke; Höhlen betreten/verlassen durch kurzes Stehenbleiben, auch in der Ich-Ansicht.
- **Mehrspieler und Server:** Passwort erst beim Beitreten (speicherbar), Serverdaten im Ordner `Server/` neben dem Startskript, Clanfarben und Fahnen über Dorfzentren, Web-Verwaltung auf 127.0.0.1:7780.
- **Linux:** Wayland als Standard (X11 wählbar), Prüfsummen für Downloads (`SHA256SUMS`), Speichern bei SIGTERM/Strg+C, Menüeintrag mit Icons und AppStream-Daten, kleinere Laufzeit.

## 0.41

- **Biome:** **Grasland, Wald, Dschungel, Savanne, Wüste, Schneeland** mit eigenen Pflanzen, Farben auf der Karte und eigenem Wachstum für Bäume und Getreide. Im Schneeland ist immer Winter und das Wasser gefroren und begehbar; in der Wüste wachsen keine Bäume und Brunnen geben ein Zehntel. Jede Welt beginnt im Grasland mit Wald in der Nähe.
- **Arbeiter-Stufen und Träger:** **0 Befehle**, **1 Wiederholen**, **2 Dorf koordiniert**, **3 Selbstständig**, **4 Programmierbar** (Wenn-dann-Regeln). Neue Welten beginnen auf Stufe 0. **Träger** sind eine eigene Aufgabe (Dorfzentrum, Figur oder „Träger schicken“ am Gebäude); Müller, Schmied und Bergleute bleiben im Betrieb. Untätige Arbeiter und abgelehnte Befehle nennen immer einen Grund. Die Holzfällerhütte beschäftigt Arbeiter, Förster pflanzen ihren Bereich voll.
- **Weite Wege:** Einheiten, Gegner und Held finden über Furten, Pässe, Rampen, Stege und Eis zum Ziel, auch weit weg vom Spieler. Unerreichbare Ziele werden gemeldet und von der Auftragsbörse ausgelassen.
- **Überfälle, Ruinen und Siedlungen:** Überfälle wachsen mit Arbeitern, Gebäuden und Verteidigung und werden eine Minute vorher angekündigt. Zerstörte Gebäude hinterlassen eine **Ruine** (Wiederaufbau zum halben Preis); das Dorfzentrum ist geschützt. Siedlungen und Lager der Gegner wachsen, besiegte zahlen Tribut oder werden übernommen.

## 0.40

- **Hafen, Schiffe und Stege:** Neuer Baumenü-Reiter **Wasser** ab dem Zeitalter Dorf. Der **Hafen** steht am Ufer (das Gebäude dreht sich beim Platzieren selbst zum Wasser) und baut aus dem Dorflager **Segelboote** (4 Leute) und **Handelsschiffe** (12 Leute); seine Arbeiter reparieren beschädigte Schiffe in der Nähe mit Brettern. **Stege** ziehst du wie Wege vom Ufer ins Wasser: Held und Arbeiter laufen darauf, Schiffe legen dort an. **Rechtsklick auf ein Schiff** schickt den Helden oder die ausgewählten Leute an Bord; liegt Wasser dazwischen, kommt das Schiff ans Ufer. An Bord fährt das Schiff per Rechtsklick aufs Wasser oder mit den Bewegungstasten, die Leiste unten zeigt alle Leute an Bord, ein Klick auf den Namen lässt sie aussteigen. Schiffe lassen sich auch ohne Held auswählen und losschicken. Sinkt eins, retten sich alle ans nächste Ufer. Mehrere Spieler können mitfahren; wer die Verbindung verliert, sitzt beim nächsten Beitritt wieder an Bord.
- **Fischer mit Booten:** Die **Fischerhütte** hat einen Steg, je Arbeiter liegt dort ein Boot. Tiefes Wasser gibt mehr Fisch, viel befischte Stellen erholen sich nach einigen Minuten. Beim Bauen und im Fenster steht, wie gut der Fischgrund ist. An kleinen Gewässern wird vom Ufer geangelt.
- **Held:** Findet auch lange Wege um Mauern, Häuser und Felsen; ohne Weg geht er zum nächsten erreichbaren Punkt. Tritt beim Bauen selbst vom Bauplatz. **Höhlen** betritt er per Rechtsklick auf den Eingang. Schlägt im Laufen zu und trifft fliehende Gegner. Bewegungstaste und Sprung: über die Kante von Mauern und Plattformen, ohne Fallschaden.
- **Portale und Mauern:** **Portale** 6×3 Felder mit Bogen zum Hindurchgehen: 2,5 s Aufladen mit Lichtstrahl, bezahlt wird erst bei der Abreise, Weggehen oder ein Treffer bricht kostenlos ab. **Eine Steinmauer** statt zwei: oben begehbar, der Wehrgang führt über Steintore und durch Steintürme.
- **Dorf und Produktion:** **Minen-Ausbau „Fokus“**: drei Stufen, jede verdoppelt den Erzanteil (höchstens 90 %). Forschung **„Bauplanung“**: viele Gebäude auf einmal ausbauen (Dorfzentrum, „Ausbauten“). **Abrissmaterial** bekommt, wer die Arbeit macht. **Dampfmaschine** mit Brennstoff-Reihenfolge und Mindestbestand Holz. Gleiche Haufen dicht beieinander werden zu einem. Jeder Gegenstand zeigt „Hergestellt in: …“.

## 0.39

- **Größen und Preise:** **Kriegsakademie** 6×6, **Holzfällerhütte** 4×4. Alle Gebäude kosten **doppelt so viel Rohholz**. **Förster** und **Werkzeugmacher** stehen im Reiter „Produktion“.
- **Laden, Absturzbericht, Arbeit:** **Ladebildschirm** sofort nach dem Klick, mit den einzelnen Schritten. **Absturzbericht:** Wurde das Spiel nicht normal beendet, zeigt der nächste Start „Das Spiel ist beim letzten Mal abgestürzt“; der Bericht liegt in `%APPDATA%\Gnomeworks\crashes` (die neuesten 10, dazu `fehler.log` mit C#-Ausnahmen) und wird nirgendwohin geschickt. **Dorfzentrum** mit drei Reitern: „Dorf“ (Ausbildung, Überblick), „Arbeit“ (Arbeitsverteilung, Arbeiter-Intelligenz, Regeln) und „Lager“ (mit „Lager-Verlauf“, auch im Lagerhaus). **Höhlen:** Beutel, Truhe und Ausgang nur aus der Nähe, sonst „Geh näher heran“.
- **Schmelze und Eingänge:** **Schmelze** (Eisenerz → Eisenbarren) und **Köhlerei** (Holz → Holzkohle) mit Arbeiter; Reihenfolge der Brennstoffe und Mindestbestand Holz im Gebäudefenster einstellbar. Der **Werkzeugmacher** arbeitet drinnen nach Bedarf. Arbeiter und Soldaten benutzen immer die **Eingangsseite**.
- **Bezahlen und Abreißen:** Ausbau und Ausbildung nehmen erst das Dorflager, dann das Inventar, nie angelegte Ausrüstung. **Entf** öffnet das Abreißen-Werkzeug, der Held läuft selbst hin; Bäume und Felsen lassen sich einzeln oder mit einem Rahmen zum Räumen markieren.

## 0.38

- **Höhlen, Minen und Feinschliff:** **Echte Höhlen** mit geschlossener Decke, unebenen Felswänden und viel Deko (Spinnweben, Ranken, Tropfsteine, Pilze, Kristalle). **Minen** außen mit Holzportal im Fels, Schienen, Lore und Halden; der Fels dahinter ist fest. **Wege** 1–4 Felder breit mit weichen Rändern und abgeschrägten Ecken. **Arbeitsradius** für Förster, Jäger, Sammler und Holzfällerhütte einstellbar, Ausbaustufen vergrößern ihn. Schmiede arbeiten in der Waffenschmiede. Portal-Reisen werden gespeichert, Feinde und Wölfe greifen Portale an. Inventar immer am rechten Rand, lange Dialoge scrollen.

## 0.37

- **Portale, Größe und Wege:** **Portale** (Zeitalter Dorf): Reisen zu eigenen Portalen bis 400 m gegen eine Gebühr aus dem Dorflager, Heimportal, Arbeiter und Soldaten per Rechtsklick hindurchschicken. **Größere Gebäude:** Häuser und Lager 4×4, übrige Dorfgebäude 3×3 bis 7×6; alte Welten wachsen mit und rücken bei Platzmangel. **Wege und Ebenen:** eigener Bau-Reiter mit Steinrampe, Steintreppe, Wegen (+25 % Tempo), Planieren und der begehbaren **Steinmauer mit Wehrgang**. **Kriegsakademie:** alle Kriegsforschung als Baum an einem Ort. **Kamera:** was die Kamera zeigt, bewegt sich genau – auch mit der freien Kamera.

## 0.36

- **Spieltest-Runde:** **Kampf:** Pfeile treffen beim Aufschlag, keine Schüsse durch Mauern, Speer mit Reichweite, sicherer Wiedereinstieg. **Gebäude:** 45°-Tore, Reparieren unter 20 %, Flechtzaun und Reisigbündel aus Ästen, Holzfällerhütte. **Wirtschaft:** Priorität je Gebäude, Setzlinge/Rezepte sperren, Ein-/Auslagern kostet Zeit, Lagerplatz je Lager, Ausbau mit reserviertem Material. **Bedienung:** Inventar und Held gemeinsam auf E, Items an Arbeiter, „,“ durch alle Bewohner, „Rausholen“, farbige Kosten-Tabellen, Wartegründe der Arbeiter. **Forschung:** Arbeiter-Intelligenz im Dorfzentrum, Kosten je Zeitalter, Lagerbuch. **Erz** als Flecken, Minen direkt an der Felswand.

## 0.35

- **Gelände-Ebenen und fertige Versionen:** **Neues Gelände:** breite, fast ebene Hochflächen mit kurzen, steilen Felskanten (7–15 m); Hänge über 40° sind nicht begehbar, natürliche Durchgänge verbinden die Ebenen, Rampen gehen weiter. **Minen** rasten an der Felswand ein (nur auf gleich gutem Erz derselben Art) und sitzen mit Felsplatten in der Wand. Alte Welten werden einmal umgestellt (Sicherung als Zip). **Fertige Versionen** für Windows (`Gnomeworks.exe`) und Linux, Serverskripte laden das Spiel selbst, der Updater tauscht fertige Versionen mit Fortschrittsanzeige aus.

## 0.34

- **Spieltest-Runde:** **Stufe 50 fertig**, Stand 52 / 52. **Höhlen** nur noch in der Ich-Perspektive mit eigener Höhlen-Minikarte (nur Erkundetes, Ausgang markiert) und Kompass. **Waffen:** Held mit 1 Waffen- und 3 Werkzeugplätzen, **Waffenwerkbank** (Forschung „Waffenhandwerk“) für Schwert, Speer, Bogen und Pfeile, **Waffenschmiede** fürs Dorf; jede Ausbildung kostet eine Waffe aus dem Dorflager; Schnellleiste 1–4 in der Höhle. **Soldaten-Haltungen** Angreifen, Verteidigen, Fliehen, Standhaft plus „Stellung halten“; **Patrouille** über bis zu 12 Punkte mit Fahnen; **Sammelpunkt** mit Linie und Fahne in der Hand; Türme nur für Bogenschützen. **Rammbock und Krieger** zerstören Banditenlager und besiegen NPC-Siedlungen im Krieg. **Eisen und Kohle:** jede Stelle hat Eisen oder Kohle (0–35 %, Ebene „Erz“), innerhalb von 50 m beides; der Ofen macht aus 2 Eisenerz 1 **Eisenbarren**; Industrie-Forschungen und Ausbau auf Stufe 3 kosten Barren. **Gebäude:** Abreißen dauert mit Balken, Ausbau mit Balken und Held hämmert sofort; der Held arbeitet nur noch auf dem Feld mit; Mühle 6 Getreide → 1 Brot (Werkbank 12 → 1 von Hand); Arbeiter verschwinden in Mühle und Sägewerk und **schlafen** nachts oder beim Warten zu Hause; Trinken am Brunnen mit Animation. **Wald** wächst nicht mehr von selbst nach: liegen gebliebene Setzlinge wurzeln nach 5–10 min; Setzlinge 1 s halten zum Herausziehen; Reiter **„Deko“** mit 10 Objekten. **Forschung** „Wetterkunde“ (Labor, Handwerk) für die Vorhersage und „Gedankenlenkung“ (Industrie) für Bauen und Forschen aus der Ferne. **Bedienung:** Baumenü-Reiter „Spieler“, Sprinten Halten/Umschalten, Mausempfindlichkeit, mehrzeilige Gebäude-Hinweise, Warnungen an der Maus, freie Kamera mit Heldensteuerung, Leben mit Zähigkeit korrekt.

## 0.33

- **Spieltest-Runde:** **Militär komplett (Stufe 54):** **Stall** und **Reiter** (Anritt trifft doppelt), **Rammbock** gegen Gebäude von Kriegsgegnern (nur mit PvP), **feindliche Kriegstrupps** aus Banditenlagern und feindlichen Fraktionen (Krieger, Schützen, Rammböcke), jede Truppenart außer Krieger wird am eigenen Gebäude erforscht. **Soldaten** sehen je Art und Rang anders aus, gleiche Statusschilder einer Gruppe werden zusammengefasst, Schläge treffen beim Niederfahren der Waffe. **Minikarte** in der Ecke (Taste N) mit Wald, Felsen, eigenen und fremden Gebäuden, Wegpunkte-Liste (L). **Hochspannungsmast** aus Stein und Metall (20 m Spannweite), Dampfmaschine 50/70/90 kW, „Mehr“-Liste gruppiert. **Wetter** zeigt beim Aufziehen „… zieht auf“. **Ereignisse je Clan**. Förster holt auf Arbeiter-Stufe 0–1 Setzlinge selbst.
- **Minikarte und Wegpunkte-Liste:** **Minikarte** oben rechts unter dem Kompass: Gelände wie auf der Karte, eigener Held, Mitspieler in der Nähe, eigene Gebäude, Gegner und Wegpunkte (nur was dein Spiel wissen darf). Nach Norden oder mit der Kamera gedreht (N-Knopf, Optionen), Mausrad oder +/− zoomt, Klick öffnet die große Karte dort. Taste **N** blendet sie aus; unter Tage gibt es keine. **Wegpunkte-Liste** (Taste **L**, `/wegpunkt`, Knopf in der Karte): alle sichtbaren Wegpunkte nach Entfernung, **Ziel** für Kompass und Minikarte, bearbeiten, eigene löschen. Die Fahne eines Pfostens zeigt die Wegpunkt-Farbe; private Pfosten anderer bleiben neutral. Der Schalter „Wegpunkte“ bleibt gespeichert.

## 0.32

- **Spieltest-Runde:** **Wegpunkte** (Pfosten oder Umschalt+Klick auf der Karte) mit Name, Symbol, Farbe und „Teilen mit: Nur ich / Clan / Verbündete / Alle“, auf Karte und Kompass, `/wegpunkt`. **Nahrung** mit Grenze je Lebensmittel (Summe ohne eigenes Limit). **Dorfzentrum** mit Reitern Dorf und Lager; Umschalt/Strg+Klick lagert Stapel oder Stück ein; Mengenauswahl rastet ein (1 → 10 → 20). **Holzgenerator** 10 kW (Ausbau 15/20 kW), Brennbalken, Holz brennt sofort, Schalter an/aus. **Regen und Schnee** vor der Kamera, auch bei weitem Zoom. Ferne Wälder mit Jahreszeit, Brunnen ohne Flackern. **Treffer** erst beim Aufschlag. **Setzlinge** werden wieder eingesammelt (ab 0.34 wächst Wald nur aus liegen gebliebenen Setzlingen nach).

## 0.31

- **Spieltest-Runde:** **Mauern** schließen an Ecken sauber, neu **Steinmauer, Steintor, Steinturm** (Handwerk), der Held baut gezogene Linien selbst fertig, Rampen-Baustelle an ihrem Platz. **Höhleneingänge** in der Felswand, unter Tage keine Karte, Ich-Perspektive in Höhlen als Option (X). **Wetter** zieht langsam auf. **Trinken** per Rechtsklick am Brunnen. **Heldenfenster** mit fester Größe und Auswahl per Klick. **Forschung** nur im passenden Gebäude, im Rathaus Reiter je Stufe. **Handel** nur mit Mitgeführtem. **Chat:** Tab-Vervollständigung, `/hilfe` seitenweise, Rechte (`game.command.*`), anklickbare Chatzeilen. **Profiler** zum Hineinzoomen, Gebäude 2–3× schneller gezeichnet. **Gebäudefenster** ohne doppelte Lageranzeige, mit Fortschritt in Mühle und Sägewerk; **Lager** mit Gruppen Nahrung und Baustoffe; Ausbauten kosten später Bretter und Stein; **Wachturm-Menü** mit Ausbau und Besatzung; Baumenü-Reiter brechen um; „Ereignisse“ und „Untätige Arbeiter“ überlappen nicht mehr; mehrzeilige Tooltips.

## 0.30

- **Militär:** Die **Kaserne** bildet Krieger und Speerträger aus, der **Schießstand** Bogenschützen (Kosten aus dem Dorflager, Wohnraum, Unterhalt 1 Nahrung pro Minute). Truppenfenster mit Warteschlange, Abbrechen und **Sammelpunkt**. Soldaten verteidigen sich und das Dorf gegen Banditen und Wölfe (im Krieg mit PvP auch gegen andere Fraktionen), sammeln Erfahrung (Rekrut bis Elite) und werden an der Kaserne besser erforscht. Befehle: Rechtsklick bewegen/angreifen, **T** Patrouille, **G** Stellung halten, **V** Haltung, **Strg+1–9** Gruppen. Befehlen darf jedes Mitglied des Teams. **0.33:** Der **Stall** bildet **Reiter** aus (schnell, doppelter Hieb nach dem Anritt, schwach gegen Speere), die Kaserne den **Rammbock** (bricht Gebäude von Kriegsgegnern, nur mit PvP). Jede Truppenart außer Krieger wird an ihrem Gebäude erforscht (alte Spielstände behalten Speerträger und Bogenschützen). Banditenlager und feindliche Fraktionen schicken **Kriegstrupps** aus Kriegern, Schützen und Rammböcken, die mit Zeitalter und Bevölkerung wachsen. **0.37:** Alle Kriegsforschung (Truppenarten, Waffen, Rüstung, Wachtürme, Mauern, Held) gibt es nur noch in der **Kriegsakademie** (Tab „Verteidigung“, Zeitalter Dorf) als Forschungsbaum; Kaserne, Schießstand und Stall bilden nur noch aus.

## 0.20

- **Speichern und Mehrspieler-Last:** **Speichern im Hintergrund:** das Spiel stockt nur noch für einen kurzen Schnappschuss (riesige Welt ≈ 28 ms statt 1,1 s), Anzeige „Speichern …“, alte Dateien bleiben bei Fehlern erhalten. **Mehrspieler:** Mitspieler bekommen nur Änderungen aus ihrer Umgebung (≈ 1–1,3 km), der Beitritt ist rund 7× kleiner und dauert etwa 1 s.

## 0.19

- **Skalierung und Server:** Lasttests mit bis zu 30 000 Arbeitern (`--bench-load`, `tools/load_bench.ps1`, `tools/mp_load.ps1`); große Kolonien verteilen Aufträge schneller. Welten bis 100 000 × 100 000 getestet. **Sicherungen** als Zip (automatisch, beim Beenden, vor Updates) mit Wiederherstellen; beschädigte Spielstände werden erkannt. **Chat** (Enter) mit Admin-Befehlen (/kick, /ban, /save, /backup …), `server.json` für den dedizierten Server. Details: [SERVER.md](SERVER.md).
- **Fraktionen und Audio:** Im Mehrspieler eigene **Clans** gründen (Taste P), einladen (auch aus der Spielerliste), Beitritt anfragen, verlassen, entfernen; **alle Mitglieder steuern alles wie der Gründer** (Gebäude, Dorf, Berufe, Forschung, Lager, Handel), optional Ränge Anführer/Mitglied; Clan-Name über den Helden und auf der Karte; Bündnis, Krieg und **Handel** zwischen Clans; PvP als Servereinstellung (Standard aus). Geräusche arbeitender Gebäude, Umgebung nach Biom und Tageszeit, Musik je nach Lage, Regler „Oberfläche“.
- **Jahreszeiten und Wetter:** Vier **Jahreszeiten** (Länge pro Welt einstellbar) mit Schnee, Herbstlaub, Tageslänge und Wachstum je Jahreszeit; regionales **Wetter** mit Vorhersage (ab 0.34 erst nach der Forschung „Wetterkunde“ im Labor), Nebel, Schnee und Gewittern mit Blitzeinschlag.

## 0.18

- **Modding:** **Mod-Manager** (Hauptmenü → „Mods“): Mods pro Welt ein- und ausschalten, Ladereihenfolge, Abhängigkeiten mit Versionsbereichen, Konflikte, Prüfung der Daten mit Datei und Zeile. **Asset-Pakete**: Icons, Texturen, Sounds und glb-Modelle, mit Versionsprüfung im Mehrspieler. **Skript-Mods** in einer kleinen Lua-Teilmenge, abgeschottet und nur auf dem Server, mit Hooks wie „Gebäude fertig“ oder „Tagesbeginn“. Details: [MODDING.md](MODDING.md).

## 0.17

- **NPC-Fraktionen:** Drei **Siedlungen** pro Welt (Bauernbund, Händlergilde, ein feindlicher Clan), auf der Karte als Ebene „Siedlungen“. Betritt der Held eine Siedlung, zeigt ein Fenster Beziehung, Ziel und Angebote; **Handel** mit dem Dorflager verbessert die Beziehung. Fraktionen wachsen im Hintergrund; ein feindlicher Clan überfällt das Dorf selten.
- **Ereignisse:** Datengetriebene **Ereignisse** (`data/events.json`, moddbar) mit Bedingungen, Abklingzeit und **Ketten** (Wolfsspuren → Angriff → Beute, Dürre → schlechte Ernte → Regen, Flüchtlinge …). Fragen mit 2–3 Antworten; im Mehrspieler zählt die erste Antwort im Team. Ab 0.33 hat jeder Clan eigene Ereignisse (Fragen, Folgen, Belohnungen am eigenen Dorf); antworten dürfen nur seine Mitglieder. „Chronik“ und Kartenebene „Ereignisse“.

## 0.16

- **Strom und Industrie:** **Strommast** (Zeitalter Industrie) verbindet alles im Umkreis von 8 m von selbst: Erzeuger, Verbraucher, andere Masten; jedes Netz hat eine eigene Bilanz (Fenster: Erzeugung/Verbrauch). Leitungen werden nicht verlegt. **Dampfmaschine** (Forschung Dampfkraft): ein Heizer feuert mit Holz aus dem Lager, 50 kW. **Mühle und Sägewerk** arbeiten mit Strom doppelt so schnell, ohne Strom wie bisher.
- **Attribute und Runen:** Heldenwerte (Leben, Rüstung, Schaden, Angriffstempo, Laufgeschwindigkeit, Abbautempo) nach dem Regelvertrag 2.0. **Heldenfenster (K)** mit Erklärung jeder Quelle. **8 Runen** in 3 Runenplätzen mit Stapelregeln (abnehmend, höchstens 2, nur 1, stärkste der Gruppe); Wölfe, Banditen und Höhlenbosse lassen Runen fallen. Der Server prüft jedes Einsetzen.
- **Heldenfortschritt:** **Erfahrung und Stufen** (Kampf, Bauen, Mitarbeit, Forschung), Skillpunkte für drei **Skillbäume**: Kämpfer, Baumeister (Aura für Arbeiter), Sammler. **Ausrüstung** in drei Plätzen (Kopf, Körper, Amulett), an der Werkbank oder als Beute. **Fähigkeiten:** Taste 1 „Kampfschrei“, Taste 2 „Wirbelschlag“ mit Abklingzeit.
- **Höhlen und Bosse:** 8 **Höhleneingänge** pro Welt (Karte: Ebene „Höhlen“). Drinnen ein erzeugtes Raum- und Gangsystem mit Fledermäusen, Spinnen und Skeletten, am Ende der **Höhlentroll** mit Lebensleiste und zwei angekündigten Spezialangriffen (seit 0.40: **Bodenstampfer** im Kreis, **Keulenschwung** vor ihm; Fläche am Boden und Hinweis oben füllen sich bis zum Einschlag). Danach ist die Höhle geräumt, die Truhe enthält Erz, Gold, Kristalle und manchmal eine Rune. Nach 4 Spielstunden ziehen wieder Monster ein.

## 0.15

- **Dorf-Ausbau:** **Spieler- und Dorfgebäude** getrennt: Werkbank, **Spielerlager** und Säge benutzt der Held selbst; Mühle, Mine, Sägewerk und Co. betreiben Arbeiter. Ein Linksklick auf ein Dorfgebäude in der Nähe öffnet sein Fenster (Arbeitsplätze, Lager, Ausbau). **Ausbau** von Gebäuden (mehr Arbeitsplätze und Lager, kostet Rohholz). **Sägewerk** (Zeitalter Dorf), größere **Mine** mit Eingang im Hang, Eingänge werden hervorgehoben und frei gehalten. Die **Mühle** braucht 8 Getreide pro Brot, die Arbeiter gehen hinein. **Nahrung als eigene Gegenstände** im Lager (Äpfel, Brot, Fisch, Jagdfleisch …), entnehmbar; Gnome essen aus ihrem Nahrungsplatz. **Werkzeugmacher**: fertigt Steinwerkzeug nach Bedarf (ab 0.39 arbeitet er wie der Waffenschmied im Gebäude); ohne ihn machen sich die Arbeiter ihr Werkzeug selbst, Bauern bekommen einen **Rechen**. **Nachfrage statt Kahlschlag**: gesammelt wird nur, solange im Lager Platz ist; Gnome am vollen Lager nehmen sofort andere Arbeit, untätige helfen beim Bauen, sonst ruhen sie 30–60 s. Gnome fällen mit 25 %, die Säge braucht 10 s. **Forschung auf Gebäude verteilt** (Dorfzentrum, Schule, Kaserne, Labor; 26 Forschungen), Kosten zuerst aus dem Lager, der Rest vom Helden; der Aufstieg ins nächste Zeitalter (5/5/10 min) steht groß unter der Rohstoffleiste. **Steuerung:** Befehle auch ohne Z-Modus, Kompass-Klick dreht um 90° (Umschalt 45°), zu weit entfernte Bauplätze orange mit Grund. Fehler behoben: Lager über der Grenze (700/600), +25 % Lager, Dach des Lagerhauses, Hover-Schrumpfen, „1/2“.

## 0.14

- Gegner (Weltoption Aus/Friedlich/Normal/Stark): Wolfsrudel, Banditenlager und Raubzüge, Kampf für Held und Arbeiter, Waffen (Holzkeule, Speer), Alarm; Verteidigung: Holzpalisade als gezogene Linie, Tor, Wachturm mit Schützen, Gebäude-Lebenspunkte und Reparatur; Lebensleiste über den Helden, Todesanimation mit Todessound für Arbeiter und Held; Tierhaltung (Weide, Hühnerstall, Hirte, Wolle, Eier, Fleisch); Rampen graben auf Plateaus; Protokoll 10.

## 0.13

- Bauablauf mit Hammer, Baubalken und Hilfe untätiger Arbeiter, Platzieren aus der Ferne, Werkzeug-Haltbarkeit, Mine, Brunnen und Wasservorrat, Förster mit Setzlingen und Arbeitsbereichen, Feldpflege, Held arbeitet mit, Ziel-Linien, Karte, freie Kamera, Terrassen-Gebirge, eigene Mauszeiger.

## 0.12

- Auftragsbörse, Lagerplatz je Rohstoff, Nahrungskette (Feld, Mühle, Fischer, Jäger, Sammler, Förster), Forschung und Zeitalter, 10.000 Gnome mit grober Fernsimulation, Förderbänder entfernt.

## 0.11

- Wegfindung für Klicks; Dorfzentrum mit gemeinsamem Dorflager, Rohstoffleiste, Arbeiter-Ausbildung, Lager und Haus; Gebäude als Baustellen; Arbeiter-Gnome mit Rahmenauswahl und Befehlen (fällen, abbauen, tragen, bauen); Hunger/Durst als Welteinstellung.

## 0.10

- Überarbeitung nach Spieltest: Werkbank und Lagerfeuer mit eigenem Fertigungsfenster (Zutaten und Ergebnisse liegen in der Station), Mengenwahl ±1/5/10, ½, Max, Baumenü mit Reitern, Fundamente unter Gebäuden am Hang, Springen und Überlaufen niedriger Gebäude, UI-Skalierung mit der Fenstergröße; Keller und Bild↑/↓-Ebenenansicht entfernt.

## 0.9

- Kellerzugang mit Kellerraum auf Ebene −1, Ofen und Säge als Maschinen, Strom mit Wasserrad, Holzgenerator, Strommasten und Lampe, Förderbänder, Greifer und Sortierer.

## 0.8

- Eventbus mit Weltstatistik, Wegweiser als erstes Objekt, Daten-Mods aus `mods/` (Beispiel-Mod, Prüfung im Mehrspieler), Ebenen −1/0/+1 mit Holzplattform und Holztreppe und Ausblenden oberer Ebenen, Tag-Nacht-Zyklus mit Uhr, Wetter (Klar, Bewölkt, Nebel, Regen, Gewitter).

## 0.7

- Bauen (Taste B) mit Vorschau, Drehen und Abreißen, Kiste mit Lager-Oberfläche, Werkbank und Lagerfeuer als Stationen mit eigenen Rezepten, Bratapfel und geröstete Kiefernsamen, Lagerfeuer-Licht.

## 0.6

- Herstellen von Hand (Taste C, Warteschlange, Stein- und Feuersteinwerkzeuge, Bretter), Hunger, Durst und Leben mit Anzeige, Essen (Rechtsklick) und Trinken (Linksklick auf Wasser), Nahrung von Bäumen, Debug-Fenster (F2), Neigen ohne Standardtaste.

## 0.5

- Mehrspieler: Hauptmenü Einzel-/Mehrspieler, Serverliste, „Für Mitspieler öffnen“, Dedicated Server, Regeln beim Host/Server (Abbau, Beutel, Inventar), andere Spieler mit Farbe, Namen und Glättung, Spielerliste (Tab), Spielstand pro Mitspieler, automatischer Mehrspieler-Test.

## 0.4.3

- Suche in der Tastenbelegung (Taste oder Aktion), Inventar auf E, Kamera drehen ohne Standardtaste, Steuerungsmodus V entfällt (Figur blickt in Laufrichtung), Startlautstärken 60/10/60/30 %, Hover zeigt Schläge und Ertrag.

## 0.4.2

- Update-Dialog: Anmeldung bei GitHub per Knopf (privates Repository).

## 0.4.1

- Leisere Startlautstärke, eigener Regler für Umgebungsgeräusche.

## 0.4

- Optionen, Sounds, Hervorhebung, ferne Bäume, Updater, neue Maussteuerung.

## 0.3

- Abbauen und Inventar.

## 0.2

- Spielfigur.

## 0.1

- Welt, Gelände-Streaming, Kamera, Spielstände.
