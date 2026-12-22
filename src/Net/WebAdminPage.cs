namespace Gnomeworks.Net;

// 0.42: the page of the web administration (one HTML file, a stylesheet and a script; no external files, no CDN).
// The script builds every element with textContent: player names, chat and log lines never become HTML.
// The Content-Security-Policy of WebHttp.Serialize allows only these three files.
public static class WebAdminPage
{
    public const string Html = """
<!DOCTYPE html>
<html lang="de">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<title>Gnomeworks – Server-Verwaltung</title>
<link rel="stylesheet" href="/app.css">
<script src="/app.js" defer></script>
</head>
<body>
<header>
  <h1>Gnomeworks <span>Server-Verwaltung</span></h1>
  <div id="who"></div>
</header>
<section id="login" hidden>
  <form id="loginForm" class="card narrow">
    <h2>Anmelden</h2>
    <p>Admin-Token (steht in <code>server.json</code> unter <code>webAdmin.token</code> und in der Server-Ausgabe beim ersten Start) oder Admin-Passwort.</p>
    <input id="secret" type="password" autocomplete="current-password" placeholder="Token oder Passwort" required>
    <button type="submit">Anmelden</button>
    <p id="loginError" class="bad"></p>
  </form>
</section>
<section id="app" hidden>
  <nav id="tabs"></nav>
  <main id="view"></main>
</section>
<div id="toast" hidden></div>
</body>
</html>
""";

    public const string Style = """
:root { --bg: #1c1f24; --card: #262a31; --line: #3a404a; --text: #e6e6e6; --dim: #9aa3ad; --accent: #d9a441; --bad: #e06c5a; --good: #7cbf6a; }
* { box-sizing: border-box; }
body { margin: 0; font: 15px/1.45 system-ui, "Segoe UI", sans-serif; background: var(--bg); color: var(--text); }
header { display: flex; justify-content: space-between; align-items: center; padding: 10px 20px; border-bottom: 1px solid var(--line); }
h1 { font-size: 20px; margin: 0; color: var(--accent); }
h1 span { color: var(--text); font-weight: normal; }
h2 { font-size: 17px; margin: 0 0 10px; }
h3 { font-size: 15px; margin: 14px 0 6px; color: var(--dim); }
nav { display: flex; flex-wrap: wrap; gap: 4px; padding: 10px 20px 0; border-bottom: 1px solid var(--line); }
nav button { background: none; border: 1px solid transparent; border-bottom: none; color: var(--dim); border-radius: 6px 6px 0 0; }
nav button.on { background: var(--card); color: var(--text); border-color: var(--line); }
main { padding: 16px 20px 40px; }
.grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(280px, 1fr)); gap: 14px; }
.card { background: var(--card); border: 1px solid var(--line); border-radius: 8px; padding: 14px 16px; margin-bottom: 14px; }
.narrow { max-width: 460px; margin: 60px auto; }
dl { display: grid; grid-template-columns: auto 1fr; gap: 3px 14px; margin: 0; }
dt { color: var(--dim); }
dd { margin: 0; word-break: break-word; }
table { width: 100%; border-collapse: collapse; }
th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid var(--line); vertical-align: top; }
th { color: var(--dim); font-weight: normal; }
button { background: #3b4250; color: var(--text); border: 1px solid var(--line); border-radius: 6px; padding: 6px 12px; font: inherit; cursor: pointer; margin: 2px 4px 2px 0; }
button:hover { border-color: var(--accent); }
button.danger { background: #5a2d28; }
button.main { background: #6b5320; }
input, select, textarea { background: #15181c; color: var(--text); border: 1px solid var(--line); border-radius: 6px; padding: 6px 8px; font: inherit; }
input[type=text], input[type=password], input[type=number], select { width: 100%; }
input[type=checkbox] { width: auto; }
label { display: block; margin: 8px 0 2px; color: var(--dim); }
label.check { display: flex; gap: 8px; align-items: center; color: var(--text); }
.row { display: flex; gap: 8px; align-items: center; }
.row > * { flex: 1; }
.row > button { flex: none; }
.hint { color: var(--dim); font-size: 13px; }
.bad { color: var(--bad); }
.good { color: var(--good); }
.warn { color: var(--accent); }
pre { background: #121417; border: 1px solid var(--line); border-radius: 6px; padding: 10px; max-height: 60vh; overflow: auto; white-space: pre-wrap; word-break: break-word; font: 12.5px/1.4 Consolas, monospace; margin: 0; }
code { background: #15181c; padding: 1px 4px; border-radius: 4px; }
#toast { position: fixed; right: 20px; bottom: 20px; max-width: 480px; background: var(--card); border: 1px solid var(--accent); border-radius: 8px; padding: 10px 14px; }
#toast.bad { border-color: var(--bad); }
.token { font: 16px Consolas, monospace; color: var(--accent); user-select: all; word-break: break-all; }
""";

