import { DurableObject } from "cloudflare:workers";

// Headset <-> relay <-> PC. The PC calls out to here, so it never has to be open to the internet and nobody learns its address.
// Secrets: PC_KEY (only the PC has it), SALT (turns an internet address into a number that can't be turned back).
const MAX_PIECE = 4_200_000, MAX_JSON = 2000, WAIT_MS = 25_000, WAIT_PIECE_MS = 75_000, MAX_WAITING = 80;
// Pieces of video take turns over four lanes, each with its own connection to the PC: one connection alone only gets a third of the PC's internet.
// All of them end in ONE relay object. Cloudflare counts how long objects are awake, together for the whole account: 13,000 GB-s a day, and one
// that never sleeps takes 11,059. That was Shutter (he now sleeps while the PC listens for him), and with four relay objects on top everything
// stopped at 14:35 on 2026-12-22. This one sleeps whenever nobody sends anything.
const LANES = 4;
// Pieces that may be in the relay's memory (128 MB) at the same time: one to the PC is there twice (2 x 4 MB), one from the PC once (8 MB). It keeps its
// place until the headset has it, but no longer than SLOW_MS, so a slow one doesn't hold up everybody. The rest wait outside, nothing of them is read yet.
const MAX_BIG = 9, SLOW_MS = 12_000;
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
  if (p.length !== 4 || !/^\d{1,4}$/.test(p[3])) return null;
  if (method === "PUT") return { op: "put", job: p[2], n: +p[3], body: MAX_PIECE };
  return method === "GET" ? { op: "get", job: p[2], n: +p[3] } : null;
}

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    const relay = env.RELAY.get(env.RELAY.idFromName("main"));
    const pc = url.pathname.match(/^\/pc(?:\/([1-3]))?$/);
    if (pc) return relay.fetch(req);
    if (url.pathname === "/pc/heard" && req.method === "POST") return heard(req, env);
    const r = route(req.method, url.pathname);
    if (!r) return json({ error: "Not found" }, 404);
    if (r.body && !(+req.headers.get("Content-Length") <= r.body)) return json({ error: "Too big" }, 413);
    const who = hex(await sha(env.SALT + "|" + (req.headers.get("CF-Connecting-IP") || ""))).slice(0, 20);
    const h = new Headers({ "X-Ask": JSON.stringify({ op: r.op, job: r.job, n: r.n, who }) });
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
    if (r.op === "status") { const a = await ask(null); return new Response(a.body, { status: a.status, headers: { "Content-Type": "application/json", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" } }); }      // the website shows this
    return ask(r.body ? req.body : null);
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
export function pack(note, bytes) {
  const n = new TextEncoder().encode(JSON.stringify(note)), b = bytes ? new Uint8Array(bytes) : new Uint8Array(0);
  const out = new Uint8Array(4 + n.length + b.length);
  new DataView(out.buffer).setUint32(0, n.length, true); out.set(n, 4); out.set(b, 4 + n.length);
  return out.buffer;
}
export function unpack(buf) {
  const len = new DataView(buf).getUint32(0, true);
  return { note: JSON.parse(new TextDecoder().decode(new Uint8Array(buf, 4, len))), bytes: new Uint8Array(buf, 4 + len) };
}

export class Relay extends DurableObject {
  waiting = new Map(); next = 1; big = 0; line = []; leaving = new Set();

  pc(k = 0) { return this.ctx.getWebSockets("pc" + k).find(s => s.readyState === 1); }
  async room() { if (this.big < MAX_BIG) this.big++; else await new Promise(go => this.line.push(go)); }
  left() { const go = this.line.shift(); if (go) go(); else this.big--; }

  async fetch(req) {
    if (new URL(req.url).pathname.startsWith("/pc")) return this.connect(req);
    if (!this.pc()) return json({ error: "off" }, 503);
    if (this.waiting.size + this.line.length >= MAX_WAITING) return json({ error: "busy" }, 429);
    const ask = JSON.parse(req.headers.get("X-Ask"));
    if (ask.op !== "put" && ask.op !== "get") return this.pass(req, ask);
    await this.room();
    let there = false; const left = () => { if (!there) { there = true; this.left(); } };
    try { return await this.pass(req, ask, left); } finally { if (!this.leaving.delete(left)) left(); }
  }

  async pass(req, ask, left) {
    let body = null;
    if (req.body) {
      body = await req.arrayBuffer();
      if (body.byteLength > (ask.op === "put" ? MAX_PIECE : MAX_JSON)) return json({ error: "Too big" }, 413);
      if (ask.op === "new") { try { ask.want = JSON.parse(new TextDecoder().decode(body)); } catch { return json({ error: "Bad request" }, 400); } body = null; }
    }
    // That lane isn't connected right now: the main one always works.
    const pc = this.pc((ask.n || 0) % LANES) || this.pc();
    if (!pc) return json({ error: "off" }, 503);
    const id = this.next++;
    const answer = new Promise(done => {
      const t = setTimeout(() => { this.waiting.delete(id); done(null); }, ask.op === "put" || ask.op === "get" ? WAIT_PIECE_MS : WAIT_MS);
      const end = a => { clearTimeout(t); this.waiting.delete(id); done(a); }; end.pc = pc; this.waiting.set(id, end);
    });
    try { pc.send(pack({ ...ask, id }, body)); } catch { this.waiting.get(id)?.(null); }
    body = null;
    const a = await answer;
    if (!a) return json({ error: "off" }, 503);
    if (a.bytes.byteLength) {
      const { readable, writable } = new FixedLengthStream(a.bytes.byteLength), w = writable.getWriter(), t = setTimeout(left, SLOW_MS);
      const end = () => { clearTimeout(t); left(); };
      this.leaving.add(left); w.write(a.bytes).then(() => w.close()).then(end, end);
      return new Response(readable, { headers: { "Content-Type": "application/octet-stream", "Cache-Control": "no-store" } });
    }
    return json(a.note.say ?? {}, a.note.status || 200);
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
