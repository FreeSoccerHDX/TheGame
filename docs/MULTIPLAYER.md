# Multiplayer – Design (Version 0.6, Roadmap-Stufen 12–16, 18–19)

Ziel: Ab jetzt wird jede Funktion von Anfang an im Mehrspieler mitgetestet. Einzelspieler ist
technisch dasselbe wie ein Host ohne Mitspieler.

## Begriffe

| Begriff | Bedeutung |
|---|---|
| Authority | Der Prozess, dem die Welt gehört: Einzelspieler, Host oder dedizierter Server. Nur er ändert Rohstoffe, Beutel und Inventare (`GameAuthority`). |
| Client | Ein Spieler, der einer fremden Welt beitritt. Er spiegelt den Zustand (`ClientMirror`) und schickt Befehle. |
| Host | Ein Spieler, dessen eigene Welt per „Für Mitspieler öffnen“ im Netz erreichbar ist. Spielt selbst mit (NetId 1). |
| Dedizierter Server | `--headless -- --server --world=<Name> [--port=7777]`: Authority ohne Bild und ohne eigenen Spieler. 0.35: mit der fertigen Version über `Server starten.cmd` bzw. `start-server.sh` ([SERVER.md](SERVER.md)). |
| NetId | Sitzungs-Id einer Verbindung (Godot-Peer-Id). 1 = Server/Host. |
| PlayerId | Dauerhafte Id aus den Einstellungen (GUID). Benennt die Spielerdatei `players/<PlayerId>.json` auf dem Server. |

## Architektur

```
             Einzelspieler / Host                               Client
 ┌─────────────────────────────────────────┐        ┌──────────────────────────────┐
 │ PlayerCharacter ─ IGameActions.Send ──┐ │        │ PlayerCharacter ─ Send ─┐    │
 │ InventoryWindow ─┘                    ▼ │        │ InventoryWindow ─┘      ▼    │
 │                   LocalActions ─► GameAuthority  │                  ClientMirror │
 │                        ▲           │  (Regeln)   │                    │     ▲    │
 │       EventReceived ───┘           ▼             │   GameCommand ─────┘     │    │
 │                       IEventSink (LocalSink      │   (zuverlässig)          │    │
 │                       oder NetServer) ──────────────► GameEvent ───────────┘    │
 │ MoveState ◄─────────── NetServer ◄────────────────── MoveState (20/s, unzuverl.) │
 └─────────────────────────────────────────┘        └──────────────────────────────┘
```

* **Vertrag:** `src/Net/NetContracts.cs` (Befehle, Ereignisse, MoveState, Schnittstellen).
  `src/Net/*.cs` ist frei von Godot-Typen und wird in `tools/CoreTests` mitkompiliert.
  Godot-abhängiger Netzcode liegt in `src/Net/Transport/`.
