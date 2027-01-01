# Entwicklung

Für alle, die am Quellcode arbeiten. Tests: [TESTING.md](TESTING.md), Mods: [MODDING.md](MODDING.md), Konzept: [konzept/](konzept/Technisches_Spielkonzept_v2.0.md), Stand: [ROADMAP.md](ROADMAP.md).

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
  Schwimmen → Baum per Rechtsklick fällen (Hover, Ziel) → Fels per Rechtsklick abbauen, mit WASD abbrechen, fertig abbauen →
  Inventar → volles Inventar (Beutel) → Beutel anklicken und aufheben → Stapel ablegen und wieder aufheben →
  Pause und Optionen → Updates → Speichern → Laden mit Vergleich. Messwerte im Log (Zeilen mit `[auto]`).
- Updater-Tests: `--update-test-zip=<zip>`, `--update-dry-run`, `--update-no-restart`, `--update-dir=<Ordner>`, `--update-no-gh`;
  0.35: `--update-auto` (prüft beim Start und installiert ohne Klick), `--update-test-mbps=<MB/s>`, `--update-shots=<Ordner>`;
  Update-Fenster ansehen (ohne echtes Update): `--update-window=demo` [`--update-demo-seconds=40`] [`--update-shots=<Ordner>`]
- 0.39: `--load-probe=<Welt,…>` misst das Laden (Zeilen `[loadprobe]`), Absturz-Tests siehe docs/TESTING.md
- Dedicated Server: `& $godot --headless --path . -- --server --world=<Name> [--seed=<Seed>] [--map=<Kartentyp>] [--land-bridges=on|off] [--port=7777] [--bind=<IP>] [--max-players=8]`
  (legt die Welt an, wenn es sie noch nicht gibt; speichert automatisch und beim Beenden)
