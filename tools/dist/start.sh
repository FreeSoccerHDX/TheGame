#!/bin/sh
# Modulare Sandbox - startet das Spiel (Linux). Setzt das Ausfuehrungsrecht, falls das Entpacken es verloren hat,
# und startet aus dem Spielordner. Weitere Argumente gehen an das Spiel.
DIR=$(cd "$(dirname "$0")" && pwd)
BIN="$DIR/ModularSandbox.x86_64"
[ -x "$BIN" ] || chmod +x "$BIN" 2>/dev/null
cd "$DIR" || exit 1
exec "$BIN" "$@"