* **Befehle** (`GameCommand`): Schlag auf Knoten, Beutel nehmen, Slot ablegen, Inventar
  verschieben/teilen/sortieren; ab 0.6 (Protokoll 2) Herstellen und Abbrechen, Essen eines Slots,
  Trinken an einem Wasserpunkt; ab 0.7 (Protokoll 3) Gebäude bauen und abreißen und Gegenstände
  zwischen Inventar und Kiste verschieben; ab 0.13 (Protokoll 9) Held baut per Schlag, Mitarbeiten in Betrieben
  (`HeroWorkCommand`), Entnehmen aus dem Dorflager, Trinken am Dorfzentrum aus dem Wasservorrat, Setzling pflanzen,
  Arbeitsbereich verschieben; Werkzeug-Abnutzung, Arbeiter in Minen (`UnitActivity.Inside`) und gepflanzte/geräumte
  Baumstellen gehen über die bestehenden Einheiten-, Gebäude- und Knoten-Ereignisse; ab 0.14 (Protokoll 10) Gegner schlagen
  (`HitEnemyCommand`), Alarm, Palisade als Linie (`PlaceWallCommand`), Rampe graben (`PlaceRampCommand`), Herde (`HerdCommand`);
  Ereignisse für Treffer, Pfeile, Gebäudeschaden, Lebenspunkte der Helden (`PlayerHealthEvent`), Fallen und Aufstehen
  (`HeroDownEvent`, `HeroRespawnEvent`) und Geländeänderung (`TerrainEditEvent`); ab 0.15 (Protokoll 11) Gebäude ausbauen
  (`UpgradeBuildingCommand`), Nahrung entnehmen und Nahrungsplatz der Arbeiter (`WorkerFoodCommand`), Forschung pro Gebäude,
  Werkzeugmacher und Kosten aus dem Inventar des Helden; ab 0.16 (Protokoll 12) Runen einsetzen/herausnehmen
  (`SocketRuneCommand`, `UnsocketRuneCommand`), Skills, Ausrüstung und Fähigkeiten (`LearnSkillCommand`, `EquipCommand`,
  `UseAbilityCommand` …), Höhlen betreten und verlassen (`CaveCommand`) mit `CaveStateEvent`, `CaveTravelEvent`, `BossSlamEvent`; ab 0.17 (Protokoll 13) NPC-Fraktionen (`FactionCommand`, `FactionStateEvent`, `FactionTravelEvent`), Ereignisse mit Antworten (`EventChoiceCommand`, `WorldEventEvent`) und Intelligenzstufen der Arbeiter; ab 0.18 (Protokoll 14) Asset-Pakete im Snapshot (Beitritt nur mit gleichen Paketen und Prüfsummen), genaue Ablehnung bei abweichenden Mods und Skript-Mods, die nur auf dem Server laufen. Ab 0.19 (Protokoll 15) Chat und Admin-Befehle (`ChatCommand`, `ChatEvent`, `AdminStateEvent`, Passwort im Hello), Spieler-Fraktionen und Diplomatie (`DiplomacyCommand`, `TradeCommand`, `HitBuildingCommand`, `TeamsEvent`), Jahreszeiten und Vorhersage im Uhr-Abgleich sowie Blitze (`LightningEvent`). Ab 0.20 (Protokoll 16) Interesse-Bereiche (`InterestEvent`): Gäste bekommen Bäume, Haufen, Einheiten und Gebäudedetails nur aus ihrer Umgebung, der Beitritts-Snapshot enthält nur diese Regionen. Ab 0.30 (Protokoll 17) Clans mit gleichen Rechten für alle Mitglieder (`DiplomacyCommand` mit Anfrage, Aufnahme, Entfernen, Führung, Einstellung, Reise), Intelligenzstufen einzelner Arbeiter (`WorkerMindCommand`) und Truppen (`TrainTroopsCommand`, `TroopCommand`, `TroopArrowEvent`); ferne Maschinen laufen grob und werden beim Betreten eines Interesse-Bereichs genau nachgerechnet. Ab 0.31 (Protokoll 18) Befehlsliste je Spieler mit Rechten (`CommandListEvent`), anklickbare Chat-Bausteine (`ChatEvent.Parts`, `ChatClickCommand`), Wetterübergänge im Uhr-Abgleich (`WorldClockSync.RampFrom/RampSeconds`) und Trinken am Brunnen über `TownDrinkCommand`. Ab 0.32 Generatoren an/aus (`SetGeneratorCommand`, Clan-Recht „Benutzen“; `Building.Off`, `BurnItem`, `BurnLeft` reisen mit dem Gebäude) und Wegpunkte (`WaypointCommand`, `WaypointsEvent`): Der Server schickt jedem Spieler nur die Wegpunkte, die er nach „Teilen mit“ sehen darf (Nur ich, Clan, Verbündete, Alle) – beim Beitritt vollständig und bei jeder Änderung, unabhängig von Entfernung und Interesse-Bereichen; „Nur ich“ verlässt den Server nie zu anderen. Clan-Beitritt zeigt die Clan-Wegpunkte sofort, Austritt blendet sie aus. Gespeichert in `entities/waypoints.json`. Die Authority prüft jeden Befehl (Reichweite zur zuletzt Ab 0.32 (Protokoll 19) Wegpunkte je Spieler nach „Teilen mit“ (`WaypointCommand`, `WaypointsEvent`, nur an Berechtigte), Angriffsbeginn mit Ausholzeit (`UnitStrikeEvent`), Generator an/aus (`SetGeneratorCommand`), einzelne Plätze einlagern (`VillageDepositCommand.Slot/Count`). Ab 0.33 (Protokoll 20) tragen Ereignisse ihren Clan (`EventEntry.Team`): jeder Clan bekommt eigene Fragen, Folgen und Belohnungen, die Ereigniskarte zeigt nur die des eigenen Clans, und `EventChoiceCommand` nimmt die Authority nur von Mitgliedern dieses Clans an (Antworten mit Kosten brauchen das Clan-Recht „Verwalten“). Ab 0.34 (Protokoll 21) Waffen- und Werkzeugplätze des Helden (`InventorySyncEvent.Gear`, `NetPlayerState.Gear`, `UnequipGearCommand`), Haltungen, Patrouillen-Punkte und Turmbesatzung (`TroopCommand.Points`, Ops „garrison“/„hold“), zeitliches Abreißen (`RemoveBuildingCommand.Cancel/Timed`, `Building.Demolish`), Schlafplatz der Arbeiter (`Unit.Home`), Setzlinge herausziehen (`PullSaplingCommand`, `ItemPile.SproutAt`), Belagerung von Lagern und Siedlungen sowie Debug-Befehle für Forschung und Ausrüstung. Ab 0.35 (Protokoll 22) neuer Geländegenerator 3 mit Ebenen und Felskanten (`generatorVersion` 3, eingeebnete Flächen als `"pad"` in `terrain.json`); Gäste brauchen dieselbe Version, alte Welten stellt der Server beim ersten Laden um. Ab 0.36 (Protokoll 23) eine Mauerlinie als ein Ereignis (`BuildingsPlacedEvent`), Forschungstempo im Job (`ResearchJob.Rate`), Gebäude-Einstellungen (`BuildingSettingsCommand`: Priorität, gesperrte Erzeugnisse), Items an Arbeiter (`WorkerGiveCommand`), Rausholen (`KickOutCommand`), Lagerbuch (`StockHistoryCommand`/`StockHistoryEvent`, nur an den Fragenden), Wartegründe der Arbeiter (`Unit.WaitReason`) und Pfeile, die erst beim Aufschlag treffen; Gegner und Soldaten im ganzen Interesse-Bereich fünfmal je Sekunde. Ab 0.37 (Protokoll 24) Portale (`PortalCommand`, `PortalTravelEvent`), Kamerapunkt der Gäste (`CameraFocusCommand`, siehe „Kamerapunkt (0.37)“), Planieren (`LevelGroundCommand`) und Steinrampen (`PlaceRampCommand.Def`). Ab 0.38 (Protokoll 25) Arbeitsradius (`SetWorkRadiusCommand`), Wegbreite (`PlaceWallCommand.Width`), Portal-Reisen der Einheiten (`Unit.PortalTrip`). Ab 0.40 (Protokoll 27) Boote und Schiffe: alle Befehle in `BoatCommand` (segeln, anhalten, steuern, an Bord, aussteigen, bauen, abwracken), dazu `BoatUpsertEvent`, `BoatRemovedEvent`, `BoatPosesEvent` (Positionen fahrender Boote, eigene überall, fremde nur im Interesse-Bereich) und `BoatHeroEvent` (an den Spieler, der ein- oder aussteigt). Leute an Bord stehen im Boot (`Boat.Crew`, `Boat.Heroes`), nicht unter den Einheiten; ein Platz gehört der Spieler-ID und bleibt bei einem Verbindungsabbruch. Ab 0.40 laden Portalreisen des Helden 2,5 s auf (`PortalGateEvent` an alle, Gebühr erst bei der Abreise), `PortalTravelEvent.Facing` ist die Blickrichtung bei der Ankunft.
  bekannten Position, Werkzeug im Inventar, Schlagrate, Platz, Rezept und Zutaten, Station in der Nähe, Wasser, Bauplatz und Baukosten).
* **Ereignisse** (`GameEvent`): Knoten geändert (an alle, mit Effekt Schlag/Fällen/Zerbröseln),
  Beutel neu/geändert/weg (an alle), Gebäude neu/geändert/weg samt Kisteninhalt (an alle), Inventar, Gewinn, Hinweis, Arbeit beendet, Herstell-Warteschlange,
  Sättigung/Wasser/Leben (nur an den betroffenen Spieler).
* **Zeitabhängige Regeln:** `GameAuthority.Tick` läuft beim Besitzer der Welt jedes Bild
  (Einzelspieler nicht während der Pause): Herstellen (`GameAuthority.Crafting.cs`) und Hunger,
  Durst, Leben (`GameAuthority.Vitals.cs`). Werte gehen gedrosselt an den Spieler (höchstens
  einmal pro Sekunde, sofort nach Essen/Trinken) und werden in `players/<Id>.json` gespeichert;
  die Warteschlange wird nicht gespeichert (Zutaten werden erst beim Fertigstellen genommen).
* **Bewegung:** Jeder Client bewegt seine Figur selbst (sofort, ohne Verzögerung) und schickt
  `MoveState` 20-mal pro Sekunde. Der Server prüft Plausibilität (Geschwindigkeit, Weltgrenze)
  und schickt sonst eine Korrektur. Andere Figuren werden mit ca. 100 ms Puffer interpoliert.
* **Effekte:** Schläge, Fällen, Zerbröseln und Schwebetexte entstehen aus den Ereignissen –
  beim Einzelspieler sofort (synchron), beim Client nach einer Paketlaufzeit.
* **Zeit:** `WorldChanges.Now` (Spielzeit der Welt) kommt vom Server (Welcome und laufend),
  damit Nachwachsen auf allen Rechnern gleich gerechnet wird.

## Protokoll