- Mehrspieler-Test: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\mp_test.ps1 -Strict` startet einen Server
  und mehrere Clients nur auf `127.0.0.1` und prüft Beitreten, Bewegung, Abbau, Beutel, Korrektur und Wiederbeitritt
- Gezielt testen: `--tour-only=village,jobs,food` (Rundgang nur mit diesen Schritten, Schlüssel in `Main.TourSteps`) und
  `tools\mp_test.ps1 -Strict -Only jobs,food` (nur diese Spielschritte plus Verbindungs- und Log-Prüfungen)
- Volltest parallel (0.34): `powershell -ExecutionPolicy Bypass -File tools\test_parallel.ps1 -Project <Kopie> -Tag <name>` teilt
  Rundgang und Mehrspieler-Test auf 5 + 5 gleichzeitige Prozesse in eigenen Projektkopien auf (~15 statt 90–120 min),
  gezielt mit `-Only <tour keys> -MpOnly <mp keys>`; Einzelheiten in [TESTING.md](TESTING.md)
- Leistung: `--bench-units=10000` (ohne Fenster: `--headless`), Ergebnisse in [PERFORMANCE.md](PERFORMANCE.md)

Spielstände liegen standardmäßig unter `%APPDATA%\Gnomeworks\Saves`.

## Release bauen

`powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_release.ps1` exportiert mit Godot (Vorlagen 4.7.2 .NET nötig) beide Zips,
baut die Installer, das Quell-Zip, `SHA256SUMS` und `release_notes.md` (fester Kopf plus der Abschnitt der Version aus
[CHANGELOG.md](CHANGELOG.md)). Die Version kommt aus `project.godot`. Der Export braucht die .NET-Laufzeitpakete im NuGet-Cache; fehlt
eins, nennt das Skript es (`-AllowNuGetDownload` lädt es einmal von nuget.org).
Seit 0.51 übersetzt der Export den Code vorab (ReadyToRun, braucht einmal `Microsoft.NETCore.App.Crossgen2.win-x64`; ohne: `-NoReadyToRun`). Danach `tools\check_release.ps1 -OutDir <Ordner>`.
Veröffentlicht wird mit dem Befehl, den das Skript am Ende ausgibt, immer mit `release_notes.md`: Der Updater liest daraus das
Weltformat und warnt Spieler, deren Welten nicht mehr laden würden.

Spielerversionen entstehen mit `GW_PLAYER` (Umgebungsvariable `GW_PLAYER_BUILD=1`): ohne Rundgang (`src/Tour`), ohne Test-Schalter und
ohne Beispiel-Mods. `-TestBuild` lässt alles drin und ist nicht zum Veröffentlichen.

## Projektaufbau

```text
src/Main/Main.cs                  Ablauf Menü → Laden → Spiel, Umgebung, Testrunde
src/Core/                    Spielstände, Einstellungen, Eingabe und Tastenbelegung, Audio, Updater, Kommandozeile
src/World/WorldGenerator.cs  Deterministischer Generator (reines C#, ohne Engine-Typen)
src/World/TileBuilder.cs     Kachel-Meshes, Skirts, Platzierungsregeln für Bäume/Felsen (Worker-Threads)
src/World/TerrainStreamer.cs Quadtree-LOD, Job-Verteilung, lückenloser Kachelwechsel, Sichtweite der Deko
src/World/FarDecor.cs        Ferne Bäume/Felsen: vereinfachte Modelle auf groben Kacheln, Ausblenden ohne Ploppen
src/World/WorldView.cs       Welt-Knoten mit Floating Origin, Wasser, Kamera, Figur, Mausstrahl auf Gelände
src/World/PlayerCharacter.cs Spielfigur: Steuerung, Bewegung, Hang, Wasser, Zielmarker
src/World/PlayerGathering.cs Abbauen und Aufheben (Zielen, Hinlaufen, Schläge, Beute)
src/World/CharacterModel.cs  Spielfigur (Gnom aus assets/models/gnome.glb), prozedurale Animation
src/World/ResourceField.cs   Bäume/Felsen als Rohstoff-Knoten, Mausstrahl-Treffer
src/World/SelectionHighlight.cs Umriss und Bodenring für Hover und Ziel
src/World/CanopyFade.cs      Kronen um die Figur ausblenden
src/World/HarvestEffects.cs  Wackeln, Späne, fallender Baum, zerbröselnder Fels, schwebende Texte
src/World/RemotePlayer*.cs   Andere Spieler: Figur in Spielerfarbe, Namensschild, Interpolation (RemoteMotion.cs)
src/Net/                     Mehrspieler: Vertrag (NetContracts.cs), Regeln (GameAuthority.cs), Client-Spiegel,
                             Protokoll (NetProtocol.cs); Transport/ mit ENet-Server und -Client.
                             Eigene Klassen neben GameAuthority (0.50): DroneFleet, PortalNetwork, VillageAi, ModScripts, ChatDesk,
                             BoatFleet, FishingFleet; was sie brauchen, steht in I…Host.cs, die Anbindung in GameAuthority.*Host50.cs
src/Game/                    Reines C#: Gegenstände, Inventar, Rohstoffe, Weltänderungen, Beutel (mit Tests)
src/UI/                      Menüs, Optionen, Update-Dialog, Ladebildschirm, HUD, Inventar (im Code gebaut)
data/                        items.json, resources.json, balancing.json (K50)
shaders/                     Gelände, Wasser, Silhouette, Kronen, Hervorhebung
assets/                      Selbst erzeugte Texturen, Icons, Musik und Sounds
tools/                       Generatoren (Texturen, Icons, Audio), make_release.ps1, build_release.ps1 (0.35), dist/ (Start- und Serverskripte der fertigen Versionen), CoreTests, MapPreview
docs/                        Roadmap, Konzept, Bilder
```

Neu erzeugen: `python tools/generate_textures.py`, `python tools/generate_icons.py`, `python tools/generate_logo.py` (Logo und Programmsymbol), `python tools/generate_audio.py`. Die Symbole aller Gebäude entstehen aus ihren 3D-Modellen: `tools\build_icons.ps1` (nach jeder Änderung an einem Modell).
Tests der Spiellogik: `dotnet run --project tools/CoreTests`.
Karte einer Welt ansehen: `dotnet run --project tools/MapPreview -- <Ausgabeordner> <Seed> <Breite> <Höhe> [<Kartentyp>] [<Landbrücken 1|0>]`; Übersicht aller Typen als ein Bild: `-- --sheet <Datei.png> all <Größe> <Seed,Seed,…>`.
