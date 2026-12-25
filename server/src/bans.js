// Bans by name. The owner's menu on the website (Ctrl+F1) talks to /api/boss, the game reads /api/bans.
//
// The menu is only a form. The password is checked here, never in the page, and every single action needs a sign-in made here, so changing the
// page gets nobody anywhere. The password itself isn't kept: only a slow scramble of it (PBKDF2, own salt, locked again with ADMIN_KEY).
// A sign-in is 32 random bytes, kept here only as a scramble, good for SIGNED_IN_MS and only from the internet address it was made from.
// The password is chosen by the owner with a one-time code (setup-code.mjs), which only somebody with the Cloudflare account can make.
//
// The game gets scrambled names and compares them itself: names of players never come here, and the list doesn't say who is on it.
const SITE = "https://monkeonyt-glitch.github.io";
const ROUNDS = 100_000, SIGNED_IN_MS = 2 * 3600_000, WINDOW_MS = 15 * 60_000, TRIES = 5, TRIES_ALL = 60, CACHE_MS = 15_000;
const MAX_HOURS = 10 * 365 * 24, MAX_BANS = 1000;
// Names nobody can be banned by: what everybody starts with, and the owner's own.
const EVERYBODY = new Set(["alexrivera", "anonymous", "x81079338"]), OWN = new Set(["monkeonyt", "monkeonytreal", "questshade", "shutter"]);
const EASY = /password|passwort|questshade|monke|qwert|asdf|12345|letmein|iloveyou|bonelab|abc123/i;

// The same in src/BanList.cs: small letters and digits only, so "Bad_Guy 1", "badguy1" and "BADGUY1" are one name. Letters of other alphabets stay as they are.
export function plain(name) {
  let o = "";
  for (const c of String(name ?? "").split("")) {
    const n = c.charCodeAt(0);
    if (n >= 65 && n <= 90) o += String.fromCharCode(n + 32); else if ((n >= 97 && n <= 122) || (n >= 48 && n <= 57) || n >= 128) o += c;
  }
  return o;
}
export async function nameKey(name) { const p = plain(name); return p.length < 3 || EVERYBODY.has(p) ? null : (await sha("questshade-ban|" + p)).slice(0, 32); }

let kept = { at: 0, bans: [], v: "0" };
export async function active(env) {
  const now = Date.now();
  if (now - kept.at < CACHE_MS) return { bans: kept.bans.filter(b => !b.until || b.until > now), v: kept.v };
  const { results } = await env.DB.prepare("SELECT * FROM bans WHERE until = 0 OR until > ?1 ORDER BY created").bind(now).all();
  const bans = results || [];
  kept = { at: now, bans, v: (await sha(JSON.stringify(bans.map(b => [b.key, b.what, b.until, b.why])))).slice(0, 8) };
  return { bans, v: kept.v };
}

// For the game.
export async function bans(env) {
  const { bans, v } = await active(env);
  return reply({ ok: true, now: Date.now(), v, bans: bans.map(b => ({ h: b.key, w: b.what, t: b.created, u: b.until, y: b.why })) }, 200, "*");
}

// May this player share a preset? who = the scrambled sender, the same one their presets are kept under, so a new name alone doesn't help.
export async function sharingBan(env, author, who) {
  const { bans } = await active(env);
  if (!bans.length) return null;
  const k = await nameKey(author), b = bans.find(b => b.key === k || JSON.parse(b.whos).includes(who));
  return b ? "You're banned from sharing presets" + (b.until ? " until " + new Date(b.until).toISOString().slice(0, 10) : "") + (b.why ? ". Reason: " + b.why : "") : null;
}

// Every two minutes: bans that ran out go, and the presets they hid come back.
export async function expire(env) {
  const now = Date.now();
  await env.DB.batch([env.DB.prepare("DELETE FROM tries WHERE created < ?1").bind(now - WINDOW_MS), env.DB.prepare("DELETE FROM boss WHERE until > 0 AND until < ?1").bind(now)]);
  const { results } = await env.DB.prepare("SELECT id, presets FROM bans WHERE until > 0 AND until < ?1").bind(now).all();
  for (const b of results || []) await lift(env, b);
}
async function lift(env, b) {
  const ids = JSON.parse(b.presets);
  await env.DB.batch([...ids.map(id => env.DB.prepare("UPDATE presets SET hidden = 0 WHERE id = ?1 AND hidden = 3").bind(id)), env.DB.prepare("DELETE FROM bans WHERE id = ?1").bind(b.id)]);
  kept.at = 0;
  return ids.length;
}

