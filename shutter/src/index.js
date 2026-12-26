import { think, looksLikeQuestion, aboutUs, logFacts, wantsLimits } from "./brain.js";
import { LIMITS } from "../private/limits.js"; // not in git: files only for DMs. To build without them: export const LIMITS = [];

const API = "https://discord.com/api/v10", REPO = "https://github.com/MonkeOnYT-glitch/QuestShade";
const GUILD = "1569078623376515165", BOT = "1569084025652650146", MODLOG = "1569084701615067216";
const STAFF = ["1569084468004790396", "1569084469430984724"];
const FORUMS = { help: "1569084792027480075", bugs: "1569084793256280084", suggest: "1569084794376036575", beta: "1573953761951490140" };
const SUPPORT_CAT = "1569084690034589766", TICKETS = "1572591591556649111";
const CHAT = ["1569084684430868604", "1570263463937319022", "1569084693112950945", "1569084694325362859"]; // general, public-feedback, beta-builds, beta-feedback
const INTENTS = 1 | 512 | 4096 | 32768; // servers, server messages, DMs, message text

const FOLLOW = 5 * 60_000;     // after an answer to somebody, their next messages count as meant for him this long, also without a mention
const SETTLE = 2500;          // wait this long for a second message before answering
const NEURONS_A_DAY = 9000;   // Cloudflare gives 10,000 free: stop before that, so this can never cost anything
const PC_LISTENS = 10 * 60_000; // the PC says every 4 minutes that it listens to Discord for him. Longer silence: he connects by himself
const PER_HOUR = 15, IDENTIFIES_A_DAY = 200;

export default {
  async scheduled(e, env, ctx) { ctx.waitUntil(stub(env).wake()); },
  async fetch(req, env) {
    if (env.TEST !== "1") return new Response("not found", { status: 404 }); // only on a PC, with wrangler dev
    const b = await req.json();
    return Response.json(await think({ AI: env.AI, TRY_MODEL: b.model, TRY_EFFORT: b.effort }, b.kind, b.turns, b.releases ?? await releases(), b.log ? logFacts(b.log, b.newest) : "", b.learned));
  },
};
const LIMITS_TEXT = `Here are the official Limits presets, made by Limits and shared with his permission:
1. Put the .ini files in UserData/QuestShade/ReShade on your headset.
2. In the game: QuestShade > Presets (the look) > ReShade imports > Reload.
They were made for PC ReShade, so QuestShade converts them and some effects can look a bit different.`;
const RANK = { maybe: 0, follow: 1, direct: 2, dm: 2 };
const stub = env => env.SHUTTER.get(env.SHUTTER.idFromName("one"));

import { DurableObject } from "cloudflare:workers";

