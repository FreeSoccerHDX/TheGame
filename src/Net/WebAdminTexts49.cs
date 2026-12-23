using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gnomeworks.Net;

/// <summary>
/// 0.49: every text of the web administration in German and English. It has its own list, not data/lang: a page in the
/// browser has nothing to do with the language of the server process, whose console and logs stay German.
/// Keys "srv.…" are answers of the server, all others go to the page (<see cref="PageJson"/>). {0}, {1} … are inserted
/// values, never translated; `…` in a page text is shown as code. The page names its language in Accept-Language.
/// </summary>
public static class WebAdminTexts
{
    public const string ServerPrefix = "srv.";
    static readonly Regex Hole = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);

    /// <summary>The first of our languages in an Accept-Language header; German without a header (scripts), English when it names neither.</summary>
    public static string Language(string acceptLanguage)
    {
        if (string.IsNullOrWhiteSpace(acceptLanguage)) return "de";
        foreach (string part in acceptLanguage.Split(','))
        {
            string code = part.Split(';', '-')[0].Trim().ToLowerInvariant();
            if (code is "de" or "en") return code;
        }
        return "en";
    }

    public static string Get(string language, string key, params object[] values)
    {
        var (german, english) = All[key];
        // One pass: a "{1}" inside a player's or world's name stays as it is.
        return Hole.Replace(language == "en" ? english : german, m =>
            int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var i && i < values.Length ? Convert.ToString(values[i], CultureInfo.InvariantCulture) : m.Value);
    }

    /// <summary>{"de": {key: text}, "en": {…}} for app.js (System.Text.Json escapes everything that is not plain ASCII).</summary>
    public static string PageJson()
    {
        var page = All.Where(t => !t.Key.StartsWith(ServerPrefix, StringComparison.Ordinal)).ToList();
        return JsonSerializer.Serialize(new { de = page.ToDictionary(t => t.Key, t => t.Value.German), en = page.ToDictionary(t => t.Key, t => t.Value.English) });
    }

    public static readonly IReadOnlyDictionary<string, (string German, string English)> All = new Dictionary<string, (string, string)>
    {
        // ---- frame, login
        ["page.title"] = ("Gnomeworks – Server-Verwaltung", "Gnomeworks – Server administration"),
        ["page.heading"] = ("Server-Verwaltung", "Server administration"),
        ["page.language"] = ("Sprache", "Language"),
        ["login.title"] = ("Anmelden", "Log in"),
        ["login.hint"] = ("Admin-Token (steht in `server.json` unter `webAdmin.token` und in der Server-Ausgabe beim ersten Start) oder Admin-Passwort.",
            "Admin token (in `server.json` under `webAdmin.token` and in the server output of the first start) or admin password."),
        ["login.secret"] = ("Token oder Passwort", "Token or password"),
        ["login.submit"] = ("Anmelden", "Log in"),
        ["login.none"] = ("Nicht angemeldet.", "Not logged in."),
        ["login.as"] = ("Angemeldet ({0})", "Logged in ({0})"),
        ["login.out"] = ("Abmelden", "Log out"),
        ["via.token"] = ("Token", "token"),
        ["via.password"] = ("Passwort", "password"),
        ["tab.status"] = ("Übersicht", "Overview"),
        ["tab.players"] = ("Spieler", "Players"),
        ["tab.perms"] = ("Rechte & Sperren", "Permissions & bans"),
        ["tab.settings"] = ("Einstellungen", "Settings"),
        ["tab.worlds"] = ("Welten", "Worlds"),
        ["tab.backups"] = ("Sicherungen", "Backups"),
        ["tab.log"] = ("Protokoll", "Log"),
        ["tab.access"] = ("Zugang", "Access"),

        // ---- used in several places
        ["all.error"] = ("Fehler {0}", "Error {0}"),
        ["all.offline"] = ("Der Server antwortet nicht.", "The server does not answer."),
        ["all.done"] = ("Erledigt.", "Done."),
        ["all.name"] = ("Name", "Name"),
        ["all.playerId"] = ("Spieler-Id", "Player ID"),
        ["all.reason"] = ("Grund (optional)", "Reason (optional)"),
        ["all.idOrName"] = ("Spieler-Id oder Name", "Player ID or name"),
        ["all.backup"] = ("Sicherung anlegen", "Make a backup"),
        ["all.mapType"] = ("Kartentyp", "Map type"),
        ["all.size"] = ("Größe", "Size"),
        ["all.seed"] = ("Seed", "Seed"),
        ["all.version"] = ("Version", "Version"),
        ["all.unban"] = ("Entsperren", "Unban"),
        ["all.opTake"] = ("Admin nehmen", "Remove admin"),
        ["all.afterRestart"] = ("gilt nach einem Neustart", "applies after a restart"),

        // ---- overview
        ["status.sayHint"] = ("Nachricht an alle Spieler", "Message to all players"),
        ["status.uptime"] = ("Laufzeit", "Uptime"),
        ["status.port"] = ("Port", "Port"),
        ["status.players"] = ("Spieler", "Players"),
        ["status.state"] = ("Zustand", "State"),
        ["status.paused"] = ("angehalten (niemand da)", "paused (nobody here)"),
        ["status.running"] = ("läuft", "running"),
        ["status.world"] = ("Welt „{0}“", "World “{0}”"),
        ["status.dayTime"] = ("Tag / Uhrzeit", "Day / time"),
        ["status.day"] = ("Tag {0}, {1}", "Day {0}, {1}"),
        ["status.units"] = ("Einheiten", "Units"),
        ["status.buildings"] = ("Gebäude", "Buildings"),
        ["status.backups"] = ("Sicherungen", "Backups"),
        ["status.load"] = ("Leistung", "Performance"),
        ["status.tickLoad"] = ("Tick-Last", "Tick load"),
        ["status.tickText"] = ("{0} ms im Mittel, {1} ms höchstens", "{0} ms on average, {1} ms at most"),
        ["status.ticks"] = ("Ticks/s", "Ticks/s"),
        ["status.fps"] = ("Bilder/s", "Frames/s"),
        ["status.mods"] = ("Mods", "Mods"),
        ["status.noMods"] = ("keine", "none"),
        ["status.actions"] = ("Aktionen", "Actions"),
        ["status.send"] = ("Senden", "Send"),
        ["status.save"] = ("Jetzt speichern", "Save now"),
        ["status.restart"] = ("Neustart", "Restart"),
        ["status.restartAsk"] = ("Server neu starten? Alle Spieler werden getrennt, die Welt wird vorher gespeichert.",
            "Restart the server? All players are disconnected; the world is saved first."),
        ["status.stop"] = ("Server stoppen", "Stop server"),
        ["status.stopAsk"] = ("Server beenden? Er startet danach nicht von selbst neu.", "Stop the server? It does not start again by itself."),

        // ---- players
        ["players.title"] = ("Verbundene Spieler ({0} / {1})", "Connected players ({0} / {1})"),
        ["players.number"] = ("Nr.", "No."),
        ["players.ping"] = ("Ping", "Ping"),
        ["players.role"] = ("Rolle", "Role"),
        ["players.none"] = ("Niemand verbunden.", "Nobody connected."),
        ["players.kick"] = ("Kicken", "Kick"),
        ["players.kickAsk"] = ("Grund für den Kick von {0} (optional):", "Reason for kicking {0} (optional):"),
        ["players.ban"] = ("Bannen", "Ban"),
        ["players.banAsk"] = ("Grund für die Sperre von {0} (optional):", "Reason for banning {0} (optional):"),
        ["players.opTakeAsk"] = ("{0} die Adminrechte nehmen?", "Remove the admin rights of {0}?"),
        ["players.opGive"] = ("Zum Admin machen", "Make admin"),
        ["players.opGiveAsk"] = ("{0} Adminrechte geben (alle Befehle)?", "Give {0} admin rights (all commands)?"),

        // ---- permissions and bans
        ["perms.title"] = ("Admins und Spielerrechte", "Admins and player permissions"),
        ["perms.groups"] = ("Gruppen", "Groups"),
        ["perms.own"] = ("Eigene Rechte", "Own permissions"),
        ["perms.opTakeAsk"] = ("Adminrechte nehmen?", "Remove the admin rights?"),
        ["perms.none"] = ("Noch niemand eingetragen.", "Nobody listed yet."),
        ["perms.addAdmin"] = ("Admin hinzufügen", "Add an admin"),
        ["perms.opGive"] = ("Admin geben", "Make admin"),
        ["perms.change"] = ("Recht oder Gruppe geben / nehmen", "Grant or revoke a permission or group"),
        ["perms.what"] = ("Recht (game.command.time) oder @Gruppe", "Permission (game.command.time) or @group"),
        ["perms.grant"] = ("Geben", "Grant"),
        ["perms.revoke"] = ("Nehmen", "Revoke"),
        ["perms.group"] = ("Gruppe", "Group"),
        ["perms.inherits"] = ("erbt von", "inherits from"),
        ["perms.permissions"] = ("Rechte", "Permissions"),
        ["perms.groupHint"] = ("Gruppen selbst ändert man in server.json (docs/SERVER.md, „Rollen, Rechte und Befehle“).",
            "The groups themselves are changed in server.json (docs/SERVER.md, in German: “Rollen, Rechte und Befehle”)."),
        ["perms.banned"] = ("Gesperrte Spieler", "Banned players"),
        ["perms.reason"] = ("Grund", "Reason"),
        ["perms.by"] = ("von", "by"),
        ["perms.since"] = ("seit", "since"),
        ["perms.noBans"] = ("Niemand gesperrt.", "Nobody is banned."),
        ["perms.ban"] = ("Sperren", "Ban"),
        ["perms.banWho"] = ("Spieler-Id (32 Zeichen) oder Name eines Verbundenen", "Player ID (32 characters) or name of a connected player"),

        // ---- settings
        ["settings.title"] = ("Server-Einstellungen (server.json)", "Server settings (server.json)"),
        ["settings.file"] = ("Datei: {0}", "File: {0}"),
        ["settings.name"] = ("Name des Servers", "Name of the server"),
        ["settings.motd"] = ("Begrüßung beim Beitritt", "Welcome message"),
        ["settings.password"] = ("Passwort zum Beitreten", "Password for joining"),
        ["settings.passwordSet"] = ("(gesetzt – leer lassen = unverändert)", "(set – leave empty to keep it)"),
        ["settings.passwordNone"] = ("(kein Passwort)", "(no password)"),
        ["settings.passwordClear"] = ("Passwort entfernen", "Remove the password"),
        ["settings.maxPlayers"] = ("Höchstzahl Spieler", "Maximum number of players"),
        ["settings.port"] = ("UDP-Port", "UDP port"),
        ["settings.bind"] = ("Adresse (bind)", "Address (bind)"),
        ["settings.bindHint"] = ("leer = alle Adressen", "empty = all addresses"),
        ["settings.backupMinutes"] = ("Sicherung alle … Minuten (0 = aus)", "Backup every … minutes (0 = off)"),
        ["settings.backupsKept"] = ("Automatische Sicherungen behalten", "Automatic backups to keep"),
        ["settings.statusLog"] = ("Statuszeile im Log alle … Sekunden (0 = aus)", "Status line in the log every … seconds (0 = off)"),
        ["settings.ai"] = ("KI-Dörfer: Schwierigkeit", "AI villages: difficulty"),
        ["settings.aiHint"] = ("gilt sofort, auch für bestehende KI-Dörfer", "applies at once, also to existing AI villages"),
        ["settings.aiWorld"] = ("wie in der Welt eingestellt ({0})", "as set in the world ({0})"),
        ["settings.aiEasy"] = ("Leicht", "Easy"),
        ["settings.aiNormal"] = ("Mittel", "Medium"),
        ["settings.aiHard"] = ("Schwer", "Hard"),
        ["settings.pause"] = ("Ohne Spieler anhalten", "Pause without players"),
        ["settings.restore"] = ("Beschädigte Welt beim Start aus der neuesten Sicherung wiederherstellen", "Restore a damaged world from the newest backup at the start"),
        ["settings.pvp"] = ("PvP: Schaden zwischen Clans im Krieg (aktive Welt, sofort)", "PvP: damage between clans at war (active world, at once)"),
        ["settings.save"] = ("Speichern", "Save"),
        ["settings.hint"] = ("Name, Passwort, Begrüßung, Sicherungen, Pause, PvP und KI-Dörfer gelten sofort; Port, Adresse und Spielerzahl nach einem Neustart. Kommandozeilen-Schalter (--port=, --world= …) gehen vor.",
            "Name, password, welcome message, backups, pause, PvP and AI villages apply at once; port, address and number of players after a restart. Command line switches (--port=, --world= …) take precedence."),

        // ---- worlds
        ["worlds.title"] = ("Welten", "Worlds"),
        ["worlds.running"] = ("(läuft)", "(running)"),
        ["worlds.next"] = ("(nach Neustart)", "(after a restart)"),
        ["worlds.choose"] = ("Als aktive Welt wählen", "Choose as active world"),
        ["worlds.sizeM"] = ("Größe (m)", "Size (m)"),
        ["worlds.playTime"] = ("Spielzeit", "Play time"),
        ["worlds.last"] = ("Zuletzt", "Last played"),
        ["worlds.hint"] = ("Die gewählte Welt lädt der Server beim nächsten Start.", "The server loads the chosen world at its next start."),
        ["worlds.restart"] = ("Jetzt neu starten", "Restart now"),
        ["worlds.restartAsk"] = ("Server jetzt neu starten? Alle Spieler werden getrennt.", "Restart the server now? All players are disconnected."),
        ["worlds.new"] = ("Neue Welt anlegen", "Create a new world"),
        ["worlds.newName"] = ("Name der neuen Welt", "Name of the new world"),
        ["worlds.seedHint"] = ("leer = zufällig", "empty = random"),
        ["worlds.minSize"] = ("{0} (ab {1} m)", "{0} (from {1} m)"),
        ["worlds.bridges"] = ("Landbrücken (Zwei/Vier Kontinente)", "Land bridges (Two/Four Continents)"),
        ["worlds.enemies"] = ("Gegner", "Enemies"),
        ["worlds.events"] = ("Ereignisse", "Events"),
        ["worlds.workers"] = ("Arbeiter zu Beginn", "Workers at the start"),
        ["worlds.activate"] = ("Danach als aktive Welt wählen", "Then choose it as active world"),
        ["worlds.create"] = ("Welt anlegen", "Create world"),

        // ---- backups
        ["backups.title"] = ("Sicherungen der Welt „{0}“", "Backups of the world “{0}”"),
        ["backups.file"] = ("Datei", "File"),
        ["backups.kind"] = ("Art", "Kind"),
        ["backups.time"] = ("Zeit", "Time"),
        ["backups.restore"] = ("Wiederherstellen", "Restore"),
        ["backups.restoreAsk"] = ("Sicherung {0} wiederherstellen? Der aktuelle Stand wird vorher gesichert, der Server startet neu.",
            "Restore the backup {0}? The current state is backed up first, then the server restarts."),
        ["backups.none"] = ("Noch keine Sicherung.", "No backup yet."),

        // ---- log
        ["log.console"] = ("Konsole", "Console"),
        ["log.command"] = ("Befehl wie in der Server-Konsole, z. B. status, players, time 08:00", "Command as in the server console, e.g. status, players, time 08:00"),
        ["log.run"] = ("Ausführen", "Run"),
        ["log.server"] = ("Server-Protokoll (letzte Zeilen)", "Server log (last lines, in German)"),
        ["log.audit"] = ("Logbuch der Web-Verwaltung", "Audit log of the web administration"),

        // ---- access
        ["access.title"] = ("Zugang zur Web-Verwaltung", "Access to the web administration"),
        ["access.address"] = ("Adresse", "Address"),
        ["access.local"] = ("Nur dieser Rechner", "Only this computer"),
        ["access.yes"] = ("ja", "yes"),
        ["access.no"] = ("nein – über SSH-Tunnel oder HTTPS-Proxy betreiben!", "no – use it through an SSH tunnel or an HTTPS proxy!"),
        ["access.via"] = ("Angemeldet über", "Logged in with"),
        ["access.sessions"] = ("Offene Sitzungen", "Open sessions"),
        ["access.password"] = ("Admin-Passwort", "Admin password"),
        ["access.passwordSet"] = ("gesetzt", "set"),
        ["access.passwordNone"] = ("keins (nur Token)", "none (token only)"),
        ["access.ends"] = ("Sitzung endet nach", "Session ends after"),
        ["access.idle"] = ("{0} min ohne Nutzung", "{0} min without use"),
        ["access.hint"] = ("Zugriff von außen nur mit webAdmin.bind bzw. --admin-bind=0.0.0.0 – dann unbedingt per SSH-Tunnel (ssh -L 7780:127.0.0.1:7780 server) oder hinter einem Reverse-Proxy mit HTTPS.",
            "Access from outside only with webAdmin.bind or --admin-bind=0.0.0.0 – then always through an SSH tunnel (ssh -L 7780:127.0.0.1:7780 server) or behind a reverse proxy with HTTPS."),
        ["access.newPassword"] = ("neues Admin-Passwort (mind. 10 Zeichen)", "new admin password (at least 10 characters)"),
        ["access.set"] = ("Setzen", "Set"),
        ["access.remove"] = ("Entfernen", "Remove"),
        ["access.removeAsk"] = ("Passwort entfernen? Dann geht die Anmeldung nur noch mit dem Token.", "Remove the password? Then only the token can log in."),
        ["access.hashHint"] = ("Gespeichert wird nur ein Hash (PBKDF2). Andere Sitzungen werden dabei beendet.", "Only a hash (PBKDF2) is stored. Other sessions are ended."),
        ["access.token"] = ("Admin-Token", "Admin token"),
        ["access.newToken"] = ("Neuen Token erzeugen", "Make a new token"),
        ["access.newTokenAsk"] = ("Neuen Token erzeugen? Der alte gilt sofort nicht mehr, andere Sitzungen werden beendet.", "Make a new token? The old one stops working at once, other sessions are ended."),
        ["access.tokenShown"] = ("Neuer Token (nur jetzt sichtbar, steht auch in server.json):", "New token (only visible now, also in server.json):"),

        // ---- answers of the server: requests, login (WebAdminHttp.cs)
        ["srv.badRequest"] = ("Ungültige Anfrage.", "Invalid request."),
        ["srv.host"] = ("Unbekannter Host-Name. Bitte http://127.0.0.1:{0}/ benutzen.", "Unknown host name. Please use http://127.0.0.1:{0}/."),
        ["srv.notFound"] = ("Nicht gefunden.", "Not found."),
        ["srv.method"] = ("Nur GET und POST.", "Only GET and POST."),
        ["srv.origin"] = ("Anfrage von einer fremden Seite abgelehnt.", "Refused a request from another site."),
        ["srv.json"] = ("Nur JSON.", "Only JSON."),
        ["srv.noSession"] = ("Nicht angemeldet.", "Not logged in."),
        ["srv.csrf"] = ("Sicherheitsprüfung fehlgeschlagen (CSRF). Seite neu laden.", "Security check failed (CSRF). Reload the page."),
        ["srv.loggedOut"] = ("Abgemeldet.", "Logged out."),
        ["srv.locked"] = ("Zu viele Fehlversuche. Bitte in {0} s erneut versuchen.", "Too many failed attempts. Please try again in {0} s."),
        ["srv.wrongSecret"] = ("Token oder Passwort falsch.", "Wrong token or password."),
        ["srv.ending"] = ("Der Server wird beendet.", "The server is shutting down."),
        ["srv.busy"] = ("Der Server antwortet gerade nicht.", "The server does not answer right now."),
        ["srv.internal"] = ("Interner Fehler: {0}", "Internal error: {0}"),

        // ---- answers of the server: actions (MainWebAdmin.cs)
        ["srv.notRunning"] = ("Der Server läuft gerade nicht.", "The server is not running right now."),
        ["srv.done"] = ("Erledigt.", "Done."),
        ["srv.noText"] = ("Kein Text.", "No text."),
        ["srv.sent"] = ("Nachricht gesendet.", "Message sent."),
        ["srv.noCommand"] = ("Kein Befehl.", "No command."),
        ["srv.whichPlayer"] = ("Welcher Spieler?", "Which player?"),
        ["srv.needPermission"] = ("Recht (game.command.time) oder @Gruppe angeben.", "Enter a permission (game.command.time) or @group."),
        ["srv.needTarget"] = ("Spieler-Id oder Name angeben.", "Enter a player ID or name."),
        ["srv.saving"] = ("Speichern läuft – Ergebnis im Protokoll.", "Saving – see the log for the result."),
        ["srv.backingUp"] = ("Sicherung läuft – Ergebnis im Protokoll.", "Making a backup – see the log for the result."),
        ["srv.restarting"] = ("Der Server startet neu. Die Seite verbindet sich gleich wieder.", "The server restarts. The page connects again in a moment."),
        ["srv.stopping"] = ("Der Server wird gespeichert und beendet.", "The server saves and shuts down."),
        ["srv.newToken"] = ("Neuer Token erzeugt; andere Sitzungen sind beendet.", "New token made; other sessions are ended."),
        ["srv.unknownAction"] = ("Unbekannte Aktion.", "Unknown action."),
        ["srv.noBackup"] = ("Keine Sicherung „{0}“.", "No backup “{0}”."),
        ["srv.badBackup"] = ("Die Sicherung {0} ist beschädigt: {1}", "The backup {0} is damaged: {1}"),
        ["srv.restoring"] = ("Sicherung {0} wird wiederhergestellt – der Server startet neu.", "Restoring the backup {0} – the server restarts."),
        ["srv.nextWorld"] = ("Nach einem Neustart lädt der Server die Welt „{0}“.", "After a restart the server loads the world “{0}”."),
        ["srv.reachable"] = ("Die Web-Verwaltung ist aus dem Netz erreichbar – nur über SSH-Tunnel oder HTTPS-Proxy benutzen.",
            "The web administration can be reached from the network – use it only through an SSH tunnel or an HTTPS proxy."),
        ["srv.roleAdmin"] = ("Admin", "Admin"),
        ["srv.rolePlayer"] = ("Spieler", "Player"),
        ["srv.passwordLong"] = ("Das Passwort ist zu lang (höchstens {0} Zeichen).", "The password is too long (at most {0} characters)."),
        ["srv.passwordShort"] = ("Das Passwort braucht mindestens {0} Zeichen.", "The password needs at least {0} characters."),
        ["srv.passwordSet"] = ("Admin-Passwort gesetzt.", "Admin password set."),
        ["srv.passwordRemoved"] = ("Admin-Passwort entfernt – Anmeldung nur noch mit dem Token.", "Admin password removed – only the token can log in now."),
        ["srv.port"] = ("Port zwischen 1 und 65535.", "Port between 1 and 65535."),
        ["srv.noAddress"] = ("„{0}“ ist keine IP-Adresse.", "“{0}” is not an IP address."),
        ["srv.noDifficulty"] = ("„{0}“ ist keine Schwierigkeit (easy, normal, hard oder world).", "“{0}” is not a difficulty (easy, normal, hard or world)."),
        ["srv.unchanged"] = ("Nichts geändert.", "Nothing changed."),
        ["srv.saved"] = ("Gespeichert.", "Saved."),
        ["srv.savedLater"] = ("Gespeichert. Port, Adresse und Spielerzahl gelten nach einem Neustart.", "Saved. Port, address and number of players apply after a restart."),
        ["srv.sizeSmall"] = ("Klein – 10.000 × 10.000", "Small – 10,000 × 10,000"),
        ["srv.sizeMedium"] = ("Mittel – 25.000 × 25.000", "Medium – 25,000 × 25,000"),
        ["srv.sizeLarge"] = ("Groß – 50.000 × 50.000", "Large – 50,000 × 50,000"),
        ["srv.sizeHuge"] = ("Riesig – 100.000 × 100.000", "Huge – 100,000 × 100,000"),
        ["srv.sizeCustom"] = ("Benutzerdefiniert", "Custom"),
        ["srv.workerLevel"] = ("Stufe {0}", "Level {0}"),
        ["srv.worldSwitch"] = ("Der Server wurde mit --world={0} gestartet: Nach einem Neustart über das Startskript gilt dieser Schalter, nicht die Auswahl hier.",
            "The server was started with --world={0}: after a restart by the start script this switch applies, not the choice here."),
        ["srv.noWorldName"] = ("Name der Welt fehlt.", "The world needs a name."),
        ["srv.worldExists"] = ("Eine Welt „{0}“ gibt es schon.", "There already is a world “{0}”."),
        ["srv.unknownSize"] = ("Unbekannte Größe.", "Unknown size."),
        ["srv.unknownMap"] = ("Unbekannter Kartentyp „{0}“.", "Unknown map type “{0}”."),
        ["srv.worldCreated"] = ("Welt „{0}“ angelegt ({1} × {2} m, {3}).", "World “{0}” created ({1} × {2} m, {3})."),
        ["srv.worldCreatedActive"] = ("Welt „{0}“ angelegt ({1} × {2} m, {3}). Sie wird nach einem Neustart geladen.", "World “{0}” created ({1} × {2} m, {3}). It is loaded after a restart."),
        ["srv.noWorld"] = ("Keine Welt „{0}“.", "No world “{0}”."),
        ["srv.worldChosen"] = ("„{0}“ wird nach einem Neustart geladen.", "“{0}” is loaded after a restart."),
    };
}
