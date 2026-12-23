#!/bin/sh
# Gnomeworks @VERSION@ - Installer fuer Linux (x86_64). Das Spiel steckt in dieser Datei; es wird nichts geladen.
#
#   sh Gnomeworks-@VERSION@-linux-install.sh              installieren; ist das Spiel schon da: Upgrade
#   sh Gnomeworks-@VERSION@-linux-install.sh --dir=ORDNER anderer Ordner (Standard: ~/.local/opt/gnomeworks)
#   sh Gnomeworks-@VERSION@-linux-install.sh --force      auch ueber eine neuere Version installieren
#   sh Gnomeworks-@VERSION@-linux-install.sh --uninstall  entfernen
#
# Ohne root, nur fuer den angemeldeten Benutzer. Welten und Einstellungen liegen in ~/.local/share/Gnomeworks;
# ein Upgrade fasst sie nie an, das Entfernen fragt danach.
#
# Gnomeworks @VERSION@ - installer for Linux (x86_64). The game is inside this file; nothing is downloaded.
#
#   sh Gnomeworks-@VERSION@-linux-install.sh              install; if the game is already there: upgrade
#   sh Gnomeworks-@VERSION@-linux-install.sh --dir=FOLDER another folder (default: ~/.local/opt/gnomeworks)
#   sh Gnomeworks-@VERSION@-linux-install.sh --force      install over a newer version too
#   sh Gnomeworks-@VERSION@-linux-install.sh --uninstall  remove
#
# No root, only for the current user. Worlds and settings are in ~/.local/share/Gnomeworks;
# an upgrade never touches them, removing the game asks about them.
#
# Sprache der Meldungen: Deutsch bei deutschem LC_ALL/LC_MESSAGES/LANG, sonst Englisch; GW_LANG=de|en geht vor.
# Language of the messages: German with a German LC_ALL/LC_MESSAGES/LANG, else English; GW_LANG=de|en overrides it.
case "${GW_LANG:-${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}}" in de*|DE*) GERMAN=1 ;; *) GERMAN=0 ;; esac
set -u
VERSION='@VERSION@'
SHA256='@SHA256@'
BINARY=Gnomeworks.x86_64
APPID=io.github.FreeSoccerHDX.Gnomeworks

# say GERMAN ENGLISH, fail GERMAN ENGLISH
say() { if [ "$GERMAN" = 1 ]; then printf '%s\n' "$1"; else printf '%s\n' "$2"; fi; }
fail() { say "Fehler: $1" "Error: $2" >&2; exit 1; }

[ -n "${HOME:-}" ] || fail "HOME ist nicht gesetzt." "HOME is not set."
SHARE="${XDG_DATA_HOME:-$HOME/.local/share}"
APPS="$SHARE/applications"
BIN="$HOME/.local/bin"
DESKTOP="$APPS/$APPID.desktop"
OLD_DESKTOP="$APPS/gnomeworks.desktop" # menu entry of the 0.41 installer
DIR=''
FORCE=0
REMOVE=0
for arg in "$@"; do
    case "$arg" in
        --dir=*) DIR=${arg#--dir=} ;;
        --force) FORCE=1 ;;
        --uninstall) REMOVE=1 ;;
        -h|--help) if [ "$GERMAN" = 1 ]; then lines=2,10; else lines=12,20; fi
            sed -n "${lines}s/^# \{0,1\}//p" "$0"; exit 0 ;;
        *) fail "Unbekannte Option: $arg (--help zeigt alle)" "Unknown option: $arg (--help lists them)" ;;
    esac
done

# The folder of the installed copy stands in its menu entry.
for d in "$DESKTOP" "$OLD_DESKTOP"; do
    if [ -z "$DIR" ] && [ -f "$d" ]; then DIR=$(sed -n 's/^Path=//p' "$d" | head -n 1); fi
