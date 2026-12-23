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
set -u
VERSION='@VERSION@'
SHA256='@SHA256@'
BINARY=Gnomeworks.x86_64
APPID=io.github.FreeSoccerHDX.Gnomeworks

say() { printf '%s\n' "$*"; }
fail() { printf 'Fehler: %s\n' "$*" >&2; exit 1; }

[ -n "${HOME:-}" ] || fail "HOME ist nicht gesetzt."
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
        -h|--help) sed -n '2,10s/^# \{0,1\}//p' "$0"; exit 0 ;;
        *) fail "Unbekannte Option: $arg (--help zeigt alle)" ;;
    esac
done

# The folder of the installed copy stands in its menu entry.
for d in "$DESKTOP" "$OLD_DESKTOP"; do
    if [ -z "$DIR" ] && [ -f "$d" ]; then DIR=$(sed -n 's/^Path=//p' "$d" | head -n 1); fi
done
[ -n "$DIR" ] || DIR="$HOME/.local/opt/gnomeworks"
case "$DIR" in /*) ;; *) DIR="$(pwd)/$DIR" ;; esac
DIR=${DIR%/}
[ -n "$DIR" ] || fail "Dieser Ordner geht nicht."
case "$DIR" in *'"'*|*'`'*|*'$'*|*'\'*|*'%'*) fail "Der Ordnername darf keines dieser Zeichen enthalten: \" \` \$ \\ %" ;; esac

if [ "$REMOVE" = 1 ]; then
    [ -f "$DIR/uninstall.sh" ] || fail "In $DIR ist kein Gnomeworks installiert."
    exec sh "$DIR/uninstall.sh"
fi

case "$(uname -m)" in x86_64|amd64) ;; *) fail "Gnomeworks braucht einen 64-Bit-PC (x86_64), hier ist $(uname -m)." ;; esac

# ---- what is there?
OLD=''
if [ -e "$DIR" ]; then
    [ -d "$DIR" ] || fail "$DIR ist kein Ordner."
    if grep -q '^name=Gnomeworks' "$DIR/build_info.txt" 2>/dev/null; then
        OLD=$(sed -n 's/^version=//p' "$DIR/build_info.txt" | head -n 1 | tr -d '\r')
    elif [ -n "$(ls -A "$DIR" 2>/dev/null)" ]; then
        fail "$DIR ist nicht leer und kein Gnomeworks. Bitte mit --dir=ORDNER einen anderen Ordner angeben."
    fi
fi
if [ -n "$OLD" ] && [ "$OLD" != "$VERSION" ] && [ "$FORCE" = 0 ]; then
    newest=$(printf '%s\n%s\n' "$OLD" "$VERSION" | sort -t. -k1,1n -k2,2n -k3,3n | tail -n 1)
    [ "$newest" = "$VERSION" ] || fail "Installiert ist schon die neuere Version $OLD (hier: $VERSION). Trotzdem installieren: --force"
fi
for exe in /proc/[0-9]*/exe; do
    [ "$(readlink "$exe" 2>/dev/null)" != "$DIR/$BINARY" ] || fail "Gnomeworks laeuft noch. Bitte erst beenden, dann nochmal starten."
done

# ---- unpack next to the target, so a broken download or a full disk changes nothing
mkdir -p "$(dirname "$DIR")" || fail "Kann $(dirname "$DIR") nicht anlegen."
TMP="$DIR.neu.$$"
mkdir "$TMP" || fail "Kann $TMP nicht anlegen."
trap 'rm -rf "$TMP"' EXIT
trap 'exit 1' HUP INT TERM
START=$(awk '/^__GNOMEWORKS_PAYLOAD__$/ { print NR + 1; exit }' "$0")
[ -n "$START" ] || fail "Diese Datei enthaelt kein Spiel. Bitte neu herunterladen."
say "Entpacke Gnomeworks $VERSION ..."
tail -n "+$START" "$0" > "$TMP/payload.tar.gz" || fail "Entpacken fehlgeschlagen (Platte voll?)."
command -v sha256sum >/dev/null 2>&1 || fail "sha256sum fehlt (Paket coreutils): ohne Pruefsumme wird nichts installiert."
[ "$(sha256sum < "$TMP/payload.tar.gz" | cut -d ' ' -f 1)" = "$SHA256" ] || fail "Die Datei ist beschaedigt. Bitte neu herunterladen."
tar -xzf "$TMP/payload.tar.gz" -C "$TMP" || fail "Entpacken fehlgeschlagen (Platte voll?)."
NEW="$TMP/Gnomeworks"
[ -f "$NEW/$BINARY" ] && [ -f "$NEW/Gnomeworks.pck" ] || fail "Das Paket ist unvollstaendig. Bitte neu herunterladen."
cp "$TMP/installer/uninstall.sh" "$NEW/uninstall.sh" || fail "Kopieren fehlgeschlagen."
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
        done || fail "Eigene Dateien im Spielordner liessen sich nicht mitnehmen. Es wurde nichts veraendert."
    fi
    mv "$DIR" "$TMP/alt" || fail "Die alte Version laesst sich nicht ersetzen. Es wurde nichts veraendert."
elif [ -d "$DIR" ]; then
    rmdir "$DIR" || fail "Kann $DIR nicht ersetzen."
fi
if ! mv "$NEW" "$DIR"; then
    [ ! -d "$TMP/alt" ] || mv "$TMP/alt" "$DIR"
    fail "Installieren fehlgeschlagen. Die alte Version ist wieder da."
fi

# ---- menu entry, icons, AppStream data, command: menu and command both start start.sh
mkdir -p "$APPS" "$SHARE/metainfo" "$BIN" || fail "Kann die Menueordner nicht anlegen."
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
Comment=Aufbauspiel mit Held und Kolonie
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

if [ -z "$OLD" ]; then say "Gnomeworks $VERSION ist installiert: $DIR"
elif [ "$OLD" = "$VERSION" ]; then say "Gnomeworks $VERSION wurde neu installiert: $DIR"
else say "Upgrade von $OLD auf $VERSION fertig: $DIR"; fi
say "Sprache des Spiels: Deutsch"
say "Starten: im Anwendungsmenue unter Spiele oder mit $BIN/gnomeworks"
say "Entfernen: sh \"$DIR/uninstall.sh\""
exit 0