export class Shutter extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.queue = []; this.chans = new Map(); this.ws = null; this.seq = null; this.sess = null; this.fails = 0; this.notBefore = 0;
    ctx.blockConcurrencyWhile(async () => {
      this.sess = await ctx.storage.get("session") || null; this.seq = this.sess?.seq ?? null;
      this.queue = await ctx.storage.get("queue") || [];
      this.seen = await ctx.storage.get("seen") || [];
      this.heardAt = await ctx.storage.get("heardAt") || 0;
      this.talks = await ctx.storage.get("talks") || {}; // channel:person -> when he last answered them
    });
  }

  // An open connection to Discord keeps this object awake, 24 h of that is 11,059 of the 13,000 free GB-s a day, shared with the DLSS 5 relay.
  // So while the PC is on it holds the connection (dlss5/server/ear.py) and calls this: with a message, or with null just to say it's there.
  pcListens() { return Date.now() - this.heardAt < PC_LISTENS; }
  async heard(m) {
    if (Date.now() - this.heardAt > 60_000) { this.heardAt = Date.now(); await this.ctx.storage.put("heardAt", this.heardAt); }
    this.quiet();
    if (m) await this.onMessage(m);
  }
  quiet() { const ws = this.ws; clearInterval(this.beat); this.ws = null; this.ready = false; if (ws) try { ws.close(4000, "the PC listens"); } catch {} }

  async wake() {
    if (this.pcListens() && !this.queue.length) return this.status();
    if (await this.ctx.storage.getAlarm() === null) await this.ctx.storage.setAlarm(Date.now());
    return this.status();
  }
  status() { return { connected: this.ws?.readyState === 1 && !!this.ready, queue: this.queue.length }; }

  // Everything slow happens here: each alarm is its own run with its own limits.
  async alarm() {
    if (this.pcListens()) this.quiet(); else try { await this.connection(); } catch (e) { console.log("connection: " + e); }
    const now = Date.now(), due = this.queue.filter(q => q.at <= now).slice(0, 4);
    for (const q of due) {
      this.queue = this.queue.filter(x => x !== q); await this.ctx.storage.put("queue", this.queue); // off the list first: never answer twice
      try { await this.handle(q); } catch (e) { console.log("handle: " + e); }
    }
    if (this.sess && this.seq !== this.sess.seq) { this.sess.seq = this.seq; await this.ctx.storage.put("session", this.sess); }
    await this.next();
  }
  async next() {
    const soon = this.queue.length ? Math.min(...this.queue.map(q => q.at)) : Infinity;
    if (this.pcListens() && soon === Infinity) return this.ctx.storage.deleteAlarm(); // nothing to do: sleep until the PC or the cron calls
    await this.ctx.storage.setAlarm(Math.max(Date.now() + 50, Math.min(Date.now() + 30_000, soon)));
  }

  // ---- Discord's live connection
  async connection() {
    const open = this.ws && this.ws.readyState === 1;
    if (open && Date.now() - this.lastAck < 100_000) return;
    if (Date.now() < this.notBefore) return;
    if (this.ws) { try { this.ws.close(4000, "stale"); } catch {} this.ws = null; }
    clearInterval(this.beat); this.ready = false;
    this.notBefore = Date.now() + Math.min(300_000, 5000 * 2 ** this.fails++); // slower each time it fails
    const url = (this.sess?.url || "wss://gateway.discord.gg").replace("wss://", "https://");
    const r = await fetch(url + "/?v=10&encoding=json", { headers: { Upgrade: "websocket" } });
    const ws = r.webSocket;
    if (!ws) { this.sess = null; console.log("no websocket: " + r.status); return; }
    ws.accept(); this.ws = ws; this.lastAck = Date.now();
    ws.addEventListener("message", e => this.ctx.waitUntil(this.onPacket(ws, e.data).catch(x => console.log("packet: " + x))));
    ws.addEventListener("close", e => {
      if (this.ws !== ws) return;
      console.log("closed " + e.code); clearInterval(this.beat); this.ws = null; this.ready = false;
      if ([4004, 4010, 4011, 4012, 4013, 4014].includes(e.code)) this.notBefore = Date.now() + 3600_000; // wrong token or settings: don't hammer
      if ([4003, 4004, 4007, 4009].includes(e.code)) { this.sess = null; this.ctx.waitUntil(this.ctx.storage.delete("session")); }
    });
  }
  send(ws, op, d) { try { ws.send(JSON.stringify({ op, d })); } catch {} }

  async onPacket(ws, data) {
    if (this.ws !== ws) return;
    const p = JSON.parse(data);
    if (p.s != null) this.seq = p.s;
    if (p.op === 10) {
      clearInterval(this.beat);
      this.beat = setInterval(() => { if (this.ws === ws) this.send(ws, 1, this.seq); }, p.d.heartbeat_interval);
      if (this.sess && this.seq != null) return this.send(ws, 6, { token: this.env.DISCORD_TOKEN, session_id: this.sess.id, seq: this.seq });
      if (!await this.count("identify", IDENTIFIES_A_DAY)) { this.notBefore = Date.now() + 3600_000; return ws.close(1000); }
      return this.send(ws, 2, { token: this.env.DISCORD_TOKEN, intents: INTENTS, properties: { os: "linux", browser: "questshade", device: "questshade" },
        presence: { since: null, afk: false, status: "online", activities: [{ name: "x", type: 4, state: "Ask me about QuestShade" }] } });
    }
    if (p.op === 11) { this.lastAck = Date.now(); return; }
    if (p.op === 1) return this.send(ws, 1, this.seq);
    if (p.op === 7) { this.notBefore = 0; return this.drop(ws); }
    if (p.op === 9) { if (!p.d) { this.sess = null; this.seq = null; await this.ctx.storage.delete("session"); } this.notBefore = Date.now() + 5000; return this.drop(ws); }
    if (p.t === "READY") { this.sess = { id: p.d.session_id, url: p.d.resume_gateway_url, seq: this.seq }; await this.ctx.storage.put("session", this.sess); }
    if (p.t === "READY" || p.t === "RESUMED") { this.ready = true; this.fails = 0; console.log(p.t); }
    if (p.t === "MESSAGE_CREATE") await this.onMessage(p.d);
  }
  drop(ws) { clearInterval(this.beat); this.ws = null; this.ready = false; try { ws.close(4000, "reconnect"); } catch {} this.ctx.waitUntil(this.ctx.storage.setAlarm(Date.now() + 1000)); }

  // Quick and free: decides if the message is worth a look at all.
  async onMessage(m) {
    if (m.author?.bot || m.webhook_id || ![0, 19].includes(m.type) || this.seen.includes(m.id)) return;
    if (m.guild_id && m.guild_id !== GUILD) return;
    const ref = m.referenced_message?.author?.id;
    const direct = (m.mentions || []).some(u => u.id === BOT) || ref === BOT;
    let kind = !m.guild_id ? "dm" : direct ? "direct" : "maybe";
    if (kind === "maybe") {
      if ((m.member?.roles || []).some(r => STAFF.includes(r)) || (ref && ref !== m.author.id) || (m.mentions || []).length || m.mention_everyone) return; // staff, or talking to someone else
      if (m.content && Date.now() - (this.talks[m.channel_id + ":" + m.author.id] || 0) < FOLLOW) kind = "follow";
      else if (!CHAT.includes(m.channel_id)) { if (!m.content && !m.attachments?.length) return; }
      else if (!looksLikeQuestion(m.content) || !aboutUs(m.content)) return;
    }
    this.seen = [...this.seen, m.id].slice(-200); await this.ctx.storage.put("seen", this.seen);
    const log = (m.attachments || []).find(a => /\.(log|txt)$/i.test(a.filename) && a.size < 12e6);
    const old = this.queue.find(q => q.ch === m.channel_id && q.uid === m.author.id);
    this.queue = this.queue.filter(q => q !== old);
    this.queue.push({ id: m.id, ch: m.channel_id, uid: m.author.id, name: m.author.username, kind: old && RANK[old.kind] > RANK[kind] ? old.kind : kind, log: log?.url || old?.log, at: Date.now() + SETTLE });
    await this.ctx.storage.put("queue", this.queue); await this.next();
  }

  async handle(q) {
    let kind = q.kind;
    if (kind === "maybe") {
      if (CHAT.includes(q.ch)) kind = "chat";
      else {
        const c = await this.channel(q.ch); if (!c) return;
        const forum = Object.values(FORUMS).includes(c.parent_id), ticket = c.parent_id === SUPPORT_CAT && c.type === 0 && q.ch !== TICKETS;
        if (!forum && !ticket) return;
        if (q.id === q.ch && (c.parent_id === FORUMS.bugs || c.parent_id === FORUMS.suggest)) return; // the server bot already greets those
        kind = "support";
      }
    }
    const msgs = (await this.api("GET", `/channels/${q.ch}/messages?limit=${kind === "chat" ? 8 : 14}`) || []).reverse();
    if (!msgs.length) return;
    const asked = kind === "direct" ? askedBefore(msgs, q.id, this.queue) : null; // "@Shutter" and nothing else
    if (asked === "done") return;
    if (asked) q = { ...q, by: q.uid, id: asked.id, uid: asked.author.id, name: asked.author.username, log: q.log || undefined };
    if (kind === "follow" && !stillWithHim(msgs, q.uid)) return;
    if (kind === "chat" || kind === "support") {
      const owner = await this.owner(); // the owner is already on it
      if (msgs.some(m => m.author.id === owner && Date.now() - Date.parse(m.timestamp) < 10 * 60_000)) return;
      if (msgs.some(m => BigInt(m.id) > BigInt(q.id) && m.author.id !== q.uid)) return; // someone answered meanwhile
    }
    if (!await this.count("u" + (q.by || q.uid), PER_HOUR, 3600_000)) return;
    if (kind === "dm" && LIMITS.length && wantsLimits(msgs.find(m => m.id === q.id)?.content) && await this.sendLimits(q)) return;
    const loud = kind === "dm" || kind === "direct";
    if (await this.used() >= NEURONS_A_DAY) {
      if (loud && await this.count("full" + q.uid, 1)) await this.reply(q, `I've hit my limit of answers for today, sorry! I'm back after midnight UTC. You can also post in <#${FORUMS.help}>.`);
      return;
    }
    const boss = await this.owner();
    if (q.uid === boss && loud && await this.learn(q, msgs.find(m => m.id === q.id))) return;
    if (loud) await this.api("POST", `/channels/${q.ch}/typing`);
    const rel = await this.releases();
    // Their log: on this message, on the one they reply to, or one they sent here before ("look at my last message").
    const isLog = a => /\.(log|txt)$/i.test(a.filename) && a.size < 12e6, mine = msgs.filter(m => m.author.id === q.uid), it = msgs.find(m => m.id === q.id);
    const file = q.log || (kind === "chat" ? null : [...(it?.referenced_message?.attachments || []), ...mine.reverse().flatMap(m => m.attachments || [])].find(isLog)?.url);
    let log = "";
    if (file && /^https:\/\/cdn\.discordapp\.com\//.test(file)) { const r = await fetch(file); if (r.ok) log = logFacts(await r.text(), (rel.match(/Newest normal version: v?(\d+\.\d+\.\d+)/) || [])[1]); }
    let a;
    try { a = await think(this.env, kind, turnsOf(msgs, q.id, boss), rel, log, await this.ctx.storage.get("learned") || []); }
    catch (e) { // the AI is down or used up: say so once in a while instead of staying silent
      console.log("think: " + e);
      if (loud && await this.count("down" + q.uid, 1, 3 * 3600_000)) await this.reply(q, `I can't answer right now, sorry! Please post in <#${FORUMS.help}> so somebody sees it.`);
      return;
    }
    await this.spend(a.neurons);
    console.log(`${kind} -> ${a.action}, ${a.neurons} neurons${a.why ? ", stopped: " + a.why : ""}`);
    if (a.action !== "skip" && !(kind === "chat" && a.action === "human")) await this.reply(q, a.text);
    const where = q.kind === "dm" ? "in a DM to me" : `https://discord.com/channels/${GUILD}/${q.ch}/${q.id}`;
    if (q.log && log) await this.note(`📄 **${q.name}** sent a log ${where}`);
    else if (a.action === "human" && kind !== "chat") await this.note(`🙋 **${q.name}** needs a person ${where}`);
  }

  // "@Shutter remember: ..." and "@Shutter forget" from the owner, nobody else.
  async learn(q, m) {
    const t = (m?.content || "").replace(/<@!?\d+>/g, "").trim(), add = t.match(/^remember(?: that)?\b[:,]?\s+([\s\S]{5,300})$/i), list = await this.ctx.storage.get("learned") || [];
    if (add) { await this.ctx.storage.put("learned", [...list, add[1].replace(/\s+/g, " ").trim()].slice(-30)); await this.reply(q, "Got it, I'll remember that."); return true; }
    if (/^forget (that|it|the last one)[.!]?$/i.test(t)) { const gone = list.pop(); await this.ctx.storage.put("learned", list); await this.reply(q, gone ? `Okay, forgot this: ${gone}` : "There's nothing to forget."); return true; }
    return false;
  }

  // Limits' own ReShade presets, with his permission. Only ever into a DM: asks Discord what kind of channel it is instead of trusting the message.
  async sendLimits(q) {
    if ((await this.channel(q.ch))?.type !== 1) return false;
    if (!await this.count("limits" + q.uid, 3)) { await this.reply(q, "I've sent you those a few times today already, scroll up a bit and they should be there."); return true; }
    const f = new FormData();
    f.set("payload_json", JSON.stringify({ content: LIMITS_TEXT, flags: 4, allowed_mentions: { parse: [], replied_user: true }, message_reference: { message_id: q.id, fail_if_not_exists: false } }));
    LIMITS.forEach(([name, b64], i) => f.set(`files[${i}]`, new Blob([Uint8Array.from(atob(b64), c => c.charCodeAt(0))], { type: "text/plain" }), name));
    if (!await this.api("POST", `/channels/${q.ch}/messages`, f)) await this.reply(q, "Sending the files didn't work, sorry! Please ask me again in a few minutes.");
    return true;
  }

  async reply(q, content) {
    if (q.kind !== "dm") {
      const now = Date.now(); this.talks = Object.fromEntries(Object.entries(this.talks).filter(([, t]) => now - t < FOLLOW)); this.talks[q.ch + ":" + q.uid] = now;
      await this.ctx.storage.put("talks", this.talks);
    }
    return this.api("POST", `/channels/${q.ch}/messages`, { content, flags: 4, allowed_mentions: { parse: [], replied_user: true }, message_reference: { message_id: q.id, fail_if_not_exists: false } });
  }
  note(content) { return this.api("POST", `/channels/${MODLOG}/messages`, { content, flags: 4, allowed_mentions: { parse: [] } }); }

  async channel(id) { if (!this.chans.has(id)) { const c = await this.api("GET", `/channels/${id}`); if (c) this.chans.set(id, c); } return this.chans.get(id); }
  async owner() { return this._owner ??= (await this.api("GET", `/guilds/${GUILD}`))?.owner_id; }
  async releases() { if (!this._rel || Date.now() - this._relAt > 15 * 60_000) { this._rel = await releases().catch(() => "") || this._rel; this._relAt = Date.now(); } return this._rel; }

  async count(key, max, every = 24 * 3600_000) {
    const k = "n:" + key, now = Date.now(); let c = await this.ctx.storage.get(k);
    if (!c || now - c.t > every) c = { t: now, n: 0 };
    if (c.n >= max) return false;
    c.n++; await this.ctx.storage.put(k, c); return true;
  }
  async used() { const u = await this.ctx.storage.get("used"); return u?.day === new Date().toISOString().slice(0, 10) ? u.n : 0; }
  async spend(n) { await this.ctx.storage.put("used", { day: new Date().toISOString().slice(0, 10), n: await this.used() + n }); }

  async api(method, path, body) {
    for (let i = 0; i < 3; i++) {
      const form = body instanceof FormData; // files: fetch sets the content type itself
      const r = await fetch(API + path, { method, body: form ? body : body && JSON.stringify(body),
        headers: { Authorization: `Bot ${this.env.DISCORD_TOKEN}`, ...(form ? {} : { "Content-Type": "application/json" }), "User-Agent": `QuestShadeBot (${REPO}, 1.0)` } });
      if (r.status === 429) { const j = await r.json().catch(() => ({})); await new Promise(s => setTimeout(s, Math.min(10, j.retry_after || 2) * 1000)); continue; }
      if (!r.ok) { console.log(`${method} ${path.replace(/\d{6,}/g, "#")} -> ${r.status}`); return null; }
      return r.status === 204 ? {} : r.json();
    }
    return null;
  }
}