ENet (`ENetMultiplayerPeer`) mit `SceneMultiplayer.SendBytes`, Nachrichten als JSON (UTF-8).
Kanal 0 zuverlässig geordnet (Handshake, Befehle, Ereignisse), Kanal 1 unzuverlässig
(Bewegung). Ablauf:

1. Client → `Hello(ProtocolVersion, GameVersion, PlayerId, Key, Name, Password, Skin)` (0.43: `Key` = geheimer Schlüssel
   des Spielers für diesen Server, siehe „Spieler-Identität“; `Skin` = Aussehen als kurzer Text, `Net/HeroSkin.cs`. Der
   Server begrenzt jeden Wert und gibt ihn in `PlayerInfo.Skin` weiter. Beide Felder sind optional: Protokoll 34 bleibt,
   ältere Versionen zeigen den gewöhnlichen Gnom)
2. Server → `Welcome(NetId, Welt: Name/Seed/Größe, WorldSnapshot, eigener PlayerState mit
   Position und Inventar, Spielerliste)` oder `Reject(Grund)` (Version, voll, Name doppelt …)
3. Danach: `PlayerJoined/PlayerLeft`, `Moves` (Sammelpaket mit Serverzeit), `Correction`,
   `Command`, `Event`, `Ping/Pong`.
4. Stufe 5: Der `WorldSnapshot` im Welcome trägt die Objekte der Welt (`Entities`, z. B. den
   Wegweiser) und die aktiven Daten-Mods des Servers (`Mods`: Id, Version, Prüfsumme). Weichen die
   Mods des Clients ab, bricht er den Beitritt ab („Mods passen nicht zum Server: …“, siehe
   [MODDING.md](MODDING.md)).
5. Weltzeit und Wetter (Stufe 29): Die Authority besitzt die `WorldClock` (Uhrzeit, Tag, Tageslänge
   `dayMinutes` aus `balancing.json`). `WorldSnapshot.Clock` beim Beitritt, danach alle 10 s ein
   `TimeEvent`; Clients rechnen dazwischen selbst weiter. Das Wetter (Klar, Bewölkt, Nebel, Regen,
   Gewitter; nur Optik) folgt einem festen Plan aus Seed und Zeit, alle Seiten berechnen dasselbe.

## Bekannte Server und Statusfrage (0.49)

* Jeder Server hat eine öffentliche, feste Kennung (`PlayerIdentities.ServerId`, aus dem Salz in `identities.json`
  abgeleitet): dieselbe an jeder Adresse und für jede Welt.
* Vor dem `Hello` fragt der Client `StatusAsk(Nonce, PlayerId)`; der Server antwortet `Status(ServerId, World,
  GameVersion, Protocol, Data, Generator, Players, MaxPlayers, Password, Access, Nonce, Proof)`. Die Serverliste stellt
  dieselbe Frage ohne beizutreten (`ServerProbe49.cs`).
* Kennt der Client die Kennung, beweisen beide Seiten mit einem gemeinsamen Token (HMAC über beide Nonces), dass sie die
  sind, die sie vorgeben. Der Schlüssel geht dabei nie über die Leitung; ein fremder Server, der die Kennung nur
  behauptet, bekommt weder Schlüssel noch Beweis. So bleibt der Held auch an einer neuen Adresse derselbe.
* Wird die Adresse eines Listeneintrags geändert, geht der Schlüssel mit (`ClientSecrets.MoveAddress`).
* Kommt jemand unter einem bekannten Namen mit anderer Kennung, sagt es ihm das Spiel (`ServerSession.NameKnown`). Der
  Host gibt ihm den früheren Helden mit `/identity <name>` zurück.
* Passt etwas nicht, entscheidet `JoinFit` (Version, Protokoll, Weltgenerator, Prüfsumme der Grunddaten ohne Wiki und
  Aufgaben) und sagt, wer aktualisieren muss. Serverliste und Beitritt benutzen dieselbe Regel.
* Im selben Netz: Die Serverliste ruft per UDP-Broadcast auf Port 7776 (`LanFinder49.cs`), offene Welten antworten mit
  ihrem Spielport. Der Aufruf verlässt das eigene Netz nicht. UPnP gibt es bewusst nicht: Das Spiel ändert keinen Router.

## Host-Dorf, Gäste und Mitglieder (0.49)

* Mit dem Öffnen wird das gemeinsame Dorf (Team 1) zum Clan des Hosts (`HomeClan49.cs`,
  `GameAuthority.HomeClan49.cs`). Neue Spieler sind Gäste oder Mitglieder (`newPlayers`). Gäste helfen mit; abreißen,
  forschen, ausbauen und Vorräte ausgeben dürfen nur Mitglieder. Das prüft allein der Server.
* Mitglieder bleiben gespeichert; wer schon einmal da war, ist beim Wiederkommen, was er war. Im Einzelspieler und nach
  „Für Mitspieler schließen“ gilt die Regel nicht. Dedizierte Server ohne `newPlayers` verhalten sich wie bis 0.48.
* Neben einem fremden Dorfzentrum darf niemand bauen, außer Verbündete. Der Chat des Dorfs meldet, wer was abreißt.

## Verbindung verloren (0.49)

* `Bye(Text, Kind)`: `kicked`, `closed`, `restart`, `replaced`, `rejoin`. Bei `restart`, `rejoin` und einem Abriss der
  Leitung versucht es der Client von selbst wieder (Countdown, „Jetzt verbinden“, „Abbrechen“; `MainReconnect49.cs`).
* Nach 2 s Stille zeigt ein Banner oben, wie lange das Spiel noch wartet (`ConnectionBanner49.cs`).

## Spieler-Identität (0.43)

* Die PlayerId ist öffentlich (Spielerliste, `/players`) und reicht nicht zum Anmelden. Jeder Client erzeugt pro
  Server (0.49: je Server-Kennung, nicht mehr je „host:port“) einen zufälligen geheimen Schlüssel (256 Bit) und schickt ihn mit dem ersten `Hello`.
* Der Server speichert nur einen gesalzenen SHA-256-Hash je PlayerId in `identities.json` neben `server.json`
  (`PlayerIdentities.cs`). Neue Id = an den Schlüssel des ersten Beitritts gebunden; bekannte Id mit richtigem
  Schlüssel = derselbe Spieler (Inventar, Clan, Adminrechte, Sperren); bekannte Id (oder die des Hosts) mit
  anderem Schlüssel = eigene neue Identität (Id aus dem Schlüssel abgeleitet), nie die des anderen.
* Client: Schlüssel und gespeicherte Passwörter in `settings.secrets.json` neben `settings.json`
  (`ClientSecrets.cs`): unter Windows mit DPAPI für den Windows-Benutzer verschlüsselt, sonst unverschlüsselt mit
  Dateirechten 600. Wer die Datei verliert, bekommt auf dem Server eine neue Identität.
* Konsole und Web-Verwaltung finden Spieler über Namen (auch offline: Name des letzten Beitritts) oder Spieler-Id.
  Test: `mp_test.ps1 -Only ident43`.

## Speichern

