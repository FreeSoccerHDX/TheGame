#!/bin/sh
# Gnomeworks - startet das Spiel (Linux). Setzt das Ausfuehrungsrecht, falls das Entpacken es verloren hat,
# und startet aus dem Spielordner. Weitere Argumente gehen an das Spiel. Menueeintrag und ~/.local/bin/gnomeworks
# starten beide dieses Skript.
# Anzeige: Wayland, ohne Wayland-Sitzung X11. Dauerhaft X11: Optionen -> Grafik & Leistung -> Anzeige-Treiber
# (schreibt override.cfg in diesen Ordner). Nur einmal: ./start.sh --display-driver x11
# oder GNOMEWORKS_DISPLAY_DRIVER=x11 ./start.sh
# Strg+C, SIGTERM und SIGHUP speichern die Welt und beenden das Spiel.
#
# Gnomeworks - starts the game (Linux) from its folder; further arguments go to the game.
# Display: Wayland, without a Wayland session X11. Always X11: Options -> display driver (writes override.cfg into this
# folder). Only once: ./start.sh --display-driver x11 or GNOMEWORKS_DISPLAY_DRIVER=x11 ./start.sh
# Ctrl+C, SIGTERM and SIGHUP save the world and quit the game.
DIR=$(cd "$(dirname "$0")" && pwd)
BIN="$DIR/Gnomeworks.x86_64"
[ -x "$BIN" ] || chmod +x "$BIN" 2>/dev/null
cd "$DIR" || exit 1
case "${GNOMEWORKS_DISPLAY_DRIVER:-}" in
    x11|wayland) exec "$BIN" --display-driver "$GNOMEWORKS_DISPLAY_DRIVER" "$@" ;;
    '') ;;
    *) case "${GW_LANG:-${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}}" in
           de*|DE*) echo "GNOMEWORKS_DISPLAY_DRIVER: x11 oder wayland (nicht $GNOMEWORKS_DISPLAY_DRIVER)" >&2 ;;
           *) echo "GNOMEWORKS_DISPLAY_DRIVER: x11 or wayland (not $GNOMEWORKS_DISPLAY_DRIVER)" >&2 ;;
       esac ;;
esac
exec "$BIN" "$@"
