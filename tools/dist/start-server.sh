#!/bin/sh
# Gnomeworks - dedizierter Server (Linux, z. B. Ubuntu). Ohne Godot und ohne .NET: das Spiel bringt beides mit.
#
#   ./start-server.sh [--config=/pfad/server.json] [--world=Name] [--port=7777] [--no-console] ...
#
# Startet Gnomeworks.x86_64 ohne Fenster als Server (docs/SERVER.md). Welten, server.json, Mods und Logs liegen im
# Ordner "Server" neben diesem Skript (--data-dir=... aendert ihn). Stellt ein Admin mit /restore eine
# Sicherung wieder her, beendet sich der Server mit Code 75 und dieses Skript startet ihn neu.
# Fehlt das Spiel neben diesem Skript, laedt es die passende Version von GitHub (curl oder wget), prueft die
# SHA-256-Pruefsumme aus der GitHub-Antwort (sha256sum; Abbruch bei Abweichung) und entpackt sie (unzip, python3
# oder bsdtar). Die GitHub-Antwort liest python3 oder jq. Dateien einer frueheren Version (release_manifest.txt)
# werden vorher entfernt, Welten und eigene Dateien bleiben.
#   GW_VERSION=0.35.0 ./start-server.sh     bestimmte Version (sonst die neueste)
#   GITHUB_TOKEN=... ./start-server.sh      nur noetig, solange das Repository privat ist (braucht curl)
#   GW_ZIP=/pfad/Gnomeworks-0.35.0-linux.zip ./start-server.sh   dieses Paket (Datei oder URL) statt GitHub
#   GW_SHA256=<64 Hex-Zeichen>              Pruefsumme fuer GW_ZIP (ohne: nicht geprueft)
# Strg+C (SIGINT) speichert die Welt und beendet den Server.
#
# Gnomeworks - dedicated server (Linux, e.g. Ubuntu). Runs Gnomeworks.x86_64 without a window (docs/SERVER.md). Worlds,
# server.json, mods and logs are in the folder "Server" next to this script (--data-dir=... changes it). If the game is
# missing, the script downloads it from GitHub, checks its SHA-256 checksum and unpacks it.
#   GW_VERSION=0.35.0 ./start-server.sh     a certain version (else the latest)
#   GITHUB_TOKEN=... ./start-server.sh      only while the repository is private (needs curl)
#   GW_ZIP=/path/Gnomeworks-0.35.0-linux.zip ./start-server.sh   this package (file or URL) instead of GitHub
#   GW_SHA256=<64 hex characters>           checksum for GW_ZIP (without it: not checked)
# Ctrl+C (SIGINT) saves the world and stops the server.
# Sprache der Meldungen: Deutsch bei deutschem LC_ALL/LC_MESSAGES/LANG, sonst Englisch; GW_LANG=de|en geht vor.
# Language of the messages: German with a German LC_ALL/LC_MESSAGES/LANG, else English; GW_LANG=de|en overrides it.
case "${GW_LANG:-${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}}" in de*|DE*) GERMAN=1 ;; *) GERMAN=0 ;; esac
set -u
REPO="FreeSoccerHDX/TheGame"
DIR=$(cd "$(dirname "$0")" && pwd)
SELF=$(basename "$0")
BIN="$DIR/Gnomeworks.x86_64"

say() { if [ "$GERMAN" = 1 ]; then echo "[start-server] $1"; else echo "[start-server] $2"; fi; } # say GERMAN ENGLISH

fetch() { # fetch URL OUTFILE [extra header]
    if command -v curl >/dev/null 2>&1; then
        if [ -n "${3:-}" ]; then curl -fL --retry 3 -H "User-Agent: Gnomeworks-Server" -H "$3" ${TOKEN:+-H "Authorization: Bearer $TOKEN"} -o "$2" "$1"
        else curl -fL --retry 3 -H "User-Agent: Gnomeworks-Server" ${TOKEN:+-H "Authorization: Bearer $TOKEN"} -o "$2" "$1"; fi
    elif command -v wget >/dev/null 2>&1; then
        if [ -n "${3:-}" ]; then wget -q --show-progress -U Gnomeworks-Server --header "$3" -O "$2" "$1"
        else wget -q --show-progress -U Gnomeworks-Server -O "$2" "$1"; fi
    else
        say "Weder curl noch wget gefunden: sudo apt install curl" "Neither curl nor wget found: sudo apt install curl"; return 1
    fi
}

unpack() { # unpack ZIP DESTDIR
    if command -v unzip >/dev/null 2>&1; then unzip -q -o "$1" -d "$2"
    elif command -v python3 >/dev/null 2>&1; then python3 -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])' "$1" "$2"
    elif command -v bsdtar >/dev/null 2>&1; then bsdtar -xf "$1" -C "$2"
    else say "Zum Entpacken fehlt unzip: sudo apt install unzip" "unzip is needed for unpacking: sudo apt install unzip"; return 1
    fi
}