* Einzelspieler und eigener Spieler des Hosts: wie bisher `players/local.json`.
* Mitspieler: `players/<PlayerId>.json` im Spielstand des Hosts/Servers (Position, Blick,
  Inventar). Beim Wiederkommen steht man dort, wo man gegangen ist, mit seinem Inventar.
* Clients speichern nichts von der fremden Welt.
* Die Weltzeit steht in `metadata.json` (`WorldHours`, Stunden seit Tag 1, 00:00; fehlt = 08:00).

## Bedienung

* Hauptmenü → **Mehrspieler**: Spielername und Serverliste (hinzufügen, bearbeiten/umbenennen,
  entfernen, „Direkt verbinden“). Adressen als `host`, `host:port` oder `[ipv6]:port`.
* Pausemenü → **Für Mitspieler öffnen**: Fenster mit den Adressen („Im selben Netz“, „Übers Internet“, je mit
  „Kopieren“), Hinweisen zu Port und Firewall und den Einstellungen: Passwort, Plätze, Gäste oder Mitglieder, wer
  beitreten darf, PvP, „beim Laden wieder öffnen“. Später im Pausemenü unter **Mitspieler und Einstellungen**.
  Als Client: **Verbindung trennen** statt Speichern.
* **Tab** (halten): Spielerliste mit Ping. Namen schweben über den anderen Figuren.
* Meldet sich jemand mit derselben PlayerId und demselben Schlüssel erneut an (z. B. nach einem Absturz), ersetzt
  die neue Verbindung die alte.
* Beim ersten „Für Mitspieler öffnen“ fragt Windows nach der Firewall-Freigabe; für Spieler außerhalb
  des Heimnetzes muss der Port (UDP, Standard 7777) im Router weitergeleitet werden.

## Kommandozeile (nach `--`)

| Schalter | Wirkung |
|---|---|
| `--server` | Dedizierter Server (mit Godot `--headless`). Dazu `--world=<Name>`, `--seed=`, `--size=`, `--port=`, `--bind=<IP>`, `--max-players=`, `--stop-file=<Datei>` (beendet und speichert, sobald die Datei existiert), `--quit-after=<s>` |
| `--join=host:port` | Tritt beim Start direkt bei; `--name=`, `--player-id=` |
| `--host=<port>` | Startet bzw. lädt eine Welt und öffnet sie (mit `--bind=127.0.0.1` nur lokal) |
| `--new-players=members/guests`, `--access=open/ask/list`, `--host-password=`, `--ask-seconds=`, `--lan-port=`, `--reconnect` | 0.49 für Tests: Rechte neuer Spieler, Zugang, Passwort und Wartezeit des Hosts, Port für den Aufruf im Netz, eigene neue Versuche eines Testclients |
| `--mods=<Ordner>` | Eigener Mod-Ordner statt `%APPDATA%\Gnomeworks\mods` (Tests, mehrere Mod-Sets) |
| `--time=HH:MM`, `--weather=<klar/bewölkt/nebel/regen/gewitter>` | Uhrzeit bzw. festes Wetter beim Laden/Erstellen einer Welt (Tests); `--log-time` schreibt `[mp] time:`-Zeilen bei jedem `TimeEvent` |
| `--mp-test=<Rolle>` | Testablauf für `tools/mp_test.ps1` (a, b, host, walk, rejoin, reject), Dauer `--mp-time=`, nur bestimmte Schritte `--mp-only=jobs,food` |

## Test

* `tools/CoreTests`: Protokoll-Rundreisen und Regeln der Authority ohne Godot.
* `tools/mp_test.ps1 [-Strict] [-Windowed] [-SkipHost] [-RunDir <Ordner>] [-Only <Schlüssel>]`: startet einen
  dedizierten Server (nur `127.0.0.1`, freie UDP-Ports, keine Firewall-Abfrage) und Clients ohne
  Fenster mit Testablauf; prüft Beitreten, abgelehnten doppelten Namen, Bewegung und Figuren in
  beide Richtungen, Korrektur eines unerlaubten Sprungs, Baum fällt bei beiden, Beutel erscheint und
  verschwindet bei beiden, Wiederbeitritt mit gleicher Position, gleichem Inventar und gleichen
  Werten, Herstellen, Essen und Trinken als Client, gleiche Weltzeit und gleiches Wetter, sauberes Beenden; danach dasselbe mit einem Host (`--host`) und einem Gast. Exit-Code 0 = alles bestanden.
* Ebenen (0.8, Stufe 11): `Building.Level` und `PlaceBuildingCommand.Level` (fehlt = 0),
  `MoveState.Level` (Höhe weiter über `Elevation`); der Server prüft Bewegung nur in X/Z, Treppen
  und Plattformen brauchen keine Ausnahme. `mp_test.ps1` prüft: Anna und Dora bauen Plattform und
  Treppe und laufen hinauf, Hanna (Host) sieht Dora auf Ebene +1 (`[mp] seen-level`).

## Aufteilung der Arbeit (0.5.0)

| Teil | Dateien |
|---|---|
| A – Netz, Server, Ablauf | `src/Net/NetProtocol.cs`, `src/Net/Transport/*`, `src/Main/Main.cs`, `src/Core/SaveSystem.cs`, `src/Core/SaveData.cs`, `src/Core/CmdArgs.cs`, `tools/mp_test.ps1`, `tools/CoreTests/NetTests.cs` |
| B – Oberfläche | `src/UI/MainMenu.cs`, `MultiplayerDialog.cs`, `ConnectionOverlay.cs`, `PlayerList.cs`, `PauseMenu.cs`, `Hud.cs`, `OptionsMenu.cs`, `UiTheme.cs`, `src/Core/GameSettings.cs`, `src/Core/InputSetup.cs` |
| C – Andere Spieler | `src/World/RemotePlayerSet.cs`, `src/World/Remote*.cs`, `src/World/PlayerCharacter.cs`, `src/World/WorldView.cs`, `src/World/CharacterModel.cs` |
| D – Regeln | `src/Net/GameAuthority.cs`, `LocalActions.cs`, `ClientMirror.cs`, `src/World/NodeLookup.cs`, `WorldSession.cs`, `PlayerGathering.cs`, `HarvestEffects.cs`, `ItemPileView.cs`, `SelectionHighlight.cs`, `src/Game/*`, `src/UI/InventoryWindow.cs`, `tools/CoreTests/AuthorityTests.cs` (+ bestehende Tests bei API-Änderungen) |

## Admin, Chat und Sicherungen (0.19, Stufe 48)

Bedienung, `server.json`, Befehle, Sicherungen und Linux: [SERVER.md](SERVER.md). Protokoll (Version 15):

* `ChatCommand(Text)` (Client → Server): Chatzeile; beginnt sie mit `/`, ist es ein Befehl. Die Authority
  (`ChatDesk.cs`) prüft die Rolle und antwortet mit `ChatEvent(FromNetId, Name, Text, Kind)`,
  `Kind` = `Player`, `System` (Antwort), `Error` (Ablehnung, deutsch), `Server` (`/say`, Kick, Bann) oder
  `Motd` (Begrüßung beim Beitritt). Die Server-Konsole hat NetId 0.
