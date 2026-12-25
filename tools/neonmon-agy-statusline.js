// Antigravity CLI statusLine command for NeonMon.
// Saves the plan name and limits agy passes to the status line so NeonMon can show them.
// Local only: no network access, no credentials, no model calls. The rest of what agy passes, such as the account's
// email, the conversation title and folder paths, is dropped.
const fs = require('fs');
const path = require('path');

const target = path.join(process.env.LOCALAPPDATA || '.', 'NeonMon', 'antigravity-statusline.json');
// agy runs this on every state change, up to several times a second.
const saveAgainAfterMs = 30 * 1000;

let input = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', chunk => (input += chunk));
process.stdin.on('end', () => {
  let payload = null;
  try { payload = JSON.parse(input); } catch {}

  const quota = buckets(payload && payload.quota);
  if (Object.keys(quota).length > 0) {
    try { save(quota, text(payload.plan_tier), text(payload.version)); } catch {}
  }

  process.stdout.write(format(quota));
});

function buckets(quota) {
  const result = {};
  for (const [id, bucket] of Object.entries(quota || {})) {
    if (!bucket || bucket.disabled || typeof bucket.remaining_fraction !== 'number') continue;
    result[id] = { remaining_fraction: bucket.remaining_fraction };
    if (typeof bucket.reset_time === 'string') result[id].reset_time = bucket.reset_time;
  }
  return result;
}

function text(value) {
  return typeof value === 'string' && value.length <= 40 ? value : null;
}

function save(quota, plan, version) {
  let stored = {};
  try { stored = JSON.parse(fs.readFileSync(target, 'utf8')) || {}; } catch {}

  const now = Date.now();
  if (JSON.stringify(stored.quota) === JSON.stringify(quota) && stored.plan === plan && now - Date.parse(stored.savedAt) < saveAgainAfterMs) return;

  fs.mkdirSync(path.dirname(target), { recursive: true });
  const temporary = `${target}.${process.pid}.tmp`;
  try {
    fs.writeFileSync(temporary, JSON.stringify({
      savedAt: new Date(now).toISOString(),
      version,
      plan,
      quota
    }));
    fs.renameSync(temporary, target);
  } catch (error) {
    try { fs.unlinkSync(temporary); } catch {}
    throw error;
  }
}

function format(quota) {
  const group = (label, prefix) => {
    const part = (name, bucket) => bucket ? `${name} ${Math.round(bucket.remaining_fraction * 100)}%` : null;
    const parts = [part('5h', quota[`${prefix}-5h`]), part('week', quota[`${prefix}-weekly`])].filter(Boolean);
    return parts.length ? `${label} ${parts.join(', ')} left` : null;
  };
  return [group('Gemini', 'gemini'), group('Claude and GPT', '3p')].filter(Boolean).join(' | ') || 'NeonMon: waiting for limits';
}
