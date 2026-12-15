#!/bin/sh
# Entfernt Gnomeworks (Linux): Programmdateien, Menueeintrag, Symbol, Befehl. Welten, Einstellungen und eigene
# Dateien im Spielordner bleiben.
DIR=$(cd "$(dirname "$0")" && pwd) || exit 1
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
fail() { printf 'Fehler: %s\n' "$*" >&2; exit 1; }
grep -q '^name=Gnomeworks' "$DIR/build_info.txt" 2>/dev/null && [ -f "$DIR/release_manifest.txt" ] || fail "$DIR ist kein Gnomeworks-Ordner."
for exe in /proc/[0-9]*/exe; do
    [ "$(readlink "$exe" 2>/dev/null)" != "$DIR/Gnomeworks.x86_64" ] || fail "Gnomeworks laeuft noch. Bitte erst beenden."
done
# The menu entry, icons and AppStream data only go when the entry belongs to this folder.
APPID=io.github.FreeSoccerHDX.Gnomeworks
if grep -Fxq "Path=$DIR" "$DATA/applications/$APPID.desktop" 2>/dev/null; then
    rm -f "$DATA/applications/$APPID.desktop" "$DATA/metainfo/$APPID.metainfo.xml" "$DATA"/icons/hicolor/*/apps/"$APPID.png"
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$DATA/applications" >/dev/null 2>&1
fi
grep -Fq "\"$DIR/start.sh\"" "$HOME/.local/bin/gnomeworks" 2>/dev/null && rm -f "$HOME/.local/bin/gnomeworks"
cd "$DIR" || exit 1
tr -d '\r' < release_manifest.txt | while IFS= read -r f; do
    case "$f" in ''|'#'*|/*|..|../*|*/..|*/../*) continue ;; esac
    rm -f -- "$f"
done
rm -rf ./data_Gnomeworks_linuxbsd_x86_64
rm -f release_manifest.txt uninstall.sh
find . -depth -type d ! -name . -exec rmdir {} \; 2>/dev/null
cd / && rmdir "$DIR" 2>/dev/null
echo "Gnomeworks ist entfernt. Welten und Einstellungen liegen weiter in $DATA/Gnomeworks."
[ ! -d "$DIR" ] || echo "Eigene Dateien liegen noch in $DIR."
exit 0
