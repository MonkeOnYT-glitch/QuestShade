// Warnings on the Discord: /warn moves somebody one step up, W1 -> W2 -> BANNED (can read, but not post or react) -> removed from the server.
// /unwarn moves them one step down. Staff can also give and take the roles by hand. Leaving and coming back doesn't clear anything.
const API = "https://discord.com/api/v10", GUILD = "1569078623376515165", MODLOG = "1569084701615067216";
const STAFF = ["1569084468004790396", "1569084469430984724"]; // Moderator, Developer
const ROLES = [["W1", 0xf1c40f], ["W2", 0xe67e22], ["BANNED", 0xe74c3c]];
const bit = n => 1n << BigInt(n), ADMIN = bit(3), MODERATE = bit(40);
// Reactions, streaming, messages, speaking, commands, asking to speak, threads, activities, sounds, voice messages, polls, apps.
const BLOCK = [6, 9, 11, 21, 31, 32, 35, 36, 38, 39, 42, 46, 49, 50].reduce((a, n) => a | bit(n), 0n);
const SETTLE_MS = 5 * 60_000;

async function call(env, method, path, body, why) {
  const r = await fetch(API + path, { method, body: body ? JSON.stringify(body) : undefined, headers: { Authorization: `Bot ${env.DISCORD_TOKEN}`, "Content-Type": "application/json",
    "User-Agent": "QuestShadeBot (https://github.com/MonkeOnYT-glitch/QuestShade, 1.0)", ...(why ? { "X-Audit-Log-Reason": encodeURIComponent(why.slice(0, 160)) } : {}) } });
  if (!r.ok) { console.log(`warns ${method} ${path.replace(/\d{6,}/g, "#")} -> ${r.status}`); return null; }
  return r.status === 204 ? {} : r.json();
}
const table = env => env.DB.prepare("CREATE TABLE IF NOT EXISTS warned (id TEXT PRIMARY KEY, name TEXT NOT NULL, stage INTEGER NOT NULL, joined INTEGER NOT NULL, at INTEGER NOT NULL, log TEXT NOT NULL DEFAULT '[]')").run();
const save = (env, id, name, stage, joined, log) => env.DB.prepare("INSERT OR REPLACE INTO warned (id, name, stage, joined, at, log) VALUES (?1, ?2, ?3, ?4, ?5, ?6)").bind(id, name, stage, joined, Date.now(), JSON.stringify(log.slice(-20))).run();
const row = (env, id) => env.DB.prepare("SELECT * FROM warned WHERE id = ?1").bind(id).first();
const stageOf = (have, ids) => ids.findLastIndex(r => (have || []).includes(r)) + 1;
const tidy = s => String(s || "").replace(/\s+/g, " ").replace(/[*_`~|<>\\]/g, "").trim().slice(0, 200);
const called = s => String(s || "").replace(/[*_`~|<>\\]/g, "\\$&");   // a name as it is, without turning into bold text
const log = (env, content) => call(env, "POST", `/channels/${MODLOG}/messages`, { content, flags: 4, allowed_mentions: { parse: [] } });

// The ids of W1, W2 and BANNED. Found by name, made when missing.
export async function warnRoles(env, all) {
  all ||= await call(env, "GET", `/guilds/${GUILD}/roles`); if (!Array.isArray(all)) return null;
  const ids = [];
  for (const [name, color] of ROLES) {
    const id = all.find(r => r.name === name && !r.managed)?.id || (await call(env, "POST", `/guilds/${GUILD}/roles`, { name, color, permissions: "0", hoist: false, mentionable: false }))?.id;
    if (!id) return null; ids.push(id);
  }
  return ids;
}

// Moves somebody to a step: exactly that role, not the others.
async function put(env, id, have, ids, stage, why) {
  if (stage && !(have || []).includes(ids[stage - 1]) && !await call(env, "PUT", `/guilds/${GUILD}/members/${id}/roles/${ids[stage - 1]}`, null, why)) return false;
  for (const r of ids) if (r !== ids[stage - 1] && (have || []).includes(r)) await call(env, "DELETE", `/guilds/${GUILD}/members/${id}/roles/${r}`, null, why);
  return true;
}

