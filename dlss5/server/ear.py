"""Shutter's ears. A bot has to hold a live connection to Discord day and night. On Cloudflare that alone takes 11,059 of the 13,000 free
GB-s a day the whole account has, and on 2026-12-22 it ran out together with the DLSS 5 relay. So while this PC is on, it holds the
connection and hands each message to Shutter, who only wakes up for that. PC off = no word from here = Shutter connects by himself again.
"""
import asyncio, json, os, time, urllib.error, urllib.request
from pathlib import Path

GUILD = "1569078623376515165"
INTENTS = 1 | 512 | 4096 | 32768      # servers, server messages, DMs, message text
HELLO = 240                           # seconds between "I'm listening". Shutter takes over after 10 minutes without one
KEEP = 1800                           # a message Shutter couldn't be reached for is tried again this long
FATAL = {4004, 4010, 4011, 4012, 4013, 4014}      # wrong token or settings: trying again doesn't help
IDENTIFIES = 100                      # new logins a day at most. Discord resets the token of a bot that does 1000


def wanted(m):
    a = m.get("author") or {}
    return not (a.get("bot") or m.get("webhook_id") or m.get("type") not in (0, 19) or m.get("guild_id") not in (None, GUILD))


def small(m):
    """Only what Shutter looks at."""
    r = m.get("referenced_message") or {}
    o = {k: m.get(k) for k in ("id", "channel_id", "guild_id", "type", "mention_everyone")}
    o["content"] = (m.get("content") or "")[:4000]
    o["author"] = {k: m["author"].get(k) for k in ("id", "username")}
    o["member"] = {"roles": (m.get("member") or {}).get("roles") or []}
    o["mentions"] = [{"id": u["id"]} for u in m.get("mentions") or []]
    o["attachments"] = [{k: a.get(k) for k in ("filename", "size", "url")} for a in (m.get("attachments") or [])[:10]]
    if r: o["referenced_message"] = {"author": {"id": (r.get("author") or {}).get("id")}}
    return o


class Ear:
    def __init__(self, url, key, token, show, gateway="wss://gateway.discord.gg"):
        self.url, self.key, self.token, self.show, self.gateway = url, key, token, show, gateway
        self.sess = None; self.seq = None; self.ready = False; self.late = []; self.logins = []; self.acked = True

    def post(self, m):
        q = urllib.request.Request(self.url, json.dumps(m).encode(), {"Authorization": "Bearer " + self.key, "Content-Type": "application/json", "User-Agent": "QuestShade-PC/1.0"})
        try:
            with urllib.request.urlopen(q, timeout=20) as r: return r.status == 200
        except (OSError, urllib.error.URLError): return False

    async def tell(self, m):
        ok = await asyncio.to_thread(self.post, m)
        if not ok and m: self.late.append((time.time(), m)); del self.late[:-50]
        return ok

    async def hello(self):
        """Tells Shutter that this PC is listening, but only while it really is."""
        was = None
        while True:
            if self.ready:
                ok = await self.tell(None)
                if ok != was: was = ok; self.show("Shutter gets his messages from this PC" if ok else "Shutter can't be reached right now, trying again")
                if ok:
                    late, self.late = self.late, []
                    for t, m in late:
                        if time.time() - t < KEEP: await self.tell(m)
                await asyncio.sleep(HELLO if ok else 60)
            else: await asyncio.sleep(1)

    async def beat(self, ws, every):
        await asyncio.sleep(every * 0.5)
        while True:
            if not self.acked: await ws.close(4000); return          # Discord stopped answering
            self.acked = False
            await ws.send(json.dumps(dict(op=1, d=self.seq))); await asyncio.sleep(every)

    async def talk(self):
        import websockets
        url = (self.sess or {}).get("url") or self.gateway; beat = None
        try:
            async with websockets.connect(url + "/?v=10&encoding=json", max_size=16_000_000, ping_interval=None, open_timeout=20) as ws:
                async for raw in ws:
                    p = json.loads(raw); op = p["op"]
                    if p.get("s") is not None: self.seq = p["s"]
                    if op == 10:
                        self.acked = True; beat = asyncio.create_task(self.beat(ws, p["d"]["heartbeat_interval"] / 1000))
                        if self.sess: await ws.send(json.dumps(dict(op=6, d=dict(token=self.token, session_id=self.sess["id"], seq=self.seq)))); continue
                        self.logins = [t for t in self.logins if time.time() - t < 86400]
                        if len(self.logins) >= IDENTIFIES: return "too many logins today"
                        self.logins.append(time.time())
                        await ws.send(json.dumps(dict(op=2, d=dict(token=self.token, intents=INTENTS, properties=dict(os="windows", browser="questshade", device="questshade"),
                            presence=dict(since=None, afk=False, status="online", activities=[dict(name="x", type=4, state="Ask me about QuestShade")])))))
                    elif op == 11: self.acked = True
                    elif op == 1: await ws.send(json.dumps(dict(op=1, d=self.seq)))
                    elif op == 7: await ws.close(4000); return "again"
                    elif op == 9:
                        if not p.get("d"): self.sess = None; self.seq = None
                        await ws.close(4000); await asyncio.sleep(3); return "again"
                    elif op == 0:
                        if p["t"] == "READY": self.sess = dict(id=p["d"]["session_id"], url=p["d"]["resume_gateway_url"])
                        if p["t"] in ("READY", "RESUMED"): self.ready = True
                        if p["t"] == "MESSAGE_CREATE" and wanted(p["d"]): asyncio.create_task(self.tell(small(p["d"])))
                code = ws.close_code
            if code in (4003, 4007, 4009): self.sess = None; self.seq = None
            return "fatal" if code in FATAL else f"closed {code}"
        finally:
            if beat: beat.cancel()

    async def run(self):
        hello = asyncio.create_task(self.hello()); wait = 2
        try:
            while True:
                try: why = await self.talk()
                except asyncio.CancelledError: raise
                except Exception as e: why = type(e).__name__          # no internet for example. Never with details: they could hold the token
                good, self.ready = self.ready, False
                if why == "fatal": self.show("Discord doesn't take Shutter's token or settings, trying again in an hour"); wait = 3600
                elif why == "too many logins today": self.show("Shutter: " + why); wait = 3600
                elif good or why == "again": wait = 2
                await asyncio.sleep(wait); wait = min(300, wait * 2)
        finally: hello.cancel()


async def listen(relay, key, home, show):
    """relay = wss://.../pc. Does nothing if this PC doesn't have Shutter's token: then he listens by himself."""
    try: token = Path((home / "shutter_token_path.txt").read_text(encoding="utf-8-sig").strip()).read_text(encoding="utf-8-sig").strip()
    except OSError: show("no token for Shutter here, he listens by himself"); return
    await Ear(relay.replace("wss://", "https://").replace("ws://", "http://") + "/heard", key, token, show).run()