sha256() { # sha256 FILE: prints the hex digest
    if command -v sha256sum >/dev/null 2>&1; then sha256sum < "$1" | cut -d ' ' -f 1
    elif command -v shasum >/dev/null 2>&1; then shasum -a 256 < "$1" | cut -d ' ' -f 1
    elif command -v python3 >/dev/null 2>&1; then python3 -I -c 'import hashlib, sys; print(hashlib.sha256(open(sys.argv[1], "rb").read()).hexdigest())' "$1"
    else say "Zum Pruefen des Downloads fehlt sha256sum (coreutils)." "sha256sum (coreutils) is needed to check the download." >&2; return 1
    fi
}

verify() { # verify FILE EXPECTED_HEX
    want=$(printf '%s' "$2" | tr 'A-F' 'a-f')
    have=$(sha256 "$1") || return 1
    if [ "$have" != "$want" ]; then
        say "Pruefsumme falsch: $(basename "$1") ist beschaedigt oder nicht das veroeffentlichte Paket." "Wrong checksum: $(basename "$1") is damaged or not the published package."
        say "  erwartet $want" "  expected $want"
        say "  erhalten $have" "  received $have"
        return 1
    fi
    say "Pruefsumme stimmt (SHA-256 $want)." "Checksum is right (SHA-256 $want)."
}

assets() { # assets RELEASE_JSON: one line per asset "name<TAB>api-url<TAB>download-url<TAB>sha256 or -"
    if command -v python3 >/dev/null 2>&1; then
        python3 -I -c '
import json, sys
for a in json.load(open(sys.argv[1], encoding="utf-8")).get("assets") or []:
    d = a.get("digest") or ""
    print("\t".join([a.get("name", ""), a.get("url", ""), a.get("browser_download_url", ""), d[7:] if d.startswith("sha256:") else "-"]))
' "$1"
    elif command -v jq >/dev/null 2>&1; then
        jq -r '.assets[]? | [.name, .url, .browser_download_url, ((.digest // "") | if startswith("sha256:") then .[7:] else "-" end)] | @tsv' "$1"
    else
        say "Zum Lesen der GitHub-Antwort fehlt python3 oder jq: sudo apt install jq" "python3 or jq is needed to read the answer of GitHub: sudo apt install jq" >&2; return 1
    fi
}

download() {
    TOKEN="${GITHUB_TOKEN:-${GH_TOKEN:-}}"
    ver="${GW_VERSION:-}"
    if [ -n "$ver" ]; then api="https://api.github.com/repos/$REPO/releases/tags/v${ver#v}"
    else api="https://api.github.com/repos/$REPO/releases/latest"; fi
    tmp=$(mktemp -d) || return 1
    if [ -n "${GW_ZIP:-}" ]; then
        # A given package (file or URL) instead of GitHub, e.g. a mirror or a test build.
        name=$(basename "$GW_ZIP")
        say "Verwende $GW_ZIP ..." "Using $GW_ZIP ..."
        if [ -f "$GW_ZIP" ]; then cp "$GW_ZIP" "$tmp/$name" || { rm -rf "$tmp"; return 1; }
        else TOKEN=""; fetch "$GW_ZIP" "$tmp/$name" || { rm -rf "$tmp"; return 1; }; fi
        if [ -n "${GW_SHA256:-}" ]; then verify "$tmp/$name" "$GW_SHA256" || { rm -rf "$tmp"; return 1; }; fi
        install_zip "$tmp" "$name"
        return
    fi
    say "Spiel fehlt in $DIR - frage GitHub nach der Version (${ver:-neueste}) ..." "No game in $DIR - asking GitHub for the version (${ver:-latest}) ..."
    fetch "$api" "$tmp/release.json" "Accept: application/vnd.github+json" || { say "GitHub nicht erreichbar ($api)." "Cannot reach GitHub ($api)."; rm -rf "$tmp"; return 1; }
    assets "$tmp/release.json" > "$tmp/assets.tsv" || { rm -rf "$tmp"; return 1; }
    tab=$(printf '\t')
    line=$(grep "^Gnomeworks-[^$tab]*-linux\.zip$tab" "$tmp/assets.tsv" | head -n 1)
    if [ -z "$line" ]; then say "Das Release hat kein Linux-Paket (Gnomeworks-<Version>-linux.zip)." "The release has no Linux package (Gnomeworks-<version>-linux.zip)."; rm -rf "$tmp"; return 1; fi
    IFS="$tab" read -r name api_url url sum <<EOF
$line
EOF
    get() { # get API_URL DOWNLOAD_URL OUTFILE
        if [ -n "$TOKEN" ]; then fetch "$1" "$3" "Accept: application/octet-stream"; else fetch "$2" "$3"; fi
    }
    if [ "$sum" = "-" ]; then
        # No digest in the GitHub answer (older upload): the SHA256SUMS asset of the release.
        sums=$(grep "^SHA256SUMS$tab" "$tmp/assets.tsv" | head -n 1)
        if [ -n "$sums" ]; then
            IFS="$tab" read -r _ sums_api sums_url _ <<EOF
$sums
EOF
            get "$sums_api" "$sums_url" "$tmp/SHA256SUMS" || { rm -rf "$tmp"; return 1; }
            sum=$(tr -d '\r' < "$tmp/SHA256SUMS" | awk -v n="$name" '$2 == n || $2 == "*" n { print $1; exit }')
        fi
        if [ -z "$sum" ] || [ "$sum" = "-" ]; then
            say "GitHub nennt keine Pruefsumme fuer $name - Abbruch. Ohne Pruefung (auf eigenes Risiko): GW_ZIP=<URL des Pakets>" "GitHub gives no checksum for $name - stopped. Without a check (at your own risk): GW_ZIP=<URL of the package>"
            rm -rf "$tmp"; return 1
        fi
    fi
    say "Lade $name${TOKEN:+ (mit Token)} ..." "Downloading $name${TOKEN:+ (with token)} ..."
    get "$api_url" "$url" "$tmp/$name" || { rm -rf "$tmp"; return 1; }
    verify "$tmp/$name" "$sum" || { rm -rf "$tmp"; return 1; }
    install_zip "$tmp" "$name"
}