// Roles somebody gets as soon as they're on the server again, once. Rows are only ever put in by hand, for one account each.
async function giveBack(env, members) {
  await env.DB.prepare("CREATE TABLE IF NOT EXISTS giveback (id TEXT PRIMARY KEY, role TEXT NOT NULL, until INTEGER NOT NULL)").run();
  for (const g of (await env.DB.prepare("SELECT * FROM giveback").all()).results || []) {
    const late = g.until < Date.now(), here = members.some(m => m.user.id === g.id);
    if (!late && !(here && await call(env, "PUT", `/guilds/${GUILD}/members/${g.id}/roles/${g.role}`, null, "is back"))) continue;
    await env.DB.prepare("DELETE FROM giveback WHERE id = ?1").bind(g.id).run();
    if (!late) await log(env, `↩️ <@${g.id}> is back and has <@&${g.role}> again`);
  }
}

// Every two minutes: BANNED stays locked out of every channel, new ones too, and who comes back gets their step back.
export async function warnTick(env) {
  await table(env);
  const ids = await warnRoles(env); if (!ids) return;
  const [channels, members] = await Promise.all([call(env, "GET", `/guilds/${GUILD}/channels`), call(env, "GET", `/guilds/${GUILD}/members?limit=1000`)]);
  let left = 6;
  for (const c of Array.isArray(channels) ? channels : []) {
    const o = (c.permission_overwrites || []).find(o => o.id === ids[2]);
    if (o && (BigInt(o.deny) & BLOCK) === BLOCK && !(BigInt(o.allow) & BLOCK)) continue;
    if (left-- <= 0) break;
    await call(env, "PUT", `/channels/${c.id}/permissions/${ids[2]}`, { type: 0, allow: String(BigInt(o?.allow || 0) & ~BLOCK), deny: String(BigInt(o?.deny || 0) | BLOCK) });
  }
  if (!Array.isArray(members)) return;
  await giveBack(env, members);
  const rows = new Map(((await env.DB.prepare("SELECT * FROM warned").all()).results || []).map(r => [r.id, r]));
  for (const m of members) {
    const r = rows.get(m.user.id), stage = stageOf(m.roles, ids), joined = Date.parse(m.joined_at) || 0;
    if (!r) { if (stage) await save(env, m.user.id, m.user.username, stage, joined, [{ t: Date.now(), s: stage, why: "given by hand" }]); continue; }
    if (Date.now() - r.at < SETTLE_MS && r.joined === joined) continue;   // a /warn may be happening right now
    if (r.joined !== joined) {
      const to = Math.max(stage, r.stage);
      if (to > stage) { if (!await put(env, r.id, m.roles, ids, to, "came back")) continue; await log(env, `↩️ <@${r.id}> (**${called(r.name)}**) came back and is **${ROLES[to - 1][0]}** again`); }
      await save(env, r.id, m.user.username, to, joined, JSON.parse(r.log));
    } else if (!stage) await env.DB.prepare("DELETE FROM warned WHERE id = ?1").bind(r.id).run();   // taken away by hand
    else if (stage !== r.stage) await save(env, r.id, m.user.username, stage, joined, JSON.parse(r.log));
  }
}

const SAYS = [
  why => `You got a warning on the QuestShade Discord (**W1**). Reason: ${why}\nAfter W2 comes BANNED: then you can only read.`,
  why => `You got your second warning on the QuestShade Discord (**W2**). Reason: ${why}\nOne more and you're BANNED: then you can only read, not post or react.`,
  why => `You're **BANNED** on the QuestShade Discord. Reason: ${why}\nYou can still read everything, but not post or react. Break the rules again and you're removed.`,
  why => `You were **removed** from the QuestShade Discord. Reason: ${why}`,
];

export const isBanned = async (env, member) => { const all = await call(env, "GET", `/guilds/${GUILD}/roles`), b = Array.isArray(all) && all.find(r => r.name === "BANNED" && !r.managed)?.id; return !!b && (member?.roles || []).includes(b); };