* `AdminStateEvent(Admins)`: NetIds der Admins, nach jedem Beitritt, Verlassen und `/op`/`/deop`; die
  Spielerliste zeigt damit das Admin-Abzeichen und für Admins Kick/Bann.
* `HelloMsg.Password` bzw. `JoinRequest.Password` (fehlt = kein Passwort); `RejectReason.Banned` (8) und
  `RejectReason.Password` (9) mit deutschem Text. Ein Kick schickt `Bye` mit dem Grund; der Client zeigt
  ihn beim Verbindungsende.
* 0.42 Passwort beim Beitreten (`JoinPassword.cs`): Fehlt das Passwort oder ist es falsch, antwortet der Server auf
  `Hello` mit `PasswordAskMsg(Wrong, Seconds, TriesLeft)` (Diskriminator `pwask`) statt mit `Reject`; der Client
  zeigt das Passwortfeld („Passwort speichern“, Abbrechen) und schickt `Hello` mit dem Passwort erneut. Ohne
  Antwort nach 60 s (`--password-seconds`) bzw. nach 5 falschen Versuchen kommt `Reject(Password)`. Erst nach dem
  richtigen Passwort ersetzt der Server eine noch offene alte Verbindung desselben Spielers. Gespeicherte
  Passwörter: 0.43 verschlüsselt in `settings.secrets.json` (`ClientSecrets`, „host:port“). Test: `mp_test.ps1 -Only join42`.
* 0.42 Mods passend machen: Lehnt der Server nur wegen Mods ab, die der Spieler installiert hat (ein- oder
  ausschalten genügt, `ModCompat.FixFor`), bietet der Fehlerdialog „Mods passend machen und verbinden“: das
  Standardprofil wird umgestellt und der Beitritt neu gestartet (nichts wird heruntergeladen).
* Speichern: Sicherungen als Zip in `World_###/backups/` (`WorldBackups.cs`), `server.json` und `bans.json`
  im Datenordner des Servers (0.42: `Server/`, siehe SERVER.md); neue Einstellungen `backupMinutes` und `backupsKept`. Spielstände aus 0.18 laden
  unverändert (vorher entsteht eine Sicherung `vor-update`).
* Kommandozeile: `--config=<server.json>`, `--password=` (beim `--join`), `--no-console`, `--no-restart`.
* Test: `mp_test.ps1 -Only admin` (Konfiguration mit Umlaut-Pfad, Konsole über stdin, Pause ohne
  Spieler, Begrüßung, Ablehnung, `/save`, Kick mit Grund, Bann und abgelehnter Wiederbeitritt,
  `bans.json`, rotierende Sicherungen); Tour-Schritt `backups`; `tools/platform_check.ps1`.
## Clans und Diplomatie (0.19, Stufe 49)

* Ohne eigenen Clan sind alle Spieler im Team 1 („Siedlergemeinschaft“, Koop wie bisher). Im Fenster
  **Clans und Diplomatie** (Taste **P**) gründet man einen Clan (eigenes Dorfzentrum und Startlager
  beim Helden), lädt Mitspieler ein, nimmt Einladungen an oder verlässt den Clan. Lager, Gebäude,
  Arbeiter, Forschung und Arbeitsprioritäten gelten je Clan; Beziehungen zu Siedlungen ebenfalls je Clan.
* Besitz: Gebäude anderer Clans lassen sich weder benutzen noch abreißen, fremde Arbeiter nicht befehligen.
* Haltung zwischen Clans: neutral, verbündet (Vorschlag + Annahme), Krieg (einseitig; Frieden braucht
  Zustimmung). Verbündete sehen das Lager des anderen. Handel: Angebot an einen Spieler eines
  anderen Clans mit dem, was Held und Arbeiter in seiner Nähe tragen (nicht im Krieg); der Empfänger nimmt an, der Server prüft und bucht alles oder nichts.
* PvP: Schaden zwischen Clans nur im Krieg **und** wenn der Server PvP erlaubt: `world_config.json` der Welt
  `"pvp": true` oder `--pvp=on` (Standard aus).
* Protokoll: `DiplomacyCommand`, `TradeCommand`, `HitBuildingCommand`, `TeamsEvent`, `WorldSnapshot.Teams`
  (fehlt bei älteren Servern = alle Team 1). Speichern: `entities/teams.json` (nur sobald es Clans gibt;
  ohne Datei = alle Team 1). Offene Handelsangebote werden nicht gespeichert.
* Test: `mp_test.ps1 -Only diplomacy` (eigener Server, Rollen `dipa`/`dipb`).
* 0.42 Clanfarbe: `PlayerTeam.Color` (Index der Spielerpalette, -1 = nach Id), beim Gründen die erste freie Farbe;
  `DiplomacyCommand("color", Name: "<Index>")` ändert sie (Recht „Verwalten“, keine Farbe eines anderen Teams).
  Arbeiter, Soldaten, Schiffe, Karte und die Fahne über jedem Dorfzentrum (`TownBanners`: „Dein Clan „X““,
  „Siedlergemeinschaft (ohne Clan)“) nehmen sie über `TeamLook`.

## Interesse: Mitspieler bekommen nur, was in ihrer Nähe passiert (0.20)

`src/Net/NetInterest.cs`, `GameAuthority.Interest.cs`, `NetServer.Broadcast/SendMoves`, `ClientMirror.ApplyInterest`.

* **Gebiet:** Jeder Gast hat ein Interessengebiet aus den 512-m-Regionen der Welt (dieselben Quadrate wie die
  Regionsdateien von `WorldChanges` und die Wurzelkacheln des Terrains). Eine Region kommt hinzu, wenn ihr
  Rechteck näher als 1024 m am Helden liegt, und fällt erst jenseits von 1280 m heraus (keine Flackerei an
  Grenzen); geprüft wird 4-mal pro Sekunde und sofort nach Sprüngen (Höhle, Siedlung, Wiederbeleben).
* **Räumliche Ereignisse** gehen nur an Gäste, deren Gebiet die Position enthält: `NodeChangedEvent`,
  `PileUpsertEvent`/`PileRemovedEvent`, `UnitUpsertEvent` beim Erscheinen (Zustandsänderungen und Positionen
  laufen seit 0.12 im Umkreis von 190 m, seit 0.47.1 für friedliche Einheiten bis 400 m, dort einmal pro
  Sekunde), Detailänderungen von Gebäuden. `MovesMsg`: Spieler im
  Gebiet mit voller Rate, andere einmal pro Sekunde (Karte, Spielerliste); der eigene Zustand geht nicht
  mehr an den Absender zurück.
* **Global bleiben** (klein): Lager und Bevölkerung, Forschung, Uhr/Wetter/Jahreszeit, Siedlungen,
  Ereignisse, Chat, Admin, Spielerliste, Geländeänderungen (Rampen ändern das bis 2,4 km sichtbare Gelände),
  Entfernen von Einheiten und Gebäuden.