    public const string Script = """
'use strict';
let csrf = null;
let tab = 'status';
let timer = null;
let toastTimer = null;
let cache = {};

const TABS = [
  ['status', 'Übersicht'], ['players', 'Spieler'], ['perms', 'Rechte & Sperren'], ['settings', 'Einstellungen'],
  ['worlds', 'Welten'], ['backups', 'Sicherungen'], ['log', 'Protokoll'], ['access', 'Zugang'],
];

function el(tag, props, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (v === null || v === undefined || v === false) continue;
    if (k === 'class') e.className = v;
    else if (k === 'text') e.textContent = v;
    else if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else if (k === 'value') e.value = v;
    else if (k === 'checked') e.checked = !!v;
    else e.setAttribute(k, v === true ? '' : String(v));
  }
  for (const c of kids.flat(Infinity)) {
    if (c === null || c === undefined || c === false) continue;
    e.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return e;
}

function toast(text, bad) {
  const t = document.getElementById('toast');
  t.textContent = text;
  t.className = bad ? 'bad' : '';
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.hidden = true; }, bad ? 8000 : 4000);
}

async function api(method, path, body) {
  const opt = { method, credentials: 'same-origin', headers: {} };
  if (method === 'POST') {
    opt.headers['Content-Type'] = 'application/json';
    if (csrf) opt.headers['X-CSRF-Token'] = csrf;
    opt.body = JSON.stringify(body || {});
  }
  const r = await fetch(path, opt);
  let data = {};
  try { data = await r.json(); } catch (e) { data = {}; }
  if (r.status === 401 && path !== '/api/login') { showLogin(); throw new Error(data.error || 'Nicht angemeldet.'); }
  if (!r.ok) throw new Error(data.error || ('Fehler ' + r.status));
  return data;
}

async function act(path, body, question) {
  if (question && !confirm(question)) return null;
  try {
    const d = await api('POST', path, body);
    toast(d.message || 'Erledigt.', d.ok === false);
    setTimeout(render, 400);
    return d;
  } catch (e) {
    toast(e.message, true);
    return null;
  }
}

function showLogin() {
  csrf = null;
  clearInterval(timer);
  document.getElementById('app').hidden = true;
  document.getElementById('login').hidden = false;
  document.getElementById('who').textContent = '';
  document.getElementById('secret').focus();
}

function showApp(via) {
  document.getElementById('login').hidden = true;
  document.getElementById('app').hidden = false;
  const who = document.getElementById('who');
  who.textContent = '';
  who.append('Angemeldet (' + via + ') ', el('button', { onclick: logout, text: 'Abmelden' }));
  const nav = document.getElementById('tabs');
  nav.textContent = '';
  for (const [key, label] of TABS) nav.append(el('button', { class: key === tab ? 'on' : '', onclick: () => { tab = key; showApp(via); }, text: label }));
  render();
  clearInterval(timer);
  timer = setInterval(() => { if (tab === 'status' || tab === 'players' || tab === 'log') render(true); }, 3000);
}

async function logout() {
  try { await api('POST', '/api/logout', {}); } catch (e) { }
  showLogin();
}

async function start() {
  document.getElementById('loginForm').addEventListener('submit', async (ev) => {
    ev.preventDefault();
    const box = document.getElementById('secret');
    const err = document.getElementById('loginError');
    err.textContent = '';
    try {
      const d = await api('POST', '/api/login', { secret: box.value });
      box.value = '';
      csrf = d.csrf;
      showApp(d.via);
    } catch (e) {
      err.textContent = e.message;
    }
  });
  try {
    const s = await api('GET', '/api/session');
    csrf = s.csrf;
    showApp(s.via);
  } catch (e) {
    showLogin();
  }
}

function fmtTime(sec) {
  sec = Math.floor(sec || 0);
  const d = Math.floor(sec / 86400), h = Math.floor(sec % 86400 / 3600), m = Math.floor(sec % 3600 / 60), s = sec % 60;
  return (d ? d + ' d ' : '') + (d || h ? h + ' h ' : '') + m + ' min ' + (d ? '' : s + ' s');
}

function fmtBytes(b) {
  if (b > 1048576) return (b / 1048576).toFixed(1).replace('.', ',') + ' MB';
  if (b > 1024) return Math.round(b / 1024) + ' KB';
  return b + ' B';
}

function dl(pairs) { return el('dl', null, pairs.map(([k, v]) => [el('dt', { text: k }), el('dd', null, v)])); }

function field(label, input, hint) { return el('div', null, el('label', { text: label }), input, hint ? el('div', { class: 'hint', text: hint }) : null); }

let renderBusy = false;
async function render(quiet) {
  if (renderBusy) return;
  renderBusy = true;
  const view = document.getElementById('view');
  try {
    const node = await VIEWS[tab]();
    if (quiet && document.activeElement && view.contains(document.activeElement) && document.activeElement.tagName !== 'BUTTON') return; // do not replace a field being typed in
    const scroll = view.querySelector('pre') ? view.querySelector('pre').scrollTop : null;
    view.textContent = '';
    view.append(node);
    const pre = view.querySelector('pre.follow');
    if (pre) pre.scrollTop = scroll === null || quiet ? pre.scrollHeight : scroll;
  } catch (e) {
    if (!quiet) { view.textContent = ''; view.append(el('p', { class: 'bad', text: e.message })); }
  } finally {
    renderBusy = false;
  }
}

const VIEWS = {
  async status() {
    const s = await api('GET', '/api/status');
    cache.status = s;
    const say = el('input', { type: 'text', maxlength: 200, placeholder: 'Nachricht an alle Spieler' });
    return el('div', null,
      s.notes.length ? el('div', { class: 'card warn' }, s.notes.map(n => el('div', { text: n }))) : null,
      el('div', { class: 'grid' },
        el('div', { class: 'card' }, el('h2', { text: s.name }), dl([
          ['Version', s.version], ['Laufzeit', fmtTime(s.uptime)], ['Port', s.bind + ':' + s.port + ' (UDP)'],
          ['Spieler', s.players.length + ' / ' + s.maxPlayers], ['Zustand', s.paused ? 'angehalten (niemand da)' : 'läuft']])),
        el('div', { class: 'card' }, el('h2', { text: 'Welt „' + s.world.name + '“' }), dl([
          ['Kartentyp', s.world.mapLabel], ['Größe', s.world.width + ' × ' + s.world.height + ' m'], ['Seed', s.world.seedText || String(s.world.seed)],
          ['Tag / Uhrzeit', 'Tag ' + s.day + ', ' + s.time], ['Einheiten', s.units], ['Gebäude', s.buildings], ['Sicherungen', s.backups]])),
        el('div', { class: 'card' }, el('h2', { text: 'Leistung' }), dl([
          ['Tick-Last', s.tickMs.toFixed(2).replace('.', ',') + ' ms im Mittel, ' + s.tickMaxMs.toFixed(1).replace('.', ',') + ' ms höchstens'],
          ['Ticks/s', s.ticksPerSecond.toFixed(1).replace('.', ',')], ['Bilder/s', s.fps.toFixed(0)],
          ['Mods', s.mods.length ? s.mods.map(m => m.name + ' ' + m.version).join(', ') : 'keine']]))),
      el('div', { class: 'card' }, el('h2', { text: 'Aktionen' }),
        el('div', { class: 'row' }, say, el('button', { class: 'main', text: 'Senden', onclick: async () => { if (say.value.trim()) { await act('/api/say', { text: say.value }); say.value = ''; } } })),
        el('div', null,
          el('button', { text: 'Jetzt speichern', onclick: () => act('/api/save') }),
          el('button', { text: 'Sicherung anlegen', onclick: () => act('/api/backup') }),
          el('button', { class: 'danger', text: 'Neustart', onclick: () => act('/api/restart', {}, 'Server neu starten? Alle Spieler werden getrennt, die Welt wird vorher gespeichert.') }),
          el('button', { class: 'danger', text: 'Server stoppen', onclick: () => act('/api/stop', {}, 'Server beenden? Er startet danach nicht von selbst neu.') }))));
  },

  async players() {
    const s = await api('GET', '/api/status');
    const rows = s.players.map(p => el('tr', null,
      el('td', { text: p.name }), el('td', { text: '#' + p.netId }), el('td', null, el('code', { text: p.playerId })),
      el('td', { text: p.ping >= 0 ? p.ping + ' ms' : '–' }), el('td', { text: p.role }),
      el('td', null,
        el('button', { text: 'Kicken', onclick: () => { const r = prompt('Grund für den Kick von ' + p.name + ' (optional):', ''); if (r !== null) act('/api/kick', { netId: p.netId, reason: r }); } }),
        el('button', { class: 'danger', text: 'Bannen', onclick: () => { const r = prompt('Grund für die Sperre von ' + p.name + ' (optional):', ''); if (r !== null) act('/api/ban', { target: p.playerId, reason: r }); } }),
        p.admin ? el('button', { text: 'Admin nehmen', onclick: () => act('/api/deop', { target: p.playerId }, p.name + ' die Adminrechte nehmen?') })
                : el('button', { text: 'Zum Admin machen', onclick: () => act('/api/op', { target: p.playerId }, p.name + ' Adminrechte geben (alle Befehle)?') }))));
    return el('div', { class: 'card' }, el('h2', { text: 'Verbundene Spieler (' + s.players.length + ' / ' + s.maxPlayers + ')' }),
      rows.length ? el('table', null, el('tr', null, ['Name', 'Nr.', 'Spieler-Id', 'Ping', 'Rolle', ''].map(h => el('th', { text: h }))), rows)
                  : el('p', { class: 'hint', text: 'Niemand verbunden.' }));
  },

  async perms() {
    const p = await api('GET', '/api/perms');
    const banId = el('input', { type: 'text', placeholder: 'Spieler-Id (32 Zeichen) oder Name eines Verbundenen' });
    const banReason = el('input', { type: 'text', placeholder: 'Grund (optional)' });
    const opId = el('input', { type: 'text', placeholder: 'Spieler-Id oder Name' });
    const grantWho = el('input', { type: 'text', placeholder: 'Spieler-Id oder Name' });
    const grantWhat = el('input', { type: 'text', placeholder: 'Recht (game.command.time) oder @Gruppe' });
    return el('div', null,
      el('div', { class: 'card' }, el('h2', { text: 'Admins und Spielerrechte' }),
        p.players.length ? el('table', null, el('tr', null, ['Name', 'Spieler-Id', 'Gruppen', 'Eigene Rechte', ''].map(h => el('th', { text: h }))),
          p.players.map(x => el('tr', null, el('td', { text: x.name || '–' }), el('td', null, el('code', { text: x.playerId })),
            el('td', { text: x.groups.join(', ') || '–' }), el('td', { text: x.permissions.join(', ') || '–' }),
            el('td', null, x.admin ? el('button', { text: 'Admin nehmen', onclick: () => act('/api/deop', { target: x.playerId }, 'Adminrechte nehmen?') }) : null))))
          : el('p', { class: 'hint', text: 'Noch niemand eingetragen.' }),
        el('h3', { text: 'Admin hinzufügen' }), el('div', { class: 'row' }, opId, el('button', { text: 'Admin geben', onclick: () => act('/api/op', { target: opId.value }) })),
        el('h3', { text: 'Recht oder Gruppe geben / nehmen' }),
        el('div', { class: 'row' }, grantWho, grantWhat,
          el('button', { text: 'Geben', onclick: () => act('/api/grant', { target: grantWho.value, what: grantWhat.value }) }),
          el('button', { text: 'Nehmen', onclick: () => act('/api/revoke', { target: grantWho.value, what: grantWhat.value }) })),
        el('h3', { text: 'Gruppen' }),
        el('table', null, el('tr', null, ['Gruppe', 'erbt von', 'Rechte'].map(h => el('th', { text: h }))),
          p.groups.map(g => el('tr', null, el('td', { text: g.name + (g.title ? ' (' + g.title + ')' : '') }), el('td', { text: g.inherits.join(', ') || '–' }), el('td', { text: g.permissions.join(', ') || '–' })))),
        el('p', { class: 'hint', text: 'Gruppen selbst ändert man in server.json (docs/SERVER.md, „Rollen, Rechte und Befehle“).' })),
      el('div', { class: 'card' }, el('h2', { text: 'Gesperrte Spieler' }),
        p.bans.length ? el('table', null, el('tr', null, ['Name', 'Spieler-Id', 'Grund', 'von', 'seit', ''].map(h => el('th', { text: h }))),
          p.bans.map(b => el('tr', null, el('td', { text: b.name || '–' }), el('td', null, el('code', { text: b.playerId })), el('td', { text: b.reason || '–' }),
            el('td', { text: b.by }), el('td', { text: new Date(b.utc).toLocaleString('de-DE') }),
            el('td', null, el('button', { text: 'Entsperren', onclick: () => act('/api/unban', { target: b.playerId }) })))))
          : el('p', { class: 'hint', text: 'Niemand gesperrt.' }),
        el('h3', { text: 'Sperren' }), el('div', { class: 'row' }, banId, banReason, el('button', { class: 'danger', text: 'Sperren', onclick: () => act('/api/ban', { target: banId.value, reason: banReason.value }) }))));
  },

  async settings() {
    const s = await api('GET', '/api/settings');
    const f = {
      name: el('input', { type: 'text', value: s.name, maxlength: 80 }),
      motd: el('input', { type: 'text', value: s.motd, maxlength: 200 }),
      password: el('input', { type: 'password', autocomplete: 'new-password', placeholder: s.passwordSet ? '(gesetzt – leer lassen = unverändert)' : '(kein Passwort)' }),
      clearPassword: el('input', { type: 'checkbox' }),
      maxPlayers: el('input', { type: 'number', min: 1, max: 64, value: s.maxPlayers }),
      port: el('input', { type: 'number', min: 1, max: 65535, value: s.port }),
      bind: el('input', { type: 'text', value: s.bind, placeholder: 'leer = alle Adressen' }),
      backupMinutes: el('input', { type: 'number', min: 0, step: 'any', value: s.backupMinutes }),
      backupsKept: el('input', { type: 'number', min: 1, max: 1000, value: s.backupsKept }),
      statusLogSeconds: el('input', { type: 'number', min: 0, step: 'any', value: s.statusLogSeconds }),
      pauseWhenEmpty: el('input', { type: 'checkbox', checked: s.pauseWhenEmpty }),
      restoreCorrupt: el('input', { type: 'checkbox', checked: s.restoreCorrupt }),
      pvp: el('input', { type: 'checkbox', checked: s.pvp }),
      aiVillages: el('select', null, [['world', 'wie in der Welt eingestellt (' + s.aiVillagesWorld + ')'], ['easy', 'Leicht'], ['normal', 'Mittel'], ['hard', 'Schwer']]
        .map(o => el('option', { value: o[0], text: o[1] }))),
    };
    f.aiVillages.value = s.aiVillages;
    const save = async () => {
      const body = {
        name: f.name.value, motd: f.motd.value, maxPlayers: +f.maxPlayers.value, port: +f.port.value, bind: f.bind.value,
        backupMinutes: +f.backupMinutes.value, backupsKept: +f.backupsKept.value, statusLogSeconds: +f.statusLogSeconds.value,
        pauseWhenEmpty: f.pauseWhenEmpty.checked, restoreCorrupt: f.restoreCorrupt.checked, pvp: f.pvp.checked,
        aiVillages: f.aiVillages.value,
      };
      if (f.clearPassword.checked) body.password = ''; else if (f.password.value) body.password = f.password.value;
      await act('/api/settings', body);
    };
    return el('div', { class: 'card' }, el('h2', { text: 'Server-Einstellungen (server.json)' }),
      el('p', { class: 'hint', text: 'Datei: ' + s.configPath }),
      el('div', { class: 'grid' },
        el('div', null,
          field('Name des Servers', f.name), field('Begrüßung beim Beitritt', f.motd),
          field('Passwort zum Beitreten', f.password), el('label', { class: 'check' }, f.clearPassword, 'Passwort entfernen'),
          field('Höchstzahl Spieler', f.maxPlayers, 'gilt nach einem Neustart'),
          field('UDP-Port', f.port, 'gilt nach einem Neustart'), field('Adresse (bind)', f.bind, 'gilt nach einem Neustart')),
        el('div', null,
          field('Sicherung alle … Minuten (0 = aus)', f.backupMinutes), field('Automatische Sicherungen behalten', f.backupsKept),
          field('Statuszeile im Log alle … Sekunden (0 = aus)', f.statusLogSeconds),
          field('KI-Dörfer: Schwierigkeit', f.aiVillages, 'gilt sofort, auch für bestehende KI-Dörfer'),
          el('label', { class: 'check' }, f.pauseWhenEmpty, 'Ohne Spieler anhalten'),
          el('label', { class: 'check' }, f.restoreCorrupt, 'Beschädigte Welt beim Start aus der neuesten Sicherung wiederherstellen'),
          el('label', { class: 'check' }, f.pvp, 'PvP: Schaden zwischen Clans im Krieg (aktive Welt, sofort)'))),
      el('p', null, el('button', { class: 'main', text: 'Speichern', onclick: save })),
      el('p', { class: 'hint', text: 'Name, Passwort, Begrüßung, Sicherungen, Pause, PvP und KI-Dörfer gelten sofort; Port, Adresse und Spielerzahl nach einem Neustart. Kommandozeilen-Schalter (--port=, --world= …) gehen vor.' }));
  },

  async worlds() {
    const w = await api('GET', '/api/worlds');
    const name = el('input', { type: 'text', maxlength: 60, placeholder: 'Name der neuen Welt' });
    const seed = el('input', { type: 'text', maxlength: 60, placeholder: 'leer = zufällig' });
    const size = el('select', null, w.sizes.map(s => el('option', { value: s.key, text: s.label })));
    size.value = 'medium';
    const width = el('input', { type: 'number', min: 2000, max: 100000, value: 25000 });
    const height = el('input', { type: 'number', min: 2000, max: 100000, value: 25000 });
    const custom = el('div', { class: 'row', hidden: true }, width, height);
    size.addEventListener('change', () => { custom.hidden = size.value !== 'custom'; });
    const map = el('select', null, w.mapTypes.map(m => el('option', { value: m.key, text: m.label + ' (ab ' + m.minSize + ' m)' })));
    const bridges = el('input', { type: 'checkbox', checked: true });
    const enemies = el('select', null, w.enemies.map(m => el('option', { value: m.key, text: m.label })));
    enemies.value = 'normal';
    const events = el('select', null, w.events.map(m => el('option', { value: m.key, text: m.label })));
    events.value = 'normal';
    const workers = el('select', null, w.workerStarts.map(m => el('option', { value: m.key, text: m.label })));
    const activate = el('input', { type: 'checkbox', checked: true });
    const rows = w.worlds.map(x => el('tr', null,
      el('td', null, x.name, x.active ? el('span', { class: 'good', text: ' (läuft)' }) : null, x.selected && !x.active ? el('span', { class: 'warn', text: ' (nach Neustart)' }) : null),
      el('td', { text: x.mapLabel }), el('td', { text: x.width + ' × ' + x.height }), el('td', { text: x.seedText || String(x.seed) }),
      el('td', { text: fmtTime(x.playSeconds) }), el('td', { text: x.lastPlayed ? new Date(x.lastPlayed).toLocaleString('de-DE') : '–' }),
      el('td', null, x.selected ? null : el('button', { text: 'Als aktive Welt wählen', onclick: () => act('/api/worlds/activate', { name: x.name }) }))));
    return el('div', null,
      w.note ? el('div', { class: 'card warn', text: w.note }) : null,
      el('div', { class: 'card' }, el('h2', { text: 'Welten' }),
        el('table', null, el('tr', null, ['Name', 'Kartentyp', 'Größe (m)', 'Seed', 'Spielzeit', 'Zuletzt', ''].map(h => el('th', { text: h }))), rows),
        el('p', { class: 'hint', text: 'Die gewählte Welt lädt der Server beim nächsten Start.' }),
        el('button', { class: 'danger', text: 'Jetzt neu starten', onclick: () => act('/api/restart', {}, 'Server jetzt neu starten? Alle Spieler werden getrennt.') })),
      el('div', { class: 'card' }, el('h2', { text: 'Neue Welt anlegen' }),
        el('div', { class: 'grid' },
          el('div', null, field('Name', name), field('Seed', seed), field('Größe', size), custom),
          el('div', null, field('Kartentyp', map), el('label', { class: 'check' }, bridges, 'Landbrücken (Zwei/Vier Kontinente)'),
            field('Gegner', enemies), field('Ereignisse', events), field('Arbeiter zu Beginn', workers),
            el('label', { class: 'check' }, activate, 'Danach als aktive Welt wählen'))),
        el('p', null, el('button', { class: 'main', text: 'Welt anlegen', onclick: () => act('/api/worlds/create', {
          name: name.value, seed: seed.value, size: size.value, width: +width.value, height: +height.value, mapType: map.value,
          landBridges: bridges.checked, enemies: enemies.value, events: events.value, workerStart: +workers.value, activate: activate.checked }) }))));
  },

  async backups() {
    const b = await api('GET', '/api/backups');
    return el('div', { class: 'card' }, el('h2', { text: 'Sicherungen der Welt „' + b.world + '“' }),
      el('p', null, el('button', { class: 'main', text: 'Sicherung anlegen', onclick: () => act('/api/backup') })),
      b.backups.length ? el('table', null, el('tr', null, ['Datei', 'Art', 'Zeit', 'Version', 'Größe', ''].map(h => el('th', { text: h }))),
        b.backups.map(x => el('tr', null, el('td', null, el('code', { text: x.file })), el('td', { text: x.reason }),
          el('td', { text: new Date(x.utc).toLocaleString('de-DE') }), el('td', { text: x.version || '–' }), el('td', { text: fmtBytes(x.bytes) }),
          el('td', null, el('button', { class: 'danger', text: 'Wiederherstellen', onclick: () => act('/api/restore', { file: x.file },
            'Sicherung ' + x.file + ' wiederherstellen? Der aktuelle Stand wird vorher gesichert, der Server startet neu.') })))))
        : el('p', { class: 'hint', text: 'Noch keine Sicherung.' }));
  },

  async log() {
    const l = await api('GET', '/api/log?lines=400');
    const cmd = el('input', { type: 'text', maxlength: 200, placeholder: 'Befehl wie in der Server-Konsole, z. B. status, players, time 08:00' });
    const run = async () => { if (!cmd.value.trim()) return; const d = await act('/api/command', { line: cmd.value }); if (d) cmd.value = ''; };
    cmd.addEventListener('keydown', ev => { if (ev.key === 'Enter') run(); });
    return el('div', null,
      el('div', { class: 'card' }, el('h2', { text: 'Konsole' }), el('div', { class: 'row' }, cmd, el('button', { class: 'main', text: 'Ausführen', onclick: run }))),
      el('div', { class: 'card' }, el('h2', { text: 'Server-Protokoll (letzte Zeilen)' }), el('pre', { class: 'follow', text: l.lines.join('\n') })),
      el('div', { class: 'card' }, el('h2', { text: 'Logbuch der Web-Verwaltung' }), el('p', { class: 'hint', text: l.auditPath }), el('pre', { text: l.audit.join('\n') || '–' })));
  },

  async access() {
    const a = await api('GET', '/api/access');
    const pw = el('input', { type: 'password', autocomplete: 'new-password', placeholder: 'neues Admin-Passwort (mind. 10 Zeichen)' });
    const tokenBox = el('div');
    return el('div', null,
      el('div', { class: 'card' }, el('h2', { text: 'Zugang zur Web-Verwaltung' }), dl([
        ['Adresse', a.url], ['Nur dieser Rechner', a.loopbackOnly ? 'ja' : 'nein – über SSH-Tunnel oder HTTPS-Proxy betreiben!'],
        ['Angemeldet über', a.via], ['Offene Sitzungen', a.sessions], ['Admin-Passwort', a.passwordSet ? 'gesetzt' : 'keins (nur Token)'],
        ['Sitzung endet nach', a.sessionMinutes + ' min ohne Nutzung']]),
        el('p', { class: 'hint', text: 'Zugriff von außen nur mit webAdmin.bind bzw. --admin-bind=0.0.0.0 – dann unbedingt per SSH-Tunnel (ssh -L 7780:127.0.0.1:7780 server) oder hinter einem Reverse-Proxy mit HTTPS.' })),
      el('div', { class: 'card' }, el('h2', { text: 'Admin-Passwort' }),
        el('div', { class: 'row' }, pw,
          el('button', { class: 'main', text: 'Setzen', onclick: () => act('/api/access/password', { password: pw.value }) }),
          a.passwordSet ? el('button', { class: 'danger', text: 'Entfernen', onclick: () => act('/api/access/password', { password: '' }, 'Passwort entfernen? Dann geht die Anmeldung nur noch mit dem Token.') }) : null),
        el('p', { class: 'hint', text: 'Gespeichert wird nur ein Hash (PBKDF2). Andere Sitzungen werden dabei beendet.' })),
      el('div', { class: 'card' }, el('h2', { text: 'Admin-Token' }),
        el('button', { class: 'danger', text: 'Neuen Token erzeugen', onclick: async () => {
          const d = await act('/api/access/token', {}, 'Neuen Token erzeugen? Der alte gilt sofort nicht mehr, andere Sitzungen werden beendet.');
          if (d && d.token) { tokenBox.textContent = ''; tokenBox.append(el('p', { text: 'Neuer Token (nur jetzt sichtbar, steht auch in server.json):' }), el('p', { class: 'token', text: d.token })); }
        } }), tokenBox));
  },
};

document.addEventListener('DOMContentLoaded', start);
""";
}
