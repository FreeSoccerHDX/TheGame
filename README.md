# Gnomeworks

<img src="assets/logo.png" alt="Logo von Gnomeworks" width="120" align="right">

**Ein Aufbauspiel mit Held und Kolonie: Du erkundest als Gnom eine riesige Welt, baust ein Dorf auf und führst deine Wichtel durch
zehn Zeitalter, von der ersten Holzhütte bis zur Gnomen-Hochtechnik. Allein oder mit Freunden.**

### [Herunterladen](https://github.com/FreeSoccerHDX/TheGame/releases/latest)

| System | Diese Datei nehmen |
|---|---|
| **Windows** 10/11 | `Gnomeworks-…-windows-setup.exe` |
| **Linux** | `Gnomeworks-…-linux-install.sh`, im Terminal starten mit `sh Gnomeworks-…-linux-install.sh` |

Alles andere auf der Seite brauchst du nicht. Kostenlos, ohne Konto, **auf Deutsch und Englisch**. Windows warnt einmal vor einer unbekannten
App, weil der Installer nicht signiert ist: „Weitere Informationen“ und dann „Trotzdem ausführen“ anklicken.

> **English:** Gnomeworks is a colony builder with a hero: explore a huge world as a gnome, build a village and lead your gnomes
> through ten ages, alone or with friends. Free, no account, fully in English. Download the `windows-setup.exe` or the
> `linux-install.sh` from the [latest release](https://github.com/FreeSoccerHDX/TheGame/releases/latest). Windows warns once
> because the installer is not signed: click “More info”, then “Run anyway”.

| | |
|---|---|
| ![Dorf mit Mühle, Feldern und Arbeitern](docs/bilder/dorf.jpg) | ![In einer Höhle mit Fackeln und Gegnern](docs/bilder/hoehle.jpg) |
| ![Soldaten im Kampf](docs/bilder/kampf.jpg) | ![Segelschiff auf dem Wasser](docs/bilder/schiff.jpg) |
| ![Verschneites Dorf im Winter](docs/bilder/winter.jpg) | ![Stadt der späten Zeitalter mit Fabrik und Türmen](docs/bilder/stadt.jpg) |

## Was dich erwartet

- **Bauen:** rund 80 Gebäude mit Ausbaustufen, Wege, Mauern, Rampen, Häfen, später Strom, Fabriken und Drohnen.
- **Wichtel:** Sie sammeln, bauen, tragen und schlafen. Je weiter du forschst, desto selbstständiger werden sie.
- **Abenteuer:** Wölfe und Banditen, Höhlen mit Bossen, Runen, Ausrüstung und Skillbäume für deinen Helden. Besiegt heißt nicht verloren: Er steht am Dorfzentrum wieder auf.
- **Welt:** sechs Biome, Jahreszeiten, Wetter, Schiffe, fremde Siedlungen, bis zu 100 × 100 km groß.
- **Mehrspieler:** eigene Welt für Freunde öffnen oder einen Server betreiben, gemeinsam in einem Clan oder gegeneinander.
- **Mods:** ohne Programmieren möglich, siehe [Deine erste Mod in 5 Minuten](docs/MODDING.md#deine-erste-mod-in-5-minuten).

Was in welcher Version dazukam, steht unter [Was ist neu?](docs/CHANGELOG.md)

## Systemvoraussetzungen

| | |
|---|---|
| System | Windows 10 oder 11 (64 Bit) oder Linux (x86_64) |
| Grafikkarte | mit Vulkan-Unterstützung und aktuellem Treiber |
| Arbeitsspeicher | 4 GB (das Spiel belegt zu Beginn rund 1,3 GB) |
| Speicherplatz | rund 220 MB, dazu Platz für deine Welten |
| Eingabe | Maus und Tastatur, kein Gamepad |

## Steuerung

Alle Tasten lassen sich unter Optionen → Maus & Tasten ändern. Im Spiel hilft das Wiki mit **F1**.

| Taste | Aktion |
|---|---|
| Linke Maustaste | Auswählen (ziehen = Rahmen), Gebäude öffnen; in Höhlen zuschlagen |
| Rechte Maustaste | Befehl an die Auswahl, sonst an den Helden: laufen, abbauen, bauen, angreifen, betreten |
| W A S D, Umschalt, Leertaste | Laufen, rennen, springen |
| B · R | Baumenü · Gebäude drehen |
| E · C | Inventar und Held · Herstellen |
| M | Karte |
| . (Punkt) · H | Nächster untätiger Arbeiter · zurück zum Helden |
| Z | Freie Kamera |
| Mausrad, mittlere Maustaste | Zoomen, Kamera drehen (auch mit Pos1 und Bild auf) |
| F11 | Vollbild |
| Esc | Pause: speichern, Optionen, Fehler melden |

## Gut zu wissen

- **Deine Welten** liegen in `%APPDATA%\Gnomeworks` (Linux: `~/.local/share/Gnomeworks`) und bleiben bei einem Update liegen. Kann eine neue
  Version sie nicht mehr laden, warnt das Spiel vor dem Update.
- **Fehler gefunden?** Im Spiel Esc → „Fehler melden“, oder direkt [hier](https://github.com/FreeSoccerHDX/TheGame/issues/new/choose).
- **Eigener Server:** `Server starten.cmd` oder `start-server.sh` im Spielordner, Anleitung in [docs/SERVER.md](docs/SERVER.md).
- **Quellcode bauen:** [docs/ENTWICKLUNG.md](docs/ENTWICKLUNG.md).

Spielen, Videos und Mods sind kostenlos erlaubt, alle übrigen Rechte bleiben beim Eigentümer dieses Repositorys:
[LICENSE.txt](LICENSE.txt). Gnomeworks benutzt die Godot Engine und .NET, siehe [THIRD_PARTY.txt](THIRD_PARTY.txt).
