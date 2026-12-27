import { DurableObject } from "cloudflare:workers";

// Headset <-> relay <-> PC. The PC calls out to here, so it never has to be open to the internet and nobody learns its address.
// Secrets: PC_KEY (only the PC has it), SALT (turns an internet address into a number that can't be turned back).
const MAX_PIECE = 8_000_000, MAX_JSON = 2000, WAIT_MS = 25_000, WAIT_PIECE_MS = 75_000, MAX_WAITING = 200;
// Pieces of video take turns over four lanes, each with its own connection to the PC: one connection alone only gets a third of the PC's internet.
// All of them end in ONE relay object. Cloudflare counts how long objects are awake, together for the whole account: 13,000 GB-s a day, and one
// that never sleeps takes 11,059. That was Shutter (he now sleeps while the PC listens for him), and with four relay objects on top everything
// stopped at 14:35 on 2026-12-22. This one sleeps whenever nobody sends anything.
const LANES = 4;
// Against bots. Most of it happens in the Worker, before the relay object or the PC hear of it:
//  - the PC signs the name of every clip, so a made-up name is refused right here
//  - one internet address can only ask so often (the [[ratelimits]] in wrangler.toml, far above what headsets do), and has at most EACH_WAITING questions open
//  - the website's numbers come from memory for a few seconds, however often somebody asks
//  - a piece of video is read here first. Somebody sending one a byte at a time only holds up themselves, not one of the MAX_BIG places
// A headset takes "busy" on a new clip as "try again in a minute", and any 503 on the rest as a hiccup: again after 1.5, 3, 6 and 12 seconds.
const EACH_WAITING = 20, STATUS_MS = 15_000;
// The paid plan has 1 million requests to the relay object a month in it, and every question from a headset is one, however big. (What the PC sends counts as
// a twentieth.) So: big pieces, and since 2.0.51 up to MANY finished pieces come back in one request, /jobs/<name>/<first>-<last>. They go through one by one.
const MANY = 8, STUCK_MS = 120_000;
// Count this up when the relay object changes. The PC never lets go of its connection, so an object that is in use can go on with the old code (2026-12-25).
const OBJECT = "main2";
// What may be in the relay's memory (128 MB) at the same time, in places of 8 MB: a piece from the PC takes one, one to the PC is there twice (here and on its
// way out). It keeps its place until the headset has it, but no longer than SLOW_MS, so a slow one doesn't hold up everybody. The rest wait outside, unread.
const MAX_BIG = 10, PLACE = 8_000_000, SLOW_MS = 12_000;
const json = (o, status = 200) => new Response(JSON.stringify(o), { status, headers: { "Content-Type": "application/json", "Cache-Control": "no-store" } });
const hex = b => [...new Uint8Array(b)].map(x => x.toString(16).padStart(2, "0")).join("");
const sha = async s => crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));

// What a headset may ask for. Anything else never reaches the PC.
export function route(method, path) {
  const p = path.replace(/\/+$/, "").split("/").filter(Boolean);
  if (p[0] !== "v1") return null;
  if (p.length === 2 && p[1] === "status" && method === "GET") return { op: "status" };
  if (p[1] !== "jobs") return null;
  if (p.length === 2) return method === "POST" ? { op: "new", body: MAX_JSON } : null;
  if (!/^[0-9a-f]{32}$/.test(p[2])) return null;
  if (p.length === 3) return method === "GET" ? { op: "state", job: p[2] } : method === "DELETE" ? { op: "drop", job: p[2] } : null;
  const some = p.length === 4 && method === "GET" && p[3].match(/^(\d{1,4})-(\d{1,4})$/);
  if (some) return +some[2] > +some[1] && +some[2] - +some[1] < MANY ? { op: "get", job: p[2], n: +some[1], to: +some[2] } : null;
  if (p.length !== 4 || !/^\d{1,4}$/.test(p[3])) return null;
  if (method === "PUT") return { op: "put", job: p[2], n: +p[3], body: MAX_PIECE };
  return method === "GET" ? { op: "get", job: p[2], n: +p[3] } : null;
}