export async function boss(req, env, action, who, notify) {
  const from = req.headers.get("Origin") || "", okFrom = from === SITE || (env.LOCAL && /^http:\/\/(localhost|127\.0\.0\.1)(:\d+)?$/.test(from));
  if (!okFrom) return reply({ error: "Not allowed" }, 403, SITE);
  if (req.method === "OPTIONS") return new Response(null, { status: 204, headers: { "Access-Control-Allow-Origin": from, "Access-Control-Allow-Methods": "POST", "Access-Control-Allow-Headers": "Authorization, Content-Type", "Access-Control-Max-Age": "600", Vary: "Origin" } });
  const say = (o, status = 200) => reply(o, status, from), no = (status, error) => say({ error }, status);
  if (req.method !== "POST") return no(405, "Not allowed");
  if (!env.ADMIN_KEY) return no(503, "The server isn't ready for this");
  const text = await req.text(); let body = null;
  try { body = text.length <= 4000 ? JSON.parse(text || "{}") : null; } catch { }
  if (!body || typeof body !== "object" || Array.isArray(body)) return no(400, "Bad request");

  if (action === "in" || action === "new") {
    // The try is written down before anything is checked, so a thousand tries at the same moment are still a thousand tries.
    const now = Date.now();
    await env.DB.prepare("INSERT INTO tries (who, created) VALUES (?1, ?2)").bind(who, now).run();
    const t = await env.DB.prepare("SELECT COUNT(*) AS n, COALESCE(SUM(who = ?1), 0) AS mine FROM tries WHERE created > ?2").bind(who, now - WINDOW_MS).first();
    if (t.mine > TRIES || t.n > TRIES_ALL) {
      if (t.mine === TRIES + 1) await notify("🔒 Ban menu: too many wrong passwords from one place, blocked for 15 minutes");
      return no(429, "Too many tries. Wait 15 minutes");
    }
    const pass = typeof body.password === "string" ? body.password.normalize("NFC") : "";
    if (action === "new") {
      const code = typeof body.code === "string" ? await sha("code|" + body.code) : "";
      const row = await env.DB.prepare("SELECT v FROM boss WHERE k = 'code' AND until > ?1").bind(now).first();
      if (!row || !same(row.v, code)) return no(403, "That link isn't right, or it was already used");
      const bad = weak(pass);
      if (bad) { await env.DB.prepare("DELETE FROM tries WHERE who = ?1").bind(who).run(); return no(400, bad); }
      const used = await env.DB.prepare("DELETE FROM boss WHERE k = 'code' AND v = ?1").bind(row.v).run();
      if (!used.meta.changes) return no(403, "That link isn't right, or it was already used");
      const salt = hex(crypto.getRandomValues(new Uint8Array(16)));
      await env.DB.batch([env.DB.prepare("DELETE FROM boss WHERE k LIKE 'in:%'"),   // a new password throws everybody out
        env.DB.prepare("INSERT INTO boss (k, v, until) VALUES ('pass', ?1, 0) ON CONFLICT (k) DO UPDATE SET v = ?1").bind(salt + ":" + await slow(env, pass, salt))]);
      await notify("🔑 Ban menu: a new password was set");
    } else {
      const row = await env.DB.prepare("SELECT v FROM boss WHERE k = 'pass'").first(), [salt, want] = (row?.v || "00:00").split(":");
      const got = pass && pass.length <= 200 ? await slow(env, pass, salt) : "";
      if (!row || !same(want, got)) return no(403, "Wrong password");
      await notify("🔑 Ban menu: signed in");
    }
    const token = hex(crypto.getRandomValues(new Uint8Array(32)));
    await env.DB.batch([env.DB.prepare("DELETE FROM tries WHERE who = ?1").bind(who), env.DB.prepare("INSERT INTO boss (k, v, until) VALUES (?1, ?2, ?3)").bind("in:" + await lock(env, "in|" + token), who, now + SIGNED_IN_MS)]);
    return say({ token, until: now + SIGNED_IN_MS });
  }

  // Everything below needs a sign-in.
  const token = /^Bearer ([0-9a-f]{64})$/.exec(req.headers.get("Authorization") || "")?.[1];
  const key = token ? "in:" + await lock(env, "in|" + token) : null;
  const signed = key && await env.DB.prepare("SELECT v FROM boss WHERE k = ?1 AND until > ?2").bind(key, Date.now()).first();
  if (!signed || !same(signed.v, who)) return no(401, "Sign in first");

  if (action === "out") { await env.DB.prepare("DELETE FROM boss WHERE k = ?1").bind(key).run(); return say({ ok: true }); }
  if (action === "list") return say(await everything(env));
  if (action === "ban") {
    const name = line(body.name, 40), k = await nameKey(name), p = plain(name);
    if (EVERYBODY.has(p)) return no(400, `"${name}" is the name everybody starts with. Banning it would ban thousands of people`);
    if (OWN.has(p)) return no(400, "That's you! You can't ban your own name");
    if (!k) return no(400, "That name is too short. It needs at least 3 letters or numbers");
    const hours = Number(body.hours), what = Number(body.what), why = line(body.why, 80), now = Date.now();
    if (!Number.isFinite(hours) || hours < 0 || hours > MAX_HOURS || (hours > 0 && hours < 1 / 60)) return no(400, "Pick how long");
    if (what !== 1 && what !== 2) return no(400, "Pick what to block");
    const until = hours ? now + Math.round(hours * 3600_000) : 0;
    const old = await env.DB.prepare("SELECT * FROM bans WHERE key = ?1").bind(k).first();
    if (!old && (await env.DB.prepare("SELECT COUNT(*) AS n FROM bans").first()).n >= MAX_BANS) return no(400, "The ban list is full");
    const theirs = (await env.DB.prepare("SELECT id, author, who, hidden FROM presets").all()).results.filter(x => plain(x.author) === p);
    const whos = JSON.stringify([...new Set([...JSON.parse(old?.whos || "[]"), ...theirs.map(x => x.who)])].slice(0, 50));
    const had = JSON.parse(old?.presets || "[]"), hide = body.hide === true ? theirs.filter(x => !x.hidden).map(x => x.id) : [], back = body.hide === true ? [] : had;
    const ids = JSON.stringify(body.hide === true ? [...new Set([...had, ...hide])] : []);
    await env.DB.batch([
      env.DB.prepare("INSERT INTO bans (id, name, key, what, why, created, until, whos, presets) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9) ON CONFLICT (key) DO UPDATE SET name = ?2, what = ?4, why = ?5, until = ?7, whos = ?8, presets = ?9")
        .bind(old?.id || hex(crypto.getRandomValues(new Uint8Array(8))), name, k, what, why, now, until, whos, ids),
      ...hide.map(id => env.DB.prepare("UPDATE presets SET hidden = 3 WHERE id = ?1 AND hidden = 0").bind(id)),
      ...back.map(id => env.DB.prepare("UPDATE presets SET hidden = 0 WHERE id = ?1 AND hidden = 3").bind(id))]);
    kept.at = 0;
    await notify(`⛔ Banned **${clean(name)}** from ${what === 2 ? "all of QuestShade" : "presets + DLSS 5"} ${until ? "until <t:" + Math.round(until / 1000) + ":f>" : "forever"}${why ? ". Reason: " + clean(why) : ""}`);
    return say(await everything(env));
  }
  if (action === "unban") {
    const b = await env.DB.prepare("SELECT id, name, presets FROM bans WHERE id = ?1").bind(String(body.id || "")).first();
    if (!b) return no(404, "That ban is already gone");
    await lift(env, b); await notify(`✅ Unbanned **${clean(b.name)}**`);
    return say(await everything(env));
  }
  return no(404, "Not found");
}

