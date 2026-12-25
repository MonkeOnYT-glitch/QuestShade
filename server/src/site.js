// People looking at the website right now. Every open page holds one connection here (a WebSocket), and everybody hears the new number the
// moment somebody comes or goes. The object sleeps in between, so an open page costs next to nothing. Nothing is saved: a page that is
// closed is forgotten. One internet address counts for at most HOUSE people, so nobody can make the number up.
const HOUSE = 8, MOST = 5000, QUIET_MS = 100_000, SWEEP_MS = 60_000;
const ORIGIN = "https://monkeonyt-glitch.github.io";

export async function site(req, env, who) {
  if (req.headers.get("Upgrade")?.toLowerCase() !== "websocket") return new Response(null, { status: 426 });
  const from = req.headers.get("Origin") || "";
  if (from !== ORIGIN && !(env.LOCAL && /^http:\/\/(localhost|127\.0\.0\.1)(:\d+)?$/.test(from))) return new Response(null, { status: 403 });
  const to = new Request("https://site/", { headers: { Upgrade: "websocket", "X-Who": who } });
  return env.SITE.get(env.SITE.idFromName("site")).fetch(to);
}

export class Site {
  constructor(state) {
    this.state = state; this.timer = null; this.sent = 0; this.last = 0;
    state.setWebSocketAutoResponse(new WebSocketRequestResponsePair("p", "k"));   // pages say "p" now and then; answered without waking up
  }
  open(but) { return this.state.getWebSockets().filter(s => s !== but && s.readyState === 1); }

  async fetch(req) {
    const who = req.headers.get("X-Who") || "?", all = this.open();
    if (all.length >= MOST || this.state.getWebSockets(who).filter(s => s.readyState === 1).length >= HOUSE) return new Response(null, { status: 429 });
    const [page, here] = Object.values(new WebSocketPair());
    this.state.acceptWebSocket(here, [who]); here.serializeAttachment(Date.now());
    here.send(String(all.length + 1));
    this.tell();
    if (!(await this.state.storage.getAlarm())) await this.state.storage.setAlarm(Date.now() + SWEEP_MS);
    return new Response(null, { status: 101, webSocket: page });
  }

  // At most once a second, however many come and go.
  tell(but) {
    if (but) this.gone = but;
    if (this.timer) return;
    this.timer = setTimeout(() => {
      this.timer = null; this.sent = Date.now();
      const all = this.open(this.gone), n = String(all.length); this.gone = null;
      for (const s of all) try { s.send(n); } catch { }
    }, Math.max(50, this.sent + 1000 - Date.now()));
  }

  webSocketMessage(ws) { try { ws.close(1008, "quiet please"); } catch { } this.tell(ws); }   // pages have nothing else to say
  webSocketClose(ws) { try { ws.close(1000); } catch { } this.tell(ws); }
  webSocketError(ws) { this.tell(ws); }

  // Phones that lose their signal never say goodbye: whoever has been silent for too long doesn't count any more.
  async alarm() {
    const now = Date.now(); let left = 0, out = false;
    for (const s of this.open()) {
      const heard = Math.max(s.deserializeAttachment() || 0, +this.state.getWebSocketAutoResponseTimestamp(s) || 0);
      if (now - heard > QUIET_MS) { out = true; try { s.close(1001, "silent"); } catch { } } else left++;
    }
    if (out) this.tell();
    if (left) await this.state.storage.setAlarm(now + SWEEP_MS);
  }
}
