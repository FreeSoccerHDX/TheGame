#!/bin/sh
# Entfernt Gnomeworks (Linux): Programmdateien, Menueeintrag, Symbol, Befehl und Reste des Updaters. Eigene Dateien im
# Spielordner bleiben. Welten und Einstellungen: im Terminal wird gefragt, sonst bleiben sie.
# Removes Gnomeworks (Linux): program files, menu entry, icon, command and leftovers of the updater. Your own files in the
# game folder stay. Worlds and settings: asks in a terminal, else they stay.
# Sprache der Meldungen: Deutsch bei deutschem LC_ALL/LC_MESSAGES/LANG, sonst Englisch; GW_LANG=de|en geht vor.
# Language of the messages: German with a German LC_ALL/LC_MESSAGES/LANG, else English; GW_LANG=de|en overrides it.
case "${GW_LANG:-${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}}" in de*|DE*) GERMAN=1 ;; *) GERMAN=0 ;; esac
# say GERMAN ENGLISH, fail GERMAN ENGLISH
say() { if [ "$GERMAN" = 1 ]; then printf '%s\n' "$1"; else printf '%s\n' "$2"; fi; }
fail() { say "Fehler: $1" "Error: $2" >&2; exit 1; }
DIR=$(cd "$(dirname "$0")" && pwd) || exit 1
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
grep -q '^name=Gnomeworks' "$DIR/build_info.txt" 2>/dev/null && [ -f "$DIR/release_manifest.txt" ] || fail "$DIR ist kein Gnomeworks-Ordner." "$DIR is not a Gnomeworks folder."
for exe in /proc/[0-9]*/exe; do
    [ "$(readlink "$exe" 2>/dev/null)" != "$DIR/Gnomeworks.x86_64" ] || fail "Gnomeworks laeuft noch. Bitte erst beenden." "Gnomeworks is still running. Please quit it first."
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
say "Gnomeworks ist entfernt." "Gnomeworks has been removed."
WORLDS="$DATA/Gnomeworks"
rm -rf -- "$WORLDS/update"
if [ -d "$WORLDS" ]; then
    answer=''
    if [ -t 0 ]; then
        say "Sollen auch deine Welten, Einstellungen, Mods und Sicherungen geloescht werden? Das laesst sich nicht rueckgaengig machen." \
            "Delete your worlds, settings, mods and backups as well? This cannot be undone."
        say "Zum Loeschen \"ja\" eintippen, sonst bleibt alles in $WORLDS:" "Type \"yes\" to delete them, else everything stays in $WORLDS:"
        read -r answer
    fi
    case "$answer" in
        ja|Ja|JA|yes|Yes|YES) rm -rf -- "$WORLDS" && say "Welten und Einstellungen sind geloescht." "Worlds and settings have been deleted." ;;
        *) say "Welten und Einstellungen liegen weiter in $WORLDS." "Worlds and settings are still in $WORLDS." ;;
    esac
fi
[ ! -d "$DIR" ] || say "Eigene Dateien liegen noch in $DIR." "Your own files are still in $DIR."
exit 0
