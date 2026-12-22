import { DurableObject } from "cloudflare:workers";

// Headset <-> relay <-> PC. The PC calls out to here, so it never has to be open to the internet and nobody learns its address.
// Secrets: PC_KEY (only the PC has it), SALT (turns an internet address into a number that can't be turned back).
const MAX_PIECE = 4_200_000, MAX_JSON = 2000, WAIT_MS = 25_000, WAIT_PIECE_MS = 75_000, MAX_WAITING = 40;
// Pieces of video take turns over four lanes, each with its own connection to the PC: one connection alone only gets a third of the PC's internet.
const LANES = 4, lane = k => (k ? "lane" + k : "main");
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
    const relay = k => env.RELAY.get(env.RELAY.idFromName(lane(k)));
    const pc = url.pathname.match(/^\/pc(?:\/([1-3]))?$/);
    if (pc) return relay(+(pc[1] || 0)).fetch(req);
    const r = route(req.method, url.pathname);
    if (!r) return json({ error: "Not found" }, 404);
    if (r.body && !(+req.headers.get("Content-Length") <= r.body)) return json({ error: "Too big" }, 413);
    const who = hex(await sha(env.SALT + "|" + (req.headers.get("CF-Connecting-IP") || ""))).slice(0, 20);
    const h = new Headers({ "X-Ask": JSON.stringify({ op: r.op, job: r.job, n: r.n, who }) });
    const ask = async (k, body) => {
      try { return await relay(k).fetch(new Request("https://relay/ask", { method: "POST", headers: h, body })); }
      catch (e) {      // Cloudflare's own free limit for today. It starts over at midnight UTC
        if (/free tier|exceeded/i.test(e.message)) return json({ error: "Cloudflare usage hit. It resets at midnight UTC", full: 86400 - Math.floor(Date.now() / 1000) % 86400 }, 429);
        throw e;
      }
    };
    const k = r.n === undefined ? 0 : r.n % LANES;
    if (r.op === "status") { const a = await ask(0, null); return new Response(a.body, { status: a.status, headers: { "Content-Type": "application/json", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" } }); }      // the website shows this
    if (!k) return ask(0, r.body ? req.body : null);
    const body = r.body ? await req.arrayBuffer() : null;
    if (body && body.byteLength > MAX_PIECE) return json({ error: "Too big" }, 413);
    const a = await ask(k, body);
    return a.headers.get("X-Nobody") ? ask(0, body) : a;      // that lane isn't connected right now: the main one always works
  },
};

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
  waiting = new Map(); next = 1;

  pc() { return this.ctx.getWebSockets("pc").find(s => s.readyState === 1); }

  async fetch(req) {
    if (new URL(req.url).pathname.startsWith("/pc")) return this.connect(req);
    const pc = this.pc();
    if (!pc) { const a = json({ error: "off" }, 503); a.headers.set("X-Nobody", "1"); return a; }
    if (this.waiting.size >= MAX_WAITING) return json({ error: "busy" }, 429);
    const ask = JSON.parse(req.headers.get("X-Ask"));
    let body = null;
    if (req.body) {
      body = await req.arrayBuffer();
      if (body.byteLength > (ask.op === "put" ? MAX_PIECE : MAX_JSON)) return json({ error: "Too big" }, 413);
      if (ask.op === "new") { try { ask.want = JSON.parse(new TextDecoder().decode(body)); } catch { return json({ error: "Bad request" }, 400); } body = null; }
    }
    const id = this.next++;
    const answer = new Promise(done => {
      const t = setTimeout(() => { this.waiting.delete(id); done(null); }, ask.op === "put" || ask.op === "get" ? WAIT_PIECE_MS : WAIT_MS);
      this.waiting.set(id, a => { clearTimeout(t); this.waiting.delete(id); done(a); });
    });
    try { pc.send(pack({ ...ask, id }, body)); } catch { this.waiting.get(id)?.(null); }
    const a = await answer;
    if (!a) return json({ error: "off" }, 503);
    if (a.bytes.byteLength) return new Response(a.bytes, { headers: { "Content-Type": "application/octet-stream", "Cache-Control": "no-store" } });
    return json(a.note.say ?? {}, a.note.status || 200);
  }

  async connect(req) {
    const want = this.env.PC_KEY, got = (req.headers.get("Authorization") || "").replace(/^Bearer /, "");
    const [a, b] = await Promise.all([sha(got), sha(want || "")]);
    if (!want || !crypto.subtle.timingSafeEqual(a, b)) return json({ error: "No" }, 401);
    if (req.headers.get("Upgrade") !== "websocket") return json({ error: "Bad request" }, 400);
    for (const old of this.ctx.getWebSockets("pc")) { try { old.close(4001, "another server took over"); } catch {} }
    const { 0: client, 1: server } = new WebSocketPair();
    this.ctx.acceptWebSocket(server, ["pc"]);
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(ws, m) {
    if (typeof m === "string") return;
    try { const a = unpack(m); this.waiting.get(a.note.id)?.(a); } catch (e) { console.log("bad answer: " + e.message); }
  }
  webSocketClose() { this.lost(); }
  webSocketError() { this.lost(); }
  lost() { if (!this.pc()) for (const done of [...this.waiting.values()]) done(null); }
}
