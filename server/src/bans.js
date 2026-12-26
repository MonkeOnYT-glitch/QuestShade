// Bans by name. The owner's menu on the website (Ctrl+F1) talks to /api/boss, the game reads /api/bans.
//
// The menu is only a form. The password is checked here, never in the page, and every single action needs a sign-in made here, so changing the
// page gets nobody anywhere. The password itself isn't kept: only a slow scramble of it (PBKDF2, own salt, locked again with ADMIN_KEY).
// A sign-in is 32 random bytes, kept here only as a scramble, good for SIGNED_IN_MS and only from the internet address it was made from.
// The password is chosen by the owner with a one-time code (setup-code.mjs), which only somebody with the Cloudflare account can make.
//
// The game gets a scrambled list and compares it itself; the list doesn't say who is on it.
//
// People (since 2.0.49): so somebody can be found and banned as one person, whatever they call themselves next, the game says its own number and the
// names on the GoPro overlay and shared presets, now and before, and since 2.0.50 the Meta username. Nothing is kept with CountMe = false, and
// everything about somebody goes FORGET_MS after they last played. The number is a scramble of the one the game made up at its first start.
const SITE = "https://monkeonyt-glitch.github.io";
const ROUNDS = 100_000, SIGNED_IN_MS = 2 * 3600_000, DEVICE_MS = 180 * 86400_000, WINDOW_MS = 15 * 60_000, TRIES = 5, TRIES_ALL = 60, CACHE_MS = 15_000;
const MAX_HOURS = 10 * 365 * 24, MAX_BANS = 1000;
const FORGET_MS = 180 * 86400_000, SEEN_MS = 25 * 60_000, MAX_NAMES = 20, NEW_FROM_ONE = 8, NEW_FROM_ALL = 3000;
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

const personKey = async id => (await sha("questshade-ban|person|" + id)).slice(0, 32);
const metaKey = async n => (await sha("questshade-ban|meta|" + plain(n))).slice(0, 32);   // the Meta account, not everybody who types the same name
export const personOf = async client => client ? (await sha("person|" + client)).slice(0, 32) : null;
const keysOf = b => [b.key, ...JSON.parse(b.more)];

// "This is player 3f2a..., now called Bad_Guy." names = { a: Meta username, o: overlay, m: preset maker, old: [...] }, undefined = not said, "" = has none now.
export async function meet(env, id, names, from) {
  const now = Date.now(), row = await env.DB.prepare("SELECT names, seen FROM people WHERE id = ?1").bind(id).first();
  const all = row ? JSON.parse(row.names) : [], before = JSON.stringify(all);
  const good = s => { const n = line(s, 24), p = plain(n); return p.length < 3 || EVERYBODY.has(p) ? null : n; };
  const put = (n, k, c) => {
    const i = all.findIndex(x => x.k === k && plain(x.n) === plain(n)), e = i < 0 ? { n, k, a: now, c: 0 } : all.splice(i, 1)[0];
    e.n = n; e.c = c || e.c; all.unshift(e);
  };
  for (const s of (names.old || []).slice(0, 10)) { const n = good(s); if (n && !all.some(x => plain(x.n) === plain(n))) put(n, "o", 0); }
  for (const k of ["m", "o", "a"]) {
    if (names[k] === undefined) continue;
    const n = good(names[k]), had = all.find(x => x.k === k && x.c);
    if (had && n && plain(had.n) === plain(n)) { had.n = n; continue; }
    if (had) { had.c = 0; had.z = now; }
    if (n) put(n, k, 1);
  }
  if (!all.length) return;
  while (all.length > MAX_NAMES) all.splice(all.findLastIndex(x => !x.c), 1);
  if (!row) {   // so nobody can fill the list with made-up players
    const t = await env.DB.prepare("SELECT COUNT(*) AS n, COALESCE(SUM(who = ?1), 0) AS mine FROM newcomers WHERE created > ?2").bind(from, now - 3600_000).first();
    if (t.mine >= NEW_FROM_ONE || t.n >= NEW_FROM_ALL) return;
    await env.DB.prepare("INSERT INTO newcomers (who, created) VALUES (?1, ?2)").bind(from, now).run();
  } else if (JSON.stringify(all) === before && now - row.seen < SEEN_MS) return;
  await env.DB.prepare("INSERT INTO people (id, names, plain, seen, made) VALUES (?1, ?2, ?3, ?4, ?4) ON CONFLICT (id) DO UPDATE SET names = ?2, plain = ?3, seen = ?4")
    .bind(id, JSON.stringify(all), "|" + [...new Set(all.map(x => plain(x.n)))].join("|") + "|", now).run();
}

