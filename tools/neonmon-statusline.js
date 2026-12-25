// Claude Code statusLine command for NeonMon.
// Saves the plan rate limits Claude Code passes to the status line so NeonMon can show them.
// Local only: no network access, no credentials, no model calls.
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');

const target = path.join(process.env.LOCALAPPDATA || '.', 'NeonMon', 'claude-statusline.json');

let input = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', chunk => (input += chunk));
process.stdin.on('end', () => {
  let payload = null;
  try { payload = JSON.parse(input); } catch {}

  const limits = payload && payload.rate_limits;
  try {
    if (limits) save(payload);
    else noteSignIn();
  } catch {}

  process.stdout.write(format(limits));
});

// Every open session redraws its status line with the last limits it saw, so the newest write can be stale.
// Each session is kept apart instead. A session is fresh when it just got an API response: its API time grew
// or its numbers changed. Each window shows the session that was fresh most recently, so a lower reading after
// an early reset wins, and readings from different accounts are not mixed when one session holds both windows.
// Sessions never seen fresh only count while none was, merged the old way: a later resets_at wins, within one
// window the higher usage wins. Windows that have already reset are kept: NeonMon shows them as fully available.
// The signed-in account is kept only as a one-way hash, so NeonMon can keep each account's history apart and tell
// when the saved limits belong to an account that signed out. The account id and the email are never saved.
const forgetAfterMs = 24 * 60 * 60 * 1000;
const seenStepMs = 60 * 60 * 1000;

function save(payload) {
  let stored = {};
  try { stored = JSON.parse(fs.readFileSync(target, 'utf8')) || {}; } catch {}

  const now = Date.now();
  const sessions = {};
  for (const [id, session] of Object.entries(stored.sessions || {})) {
    if (session && now - session.seenAt < forgetAfterMs) sessions[id] = session;
  }

  const signedIn = account();
  const id = String(payload.session_id || 'unknown');
  const incoming = windows(payload.rate_limits);
  const api = payload.cost && typeof payload.cost.total_api_duration_ms === 'number'
    ? payload.cost.total_api_duration_ms : null;
  const previous = sessions[id];
  // Right after a switch, a session never seen before can only hold the new account's limits.
  const switched = previous == null && signedIn != null && stored.account != null && stored.account !== signedIn;
  const fresh = switched || (previous != null && (
    (api != null && previous.api != null && api > previous.api)
    || Object.keys(incoming).some(name => !same(incoming[name], previous.limits[name]))));
  const session = {
    seenAt: previous && now - previous.seenAt < seenStepMs ? previous.seenAt : now,
    observedAt: fresh ? now : previous ? previous.observedAt : null,
    account: fresh ? signedIn : previous && previous.account || null,
    api,
    limits: { ...(previous ? previous.limits : {}), ...incoming }
  };
  sessions[id] = session;

  const carried = windows(stored.rate_limits);
  const merged = {};
  let current = false;
  let owner = stored.account || null;
  for (const name of new Set([...Object.keys(carried), ...Object.values(sessions).flatMap(s => Object.keys(s.limits))])) {
    const [source, best] = choose(name, sessions, carried[name]);
    if (best) merged[name] = best;
    if (source != null) owner = sessions[source].account;
    if (source === id && best.resets_at > now / 1000) current = true;
  }

  const changed = JSON.stringify(merged) !== JSON.stringify(carried)
    || JSON.stringify(previous) !== JSON.stringify(session)
    || owner !== (stored.account || null) || signedIn !== (stored.signedIn || null);
  // A stale session neither changes the numbers nor refreshes savedAt.
  if (!current && !changed) return;
  write({
    savedAt: current || !stored.savedAt ? new Date(now).toISOString() : stored.savedAt,
    version: payload.version || null,
    account: owner,
    signedIn,
    rate_limits: merged,
    sessions
  });
}

// A session without limits yet still shows who is signed in.
function noteSignIn() {
  let stored = null;
  try { stored = JSON.parse(fs.readFileSync(target, 'utf8')); } catch {}
  const signedIn = account();
  if (stored && stored.rate_limits && signedIn != null && signedIn !== stored.signedIn) write({ ...stored, signedIn });
}

function account() {
  try {
    const folder = process.env.CLAUDE_CONFIG_DIR || os.homedir();
    const id = JSON.parse(fs.readFileSync(path.join(folder, '.claude.json'), 'utf8')).oauthAccount.accountUuid;
    return id ? crypto.createHash('sha256').update('neonmon:' + id).digest('hex').slice(0, 16) : null;
  } catch {
    return null;
  }
}

function write(data) {
  fs.mkdirSync(path.dirname(target), { recursive: true });
  const temporary = `${target}.${process.pid}.tmp`;
  try {
    fs.writeFileSync(temporary, JSON.stringify(data));
    fs.renameSync(temporary, target);
  } catch (error) {
    try { fs.unlinkSync(temporary); } catch {}
    throw error;
  }
}

// Returns the id of the session the window comes from (null when carried over) and the window.
function choose(name, sessions, carried) {
  let freshest = null;
  for (const [id, session] of Object.entries(sessions)) {
    const window = session.limits[name];
    if (window && session.observedAt != null && (!freshest || session.observedAt > freshest[2])) {
      freshest = [id, window, session.observedAt];
    }
  }
  if (freshest) return [freshest[0], freshest[1]];

  let best = [null, carried];
  for (const [id, session] of Object.entries(sessions)) {
    const window = session.limits[name];
    if (window && pick(best[1], window) === window) best = [id, window];
  }
  return best;
}

function windows(limits) {
  const result = {};
  for (const [name, window] of Object.entries(limits || {})) {
    if (valid(window)) result[name] = window;
  }
  return result;
}

function same(a, b) {
  return !!a && !!b && a.used_percentage === b.used_percentage && Math.abs(a.resets_at - b.resets_at) <= 60;
}

function valid(window) {
  return window && typeof window.used_percentage === 'number' && typeof window.resets_at === 'number'
    ? window : null;
}

function pick(a, b) {
  if (!a || !b) return a || b;
  // resets_at differs by a few seconds between sessions; a minute apart is still the same window.
  if (Math.abs(a.resets_at - b.resets_at) > 60) return a.resets_at > b.resets_at ? a : b;
  return b.used_percentage >= a.used_percentage ? b : a;
}

function format(limits) {
  if (!limits) return 'usage: waiting for first response';
  const part = (label, window) => {
    if (!window || window.used_percentage == null) return null;
    const minutes = Math.max(0, Math.round((window.resets_at * 1000 - Date.now()) / 60000));
    const left = minutes >= 1440
      ? `${Math.floor(minutes / 1440)}d${Math.floor(minutes % 1440 / 60)}h`
      : `${Math.floor(minutes / 60)}h${minutes % 60}m`;
    return `${label} ${Math.round(100 - window.used_percentage)}% left (${left})`;
  };
  return [part('5h', limits.five_hour), part('7d', limits.seven_day)].filter(Boolean).join(' · ');
}