done
[ -n "$DIR" ] || DIR="$HOME/.local/opt/gnomeworks"
case "$DIR" in /*) ;; *) DIR="$(pwd)/$DIR" ;; esac
DIR=${DIR%/}
[ -n "$DIR" ] || fail "Dieser Ordner geht nicht." "This folder cannot be used."
case "$DIR" in *'"'*|*'`'*|*'$'*|*'\'*|*'%'*) fail "Der Ordnername darf keines dieser Zeichen enthalten: \" \` \$ \\ %" "The folder name must not contain any of these characters: \" \` \$ \\ %" ;; esac

if [ "$REMOVE" = 1 ]; then
    [ -f "$DIR/uninstall.sh" ] || fail "In $DIR ist kein Gnomeworks installiert." "There is no Gnomeworks installed in $DIR."
    exec sh "$DIR/uninstall.sh"
fi

case "$(uname -m)" in x86_64|amd64) ;; *) fail "Gnomeworks braucht einen 64-Bit-PC (x86_64), hier ist $(uname -m)." "Gnomeworks needs a 64-bit PC (x86_64), this is $(uname -m)." ;; esac

# ---- what is there?
OLD=''
if [ -e "$DIR" ]; then
    [ -d "$DIR" ] || fail "$DIR ist kein Ordner." "$DIR is not a folder."
    if grep -q '^name=Gnomeworks' "$DIR/build_info.txt" 2>/dev/null; then
        OLD=$(sed -n 's/^version=//p' "$DIR/build_info.txt" | head -n 1 | tr -d '\r')
    elif [ -n "$(ls -A "$DIR" 2>/dev/null)" ]; then
        fail "$DIR ist nicht leer und kein Gnomeworks. Bitte mit --dir=ORDNER einen anderen Ordner angeben." "$DIR is not empty and not Gnomeworks. Please choose another folder with --dir=FOLDER."
    fi
fi
if [ -n "$OLD" ] && [ "$OLD" != "$VERSION" ] && [ "$FORCE" = 0 ]; then
    newest=$(printf '%s\n%s\n' "$OLD" "$VERSION" | sort -t. -k1,1n -k2,2n -k3,3n | tail -n 1)
    [ "$newest" = "$VERSION" ] || fail "Installiert ist schon die neuere Version $OLD (hier: $VERSION). Trotzdem installieren: --force" "The newer version $OLD is already installed (this one: $VERSION). Install anyway: --force"
fi
for exe in /proc/[0-9]*/exe; do
    [ "$(readlink "$exe" 2>/dev/null)" != "$DIR/$BINARY" ] || fail "Gnomeworks laeuft noch. Bitte erst beenden, dann nochmal starten." "Gnomeworks is still running. Please quit it first, then start this again."
done

# ---- unpack next to the target, so a broken download or a full disk changes nothing
mkdir -p "$(dirname "$DIR")" || fail "Kann $(dirname "$DIR") nicht anlegen." "Cannot create $(dirname "$DIR")."
TMP="$DIR.neu.$$"
mkdir "$TMP" || fail "Kann $TMP nicht anlegen." "Cannot create $TMP."
trap 'rm -rf "$TMP"' EXIT
trap 'exit 1' HUP INT TERM
START=$(awk '/^__GNOMEWORKS_PAYLOAD__$/ { print NR + 1; exit }' "$0")
[ -n "$START" ] || fail "Diese Datei enthaelt kein Spiel. Bitte neu herunterladen." "This file contains no game. Please download it again."
say "Entpacke Gnomeworks $VERSION ..." "Unpacking Gnomeworks $VERSION ..."
tail -n "+$START" "$0" > "$TMP/payload.tar.gz" || fail "Entpacken fehlgeschlagen (Platte voll?)." "Unpacking failed (disk full?)."
command -v sha256sum >/dev/null 2>&1 || fail "sha256sum fehlt (Paket coreutils): ohne Pruefsumme wird nichts installiert." "sha256sum is missing (package coreutils): nothing is installed without a checksum."
[ "$(sha256sum < "$TMP/payload.tar.gz" | cut -d ' ' -f 1)" = "$SHA256" ] || fail "Die Datei ist beschaedigt. Bitte neu herunterladen." "The file is damaged. Please download it again."
tar -xzf "$TMP/payload.tar.gz" -C "$TMP" || fail "Entpacken fehlgeschlagen (Platte voll?)." "Unpacking failed (disk full?)."
NEW="$TMP/Gnomeworks"
[ -f "$NEW/$BINARY" ] && [ -f "$NEW/Gnomeworks.pck" ] || fail "Das Paket ist unvollstaendig. Bitte neu herunterladen." "The package is incomplete. Please download it again."
cp "$TMP/installer/uninstall.sh" "$NEW/uninstall.sh" || fail "Kopieren fehlgeschlagen." "Copying failed."
find "$NEW" -type d -exec chmod 755 {} + && find "$NEW" -type f -exec chmod 644 {} +
for f in "$BINARY" start.sh start-server.sh uninstall.sh; do [ ! -f "$NEW/$f" ] || chmod 755 "$NEW/$f"; done