// The text for whoever typed the command. Only they see it.
export async function warnCommand(env, i) {
  const by = i.member?.user, can = BigInt(i.member?.permissions || 0);
  if (i.guild_id !== GUILD || !by || !(can & (ADMIN | MODERATE))) return "Only staff can do that.";
  const opt = n => i.data.options?.find(o => o.name === n)?.value, id = String(opt("user") || ""), u = i.data.resolved?.users?.[id], m = i.data.resolved?.members?.[id];
  if (!u) return "I can't find that person.";
  if (u.bot) return "That's a bot.";
  if (id === by.id) return "That's you.";
  if (!m) return "They aren't on the server.";
  if (m.roles.some(r => STAFF.includes(r)) || BigInt(m.permissions || 0) & (ADMIN | MODERATE)) return "They're staff, so that doesn't work on them.";
  await table(env);
  const ids = await warnRoles(env); if (!ids) return "Discord isn't answering. Try again in a minute.";
  const old = await row(env, id), has = stageOf(m.roles, ids), joined = Date.parse(m.joined_at) || 0, past = old ? JSON.parse(old.log) : [], who = `<@${id}> (**${called(u.username)}**)`;
  // Came back a moment ago and doesn't have the role again yet: what's written down counts.
  const now = old && old.joined !== joined ? Math.max(has, old.stage) : has;

  if (i.data.name === "unwarn") {
    if (!now) return `${who} has no warnings.`;
    if (!await put(env, id, m.roles, ids, now - 1, `by ${by.username}`)) return "Discord said no. Try again in a minute.";
    if (now > 1) await save(env, id, u.username, now - 1, joined, [...past, { t: Date.now(), s: now - 1, by: by.id }]); else await env.DB.prepare("DELETE FROM warned WHERE id = ?1").bind(id).run();
    await log(env, `✅ ${who} went from **${ROLES[now - 1][0]}** down to **${now > 1 ? ROLES[now - 2][0] : "no warnings"}**, by <@${by.id}>`);
    return `${who} is now ${now > 1 ? "**" + ROLES[now - 2][0] + "**" : "free of warnings"}.`;
  }

  const why = tidy(opt("reason")) || "no reason given", want = ROLES.findIndex(r => r[0] === opt("level")) + 1;
  if (want && want <= now) return `${who} is already **${ROLES[now - 1][0]}**.`;
  const to = want || now + 1, note = [...past, { t: Date.now(), s: Math.min(to, 3), by: by.id, why }];
  if (to < 4 && !await put(env, id, m.roles, ids, to, `${ROLES[to - 1][0]} by ${by.username}: ${why}`)) return "Discord said no. Try again in a minute.";
  await save(env, id, u.username, Math.min(to, 3), joined, note);
  const dm = await call(env, "POST", "/users/@me/channels", { recipient_id: id }), told = dm?.id && await call(env, "POST", `/channels/${dm.id}/messages`, { content: SAYS[to - 1](why), allowed_mentions: { parse: [] } });
  if (to === 4 && !await call(env, "DELETE", `/guilds/${GUILD}/members/${id}`, null, `removed by ${by.username}: ${why}`)) return "I couldn't remove them. Do it by hand: right-click them, Kick.";
  await log(env, to === 4 ? `🚪 ${who} was **removed** by <@${by.id}>. Reason: ${why}` : `${to === 3 ? "⛔" : "⚠️"} ${who} got **${ROLES[to - 1][0]}** from <@${by.id}>. Reason: ${why}`);
  return (to === 4 ? `${who} is removed from the server. If they come back, they're BANNED again.` : `${who} is now **${ROLES[to - 1][0]}**. ${["Next is W2.", "Next is BANNED.", "They can only read now. One more and they're removed."][to - 1]}`) + (told ? "" : " I couldn't DM them, so they don't know why.");
}

const person = { type: 6, name: "user", description: "Who", required: true };
export const COMMANDS = [
  { name: "warn", description: "One step up: W1, W2, BANNED, then removed from the server", default_member_permissions: String(MODERATE), contexts: [0], integration_types: [0], options: [person,
    { type: 3, name: "reason", description: "They get to see this", required: true, max_length: 200 },
    { type: 3, name: "level", description: "Skip steps: go straight to this one", choices: ROLES.map(([n]) => ({ name: n, value: n })) }] },
  { name: "unwarn", description: "One step down: BANNED, W2, W1, no warnings", default_member_permissions: String(MODERATE), contexts: [0], integration_types: [0], options: [person] },
];