* **Gebäude:** Alle Gebäude sind jedem Client bekannt (Karte M, Forschungsbedingungen, Navigation, Strom).
  Ein `BuildingUpsertEvent` geht an alle, wenn sich der grobe Schlüssel ändert (Typ, Ort, Drehung, Team,
  Stufe, Baustelle/fertig, Ausbau läuft; `NetInterest.CoarseKey`), sonst (Lager, Maschine, Werkbank,
  Feld, Schaden, Besatzung) nur ins Gebiet. Außerhalb können diese Details alt sein; die Fenster öffnet man
  ohnehin nur in der Nähe, und eine eintretende Region bringt ihre Gebäude frisch mit.
* **Beitritt:** `WorldSnapshot` enthält Knotenzustände, Haufen und Einheiten nur im Gebiet
  (`WorldSnapshot.Interest` = Liste der Regionen), alles Globale und alle Gebäude ganz.
* **Gebietswechsel:** `InterestEvent(Enter, Leave, Nodes, Piles, Buildings, Units)` an den Gast. Für jede
  eintretende Region ersetzt der Client alles, was er dort hatte (auch Entfernungen: ein in der Abwesenheit
  aufgehobener Haufen verschwindet, ein nachgewachsener Baum steht wieder). Für austretende Regionen vergisst
  er Haufen und Einheiten; Knotenzustände (gefällte Bäume) und Gebäude bleiben stehen.
* **Unverändert:** Einheitensimulation, Regeln und Authority; Einzelspieler und der eigene Spieler des Hosts
  (ihr Spiegel ist die Authority selbst) bekommen alles wie bisher.
* **Protokoll (0.20, neu):** Ereignis `InterestEvent` (`"interest"`), Befehl `DebugInterestCommand`
  (`"interest-debug"`, nur Tests), Feld `WorldSnapshot.Interest`. Die Bedeutung von `WelcomeMsg.Snapshot`
  ändert sich (Teilmenge), daher neue Protokollnummer.
* **Test:** Core-Tests `interest: …` (`tools/CoreTests/InterestTests.cs`); `mp_test.ps1 -Only interest`
  (Anna: ferner Haufen und Baum werden nicht geschickt, Hinsprung bringt beides richtig, zurück vergessen,
  Änderungen in der Abwesenheit kommen beim zweiten Besuch frisch an); Messungen in
  [PERFORMANCE.md](PERFORMANCE.md) „0.20“.

### Kamerapunkt (0.37)

`src/Game/CameraFocus.cs` (`CameraFocusRules`), `GameAuthority.CameraFocus.cs`, `MainCameraFocus.cs`.

* **Meldung:** Jeder Spieler (Einzelspieler, Host, Gast) meldet den Bodenpunkt seiner Kamera mit
  `CameraFocusCommand(X, Z, Far)` (`"camera"`) – auch mit freier Kamera –, höchstens zweimal pro Sekunde, wenn er
  sich mindestens 4 m bewegt hat (nach einem Sprung ab 40 m oder einem Zoomwechsel schon nach 0,2 s). Weiter als
  160 m herausgezoomt sendet der Client `Far = true`: kein Kamerapunkt für die Simulation, die Fernsicht bleibt grob. Seit 0.47.1
  zählt der Punkt aber weiter dafür, welche Einheiten und Regionen ein Gast bekommt (gemeldet ab 25 m Bewegung).
* **Simulation:** `NearAnyPlayer` (der eine Nähe-Test für Einheiten, Maschinen, Strom, Wolf-Abbau) zählt den
  Kamerapunkt mit dem Radius minus 50 m (Einheiten: 150 m, Rückfall ab 180 m; am Helden 200/230 m).
* **Gäste:** Einheiten bis 160 m um den Kamerapunkt kommen wie die am Helden – mit jedem Abgleich (5/s);
  Regionen bis 160 m um den Punkt treten dem Gebiet bei. Pfeile, Schläge und Treffer dort kommen ebenfalls.
  Seit 0.47.1 kommen friedliche Einheiten bis 400 m um Held und Kamerapunkt einmal pro Sekunde (Zustand und Position
  zusammen): Gäste sehen Gnome so weit wie der Host. Wölfe und Banditen bleiben bei 190/160 m, weiter zeichnet sie niemand.
* **Gegen Ausspähen:** Der Server nimmt den Punkt nur bis 230 m vom eigenen Helden, bis 160 m von einem
  Gebäude oder bis 60 m von einer Einheit des eigenen Teams; sonst zieht er ihn auf den 230-m-Kreis um den Helden
  zurück. Ein nur wegen des Helden angenommener Punkt verfällt, wenn der Held sich ohne neue Meldung entfernt.
  Die freie Kamera selbst bleibt wie bisher 190 m um den Helden.
* **Wechsel grob → genau:** Der Server setzt eine Einheit, die grob in einem Stamm oder Gebäude stand, auf einen
  freien Platz; die Ansicht (`UnitView.Smooth`) blendet jeden Sprung über 0,75 m weich aus (höchstens 5 m/s).
* **Protokoll:** neuer Befehl `CameraFocusCommand` (neue Protokollnummer nötig). Speicherstand unverändert.
* **Test:** Core-Tests `camera 0.37: …`, Tour `camview`, `mp_test.ps1 -Only camview`.

## 0.39 – Abreißen und Markieren (Entf)

* **Markierungen gehören dem Clan:** `MarkNodesCommand(Op, Nodes)` (`"marks"`; mark, unmark, clear, sync), höchstens 200
  Bäume und Felsen je Befehl und 600 je Clan. `ClearMarksEvent(Full, Added, Removed)` geht an alle Mitglieder des Clans
  (nicht nach Entfernung): beim Beitritt und Clan-Wechsel alles, danach nur Unterschiede. Andere Clans sehen nichts davon.
* **Arbeiter:** `Unit.Clearing` (im Abgleich und im Spielstand) kennzeichnet, wer Markiertes räumt.
* **Abreißen aus der Ferne:** Der Server prüft die Reichweite wie bisher; der Client schickt den Befehl erst, wenn der
  Held angekommen ist.
* **Protokoll:** neue Nachrichten und ein neues Feld; 0.39 hat dafür und für die Brennstoff-Einstellungen der Schmelze (`BuildingSettingsCommand`: Fuel, FuelMove, WoodReserve) Protokoll 26. **Spielstand:** `entities/clearmarks.json`
  (fehlt = keine Markierungen).
* **Test:** Core-Tests `clearmarks: …`, Tour `demolish39`, `mp_test.ps1 -Only marks39`.

## 0.42 – Signale (Q) und Höhlen durch Stehenbleiben