# ---- swap: the old program folder stays until the new one is in place; foreign files in it move along
trap '' HUP INT TERM # no half swap
if [ -n "$OLD" ]; then
    if [ -f "$DIR/release_manifest.txt" ]; then
        ( cd "$DIR" && find . -type f ! -path './data_Gnomeworks_*' ) | sed 's#^\./##' | while IFS= read -r f; do
            tr -d '\r' < "$DIR/release_manifest.txt" | grep -Fxq -- "$f" && continue
            [ ! -e "$NEW/$f" ] || continue
            mkdir -p "$NEW/$(dirname "$f")" && cp -p "$DIR/$f" "$NEW/$f" || exit 1
        done || fail "Eigene Dateien im Spielordner liessen sich nicht mitnehmen. Es wurde nichts veraendert." "Your own files in the game folder could not be moved along. Nothing was changed."
    fi
    mv "$DIR" "$TMP/alt" || fail "Die alte Version laesst sich nicht ersetzen. Es wurde nichts veraendert." "The old version cannot be replaced. Nothing was changed."
elif [ -d "$DIR" ]; then
    rmdir "$DIR" || fail "Kann $DIR nicht ersetzen." "Cannot replace $DIR."
fi
if ! mv "$NEW" "$DIR"; then
    [ ! -d "$TMP/alt" ] || mv "$TMP/alt" "$DIR"
    fail "Installieren fehlgeschlagen. Die alte Version ist wieder da." "The installation failed. The old version is back."
fi

# ---- menu entry, icons, AppStream data, command: menu and command both start start.sh
mkdir -p "$APPS" "$SHARE/metainfo" "$BIN" || fail "Kann die Menueordner nicht anlegen." "Cannot create the menu folders."
if grep -Fxq "Path=$DIR" "$OLD_DESKTOP" 2>/dev/null; then rm -f "$OLD_DESKTOP" "$SHARE/icons/hicolor/256x256/apps/gnomeworks.png"; fi
for icon in "$DIR"/share/icons/hicolor/*/apps/"$APPID.png"; do
    [ -f "$icon" ] || continue
    size=$(basename "$(dirname "$(dirname "$icon")")")
    mkdir -p "$SHARE/icons/hicolor/$size/apps" && cp "$icon" "$SHARE/icons/hicolor/$size/apps/$APPID.png"
done
[ ! -f "$DIR/share/metainfo/$APPID.metainfo.xml" ] || cp "$DIR/share/metainfo/$APPID.metainfo.xml" "$SHARE/metainfo/$APPID.metainfo.xml"
sed -e '/^Exec=/d' -e '/^Path=/d' -e '/^TryExec=/d' "$DIR/share/applications/$APPID.desktop" > "$DESKTOP" 2>/dev/null || cat > "$DESKTOP" <<EOF
[Desktop Entry]
Type=Application
Name=Gnomeworks
Comment=Colony builder with a hero
Comment[de]=Aufbauspiel mit Held und Kolonie
Icon=$APPID
Terminal=false
Categories=Game;StrategyGame;
StartupWMClass=Gnomeworks
EOF
printf 'Exec="%s/start.sh"\nPath=%s\n' "$DIR" "$DIR" >> "$DESKTOP"
if [ ! -e "$BIN/gnomeworks" ] || grep -q 'Gnomeworks-Starter' "$BIN/gnomeworks" 2>/dev/null; then
    printf '#!/bin/sh\n# Gnomeworks-Starter\nexec "%s/start.sh" "$@"\n' "$DIR" > "$BIN/gnomeworks" && chmod 755 "$BIN/gnomeworks"
fi
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APPS" >/dev/null 2>&1
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$SHARE/icons/hicolor" >/dev/null 2>&1

if [ -z "$OLD" ]; then say "Gnomeworks $VERSION ist installiert: $DIR" "Gnomeworks $VERSION is installed: $DIR"
elif [ "$OLD" = "$VERSION" ]; then say "Gnomeworks $VERSION wurde neu installiert: $DIR" "Gnomeworks $VERSION was installed again: $DIR"
else say "Upgrade von $OLD auf $VERSION fertig: $DIR" "Upgrade from $OLD to $VERSION finished: $DIR"; fi
say "Sprache des Spiels: beim ersten Start wie das System (Deutsch oder Englisch), spaeter in den Optionen" \
    "Language of the game: at the first start that of the system (German or English), later in the options"
say "Starten: im Anwendungsmenue unter Spiele oder mit $BIN/gnomeworks" "Start: in the application menu under Games or with $BIN/gnomeworks"
say "Entfernen: sh \"$DIR/uninstall.sh\"" "Remove: sh \"$DIR/uninstall.sh\""
exit 0