// The game's own words, in the X-QuestShade-Player header: number.base64url({"o": "...", "m": "...", "a": "...", "old": "one\\ntwo"})
export async function player(req, env, from) {
  const m = /^([0-9a-f]{32})\.([A-Za-z0-9_-]{2,1500})$/.exec(req.headers.get("X-QuestShade-Player") || ""); if (!m) return;
  let o; try { o = JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(m[2].replace(/-/g, "+").replace(/_/g, "/")), c => c.charCodeAt(0)))); } catch { return; }
  if (typeof o?.o !== "string" || typeof o.m !== "string") return;
  const s = v => typeof v === "string" ? v : "";
  await meet(env, m[1], { o: s(o.o), m: s(o.m), a: s(o.a) || undefined, old: s(o.old).split("\n").filter(Boolean) }, from);
}

let kept = { at: 0, bans: [], v: "0" };
export async function active(env) {
  const now = Date.now();
  if (now - kept.at < CACHE_MS) return { bans: kept.bans.filter(b => !b.until || b.until > now), v: kept.v };
  const { results } = await env.DB.prepare("SELECT * FROM bans WHERE until = 0 OR until > ?1 ORDER BY created").bind(now).all();
  const bans = results || [];
  kept = { at: now, bans, v: (await sha(JSON.stringify(bans.map(b => [b.key, b.more, b.what, b.until, b.why])))).slice(0, 8) };
  return { bans, v: kept.v };
}

// For the game.
export async function bans(env) {
  const { bans, v } = await active(env);
  return reply({ ok: true, now: Date.now(), v, bans: bans.flatMap(b => keysOf(b).map(h => ({ h, w: b.what, t: b.created, u: b.until, y: b.why }))) }, 200, "*");
}

// May this player use the shared presets? person = their number, who = the scrambled sender their older presets are kept under, author = the name
// they want to share with. Checked here too, so an older QuestShade that knows nothing about bans doesn't help.
export async function presetBan(env, person, who, author) {
  const { bans } = await active(env);
  if (!bans.length) return null;
  const k = author ? await nameKey(author) : null, me = person ? await personKey(person) : null;
  const b = bans.find(b => { const l = keysOf(b); return (k && l.includes(k)) || (me && l.includes(me)) || JSON.parse(b.whos).includes(who); });
  return b ? "You're banned from shared presets" + (b.until ? " until " + new Date(b.until).toISOString().slice(0, 10) : "") + (b.why ? ". Reason: " + b.why : "") : null;
}

