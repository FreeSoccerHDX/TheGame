#!/bin/sh
# Gnomeworks - startet das Spiel (Linux). Setzt das Ausfuehrungsrecht, falls das Entpacken es verloren hat,
# und startet aus dem Spielordner. Weitere Argumente gehen an das Spiel. Menueeintrag und ~/.local/bin/gnomeworks
# starten beide dieses Skript.
# Anzeige: Wayland, ohne Wayland-Sitzung X11. Dauerhaft X11: Optionen -> Grafik & Leistung -> Anzeige-Treiber
# (schreibt override.cfg in diesen Ordner). Nur einmal: ./start.sh --display-driver x11
# oder GNOMEWORKS_DISPLAY_DRIVER=x11 ./start.sh
# Strg+C, SIGTERM und SIGHUP speichern die Welt und beenden das Spiel.
DIR=$(cd "$(dirname "$0")" && pwd)
BIN="$DIR/Gnomeworks.x86_64"
[ -x "$BIN" ] || chmod +x "$BIN" 2>/dev/null
cd "$DIR" || exit 1
case "${GNOMEWORKS_DISPLAY_DRIVER:-}" in
    x11|wayland) exec "$BIN" --display-driver "$GNOMEWORKS_DISPLAY_DRIVER" "$@" ;;
    '') ;;
    *) echo "GNOMEWORKS_DISPLAY_DRIVER: x11 oder wayland (nicht $GNOMEWORKS_DISPLAY_DRIVER)" >&2 ;;
esac
exec "$BIN" "$@"