// An address at home with IPv6 has more numbers than anybody could count, all of them the same connection. The first half of it is what stays the same.
export function home(ip) {
  if (!ip.includes(":")) return ip;
  const [a, b] = ip.toLowerCase().split("::"), l = a ? a.split(":") : [], r = b ? b.split(":") : [];
  const all = b === undefined ? l : [...l, ...Array(Math.max(0, 8 - l.length - r.length)).fill("0"), ...r];
  return all.slice(0, 4).map(x => x.replace(/^0+(?=.)/, "")).join(":") + "::/64";
}

let signer, seen;
async function real(job, key) {
  signer ??= await crypto.subtle.importKey("raw", new TextEncoder().encode(key || ""), { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const want = hex(await crypto.subtle.sign("HMAC", signer, new TextEncoder().encode("job|" + job.slice(0, 20)))).slice(0, 12);
  return crypto.subtle.timingSafeEqual(new TextEncoder().encode(want), new TextEncoder().encode(job.slice(20)));
}
const site = s => new Response(s.text, { status: s.status, headers: { "Content-Type": "application/json", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" } });

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    const relay = env.RELAY.get(env.RELAY.idFromName(OBJECT));
    const pc = url.pathname.match(/^\/pc(?:\/([1-3]))?$/);
    if (pc) return await isPc(req, env) ? relay.fetch(req) : json({ error: "No" }, 401);
    if (url.pathname === "/pc/heard" && req.method === "POST") return heard(req, env);
    const r = route(req.method, url.pathname);
    if (!r) return json({ error: "Not found" }, 404);
    // Closing time: "npx wrangler deploy --var CLOSED:<until, in ms>" says "off" to everybody new, while clips that are being made or fetched go on. Ends by itself.
    if (Date.now() < +(env.CLOSED || 0) && ["status", "new", "put"].includes(r.op)) return site({ text: '{"error":"off"}', status: 503 });
    if (r.op === "status" && seen && Date.now() - seen.at < STATUS_MS) return site(seen);
    const size = +(req.headers.get("Content-Length") || NaN);
    if (r.body && !(size > 0 && size <= r.body)) return json({ error: "Too big" }, 413);
    if (r.job && !await real(r.job, env.PC_KEY)) return json({ error: "gone" }, 404);
    const who = hex(await sha(env.SALT + "|" + home(req.headers.get("CF-Connecting-IP") || ""))).slice(0, 20);
    const often = r.op === "new" ? env.NEW : r.op === "put" || r.op === "get" ? env.PIECES : env.ASKS;
    // No limit for everybody together: with one, a few dozen bots would lock out all the real people. The PC sorts those out itself (server.py, "against bots").
    if (!(await often.limit({ key: who })).success) return json({ error: "busy" }, r.op === "new" ? 429 : 503);
    const h = new Headers({ "X-Ask": JSON.stringify({ op: r.op, job: r.job, n: r.n, to: r.to, who, size: r.op === "put" ? size : undefined }) });
    const ask = async body => {
      try { return await relay.fetch(new Request("https://relay/ask", { method: "POST", headers: h, body })); }
      catch (e) {
        console.log("relay: " + e.message);      // Cloudflare's own free limit for today. It starts over at midnight UTC
        if (/free tier|exceeded/i.test(e.message)) {
          // Cloudflare can be late with its reset (2026-12-22: still closed after midnight UTC). In the first hours of the day: look again in 15 minutes, not tomorrow.
          const day = Math.floor(Date.now() / 1000) % 86400;
          return json({ error: "Cloudflare usage hit. It resets at midnight UTC", full: day < 6 * 3600 ? 900 : 86400 - day }, 429);
        }
        throw e;
      }
    };
    if (r.op === "status") { const a = await ask(null); seen = { at: Date.now(), status: a.status, text: await a.text() }; return site(seen); }      // the website shows this
    let body = null;
    if (r.body) { try { body = await req.arrayBuffer(); } catch { return json({ error: "Bad request" }, 400); } }
    return ask(body);
  },
};

const isPc = async (req, env) => {
  const want = env.PC_KEY, got = (req.headers.get("Authorization") || "").replace(/^Bearer /, "");
  const [a, b] = await Promise.all([sha(got), sha(want || "")]);
  return !!want && crypto.subtle.timingSafeEqual(a, b);
};

// The PC listens to Discord for Shutter and says so every few minutes (body "null") or hands him a message.
async function heard(req, env) {
  if (!await isPc(req, env)) return json({ error: "No" }, 401);
  if (!(+req.headers.get("Content-Length") <= 40_000)) return json({ error: "Too big" }, 413);
  let m; try { m = await req.json(); } catch { return json({ error: "Bad request" }, 400); }
  try { await env.SHUTTER.get(env.SHUTTER.idFromName("one")).heard(m); return json({}); }
  catch (e) { console.log("shutter: " + e.message); return json({ error: "off" }, 503); }
}

// One message = 4 bytes (length of the note), the note (JSON), then the piece of video if there is one.
export function pack(note, room = 0) {      // room = so many bytes stay empty at the end, for the piece
  const n = new TextEncoder().encode(JSON.stringify(note)), out = new Uint8Array(4 + n.length + room);
  new DataView(out.buffer).setUint32(0, n.length, true); out.set(n, 4);
  return out;
}
export function unpack(buf) {
  const len = new DataView(buf).getUint32(0, true);
  return { note: JSON.parse(new TextDecoder().decode(new Uint8Array(buf, 4, len))), bytes: new Uint8Array(buf, 4 + len) };
}

const said = a => a ? json(a.note.say ?? {}, a.note.status || 200) : json({ error: "off" }, 503);

export class Relay extends DurableObject {
  waiting = new Map(); by = new Map(); next = 1; big = 0; line = [];

  pc(k = 0) { return this.ctx.getWebSockets("pc" + k).find(s => s.readyState === 1); }
  // Of the connections to the PC the one with the least on its way. That a lane isn't connected right now is fine, the main one always works.
  lane(n) {
    const busy = new Map(); for (const w of this.waiting.values()) busy.set(w.pc, (busy.get(w.pc) || 0) + 1);
    let best = null; for (let k = 0; k < LANES; k++) { const s = this.pc((n + k) % LANES); if (s && (!best || (busy.get(s) || 0) < (busy.get(best) || 0))) best = s; }
    return best;
  }
  // Waits for its turn. What comes back gives the place free again, once.
  async room(places) {
    if (!this.line.length && this.big + places <= MAX_BIG) this.big += places; else await new Promise(go => this.line.push({ places, go }));
    let there = false;
    return () => {
      if (there) return; there = true; this.big -= places;
      while (this.line.length && this.big + this.line[0].places <= MAX_BIG) { const x = this.line.shift(); this.big += x.places; x.go(); }
    };
  }

  async fetch(req) {
    if (new URL(req.url).pathname.startsWith("/pc")) return this.connect(req);
    if (!this.pc()) return json({ error: "off" }, 503);
    const ask = JSON.parse(req.headers.get("X-Ask")), n = this.by.get(ask.who) || 0;
    if (this.waiting.size + this.line.length >= MAX_WAITING || n >= EACH_WAITING) return json({ error: "busy" }, ask.op === "new" ? 429 : 503);
    this.by.set(ask.who, n + 1);
    try { return await this.take(req, ask); }
    finally { const k = this.by.get(ask.who) - 1; if (k > 0) this.by.set(ask.who, k); else this.by.delete(ask.who); }
  }

  async take(req, ask) {
    if (ask.op === "get") return this.give(ask);
    if (ask.op !== "put") {
      if (ask.op === "new") {
        const body = await req.arrayBuffer(); if (body.byteLength > MAX_JSON) return json({ error: "Too big" }, 413);
        try { ask.want = JSON.parse(new TextDecoder().decode(body)); } catch { return json({ error: "Bad request" }, 400); }
      }
      return said(await this.call(ask, null, WAIT_MS));
    }
    const { size } = ask; delete ask.size;
    if (!(size > 0 && size <= MAX_PIECE)) return json({ error: "Too big" }, 413);
    const left = await this.room(Math.max(1, Math.ceil(2 * size / PLACE)));
    try { return said(await this.call(ask, req.body, WAIT_PIECE_MS, size)); } finally { left(); }
  }

  // Asks the PC. null = no answer.
  async call(ask, body, wait, size = 0) {
    const id = this.next++, m = pack({ ...ask, id }, size);
    if (body) { let at = m.length - size; for await (const c of body) { if (at + c.length > m.length) return null; m.set(c, at); at += c.length; } if (at !== m.length) return null; }
    const pc = ask.op === "put" || ask.op === "get" ? this.lane(ask.n) : this.pc();
    if (!pc) return null;
    const answer = new Promise(done => {
      const t = setTimeout(() => { this.waiting.delete(id); done(null); }, wait);
      const end = a => { clearTimeout(t); this.waiting.delete(id); done(a); }; end.pc = pc; this.waiting.set(id, end);
    });
    try { pc.send(m); } catch { this.waiting.get(id)?.(null); }
    return answer;
  }

  // Finished pieces for a headset, one after the other. If one doesn't come the connection breaks off there, and the headset asks again from that one on.
  async give(ask) {
    const last = ask.to ?? ask.n; delete ask.to;
    let left = await this.room(1), a = null;
    try { a = await this.call(ask, null, WAIT_PIECE_MS); } finally { if (!a?.bytes.byteLength) left(); }
    if (!a?.bytes.byteLength) return said(a);
    const { readable, writable } = last === ask.n ? new FixedLengthStream(a.bytes.byteLength) : new IdentityTransformStream(), w = writable.getWriter();
    this.ctx.waitUntil((async () => {
      try {
        for (let n = ask.n; ; ) {
          const t = setTimeout(left, SLOW_MS); let stuck;
          try { await Promise.race([w.write(a.bytes), new Promise((_, no) => { stuck = setTimeout(() => no(new Error("stuck")), STUCK_MS); })]); } finally { clearTimeout(t); clearTimeout(stuck); left(); a = null; }
          if (n++ >= last) break;
          left = await this.room(1);
          try { a = await this.call({ ...ask, n, more: 1 }, null, WAIT_PIECE_MS); } finally { if (!a?.bytes.byteLength) left(); }
          if (!a?.bytes.byteLength) throw new Error("no more");
        }
        await w.close();
      } catch (e) { w.abort(e).catch(() => {}); }
    })());
    return new Response(readable, { headers: { "Content-Type": "application/octet-stream", "Cache-Control": "no-store" } });
  }

  async connect(req) {
    if (!await isPc(req, this.env)) return json({ error: "No" }, 401);
    if (req.headers.get("Upgrade") !== "websocket") return json({ error: "Bad request" }, 400);
    const tag = "pc" + (+new URL(req.url).pathname.split("/")[2] || 0);
    for (const old of this.ctx.getWebSockets(tag)) { try { old.close(4001, "another server took over"); } catch {} }
    const { 0: client, 1: server } = new WebSocketPair();
    this.ctx.acceptWebSocket(server, [tag]);
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(ws, m) {
    if (typeof m === "string") return;
    try { const a = unpack(m); this.waiting.get(a.note.id)?.(a); } catch (e) { console.log("bad answer: " + e.message); }
  }
  webSocketClose(ws) { this.lost(ws); }
  webSocketError(ws) { this.lost(ws); }
  lost(ws) { for (const done of [...this.waiting.values()]) if (done.pc === ws || done.pc.readyState !== 1) done(null); }      // the headset asks again
}