* **Signale:** `PingCommand(Kind, X, Z)` (`"ping"`; Hier hin, Gefahr, Angriff, Verteidigen, Rohstoffe, Hilfe). Die
  Authority prüft Art und Ort, begrenzt auf 3 Signale je 4 s Spielzeit (sonst `NoticeEvent`) und schickt
  `PingEvent(NetId, Name, Kind, X, Z)` (`"ping"`) an alle Mitglieder des Clans des Absenders, sonst an niemanden.
  Nichts davon wird gespeichert; die Anzeige endet nach 8 s (Ticks des Ereignisses).
* **Höhle betreten/verlassen durch Stehenbleiben:** Die Authority prüft jeden Tick, ob ein Held im Höhleneingang oder
  im Ausgang steht (Radius 1,6 m) und sich nicht bewegt. Dann `CaveGateEvent("start", Cave, Action, 1.5, Elapsed)`
  (`"cave-gate"`) nur an diesen Spieler; nach 1,5 s derselbe Weg wie `CaveCommand` (`CaveTravelEvent`), bei Bewegung
  `"cancel"`. Nach einer Reise oder einem Sprung muss der Held die Zone erst verlassen.
* **Protokoll:** neue Nachrichten (`PingCommand`, `PingEvent`, `CaveGateEvent`), die Version setzt der Lead.
* **Test:** Core-Tests `0.42 …`, Touren `pings42`, `cavegate42`, `mp_test.ps1 -Only pings42,cavegate42`.

## 0.40 – Protokoll 27

* **Schiffe:** `BoatCommand` und vier Ereignisse, siehe oben. Spielstand: `entities/boats.json` (fehlt = keine Schiffe).
* **Portale:** `PortalGateEvent` (Aufladen, Abbruch, Abreise) sehen alle in der Nähe.
* **Ausbauten im Dorfzentrum:** `CollectiveUpgradeCommand` mit einer Liste von Gebäuden; der Host prüft jedes einzeln wie bei
  `UpgradeBuildingCommand`.
* **Boss:** `BossSlamEvent` hat Art, Blickrichtung und Winkel (Kreis oder Schwung nach vorn).
* **Nahrung:** `VitalsEvent` meldet die Rest-Sekunden der Heilung durch eine Mahlzeit.
* **Kartentyp und Landbrücken:** stehen in der Weltkonfiguration und kommen mit dem Beitritt (`WorldInfo.MapType`, `WorldInfo.LandBridges`); `mapType` und `landBridges` in der server.json.
* **Nahkampf:** Gegen laufende Ziele erlaubt der Server 0,8 m mehr Reichweite, weil der Held im Laufen zuschlägt.
* **Tests:** `mp_test.ps1 -Only heromove40,wall40,fisher40,ships40,cavefight40,economy40,ui40,piles40,maptypes,portals,biomes`.

## Überfälle, Ruinen und Siedlungen

* **Überfälle:** Je Kolonie gibt es ein Bedrohungsbudget (`src/Game/Threat.cs`, Zahlen in `data/enemies.json` unter `raids` und
  `modes`). `RaidWarningEvent` (Sekunden, Richtung, grobe Größe; 0 Sekunden = vorbei) geht nur an das angegriffene Team; laufende
  und angekündigte Überfälle stehen in `entities/factions.json` (`raids`).
* **Ruinen:** `RuinEvent` (Ruine oder weg) an alle, `RuinCommand` (wieder aufbauen oder abräumen; Id 0 = alle eigenen).
  Spielstand: `entities/ruins.json`, beim Beitritt im Snapshot.
* **Siedlungen:** `FactionState.Built` sagt, wie viele Bauten des festen Plans stehen (`src/Game/Towns.cs`, Stufen und Bauten in
  `data/factions.json`); dazu `Goods`, `Damage` und `GuardsOut`. Wachen sind normale Gegner-Einheiten. `FactionAction.Annex`
  übernimmt eine unterworfene Siedlung: ihre Gebäude, Ruinen und Arbeiter kommen als gewöhnliche Ereignisse.
* **Tests:** Core-Tests `raid`, `follow-up`, `ruins`, `towns:`; Tour `raids,ruins,towns,conquest,factions`;
  `mp_test.ps1 -Only raids,towns,conquest,factions`.

## 0.41 – Protokoll 28

* **Aufträge:** `OrderNoteEvent` (Grund an der angeklickten Stelle) geht nur an den Spieler, der befohlen hat.
* **Träger:** `transport`-Befehl (schicken, Beruf, Anzahl); Felder `Porter`, `PorterAt`, `PorterOnce` an der Einheit.
* **Ausrüstung und Bezahlen:** `HeroGearEvent` (Geräusch) und `CostPaidEvent` (Anteile aus Lager und Inventar) gehen nur an den Auslöser.
* **Pflanzen:** Art und Wachstum stehen in der gepflanzten Pflanze (`kind`, `growth`).
* **Weite Wege:** rechnet nur der Server; es wird nichts Neues übertragen.
* **Tests:** `mp_test.ps1 -Only raids,towns,maptypes,workorders,biomes,intelligence,doors`.

## 0.42 – Protokoll 29

* **Portale:** `PortalCommand` mit optionalem `Name`; `Building.PortalName`.
* **Signale:** `PingCommand` / `PingEvent` (nur an den eigenen Clan), Höhlentor `CaveGateEvent`.
* **Beitreten:** `PasswordAskMsg` (`pwask`) fragt nach dem Passwort statt sofort abzulehnen (60 s, 5 Versuche).
* **Clans:** `PlayerTeam.Color` in `TeamsEvent` und `WorldSnapshot.Teams`; `DiplomacyCommand` Op `color`.
* **Tests:** `mp_test.ps1 -Only portals42,pings42,cavegate42,ui42c,join42,admin_web`.

## 0.43 – Protokoll 30

* **Identität:** `HelloMsg` hat das Pflichtfeld `Key` (geheimer Schlüssel pro Server, siehe „Spieler-Identität“); ohne gültigen Schlüssel `BadPlayerId`.
* **Clans:** `PlayerTeam.FormerMembers` und `AbandonedSince` in `TeamsEvent` und `WorldSnapshot.Teams`; `DiplomacyCommand` Op `debug-found-wait` (nur mit Debug-Befehlen).
* **Überfälle:** `RaidWarningEvent` X/Z ist jetzt der Erscheinungspunkt, `Size` enthält „· Bedrohung: …“ (Format gleich).
* **Arbeit:** neuer Prioritätsschlüssel `craft` (Handwerk) in `JobConfigEvent` / `VillageTeamData.Jobs`.
* **Tests:** `mp_test.ps1 -Only ident43,guard43,clan43,combat43`.

## 0.44 – Protokoll 31

* **Bedrohung:** neues `ThreatEvent(Text)` (`threat`) an alle Spieler eines Clans, wenn sich seine Zeile „Bedrohung: …“ ändert.
* **Truppen:** `TroopCommand` Op `attack_hero` (Value = Id des fremden Helden); abgelehnt ohne eigene Kämpfer oder wenn der Held nicht angegriffen werden darf.
* **Welt:** `WorldConfig.GameSpeed` und `NightRest` (Feierabend: Arbeiter ruhen nachts im Haus oder vor Ort).
* **Tests:** `mp_test.ps1 -Only ages44,heroattack44,speed44`.

