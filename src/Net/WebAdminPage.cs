namespace Gnomeworks.Net;

// 0.49: German and English (WebAdminTexts49.cs); the texts are part of app.js, the page picks one of them.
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
<title>Gnomeworks</title>
<link rel="stylesheet" href="/app.css">
<script src="/app.js" defer></script>
</head>
<body>
<header>
  <h1>Gnomeworks <span data-t="page.heading"></span></h1>
  <div id="right"><div id="who"></div><div id="lang" role="group"></div></div>
</header>
<section id="login" hidden>
  <form id="loginForm" class="card narrow">
    <h2 data-t="login.title"></h2>
    <p data-t="login.hint"></p>
    <input id="secret" type="password" autocomplete="current-password" data-placeholder="login.secret" required>
    <button type="submit" data-t="login.submit"></button>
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
#right { display: flex; flex-wrap: wrap; justify-content: flex-end; align-items: center; gap: 6px 16px; }
#lang { display: flex; gap: 4px; }
#lang button { margin: 0; padding: 3px 9px; color: var(--dim); }
#lang button.on { color: var(--text); border-color: var(--accent); }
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
let via = '';
const TEXTS = __TEXTS__;
const LANG_KEY = 'gw_lang';
let lang = pickLanguage();

const TABS = [
  ['status', 'tab.status'], ['players', 'tab.players'], ['perms', 'tab.perms'], ['settings', 'tab.settings'],
  ['worlds', 'tab.worlds'], ['backups', 'tab.backups'], ['log', 'tab.log'], ['access', 'tab.access'],
];

// The language chosen here (kept in this browser), else the first of the browser's languages we have, else English.
function pickLanguage() {
  try {
    const saved = localStorage.getItem(LANG_KEY);
    if (saved === 'de' || saved === 'en') return saved;
  } catch (e) { } // storage switched off
  for (const l of navigator.languages || [navigator.language]) {
    const code = String(l).slice(0, 2).toLowerCase();
    if (code === 'de' || code === 'en') return code;
  }
  return 'en';
}

// A text in the chosen language; {0}, {1} … are replaced in one pass, so names are never read as text of ours.
function t(key, ...values) {
  return TEXTS[lang][key].replace(/\{(\d+)\}/g, (hole, i) => i < values.length ? String(values[i]) : hole);
}

function locale() { return lang === 'de' ? 'de-DE' : 'en-US'; }
function num(n, digits) { return n.toLocaleString(locale(), { minimumFractionDigits: digits, maximumFractionDigits: digits, useGrouping: false }); }
function when(utc) { return new Date(utc).toLocaleString(locale()); }
function heads(...keys) { return el('tr', null, keys.map(k => el('th', { text: k ? t(k) : '' }))); }

// The fixed parts of the page: [data-t] and [data-placeholder] name their text; `…` becomes a code element.
function showTexts() {
  document.documentElement.lang = lang;
  document.title = t('page.title');
  for (const e of document.querySelectorAll('[data-t]')) {
    e.textContent = '';
    t(e.dataset.t).split('`').forEach((part, i) => e.append(i % 2 ? el('code', { text: part }) : part));
  }
  for (const e of document.querySelectorAll('[data-placeholder]')) e.placeholder = t(e.dataset.placeholder);
  const box = document.getElementById('lang');
  box.textContent = '';
  box.setAttribute('aria-label', t('page.language'));
  for (const [code, name] of [['de', 'Deutsch'], ['en', 'English']])
    box.append(el('button', { type: 'button', lang: code, class: code === lang ? 'on' : '', 'aria-pressed': code === lang ? 'true' : 'false', text: name, onclick: () => setLanguage(code) }));
}

function setLanguage(code) {
  if (code === lang) return;
  lang = code;
  try { localStorage.setItem(LANG_KEY, code); } catch (e) { }
  document.getElementById('loginError').textContent = '';
  document.getElementById('toast').hidden = true;
  showTexts();
  if (csrf) showApp();
}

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
  const box = document.getElementById('toast');
  box.textContent = text;
  box.className = bad ? 'bad' : '';
  box.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { box.hidden = true; }, bad ? 8000 : 4000);
}