// Somebody only wrote "@Shutter": which message do they mean? The one they reply to, or else the last question before it.
// Returns that message, "done" if it has just been answered or is about to be, or null if there is none (then it's just a hello).
export function askedBefore(msgs, id, queue = []) {
  const at = msgs.findIndex(m => m.id === id), me = msgs[at];
  if (!me || (me.content || "").replace(/<@[!&]?\d+>/g, "").trim() || me.attachments?.length) return null;
  const ref = me.referenced_message;
  if (ref) return ref.author?.id === BOT ? null : msgs.find(m => m.id === ref.id) || null;
  const t = msgs.slice(0, at).findLast(m => !m.author.bot && Date.parse(me.timestamp) - Date.parse(m.timestamp) < 30 * 60_000 && looksLikeQuestion((m.content || "").replace(/<@[!&]?\d+>/g, "")));
  if (!t) return null;
  if (queue.some(x => x.id === t.id)) return "done";
  const a = msgs.find(m => m.author.id === BOT && (m.message_reference?.message_id || m.referenced_message?.id) === t.id);
  return !a ? t : Date.parse(me.timestamp) - Date.parse(a.timestamp) < 2 * 60_000 ? "done" : null;
}

// After his answer to somebody: did only the two of them write since then?
export function stillWithHim(msgs, uid) {
  const i = msgs.findLastIndex(m => m.author.id === BOT && m.referenced_message?.author?.id === uid);
  return i >= 0 && msgs.slice(i + 1).every(m => m.author.id === uid || m.author.id === BOT);
}