// What the menu shows: the bans, and who shares presets (for picking a name).
async function everything(env) {
  const now = Date.now(), all = (await env.DB.prepare("SELECT id, name, what, why, created, until, presets FROM bans WHERE until = 0 OR until > ?1 ORDER BY created DESC").bind(now).all()).results || [];
  const m = new Map();
  for (const p of (await env.DB.prepare("SELECT author, who, hidden, created FROM presets ORDER BY created DESC").all()).results || []) {
    const k = plain(p.author); if (k.length < 3 || EVERYBODY.has(k) || OWN.has(k)) continue;
    const e = m.get(k) || { name: p.author, presets: 0, whos: new Set() }; e.presets++; e.whos.add(p.who); m.set(k, e);
  }
  return { ok: true, now, bans: all.map(b => ({ id: b.id, name: b.name, what: b.what, why: b.why, created: b.created, until: b.until, hidden: JSON.parse(b.presets).length })), makers: [...m.values()].slice(0, 500).map(e => ({ name: e.name, presets: e.presets, people: e.whos.size })) };
}

function weak(p) {
  if (p.length < 12) return "Make it at least 12 characters. Four random words are great";
  if (p.length > 200) return "That's too long";
  if (new Set(p.toLowerCase()).size < 6 || EASY.test(p)) return "That one is too easy to guess. Four random words are great";
  return null;
}
async function slow(env, pass, salt) {
  const k = await crypto.subtle.importKey("raw", new TextEncoder().encode(pass), "PBKDF2", false, ["deriveBits"]);
  return lock(env, "pass|" + hex(new Uint8Array(await crypto.subtle.deriveBits({ name: "PBKDF2", hash: "SHA-256", salt: unhex(salt), iterations: ROUNDS }, k, 256))));
}
async function lock(env, s) {
  const e = new TextEncoder(), k = await crypto.subtle.importKey("raw", e.encode("boss|" + env.ADMIN_KEY), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return hex(new Uint8Array(await crypto.subtle.sign("HMAC", k, e.encode(s))));
}
// Takes the same time whether the first or the last letter is wrong.
export function same(a, b) {
  a = String(a); b = String(b); let d = a.length ^ b.length;
  for (let i = 0; i < a.length; i++) d |= a.charCodeAt(i) ^ (b.charCodeAt(i % (b.length || 1)) || 0);
  return d === 0;
}
const hex = b => [...b].map(x => x.toString(16).padStart(2, "0")).join(""), unhex = s => Uint8Array.from(s.match(/../g) || [], x => parseInt(x, 16));
async function sha(s) { return hex(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s)))); }
const line = (s, max) => String(typeof s === "string" ? s : "").replace(/[\u0000-\u001f\u007f\u200b-\u200f\u2028-\u202e<>]/g, " ").replace(/\s+/g, " ").trim().slice(0, max).trim();
const clean = s => String(s).replace(/[*_`~|>@\[\]()#]/g, "");
function reply(o, status, from) {
  return new Response(JSON.stringify(o), { status, headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff", "Access-Control-Allow-Origin": from, Vary: "Origin" } });
}