install_zip() { # install_zip TMPDIR ZIPNAME: unpack and copy into the script's folder
    tmp=$1
    name=$2
    mkdir -p "$tmp/unpacked" && unpack "$tmp/$name" "$tmp/unpacked" || { rm -rf "$tmp"; return 1; }
    root="$tmp/unpacked/Gnomeworks"
    [ -d "$root" ] || root="$tmp/unpacked"
    [ -f "$root/Gnomeworks.x86_64" ] || { say "Das Paket $name enthielt kein Gnomeworks.x86_64." "The package $name contained no Gnomeworks.x86_64."; rm -rf "$tmp"; return 1; }
    remove_old
    # Copy everything except this running script (a shell reads its script while it runs).
    for f in "$root"/* "$root"/.[!.]*; do
        [ -e "$f" ] || continue
        [ "$(basename "$f")" = "$SELF" ] && continue
        cp -R "$f" "$DIR/" || { say "Kopieren nach $DIR fehlgeschlagen." "Copying to $DIR failed."; rm -rf "$tmp"; return 1; }
    done
    rm -rf "$tmp"
    [ -f "$BIN" ] || { say "Das Paket $name enthielt kein Gnomeworks.x86_64." "The package $name contained no Gnomeworks.x86_64."; return 1; }
    say "$name entpackt nach $DIR." "$name unpacked to $DIR."
}

remove_old() { # the files of an earlier version (its release_manifest.txt); worlds and own files stay
    [ -f "$DIR/release_manifest.txt" ] || return 0
    say "Entferne die Dateien der alten Version ..." "Removing the files of the old version ..."
    tr -d '\r' < "$DIR/release_manifest.txt" | while IFS= read -r f; do
        case "$f" in ''|'#'*|/*|..|../*|*/..|*/../*) continue ;; esac
        [ "$f" = "$SELF" ] && continue
        rm -f -- "$DIR/$f"
    done
    rm -rf "$DIR/data_Gnomeworks_linuxbsd_x86_64"
    rm -f "$DIR/release_manifest.txt"
}

if [ ! -f "$BIN" ]; then
    download || exit 1
fi
[ -x "$BIN" ] || chmod +x "$BIN" || { say "Kann $BIN nicht ausfuehrbar machen." "Cannot make $BIN executable."; exit 1; }

cd "$DIR" || exit 1
# The server runs in the foreground (stdin = console commands; Ctrl+C reaches it directly and it saves). A trapped
# SIGINT only keeps this script from restarting it afterwards.
say "Web-Verwaltung: http://127.0.0.1:7780/ im Browser auf diesem Rechner (Token: Server/server.json, webAdmin.token; von aussen: ssh -L 7780:127.0.0.1:7780)" \
    "Web administration: http://127.0.0.1:7780/ in a browser on this computer (token: Server/server.json, webAdmin.token; from outside: ssh -L 7780:127.0.0.1:7780)"
stop=0
trap 'stop=1' INT
while :; do
    "$BIN" --headless -- --server --no-restart --data-dir="$DIR/Server" "$@"
    code=$?
    if [ "$code" -eq 75 ] && [ "$stop" -eq 0 ]; then
        say "Neustart angefordert (Sicherung oder Web-Verwaltung) - starte den Server neu ..." "Restart requested (backup or web administration) - starting the server again ..."
        continue
    fi
    [ "$code" -eq 0 ] || say "Server beendet mit Code $code." "Server ended with code $code."
    exit "$code"
done