// Discord's messages -> what he reads: who replied to what, how old it is, and which one to answer.
export function turnsOf(msgs, id, owner, now = Date.now()) {
  const name = u => u.id === BOT ? "Shutter" : u.username;
  const text = m => (m.content || "").replace(new RegExp(`<@!?${BOT}>`, "g"), "").trim().slice(0, 900) + (m.attachments || []).map(a => ` [file: ${a.filename}]`).join("");
  return msgs.map(m => ({ who: name(m.author), owner: m.author.id === owner, text: text(m), age: (now - Date.parse(m.timestamp)) / 1000, mark: m.id === id,
    to: m.referenced_message ? { who: name(m.referenced_message.author), text: text(m.referenced_message) || "(no text)" } : undefined })).filter(t => t.text || t.mark);
}

// Newest version and newest beta with their notes, so nobody has to teach him after a release.
async function releases() {
  const latest = (await fetch(REPO + "/releases/latest", { redirect: "manual" })).headers.get("location")?.split("/").pop();
  const x = await (await fetch(REPO + "/releases.atom")).text();
  const un = s => s.replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, "&").replace(/<[^>]+>/g, " ").replace(/\s+/g, " ").trim();
  const e = [...x.matchAll(/<entry>([\s\S]*?)<\/entry>/g)].map(m => ({ tag: (m[1].match(/releases\/tag\/([^"]+)"/) || [])[1], body: un((m[1].match(/<content[^>]*>([\s\S]*?)<\/content>/) || [])[1] || "") }));
  const i = e.findIndex(r => r.tag === latest), beta = i > 0 ? e[0] : null;
  if (!latest) return "";
  return `Newest normal version: ${latest}. ${e[i]?.body.slice(0, 700) || ""}\n${beta ? `Newest beta (testers only): ${beta.tag}. ${beta.body.slice(0, 700)} Download: ${REPO}/releases/tag/${beta.tag}` : "There is no newer beta."}`;
}