// Every two minutes: bans that ran out go, and the presets they hid come back.
export async function expire(env) {
  const now = Date.now();
  await env.DB.batch([env.DB.prepare("DELETE FROM tries WHERE created < ?1").bind(now - WINDOW_MS), env.DB.prepare("DELETE FROM boss WHERE until > 0 AND until < ?1").bind(now),
    env.DB.prepare("DELETE FROM newcomers WHERE created < ?1").bind(now - 3600_000), env.DB.prepare("DELETE FROM people WHERE seen < ?1").bind(now - FORGET_MS)]);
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
    // A device that has signed in before is counted by itself: strangers who use up all the tries can't lock the owner out. It still needs the password.
    const now = Date.now(), dev = /^[0-9a-f]{64}$/.test(body.device) ? "dev:" + await lock(env, "dev|" + body.device) : null;
    const known = dev && await env.DB.prepare("SELECT v FROM boss WHERE k = ?1 AND until > ?2").bind(dev, now).first(), home = who;   // home: the address the sign-in will count from
    if (known) who = dev;
    await env.DB.prepare("INSERT INTO tries (who, created) VALUES (?1, ?2)").bind(who, now).run();
    const t = await env.DB.prepare("SELECT COUNT(*) AS n, COALESCE(SUM(who = ?1), 0) AS mine FROM tries WHERE created > ?2").bind(who, now - WINDOW_MS).first();
    if (t.mine > TRIES || (!known && t.n > TRIES_ALL)) {
      if (t.mine === TRIES + 1 && (await env.DB.prepare("INSERT INTO boss (k, v, until) VALUES ('told', '', ?1) ON CONFLICT (k) DO UPDATE SET until = ?1 WHERE until < ?2").bind(now + 3600_000, now).run()).meta.changes) await notify("🔒 Ban menu: too many wrong passwords from one place, blocked for 15 minutes");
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
      await env.DB.batch([env.DB.prepare("DELETE FROM boss WHERE k LIKE 'in:%' OR k LIKE 'dev:%'"),   // a new password throws everybody out
        env.DB.prepare("INSERT INTO boss (k, v, until) VALUES ('pass', ?1, 0) ON CONFLICT (k) DO UPDATE SET v = ?1").bind(salt + ":" + await slow(env, pass, salt))]);
      await notify("🔑 Ban menu: a new password was set");
    } else {
      const row = await env.DB.prepare("SELECT v FROM boss WHERE k = 'pass'").first(), [salt, want] = (row?.v || "00:00").split(":");
      const got = pass && pass.length <= 200 ? await slow(env, pass, salt) : "";
      if (!row || !same(want, got)) return no(403, "Wrong password");
      await notify("🔑 Ban menu: signed in");
    }
    const token = hex(crypto.getRandomValues(new Uint8Array(32))), device = known && action === "in" ? undefined : hex(crypto.getRandomValues(new Uint8Array(32)));
    if (device) await env.DB.prepare("INSERT INTO boss (k, v, until) VALUES (?1, '', ?2)").bind("dev:" + await lock(env, "dev|" + device), now + DEVICE_MS).run();
    await env.DB.batch([env.DB.prepare("DELETE FROM tries WHERE who = ?1").bind(who), env.DB.prepare("INSERT INTO boss (k, v, until) VALUES (?1, ?2, ?3)").bind("in:" + await lock(env, "in|" + token), home, now + SIGNED_IN_MS)]);
    return say({ token, until: now + SIGNED_IN_MS, device });
  }

  // Everything below needs a sign-in.
  const token = /^Bearer ([0-9a-f]{64})$/.exec(req.headers.get("Authorization") || "")?.[1];
  const key = token ? "in:" + await lock(env, "in|" + token) : null;
  const signed = key && await env.DB.prepare("SELECT v FROM boss WHERE k = ?1 AND until > ?2").bind(key, Date.now()).first();
  if (!signed || !same(signed.v, who)) return no(401, "Sign in first");

  if (action === "out") { await env.DB.prepare("DELETE FROM boss WHERE k = ?1").bind(key).run(); return say({ ok: true }); }
  if (action === "list") return say(await everything(env));
  if (action === "find") return say({ ok: true, now: Date.now(), people: await find(env, String(body.q || "").slice(0, 60)) });
  if (action === "ban" && body.person !== undefined) {
    const id = String(body.person), row = /^[0-9a-f]{32}$/.test(id) ? await env.DB.prepare("SELECT * FROM people WHERE id = ?1").bind(id).first() : null;
    if (!row) return no(404, "That player isn't in the list any more");
    const all = JSON.parse(row.names), mine = await onlyTheirs(env, id, all);
    return await put(id, (all.find(x => x.c && x.k === "a") || all.find(x => x.c) || all[0]).n, await personKey(id), body.names === true ? mine : [], await metas(all), x => x.person === id || (!x.person && mine.includes(plain(x.author))));
  }
  if (action === "ban") {
    const name = line(body.name, 40), k = await nameKey(name), p = plain(name);
    if (EVERYBODY.has(p)) return no(400, `"${name}" is the name everybody starts with. Banning it would ban thousands of people`);
    if (OWN.has(p)) return no(400, "That's you! You can't ban your own name");
    if (!k) return no(400, "That name is too short. It needs at least 3 letters or numbers");
    return await put("", name, k, [], [], x => plain(x.author) === p);
  }
  // k = what is banned, also = plain names banned with it, accounts = keys of their Meta account, theirs = which presets are theirs
  async function put(person, name, k, also, accounts, theirsIs) {
    const hours = Number(body.hours), what = Number(body.what), why = line(body.why, 80), now = Date.now();
    if (!Number.isFinite(hours) || hours < 0 || hours > MAX_HOURS || (hours > 0 && hours < 1 / 60)) return no(400, "Pick how long");
    if (what !== 1 && what !== 2) return no(400, "Pick what to block");
    const until = hours ? now + Math.round(hours * 3600_000) : 0;
    const old = await env.DB.prepare("SELECT * FROM bans WHERE key = ?1").bind(k).first();
    if (!old && (await env.DB.prepare("SELECT COUNT(*) AS n FROM bans").first()).n >= MAX_BANS) return no(400, "The ban list is full");
    const theirs = (await env.DB.prepare("SELECT id, author, who, hidden, person FROM presets").all()).results.filter(theirsIs);
    const whos = JSON.stringify([...new Set([...JSON.parse(old?.whos || "[]"), ...theirs.map(x => x.who)])].slice(0, 50));
    const had = JSON.parse(old?.presets || "[]"), hide = body.hide === true ? theirs.filter(x => !x.hidden).map(x => x.id) : [], back = body.hide === true ? [] : had;
    const ids = JSON.stringify(body.hide === true ? [...new Set([...had, ...hide])] : []);
    const more = JSON.stringify([...accounts, ...(await Promise.all(also.map(nameKey)))]);
    await env.DB.batch([
      env.DB.prepare("INSERT INTO bans (id, name, key, what, why, created, until, whos, presets, person, more, names) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12) ON CONFLICT (key) DO UPDATE SET name = ?2, what = ?4, why = ?5, until = ?7, whos = ?8, presets = ?9, more = ?11, names = ?12")
        .bind(old?.id || hex(crypto.getRandomValues(new Uint8Array(8))), name, k, what, why, now, until, whos, ids, person, more, also.length),
      ...hide.map(id => env.DB.prepare("UPDATE presets SET hidden = 3 WHERE id = ?1 AND hidden = 0").bind(id)),
      ...back.map(id => env.DB.prepare("UPDATE presets SET hidden = 0 WHERE id = ?1 AND hidden = 3").bind(id))]);
    kept.at = 0;
    await notify(`⛔ Banned ${person ? "the player" : "the name"} **${clean(name)}** from ${what === 2 ? "all of QuestShade" : "presets + DLSS 5"} ${until ? "until <t:" + Math.round(until / 1000) + ":f>" : "forever"}${why ? ". Reason: " + clean(why) : ""}`);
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

// Names of this player that can be banned with them: not one that somebody else uses too, nor everybody's or the owner's.
// Somebody with the same Meta account is the same player, who deleted QuestShade's files in between.
const metas = async all => [...new Set(await Promise.all(all.filter(x => x.k === "a").map(x => metaKey(x.n))))];
async function onlyTheirs(env, id, all) {
  const l = [...new Set(all.map(x => plain(x.n)))].filter(p => p.length >= 3 && !EVERYBODY.has(p) && !OWN.has(p)); if (!l.length) return [];
  const others = (await env.DB.prepare(`SELECT plain, names FROM people WHERE id != ?1 AND (${l.map((_, i) => "instr(plain, ?" + (i + 2) + ") > 0").join(" OR ")})`).bind(id, ...l.map(p => "|" + p + "|")).all()).results || [];
  const acc = new Set(all.filter(x => x.k === "a").map(x => plain(x.n))), strangers = others.filter(o => !JSON.parse(o.names).some(x => x.k === "a" && acc.has(plain(x.n))));
  return l.filter(p => !strangers.some(o => o.plain.includes("|" + p + "|")));
}

// The search: by any name somebody has or had. Nothing typed = who played last.
async function find(env, q) {
  const p = plain(q); if (q.trim() && !p) return [];
  const rows = (await (p ? env.DB.prepare("SELECT * FROM people WHERE instr(plain, ?1) > 0 ORDER BY (instr(plain, ?2) > 0) DESC, seen DESC LIMIT 30").bind(p, "|" + p + "|") : env.DB.prepare("SELECT * FROM people ORDER BY seen DESC LIMIT 12")).all()).results || [];
  if (!rows.length) return [];
  const { bans } = await active(env), many = new Map(((await env.DB.prepare(`SELECT person, COUNT(*) AS n FROM presets WHERE person IN (${rows.map((_, i) => "?" + (i + 1)).join()}) GROUP BY person`).bind(...rows.map(r => r.id)).all()).results || []).map(x => [x.person, x.n]));
  return Promise.all(rows.map(async r => {
    const all = JSON.parse(r.names), keys = [await personKey(r.id), ...(await metas(all)), ...(await Promise.all(all.map(x => nameKey(x.n))))];
    return { id: r.id, seen: r.seen, presets: many.get(r.id) || 0, own: all.some(x => OWN.has(plain(x.n))), banned: bans.some(b => keysOf(b).some(k => keys.includes(k))),
      alone: await onlyTheirs(env, r.id, all).then(l => all.filter((x, i) => l.includes(plain(x.n)) && all.findIndex(y => plain(y.n) === plain(x.n)) === i).map(x => x.n)),
      names: all.map(x => ({ n: x.n, k: x.k, c: !!x.c, z: x.z || 0 })) };
  }));
}

// What the menu shows: the bans, and who shares presets (for picking a name).
async function everything(env) {
  const now = Date.now(), all = (await env.DB.prepare("SELECT id, name, what, why, created, until, presets, person, names FROM bans WHERE until = 0 OR until > ?1 ORDER BY created DESC").bind(now).all()).results || [];
  const m = new Map();
  for (const p of (await env.DB.prepare("SELECT author, who, hidden, created FROM presets WHERE person IS NULL ORDER BY created DESC").all()).results || []) {
    const k = plain(p.author); if (k.length < 3 || EVERYBODY.has(k) || OWN.has(k)) continue;
    const e = m.get(k) || { name: p.author, presets: 0, whos: new Set() }; e.presets++; e.whos.add(p.who); m.set(k, e);
  }
  return { ok: true, now, bans: all.map(b => ({ id: b.id, name: b.name, what: b.what, why: b.why, created: b.created, until: b.until, hidden: JSON.parse(b.presets).length, person: !!b.person, names: b.names })), makers: [...m.values()].slice(0, 500).map(e => ({ name: e.name, presets: e.presets, people: e.whos.size })) };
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