async function api(method, path, body) {
  const opt = { method, credentials: 'same-origin', headers: { 'Accept-Language': lang } };
  if (method === 'POST') {
    opt.headers['Content-Type'] = 'application/json';
    if (csrf) opt.headers['X-CSRF-Token'] = csrf;
    opt.body = JSON.stringify(body || {});
  }
  let r;
  try { r = await fetch(path, opt); } catch (e) { throw new Error(t('all.offline')); }
  let data = {};
  try { data = await r.json(); } catch (e) { data = {}; }
  if (r.status === 401 && path !== '/api/login') { showLogin(); throw new Error(data.error || t('login.none')); }
  if (!r.ok) throw new Error(data.error || t('all.error', r.status));
  return data;
}

async function act(path, body, question) {
  if (question && !confirm(question)) return null;
  try {
    const d = await api('POST', path, body);
    toast(d.message || t('all.done'), d.ok === false);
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

function showApp() {
  document.getElementById('login').hidden = true;
  document.getElementById('app').hidden = false;
  const who = document.getElementById('who');
  who.textContent = '';
  who.append(t('login.as', viaText(via)) + ' ', el('button', { onclick: logout, text: t('login.out') }));
  const nav = document.getElementById('tabs');
  nav.textContent = '';
  for (const [key, label] of TABS) nav.append(el('button', { class: key === tab ? 'on' : '', onclick: () => { tab = key; showApp(); }, text: t(label) }));
  render();
  clearInterval(timer);
  timer = setInterval(() => { if (tab === 'status' || tab === 'players' || tab === 'log') render(true); }, 3000);
}

function viaText(v) { return v === 'Passwort' ? t('via.password') : v === 'Token' ? t('via.token') : v; }

async function logout() {
  try { await api('POST', '/api/logout', {}); } catch (e) { }
  showLogin();
}

async function start() {
  showTexts();
  document.getElementById('loginForm').addEventListener('submit', async (ev) => {
    ev.preventDefault();
    const box = document.getElementById('secret');
    const err = document.getElementById('loginError');
    err.textContent = '';
    try {
      const d = await api('POST', '/api/login', { secret: box.value });
      box.value = '';
      csrf = d.csrf;
      via = d.via;
      showApp();
    } catch (e) {
      err.textContent = e.message;
    }
  });
  try {
    const s = await api('GET', '/api/session');
    csrf = s.csrf;
    via = s.via;
    showApp();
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
  if (b > 1048576) return num(b / 1048576, 1) + ' MB';
  if (b > 1024) return Math.round(b / 1024) + ' KB';
  return b + ' B';
}

function dl(pairs) { return el('dl', null, pairs.map(([k, v]) => [el('dt', { text: k }), el('dd', null, v)])); }

function field(label, input, hint) { return el('div', null, el('label', { text: label }), input, hint ? el('div', { class: 'hint', text: hint }) : null); }

let renderBusy = false;
async function render(quiet) {
  if (renderBusy) { if (!quiet) setTimeout(render, 100); return; } // a click during the 3 s refresh is not lost
  renderBusy = true;
  const asked = tab + lang;
  const view = document.getElementById('view');
  try {
    const node = await VIEWS[tab]();
    if (asked !== tab + lang) return; // another tab or language was chosen meanwhile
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
    const say = el('input', { type: 'text', maxlength: 200, placeholder: t('status.sayHint') });
    return el('div', null,
      s.notes.length ? el('div', { class: 'card warn' }, s.notes.map(n => el('div', { text: n }))) : null,
      el('div', { class: 'grid' },
        el('div', { class: 'card' }, el('h2', { text: s.name }), dl([
          [t('all.version'), s.version], [t('status.uptime'), fmtTime(s.uptime)], [t('status.port'), s.bind + ':' + s.port + ' (UDP)'],
          [t('status.players'), s.players.length + ' / ' + s.maxPlayers], [t('status.state'), s.paused ? t('status.paused') : t('status.running')]])),
        el('div', { class: 'card' }, el('h2', { text: t('status.world', s.world.name) }), dl([
          [t('all.mapType'), s.world.mapLabel], [t('all.size'), s.world.width + ' × ' + s.world.height + ' m'], [t('all.seed'), s.world.seedText || String(s.world.seed)],
          [t('status.dayTime'), t('status.day', s.day, s.time)], [t('status.units'), s.units], [t('status.buildings'), s.buildings], [t('status.backups'), s.backups]])),
        el('div', { class: 'card' }, el('h2', { text: t('status.load') }), dl([
          [t('status.tickLoad'), t('status.tickText', num(s.tickMs, 2), num(s.tickMaxMs, 1))],
          [t('status.ticks'), num(s.ticksPerSecond, 1)], [t('status.fps'), s.fps.toFixed(0)],
          [t('status.mods'), s.mods.length ? s.mods.map(m => m.name + ' ' + m.version).join(', ') : t('status.noMods')]]))),
      el('div', { class: 'card' }, el('h2', { text: t('status.actions') }),
        el('div', { class: 'row' }, say, el('button', { class: 'main', text: t('status.send'), onclick: async () => { if (say.value.trim()) { await act('/api/say', { text: say.value }); say.value = ''; } } })),
        el('div', null,
          el('button', { text: t('status.save'), onclick: () => act('/api/save') }),
          el('button', { text: t('all.backup'), onclick: () => act('/api/backup') }),
          el('button', { class: 'danger', text: t('status.restart'), onclick: () => act('/api/restart', {}, t('status.restartAsk')) }),
          el('button', { class: 'danger', text: t('status.stop'), onclick: () => act('/api/stop', {}, t('status.stopAsk')) }))));
  },

  async players() {
    const s = await api('GET', '/api/status');
    const rows = s.players.map(p => el('tr', null,
      el('td', { text: p.name }), el('td', { text: '#' + p.netId }), el('td', null, el('code', { text: p.playerId })),
      el('td', { text: p.ping >= 0 ? p.ping + ' ms' : '–' }), el('td', { text: p.role }),
      el('td', null,
        el('button', { text: t('players.kick'), onclick: () => { const r = prompt(t('players.kickAsk', p.name), ''); if (r !== null) act('/api/kick', { netId: p.netId, reason: r }); } }),
        el('button', { class: 'danger', text: t('players.ban'), onclick: () => { const r = prompt(t('players.banAsk', p.name), ''); if (r !== null) act('/api/ban', { target: p.playerId, reason: r }); } }),
        p.admin ? el('button', { text: t('all.opTake'), onclick: () => act('/api/deop', { target: p.playerId }, t('players.opTakeAsk', p.name)) })
                : el('button', { text: t('players.opGive'), onclick: () => act('/api/op', { target: p.playerId }, t('players.opGiveAsk', p.name)) }))));
    return el('div', { class: 'card' }, el('h2', { text: t('players.title', s.players.length, s.maxPlayers) }),
      rows.length ? el('table', null, heads('all.name', 'players.number', 'all.playerId', 'players.ping', 'players.role', ''), rows)
                  : el('p', { class: 'hint', text: t('players.none') }));
  },

  async perms() {
    const p = await api('GET', '/api/perms');
    const banId = el('input', { type: 'text', placeholder: t('perms.banWho') });
    const banReason = el('input', { type: 'text', placeholder: t('all.reason') });
    const opId = el('input', { type: 'text', placeholder: t('all.idOrName') });
    const grantWho = el('input', { type: 'text', placeholder: t('all.idOrName') });
    const grantWhat = el('input', { type: 'text', placeholder: t('perms.what') });
    return el('div', null,
      el('div', { class: 'card' }, el('h2', { text: t('perms.title') }),
        p.players.length ? el('table', null, heads('all.name', 'all.playerId', 'perms.groups', 'perms.own', ''),
          p.players.map(x => el('tr', null, el('td', { text: x.name || '–' }), el('td', null, el('code', { text: x.playerId })),
            el('td', { text: x.groups.join(', ') || '–' }), el('td', { text: x.permissions.join(', ') || '–' }),
            el('td', null, x.admin ? el('button', { text: t('all.opTake'), onclick: () => act('/api/deop', { target: x.playerId }, t('perms.opTakeAsk')) }) : null))))
          : el('p', { class: 'hint', text: t('perms.none') }),
        el('h3', { text: t('perms.addAdmin') }), el('div', { class: 'row' }, opId, el('button', { text: t('perms.opGive'), onclick: () => act('/api/op', { target: opId.value }) })),
        el('h3', { text: t('perms.change') }),
        el('div', { class: 'row' }, grantWho, grantWhat,
          el('button', { text: t('perms.grant'), onclick: () => act('/api/grant', { target: grantWho.value, what: grantWhat.value }) }),
          el('button', { text: t('perms.revoke'), onclick: () => act('/api/revoke', { target: grantWho.value, what: grantWhat.value }) })),
        el('h3', { text: t('perms.groups') }),
        el('table', null, heads('perms.group', 'perms.inherits', 'perms.permissions'),
          p.groups.map(g => el('tr', null, el('td', { text: g.name + (g.title ? ' (' + g.title + ')' : '') }), el('td', { text: g.inherits.join(', ') || '–' }), el('td', { text: g.permissions.join(', ') || '–' })))),
        el('p', { class: 'hint', text: t('perms.groupHint') })),
      el('div', { class: 'card' }, el('h2', { text: t('perms.banned') }),
        p.bans.length ? el('table', null, heads('all.name', 'all.playerId', 'perms.reason', 'perms.by', 'perms.since', ''),
          p.bans.map(b => el('tr', null, el('td', { text: b.name || '–' }), el('td', null, el('code', { text: b.playerId })), el('td', { text: b.reason || '–' }),
            el('td', { text: b.by }), el('td', { text: when(b.utc) }),
            el('td', null, el('button', { text: t('all.unban'), onclick: () => act('/api/unban', { target: b.playerId }) })))))
          : el('p', { class: 'hint', text: t('perms.noBans') }),
        el('h3', { text: t('perms.ban') }), el('div', { class: 'row' }, banId, banReason, el('button', { class: 'danger', text: t('perms.ban'), onclick: () => act('/api/ban', { target: banId.value, reason: banReason.value }) }))));
  },

  async settings() {
    const s = await api('GET', '/api/settings');
    const f = {
      name: el('input', { type: 'text', value: s.name, maxlength: 80 }),
      motd: el('input', { type: 'text', value: s.motd, maxlength: 200 }),
      password: el('input', { type: 'password', autocomplete: 'new-password', placeholder: s.passwordSet ? t('settings.passwordSet') : t('settings.passwordNone') }),
      clearPassword: el('input', { type: 'checkbox' }),
      maxPlayers: el('input', { type: 'number', min: 1, max: 64, value: s.maxPlayers }),
      port: el('input', { type: 'number', min: 1, max: 65535, value: s.port }),
      bind: el('input', { type: 'text', value: s.bind, placeholder: t('settings.bindHint') }),
      backupMinutes: el('input', { type: 'number', min: 0, step: 'any', value: s.backupMinutes }),
      backupsKept: el('input', { type: 'number', min: 1, max: 1000, value: s.backupsKept }),
      statusLogSeconds: el('input', { type: 'number', min: 0, step: 'any', value: s.statusLogSeconds }),
      pauseWhenEmpty: el('input', { type: 'checkbox', checked: s.pauseWhenEmpty }),
      restoreCorrupt: el('input', { type: 'checkbox', checked: s.restoreCorrupt }),
      pvp: el('input', { type: 'checkbox', checked: s.pvp }),
      aiVillages: el('select', null, [['world', t('settings.aiWorld', s.aiVillagesWorld)], ['easy', t('settings.aiEasy')], ['normal', t('settings.aiNormal')], ['hard', t('settings.aiHard')]]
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
    return el('div', { class: 'card' }, el('h2', { text: t('settings.title') }),
      el('p', { class: 'hint', text: t('settings.file', s.configPath) }),
      el('div', { class: 'grid' },
        el('div', null,
          field(t('settings.name'), f.name), field(t('settings.motd'), f.motd),
          field(t('settings.password'), f.password), el('label', { class: 'check' }, f.clearPassword, t('settings.passwordClear')),
          field(t('settings.maxPlayers'), f.maxPlayers, t('all.afterRestart')),
          field(t('settings.port'), f.port, t('all.afterRestart')), field(t('settings.bind'), f.bind, t('all.afterRestart'))),
        el('div', null,
          field(t('settings.backupMinutes'), f.backupMinutes), field(t('settings.backupsKept'), f.backupsKept),
          field(t('settings.statusLog'), f.statusLogSeconds),
          field(t('settings.ai'), f.aiVillages, t('settings.aiHint')),
          el('label', { class: 'check' }, f.pauseWhenEmpty, t('settings.pause')),
          el('label', { class: 'check' }, f.restoreCorrupt, t('settings.restore')),
          el('label', { class: 'check' }, f.pvp, t('settings.pvp')))),
      el('p', null, el('button', { class: 'main', text: t('settings.save'), onclick: save })),
      el('p', { class: 'hint', text: t('settings.hint') }));
  },

  async worlds() {
    const w = await api('GET', '/api/worlds');
    const name = el('input', { type: 'text', maxlength: 60, placeholder: t('worlds.newName') });
    const seed = el('input', { type: 'text', maxlength: 60, placeholder: t('worlds.seedHint') });
    const size = el('select', null, w.sizes.map(s => el('option', { value: s.key, text: s.label })));
    size.value = 'medium';
    const width = el('input', { type: 'number', min: 2000, max: 100000, value: 25000 });
    const height = el('input', { type: 'number', min: 2000, max: 100000, value: 25000 });
    const custom = el('div', { class: 'row', hidden: true }, width, height);
    size.addEventListener('change', () => { custom.hidden = size.value !== 'custom'; });
    const map = el('select', null, w.mapTypes.map(m => el('option', { value: m.key, text: t('worlds.minSize', m.label, m.minSize) })));
    const bridges = el('input', { type: 'checkbox', checked: true });
    const enemies = el('select', null, w.enemies.map(m => el('option', { value: m.key, text: m.label })));
    enemies.value = 'normal';
    const events = el('select', null, w.events.map(m => el('option', { value: m.key, text: m.label })));
    events.value = 'normal';
    const workers = el('select', null, w.workerStarts.map(m => el('option', { value: m.key, text: m.label })));
    const activate = el('input', { type: 'checkbox', checked: true });
    const rows = w.worlds.map(x => el('tr', null,
      el('td', null, x.name, x.active ? el('span', { class: 'good', text: ' ' + t('worlds.running') }) : null, x.selected && !x.active ? el('span', { class: 'warn', text: ' ' + t('worlds.next') }) : null),
      el('td', { text: x.mapLabel }), el('td', { text: x.width + ' × ' + x.height }), el('td', { text: x.seedText || String(x.seed) }),
      el('td', { text: fmtTime(x.playSeconds) }), el('td', { text: x.lastPlayed ? when(x.lastPlayed) : '–' }),
      el('td', null, x.selected ? null : el('button', { text: t('worlds.choose'), onclick: () => act('/api/worlds/activate', { name: x.name }) }))));
    return el('div', null,
      w.note ? el('div', { class: 'card warn', text: w.note }) : null,
      el('div', { class: 'card' }, el('h2', { text: t('worlds.title') }),
        el('table', null, heads('all.name', 'all.mapType', 'worlds.sizeM', 'all.seed', 'worlds.playTime', 'worlds.last', ''), rows),
        el('p', { class: 'hint', text: t('worlds.hint') }),
        el('button', { class: 'danger', text: t('worlds.restart'), onclick: () => act('/api/restart', {}, t('worlds.restartAsk')) })),
      el('div', { class: 'card' }, el('h2', { text: t('worlds.new') }),
        el('div', { class: 'grid' },
          el('div', null, field(t('all.name'), name), field(t('all.seed'), seed), field(t('all.size'), size), custom),
          el('div', null, field(t('all.mapType'), map), el('label', { class: 'check' }, bridges, t('worlds.bridges')),
            field(t('worlds.enemies'), enemies), field(t('worlds.events'), events), field(t('worlds.workers'), workers),
            el('label', { class: 'check' }, activate, t('worlds.activate')))),
        el('p', null, el('button', { class: 'main', text: t('worlds.create'), onclick: () => act('/api/worlds/create', {
          name: name.value, seed: seed.value, size: size.value, width: +width.value, height: +height.value, mapType: map.value,
          landBridges: bridges.checked, enemies: enemies.value, events: events.value, workerStart: +workers.value, activate: activate.checked }) }))));
  },

  async backups() {
    const b = await api('GET', '/api/backups');
    return el('div', { class: 'card' }, el('h2', { text: t('backups.title', b.world) }),
      el('p', null, el('button', { class: 'main', text: t('all.backup'), onclick: () => act('/api/backup') })),
      b.backups.length ? el('table', null, heads('backups.file', 'backups.kind', 'backups.time', 'all.version', 'all.size', ''),
        b.backups.map(x => el('tr', null, el('td', null, el('code', { text: x.file })), el('td', { text: x.reason }),
          el('td', { text: when(x.utc) }), el('td', { text: x.version || '–' }), el('td', { text: fmtBytes(x.bytes) }),
          el('td', null, el('button', { class: 'danger', text: t('backups.restore'), onclick: () => act('/api/restore', { file: x.file },
            t('backups.restoreAsk', x.file)) })))))
        : el('p', { class: 'hint', text: t('backups.none') }));
  },

  async log() {
    const l = await api('GET', '/api/log?lines=400');
    const cmd = el('input', { type: 'text', maxlength: 200, placeholder: t('log.command') });
    const run = async () => { if (!cmd.value.trim()) return; const d = await act('/api/command', { line: cmd.value }); if (d) cmd.value = ''; };
    cmd.addEventListener('keydown', ev => { if (ev.key === 'Enter') run(); });
    return el('div', null,
      el('div', { class: 'card' }, el('h2', { text: t('log.console') }), el('div', { class: 'row' }, cmd, el('button', { class: 'main', text: t('log.run'), onclick: run }))),
      el('div', { class: 'card' }, el('h2', { text: t('log.server') }), el('pre', { class: 'follow', text: l.lines.join('\n') })),
      el('div', { class: 'card' }, el('h2', { text: t('log.audit') }), el('p', { class: 'hint', text: l.auditPath }), el('pre', { text: l.audit.join('\n') || '–' })));
  },

  async access() {
    const a = await api('GET', '/api/access');
    const pw = el('input', { type: 'password', autocomplete: 'new-password', placeholder: t('access.newPassword') });
    const tokenBox = el('div');
    return el('div', null,
      el('div', { class: 'card' }, el('h2', { text: t('access.title') }), dl([
        [t('access.address'), a.url], [t('access.local'), a.loopbackOnly ? t('access.yes') : t('access.no')],
        [t('access.via'), viaText(a.via)], [t('access.sessions'), a.sessions], [t('access.password'), a.passwordSet ? t('access.passwordSet') : t('access.passwordNone')],
        [t('access.ends'), t('access.idle', a.sessionMinutes)]]),
        el('p', { class: 'hint', text: t('access.hint') })),
      el('div', { class: 'card' }, el('h2', { text: t('access.password') }),
        el('div', { class: 'row' }, pw,
          el('button', { class: 'main', text: t('access.set'), onclick: () => act('/api/access/password', { password: pw.value }) }),
          a.passwordSet ? el('button', { class: 'danger', text: t('access.remove'), onclick: () => act('/api/access/password', { password: '' }, t('access.removeAsk')) }) : null),
        el('p', { class: 'hint', text: t('access.hashHint') })),
      el('div', { class: 'card' }, el('h2', { text: t('access.token') }),
        el('button', { class: 'danger', text: t('access.newToken'), onclick: async () => {
          const d = await act('/api/access/token', {}, t('access.newTokenAsk'));
          if (d && d.token) { tokenBox.textContent = ''; tokenBox.append(el('p', { text: t('access.tokenShown') }), el('p', { class: 'token', text: d.token })); }
        } }), tokenBox));
  },
};

document.addEventListener('DOMContentLoaded', start);
""";

    /// <summary>app.js as it is served: the script with the texts of both languages.</summary>
    public static readonly string AppJs = Script.Replace("__TEXTS__", WebAdminTexts.PageJson());
}