## 0.45 – Protokoll 32

* **Erz-Karte:** `OreMapEvent(Spots)` (`ore-map`) mit den Vorkommen, die der eigene Clan erkundet hat; nur an dessen Spieler.
* **Held als Anführer:** `HeroOrderCommand(Order)` und `HeroOrderEvent(NetId, Order, X, Z, Troops, Seconds)` (`hero-order`), das Ereignis nur an den eigenen Clan; Abklingzeiten in `HeroProgressData`.
* **Katapult:** `StoneThrowEvent(Unit, FromX, FromZ, ToX, ToZ, Flight)` (`stone-throw`).
* **Einheiten:** neue Felder `Cart` (Handkarren), `SleptAt`, `SleptDay`, `Rested` (Hausbonus); `ToolsData` mit viertem Platz (Hammer).
* **Welten:** `schemaVersion` 2; ein dedizierter Server mit älterer Welt endet mit Code 3, ohne etwas zu schreiben.
* **Tests:** `mp_test.ps1 -Only oremap45,handcart45,leader45,housing45,brickworks45,castle45`.

## 0.53 – Protokoll 39 (Trupps in Höhlen)

- Befehl `CaveRaidCommand(Op, Cave, Units, Chest)`: `odds` fragt die Siegchance ab, `start` schickt den Trupp los, `open` öffnet eine heimgetragene Truhe. Antwort auf `odds` ist `CaveRaidOddsEvent` nur an den Fragenden.
- `CaveRaidsEvent`: Trupps gehen nur an den eigenen Clan, Truhen an alle. Chance, Verluste und Beute würfelt allein der Server.
- `CaveCommand` mit `Enter` lehnt der Server ab, solange `heroEnters` in `data/caves.json` auf `false` steht.
- **Tests:** `mp_test.ps1 -Only caves49`.

## 0.52.1 – Protokoll 38 (Stufen für Langhaus und Steinhaus)

- Keine neuen Nachrichten. Neue Gebäudestufen in `data/buildings.json` und geänderte Werte für Äpfel: Server und Spieler brauchen dieselben Daten.

## 0.52 – Protokoll 37 (Armbrust, Handelsschiffe)

- `TroopArrowEvent` hat `Bolt`: Schuss mit der Armbrust des Helden, nur für Aussehen und Ton. Den Takt des Spannens misst der Server ab dem letzten Armbrustschuss.
- Befehl `ship-trade` (losschicken braucht das Recht „Verwalten“, beenden und ausladen darf jedes Mitglied), Ereignis `ship-reach` mit den erreichbaren Siedlungen, Felder `Hold` und `Trip` am Schiff. Laderaum und Fahrt gehen nur an den eigenen Clan.

## 0.51 – Protokoll 36 (Feierabend in laufender Welt)

* **Befehl:** `NightRestCommand(On)` (`night-rest`), Recht „Verwalten“; Antwort ist das vorhandene `WorkerRulesEvent` an alle.
* **Felder:** `WorkerRulesData.NightRest` (Wahl des Dorfs, leer = Welt-Einstellung; gespeichert in `village.json`), `WorldSnapshot.NightRest` (Welt-Einstellung).
* **Vorspulen bis zum Morgen** ist ein Spieltempo: nur allein, nichts davon geht übers Netz.
* **Tests:** `mp_test.ps1 -Only speed44,rights49`.

## 0.49 – Protokoll 35 (Einstieg)
- `LookMsg(NetId, Skin)` (`look`): „Held gestalten“ im laufenden Spiel. Der Client schickt sein neues Aussehen, der Server bereinigt den Code (`HeroSkin.Clean`), merkt ihn in `PlayerInfo` und schickt ihn an alle anderen.
- Neue Nachrichten: `ask` (`StatusAskMsg`), `status` (`StatusMsg`), `slots` (`SlotsMsg`), `wait` (`JoinWaitMsg`: der Host entscheidet noch).
- Neue Felder: `Hello.Proof/Data/Generator`, `Welcome.Server` (`ServerSession`), `Reject.Fit`, `Bye.Kind`, `ChatCommand.Clan`; neue Gründe `RejectReason.Data` (10) und `Access` (11); `ChatKind.Clan` (5) und `Whisper` (6).
- Neue Ereignisse: `join-requests` (wer vor der Tür wartet, nur an Spieler mit dem Recht `game.command.kick`), `clan-count` (Antwort auf `DiplomacyCommand("count")`). Neue Diplomatie-Einstellungen `new-members`, `new-guests`.
- Testschlüssel in `tools/mp_test.ps1`: `look49`, `rights49`; Tour-Schritt `net49`.

## 0.47 – Protokoll 34
Keine neuen Nachrichtentypen; Welten aus 0.46 laden (fehlende Felder bekommen Standardwerte).
- `PlayerTeam.Ai` (`AiVillage`, in `TeamsEvent`, Snapshot und `teams.json`): Zustand eines KI-Dorfs, darin `Relations` und `Dip` (Angebote, Angriff, Trupp).
- `WorldConfig.AiVillages`: Schwierigkeit 0/1/2; fehlt das Feld (auch auf neuen Serverwelten), gilt Mittel.
- `DiplomacyCommand`: `ai-trade` (Team, Name = „Ware>Ware“), `ai-gift` (Team, Player = Anzahl, Name = Ware). Nur mit `--debug-commands`: `debug-ai-expire`, `debug-ai-think`, `debug-ai-difficulty`, `debug-ai-relation`, `debug-ai-troops`, `debug-ai-attack`.
- `DebugInterestCommand`: `widecam-land`, `widecam-sees`, `widecam-remove` (nur Tests). Die freie Kamera nutzt den Kamerapunkt aus 0.37.
- Kämpfe mit einem KI-Dorf brauchen Krieg, aber nicht den PvP-Schalter des Servers.
- Testschlüssel in `tools/mp_test.ps1`: `widecam`, `ai47`, `ai47rel`.

## 0.46 – Protokoll 33

* **Fabrik:** `BuildingSettingsCommand.Product` (Gegenstands-Id der Serie) und `Building.Product`; Leuchtspulen lehnt der Server vor der Elektrozeit ab.
* **Strom:** Feld `Building.PowerDraw`; der Server entscheidet, ob ein Gebäude mit `requiresPower` arbeitet.
* **Bohrturm:** `OreSeenEvent` (`ore-seen`, erkundetes Gebiet, nur an den eigenen Clan); Felder `Building.OreLeft`, `Building.Drilling`.
* **Militär:** `TeslaFlashEvent` (`tesla-flash`).
* **Weltenuhr:** Feld `Building.Wonder`.
* **Drohnen:** `DronesEvent` (`drones`, nur beim Wechsel der Flugphase); Felder `Building.Drones`, `Building.Parcels`.
* **Welten:** `schemaVersion` 3.
* **Tests:** `mp_test.ps1 -Only factory46,power46,housing46,drill46,military46,wonder46,drones46`.
