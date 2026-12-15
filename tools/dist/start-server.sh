#!/bin/sh
# Gnomeworks - dedizierter Server (Linux, z. B. Ubuntu). Ohne Godot und ohne .NET: das Spiel bringt beides mit.
#
#   ./start-server.sh [--config=/pfad/server.json] [--world=Name] [--port=7777] [--no-console] ...
#
# Startet Gnomeworks.x86_64 ohne Fenster als Server (docs/SERVER.md). Stellt ein Admin mit /restore eine
# Sicherung wieder her, beendet sich der Server mit Code 75 und dieses Skript startet ihn neu.
# Fehlt das Spiel neben diesem Skript, laedt es die passende Version von GitHub (curl oder wget) und entpackt sie
# (unzip, python3 oder bsdtar):
#   GW_VERSION=0.35.0 ./start-server.sh     bestimmte Version (sonst die neueste)
#   GITHUB_TOKEN=... ./start-server.sh      nur noetig, solange das Repository privat ist (braucht curl)
#   GW_ZIP=/pfad/Gnomeworks-0.35.0-linux.zip ./start-server.sh   dieses Paket (Datei oder URL) statt GitHub
# Strg+C (SIGINT) speichert die Welt und beendet den Server.
set -u
REPO="FreeSoccerHDX/TheGame"
DIR=$(cd "$(dirname "$0")" && pwd)
SELF=$(basename "$0")
BIN="$DIR/Gnomeworks.x86_64"

say() { echo "[start-server] $*"; }

fetch() { # fetch URL OUTFILE [extra header]
    if command -v curl >/dev/null 2>&1; then
        if [ -n "${3:-}" ]; then curl -fL --retry 3 -H "User-Agent: Gnomeworks-Server" -H "$3" ${TOKEN:+-H "Authorization: Bearer $TOKEN"} -o "$2" "$1"
        else curl -fL --retry 3 -H "User-Agent: Gnomeworks-Server" ${TOKEN:+-H "Authorization: Bearer $TOKEN"} -o "$2" "$1"; fi
    elif command -v wget >/dev/null 2>&1; then
        if [ -n "${3:-}" ]; then wget -q --show-progress -U Gnomeworks-Server --header "$3" -O "$2" "$1"
        else wget -q --show-progress -U Gnomeworks-Server -O "$2" "$1"; fi
    else
        say "Weder curl noch wget gefunden: sudo apt install curl"; return 1
    fi
}

unpack() { # unpack ZIP DESTDIR
    if command -v unzip >/dev/null 2>&1; then unzip -q -o "$1" -d "$2"
    elif command -v python3 >/dev/null 2>&1; then python3 -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1]).extractall(sys.argv[2])' "$1" "$2"
    elif command -v bsdtar >/dev/null 2>&1; then bsdtar -xf "$1" -C "$2"
    else say "Zum Entpacken fehlt unzip: sudo apt install unzip"; return 1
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
        say "Verwende $GW_ZIP ..."
        if [ -f "$GW_ZIP" ]; then cp "$GW_ZIP" "$tmp/$name" || { rm -rf "$tmp"; return 1; }
        else TOKEN=""; fetch "$GW_ZIP" "$tmp/$name" || { rm -rf "$tmp"; return 1; }; fi
        install_zip "$tmp" "$name"
        return
    fi
    say "Spiel fehlt in $DIR - frage GitHub nach der Version (${ver:-neueste}) ..."
    fetch "$api" "$tmp/release.json" "Accept: application/vnd.github+json" || { say "GitHub nicht erreichbar ($api)."; rm -rf "$tmp"; return 1; }
    json=$(tr -d '\n\r' < "$tmp/release.json")
    asset=$(printf '%s' "$json" | tr '{' '\n' | grep '"name": *"Gnomeworks-[^"]*-linux\.zip"' | head -n 1)
    name=$(printf '%s' "$asset" | grep -o 'Gnomeworks-[^"]*-linux\.zip' | head -n 1)
    if [ -z "$name" ]; then say "Das Release hat kein Linux-Paket (Gnomeworks-<Version>-linux.zip)."; rm -rf "$tmp"; return 1; fi
    if [ -n "$TOKEN" ]; then
        url=$(printf '%s' "$asset" | grep -o '"url": *"[^"]*"' | head -n 1 | sed 's/.*"\(https[^"]*\)"$/\1/')
        say "Lade $name (mit Token) ..."
        fetch "$url" "$tmp/$name" "Accept: application/octet-stream" || { rm -rf "$tmp"; return 1; }
    else
        url=$(printf '%s' "$json" | grep -o '"browser_download_url": *"[^"]*-linux\.zip"' | head -n 1 | sed 's/.*"\(https[^"]*\)"$/\1/')
        say "Lade $name ..."
        fetch "$url" "$tmp/$name" || { rm -rf "$tmp"; return 1; }
    fi
    install_zip "$tmp" "$name"
}

install_zip() { # install_zip TMPDIR ZIPNAME: unpack and copy into the script's folder
    tmp=$1
    name=$2
    mkdir -p "$tmp/unpacked" && unpack "$tmp/$name" "$tmp/unpacked" || { rm -rf "$tmp"; return 1; }
    root="$tmp/unpacked/Gnomeworks"
    [ -d "$root" ] || root="$tmp/unpacked"
    # Copy everything except this running script (a shell reads its script while it runs).
    for f in "$root"/* "$root"/.[!.]*; do
        [ -e "$f" ] || continue
        [ "$(basename "$f")" = "$SELF" ] && continue
        cp -R "$f" "$DIR/" || { say "Kopieren nach $DIR fehlgeschlagen."; rm -rf "$tmp"; return 1; }
    done
    rm -rf "$tmp"
    [ -f "$BIN" ] || { say "Das Paket $name enthielt kein Gnomeworks.x86_64."; return 1; }
    say "$name entpackt nach $DIR."
}

if [ ! -f "$BIN" ]; then
    download || exit 1
fi
[ -x "$BIN" ] || chmod +x "$BIN" || { say "Kann $BIN nicht ausfuehrbar machen."; exit 1; }
if command -v ldconfig >/dev/null 2>&1 && ! ldconfig -p 2>/dev/null | grep -q 'libicuuc\.so'; then
    say "Hinweis: libicu fehlt vermutlich (.NET braucht sie): sudo apt install libicu74   (aeltere Ubuntu: libicu70 / libicu66)"
fi

cd "$DIR" || exit 1
# The server runs in the foreground (stdin = console commands; Ctrl+C reaches it directly and it saves). A trapped
# SIGINT only keeps this script from restarting it afterwards.
say "Web-Verwaltung: http://127.0.0.1:7780/ im Browser auf diesem Rechner (Token: Server/server.json, webAdmin.token; von aussen: ssh -L 7780:127.0.0.1:7780)"
stop=0
trap 'stop=1' INT
while :; do
    "$BIN" --headless -- --server --no-restart "$@"
    code=$?
    if [ "$code" -eq 75 ] && [ "$stop" -eq 0 ]; then
        say "Neustart angefordert (Sicherung oder Web-Verwaltung) - starte den Server neu ..."
        continue
    fi
    [ "$code" -eq 0 ] || say "Server beendet mit Code $code."
    exit "$code"
done
