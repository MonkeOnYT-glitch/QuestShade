"""The DLSS 5 server. Runs in the background on your PC (install.ps1 starts it with Windows): takes videos and photos from QuestShade
through the relay, runs them through DLSS 5 a few at a time, gives them back, deletes them. Uses nothing on the graphics card while nobody
sends anything. The icon next to the clock shows how many it did, sets how many it does at the same time, and turns it off and on.

    server.py                                 be the server
    server.py --file in.mp4 out.mp4 [json]    just do one video or photo (.png) on this PC (nothing is sent anywhere)
"""
import asyncio, ctypes, hashlib, hmac, json, logging, logging.handlers, msvcrt, os, re, secrets, shutil, struct, subprocess, sys, threading, time
from collections import Counter as Tally
from pathlib import Path

import ear
import games
import limits
import lowrights

HERE = Path(__file__).resolve().parent
URL = os.environ.get("DLSS5_RELAY", "wss://questshade-dlss5.questshade.workers.dev/pc")
KEY_FILE = Path(os.environ.get("DLSS5_KEY_FILE", r"C:\QSBuild\dlss5\pc_key.txt"))
JOBS = Path(os.environ.get("DLSS5_JOBS", r"C:\QSBuild\dlss5\jobs"))
HOME = Path(os.environ.get("DLSS5_HOME", r"C:\QSBuild\dlss5"))          # the log, the counter and the off switch live here
ASKS = HOME / "asks.json"             # how much of today's Cloudflare usage is gone
QUEUE, ASKS_PER_DAY = 20, 300_000     # nobody has a daily limit. This one is for everybody together, so a bad day can't cost much: the paid plan (since 2026-12-24) has 10 million requests a month in it, that is 333,000 a day, and the website and Shutter need some too
MORE, MORE_ASKS = 2, 2_500             # after that stop: whoever had something in line or being made may still send this many, as long as all of it together stays under this many requests
MOST, EACH = 6, 5                      # videos at the same time while a game runs, if the graphics card has the memory for it (see at_once). And how many of those one person can have
CHOICES = (8, 6, 4, 2, 1)              # what the icon's menu offers instead of the automatic number
OTHERS = 3000                          # other programs use more graphics memory (MB) than this = treated like a game
LONG = 150_000_000                     # videos of this many bytes never take every place, so short ones don't wait half an hour behind them
NEED, SPARE = dict(video=1650, photo=1500), 1500      # graphics memory (MB) one takes, and what stays free for games. No room = one at a time
BACK = limits.BIG_PIECE                 # finished videos go back in big pieces: half the requests. Every version of the mod takes up to 8 MB
MANY = 8                               # and since 2.0.51 it fetches up to this many of them in one request. The relay only passes on what the headset asks for, 1 here = one by one again
QUICK = 1_500_000                      # bytes a second. Who sent a clip at least this fast sends the next one in big pieces too. A slow one could run into the mod's 2 minutes for a piece
HOLD = 20                              # seconds a "how far is it?" waits for news before it gets the same answer again. Headsets ask every 1.5 s and every question costs one of the day's requests: two thirds of them were these (2026-12-24). The relay gives up after 25
SILENT = 150                           # seconds without any progress = it hangs
CHATTY = ASKS_PER_DAY // 10             # questions a day from one internet address, pieces of video not counted. Nobody making videos gets near it (one takes 10 to 200), a bot does
FAKES, AGAIN, EMPTY = 8, 8, 60         # broken or empty clips an hour before one address has to wait an hour. How often the same piece may go in or out. How many announced clips may have sent nothing yet
STILL = 120                            # seconds without a new piece, then an upload may lose its place, but only if somebody else needs it
GONE = dict(sending=180, waiting=180, working=900, done=1800, failed=900)     # seconds without a word from the headset before its video is thrown away
MIN_FREE = 25_000_000_000
LANES = 4                               # connections to the relay. Pieces of video share them, one alone only gets about a third of what the internet here can do


LOG = logging.getLogger("dlss5")


def show(*a):
    LOG.info(" ".join(map(str, a)))


_key = None


def sign(a):
    """The second part of a clip's name. The relay can work it out too (same secret), so made-up names stop there and never get to this PC."""
    global _key
    if _key is None: _key = KEY_FILE.read_text().strip().encode()
    return hmac.new(_key, b"job|" + a.encode(), hashlib.sha256).hexdigest()[:12]


def begins_right(photo, b):
    """Every MP4 and every PNG starts the same way. Programs, archives and pages don't."""
    return b[:8] == b"\x89PNG\r\n\x1a\n" and b[12:16] == b"IHDR" if photo else b[4:8] == b"ftyp" and 8 <= int.from_bytes(b[:4], "big") <= 1024


def write(path, text):
    """Never leaves half a file, even if the power goes."""
    t = path.with_suffix(".new")
    with open(t, "w", encoding="utf8") as f: f.write(text); f.flush(); os.fsync(f.fileno())       # really on the disk before it takes the old one's place. Without this a power cut left only zeros (2026-12-25)
    os.replace(t, path)


def card(what="free"):
    """Free (or total) graphics memory in MB, 0 if nobody knows."""
    try: return int(subprocess.run(["nvidia-smi", "--query-gpu=memory." + what, "--format=csv,noheader,nounits"], capture_output=True, text=True, timeout=10, creationflags=0x08000000).stdout.split()[0])
    except (OSError, ValueError, IndexError, subprocess.SubprocessError): return 0


def at_once(total):
    """8 GB = 3 videos at the same time, 12 GB = 5, 16 GB = 6. Worked out at every start, so a new graphics card needs no setting."""
    return max(1, min(MOST, (total - 2 * SPARE) // NEED["video"]))


def at_once_alone(total):
    """No game running: 8 GB = 3, 12 GB and more = 8. The card is busy all the time from 2 on, so more of them never helps. On 8 GB more than 3 even slowed everything down:
    with 2 or 3 passes each they didn't fit on the card any more, and Windows kept moving their memory back and forth."""
    return 8 if total >= 12000 else min(3, at_once(total))


def takes(j):
    """Graphics memory (MB) one really takes, measured: every pass needs its own."""
    return NEED["photo"] if j.photo else 1060 + 545 * (j.settings["passes"] - 1)


class Counter:
    """How many videos and photos this server has finished, ever, and for how many people. Only shown on this PC, headsets never get the people.
    A person = 5 characters of the relay's scrambled internet address. Thousands of addresses share each one, so nobody can be found from it."""
    def __init__(self, path):
        self.who_path = path.with_name("people.json"); self.who = set()
        try: self.who.update(w for w in json.loads(self.who_path.read_text(encoding="utf8")) if isinstance(w, str) and len(w) == 5)
        except (OSError, ValueError, TypeError): pass
        self.path = path; self.n = dict(videos=0, photos=0, seconds=0.0)
        try: self.n.update({k: v for k, v in json.loads(path.read_text(encoding="utf8")).items() if k in self.n and isinstance(v, (int, float))})
        except FileNotFoundError: pass
        except (OSError, ValueError, AttributeError): self.from_log()

    def from_log(self):
        """The file is damaged: every finished clip also wrote the count into the log."""
        most = dict(videos=0, photos=0)
        for p in (self.path.with_name("server.log" + x) for x in (".2", ".1", "")):
            try: t = p.read_text(encoding="utf8", errors="replace")
            except OSError: continue
            for v, f in re.findall(r"([\d,]+) videos?, ([\d,]+) photos? done", t): most = dict(videos=max(most["videos"], int(v.replace(",", ""))), photos=max(most["photos"], int(f.replace(",", ""))))
        self.n.update(most); show(f"the counter's file was damaged, took the numbers from the log: {self.text()}")
        try: write(self.path, json.dumps(self.n))
        except OSError as e: show("couldn't save the counter:", e)

    def add(self, photo, seconds, who=None):
        code = who[:5] if isinstance(who, str) and len(who) >= 5 else None
        if code and code not in self.who:
            self.who.add(code)
            try: write(self.who_path, json.dumps(sorted(self.who)))
            except OSError as e: show("couldn't save the people counter:", e)
        self.n["photos" if photo else "videos"] += 1; self.n["seconds"] = round(self.n["seconds"] + seconds, 1)
        try: write(self.path, json.dumps(self.n))
        except OSError as e: show("couldn't save the counter:", e)

    def text(self):
        v, p, w = self.n["videos"], self.n["photos"], len(self.who)
        return f"{v:,} video{'s' * (v != 1)}, {p:,} photo{'s' * (p != 1)} done" + (f" for {w:,} {'person' if w == 1 else 'people'}" if w else "")


class Render:
    """One video or photo in its own low-rights process, see render.py."""
    def __init__(self, src, dst, settings):
        self.at = 0.0; self.error = None; self.info = None; self.why = ""; self.paused = False
        self.f = open(dst, "w+b"); h = msvcrt.get_osfhandle(self.f.fileno()); os.set_handle_inheritable(h, True)
        si = subprocess.STARTUPINFO(); si.lpAttributeList = {"handle_list": [h]}
        env = {k: v for k, v in os.environ.items() if k.upper() not in ("DLSS5_KEY_FILE",)}
        self.job = lowrights.job(8_000_000_000, 30)      # NVIDIA starts several little programs of its own, with 8 there was no place left for the face finder
        self.p = subprocess.Popen([sys.executable, "-W", "ignore", str(HERE / "render.py"), str(src), str(h), json.dumps(settings)], cwd=HERE, env=env,
                                  stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE, startupinfo=si, close_fds=True, creationflags=0x08000000 | 0x00004000)
        lowrights.put_in(self.job, self.p)

    def run(self, silent=SILENT):
        err = []
        threading.Thread(target=lambda: err.extend(l.decode("utf-8", "replace").strip() for l in self.p.stderr), daemon=True).start()
        heard = [time.time()]; over = threading.Event()
        def look():
            while not over.wait(5):
                if self.paused: heard[0] = time.time()
                if time.time() - heard[0] > silent: self.error = "DLSS 5 got stuck on that one"; self.kill(); return
        threading.Thread(target=look, daemon=True).start()
        for line in self.p.stdout:
            heard[0] = time.time()
            try: m = json.loads(line)
            except ValueError: continue
            if "at" in m: self.at = float(m["at"])
            if "error" in m: self.error = str(m["error"])[:120]
            if m.get("done"): self.info = m
        self.p.wait(); over.set(); self.f.close(); j, self.job = self.job, None; lowrights.end(j)
        self.why = " / ".join(err[-3:])
        if not self.info and not self.error: self.error = "DLSS 5 couldn't do that one"
        return self.info

    def size(self):
        """How much of the finished file is written. Everything but its very beginning stays as it is from then on, so it can already be sent."""
        try: return os.fstat(self.f.fileno()).st_size
        except (OSError, ValueError): return 0

    def pause(self, on):
        if self.job and on != self.paused: self.paused = on; lowrights.pause(self.job, on)

    def kill(self):
        try: self.p.kill()
        except OSError: pass


class Job:
    told = None                         # what the headset knows already, see news()

    def __init__(self, who, want, piece=limits.PIECE):
        self.photo = want.get("kind") == "photo"; end = "png" if self.photo else "mp4"
        a = secrets.token_hex(10); self.id = a + sign(a); self.who = who; self.size = want["size"]; self.settings = limits.settings(want.get("settings"))
        self.dir = JOBS / self.id; self.dir.mkdir(parents=True); self.src, self.dst = self.dir / f"in.{end}", self.dir / f"out.{end}"
        self.src.touch(); self.have = set(); self.state = "sending"; self.error = None; self.r = None; self.heard = self.moved = self.born = time.time(); self.began = 0; self.seen = Tally()
        self.piece = piece; self.pieces = -(-self.size // piece)

    @classmethod
    def back(cls, folder):
        """One that was finished before the server restarted. None = it wasn't."""
        try: who = (folder / "done").read_text(encoding="utf8")
        except OSError: return None
        dst = next((f for f in (folder / "out.mp4", folder / "out.png") if f.exists()), None)
        if dst is None: return None
        j = cls.__new__(cls); j.photo = dst.suffix == ".png"; j.id = folder.name; j.who = who or folder.name; j.size = dst.stat().st_size; j.settings = {}
        j.dir, j.src, j.dst = folder, folder / ("in" + dst.suffix), dst; j.have = set(); j.pieces = 0; j.piece = limits.PIECE; j.state = "done"; j.error = None; j.r = None; j.heard = j.moved = j.born = time.time(); j.began = 0; j.seen = Tally()
        return j

    got = property(lambda j: len(j.have))
    empty = property(lambda j: j.state == "sending" and not j.have)      # announced, but nothing came yet: takes nobody's place and no room
    kind = property(lambda j: "photo" if j.photo else "video")
    long = property(lambda j: not j.photo and j.size > LONG)


class Server:
    def __init__(self):
        self.jobs = {}; self.line = []; self.tasks = set(); self.total = card("total"); self.game = None; self.places = at_once(self.total); self.day = None; self.asks = 0; self.kinds = Tally(); self.kept = 0; self.late = None; self.wake = asyncio.Event(); self.fakes = {}; self.by = Tally(); self.quick = set()
        self.count = Counter(HOME / "count.json"); self.off_file = HOME / "off"; self.on = not self.off_file.exists(); self.switched = asyncio.Event()
        self.most_file = HOME / "at_once"; self.most = None                  # picked in the icon's menu, None = automatic
        try: n = int(self.most_file.read_text(encoding="utf8")); self.most = n if n in CHOICES else None
        except (OSError, ValueError): pass
        self.places = self.most or self.places
        self.linked = False; self.ws = None; self.lanes = {}; self.turn = asyncio.Lock(); self.loop = asyncio.get_running_loop()

    def switch(self, on):
        """From the icon's menu (its own thread). Stays that way after a restart."""
        try: self.off_file.unlink(missing_ok=True) if on else self.off_file.write_text("The DLSS 5 server stays off while this file exists.")
        except OSError as e: show("couldn't save the switch:", e)
        def go():
            self.on = on; self.switched.set(); show("switched on" if on else "switched off")
            if not on:
                for j in list(self.jobs.values()): self.drop(j)
                for ws in [self.ws, *self.lanes.values()]:
                    if ws: asyncio.ensure_future(ws.close())
        self.loop.call_soon_threadsafe(go)

    def allowed(self):
        return self.most or (at_once(self.total) if self.game else at_once_alone(self.total))

    def limit(self, n):
        """From the icon's menu (its own thread): this many at the same time, photos too, game or not. None = automatic. Nothing gets thrown away, look() lets the ones too many stand still."""
        self.most = n
        try: write(self.most_file, str(n)) if n else self.most_file.unlink(missing_ok=True)
        except OSError as e: show("couldn't save how many at a time:", e)
        def go(): self.places = self.allowed(); self.wake.set(); show(f"set to {n} at a time" if n else f"set to automatic, up to {self.places} videos at once")
        self.loop.call_soon_threadsafe(go)

    def people(self):
        """How many different people have a video being worked on or in line right now (the website shows it)."""
        return len({j.who for j in list(self.jobs.values()) if not j.photo and j.state in ("waiting", "working")})

    def title(self):
        n = sum(bool(j.r and j.r.paused) for j in self.working())
        head = "DLSS 5: " + ("off" if not self.on else "connecting" if not self.linked else ", ".join(["on"] + [f"{self.most} at a time"] * bool(self.most) + [f"{n} paused" + ("" if self.most else " for a game")] * bool(n)))
        return "\n".join([head, *self.stats()])[:127]      # Windows takes no more, and the icon would stop

    def stats(self):
        """The three lines on the icon next to the clock."""
        now = self.working(); p = sum(j.photo for j in now); v = len(now) - p; line = len(self.line)
        kinds = [f"{n} {what}{'s' * (n != 1)}" for n, what in ((v, "video"), (p, "photo")) if n]
        return [f"Processing now: {', '.join(kinds) or 'nothing'}" + (f" ({line} waiting)" if line else ""), f"Videos done: {self.count.n['videos']:,}", f"Photos done: {self.count.n['photos']:,}"]

    def working(self): return [j for j in list(self.jobs.values()) if j.state == "working"]

    # Counted like Cloudflare does: a day starts at midnight UTC. Written down now and then, so a restart doesn't start over.
    def today(self):
        d = time.strftime("%Y%m%d", time.gmtime())
        if d == self.day: return
        self.by.clear()
        if self.day is None:
            try: o = json.loads(ASKS.read_text(encoding="utf8")); same = o["day"] == d; self.asks = int(o["asks"]) if same else 0; self.kinds = Tally(o.get("kinds") if same else None)
            except (OSError, ValueError, TypeError, KeyError, AttributeError): self.asks = 0; self.kinds = Tally()
        else: show(f"yesterday: {self.asks:,} requests, {dict(self.kinds)}"); self.asks = 0; self.kinds = Tally()
        self.day = d; self.kept = self.asks; self.late = None

    def keep(self):
        self.kept = self.asks
        try: write(ASKS, json.dumps(dict(day=self.day, asks=self.asks, kinds=self.kinds)))
        except OSError: pass

    def full(self, who=None, pieces=0):
        """Seconds until there is room again, 0 = there is. Everything that is already here gets finished anyway, this is only about new ones."""
        if self.asks <= ASKS_PER_DAY: return 0
        if self.late is None:                                              # the stop was hit just now: who was in the middle of something?
            self.late = {j.who: MORE for j in list(self.jobs.values()) if j.state in ("sending", "waiting", "working") or time.time() - j.heard < 120}
            show(f"the daily stop is hit, {len(self.late)} people may still send {MORE} more each")
        if self.late.get(who, 0) > 0 and self.asks + 3 * pieces <= ASKS_PER_DAY + MORE_ASKS: return 0      # a piece goes in, comes back, and some questions in between
        return 86400 - int(time.time()) % 86400

    # ---- against bots ----
    def fake(self, who, why):
        """A clip that wasn't one."""
        now = time.time(); self.fakes = {w: t for w, t in self.fakes.items() if t[-1] > now - 3600}
        l = self.fakes[who] = [t for t in self.fakes.get(who, ()) if t > now - 3600] + [now]
        if len(l) == FAKES: show(f"somebody sent {FAKES} broken or empty clips ({why}), no new ones from there for an hour")

    def waits(self, who):
        """Why this address can't send anything right now, None = it can."""
        l = self.fakes.get(who, ())
        if len(l) >= FAKES and time.time() - l[-1] < 3600: return "Too many broken clips from you. Try again in an hour"
        if self.by[who] > CHATTY: return "That was a lot for one day. Try again tomorrow"

    def squeeze(self):
        """Somebody needs the place: the upload that has stood still longest goes. Its headset starts over if it is still there."""
        still = [j for j in list(self.jobs.values()) if j.state == "sending" and time.time() - j.moved > STILL]
        if still: self.drop(min(still, key=lambda j: j.moved))
        return bool(still)

    def open(self): return [j for j in list(self.jobs.values()) if j.state in ("sending", "waiting", "working") and not j.empty]

    def coming(self): return sum(j.size - j.got * j.piece + (0 if j.photo else j.settings["room"]) for j in self.open())

    def too_often(self, j, what, n):
        """The same piece again and again. A bad connection needs it two or three times."""
        j.seen[what, n] += 1
        if j.seen[what, n] <= AGAIN: return False
        self.fake(j.who, "the same piece over and over"); self.drop(j); return True

    # ---- what headsets can ask ----
    def answer(self, q, data):
        """-> (status, note, bytes)"""
        a = self.reply(q, data)
        # What was refused doesn't use up everybody's day, or a bot could. Only on the paid plan: the free one stops at 100,000 whatever they were.
        if (a[0] in (400, 404, 413, 415, 429) or (a[0] == 409 and q.get("op") == "new")) and ASKS_PER_DAY > 100_000: self.asks -= 1; self.kinds["refused"] += 1
        return a

    def reply(self, q, data):
        self.today(); op = "more" if q.get("more") else q.get("op"); self.kinds[op] += 1
        if op == "more": op = "get"                                          # came along with the one before it, that is no request of its own
        else: self.asks += 1
        if self.asks - self.kept >= 100: self.keep()
        left = self.full(q.get("who"))
        if op == "status": return 200, dict(on=self.on, waiting=len(self.line), working=len(self.working()), people=self.people(), videos=self.count.n["videos"], photos=self.count.n["photos"], seconds=limits.MAX_SECONDS, bytes=limits.MAX_BYTES, **(dict(full=left) if left else {})), b""
        if op not in ("put", "get"): self.by[q.get("who")] += 1
        if op == "new": return self.new(q)
        j = self.jobs.get(q.get("job"))
        if j is None: return 404, dict(error="gone"), b""
        if self.by[q.get("who")] > 2 * CHATTY: self.drop(j); return 404, dict(error="gone"), b""
        j.heard = time.time()
        if op == "put": return self.put(j, q["n"], data)
        if op == "state": return 200, self.describe(j), b""
        if op == "get": return self.get(j, q["n"])
        if op == "drop": self.drop(j); return 200, dict(ok=True), b""
        return 400, dict(error="Bad request"), b""

    def new(self, q):
        want = q.get("want"); who = q.get("who")
        if not isinstance(want, dict) or not isinstance(want.get("size"), int) or isinstance(want.get("size"), bool) or want["size"] < 4096: return 400, dict(error="Bad request"), b""
        kind = "photo" if want.get("kind") == "photo" else "video"
        if want["size"] > (limits.MAX_PHOTO_BYTES if kind == "photo" else limits.MAX_BYTES): return 413, dict(error="That photo is too big" if kind == "photo" else f"That video is too big (up to {limits.MAX_SECONDS // 60} minutes)"), b""
        if not self.on: return 503, dict(error="off"), b""
        if why := self.waits(who): return 429, dict(error=why), b""
        own = sorted((j for j in list(self.jobs.values()) if j.who == who), key=lambda j: j.heard)
        while len(own) >= EACH:
            if time.time() - own[0].heard < 30: return 409, dict(error=f"{EACH} of yours are being worked on already"), b""
            j = own.pop(0); self.drop(j)                                   # the headset forgot about that one
            if j.empty: self.fake(who, "announced, never sent")
        # A few places stay free for who has nothing here yet, so nobody can fill the whole line on their own.
        places = QUEUE if any(j.state in ("sending", "waiting", "working") for j in own) else QUEUE + QUEUE // 2
        piece = limits.BIG_PIECE if who in self.quick else limits.PIECE
        while len(self.open()) >= places:
            if not self.squeeze(): return 429, dict(error="Too many people are waiting, try again in a few minutes"), b""
        if left := self.full(who, -(-want["size"] // piece)): return 429, dict(error=f"Cloudflare usage hit. It will reset in {left // 3600} h {left % 3600 // 60} min", full=left), b""
        while shutil.disk_usage(JOBS).free - self.coming() < MIN_FREE:
            if not self.squeeze(): return 503, dict(error="The server is out of space"), b""
        nothing = [j for j in list(self.jobs.values()) if j.empty]
        if len(nothing) >= EMPTY:                                          # the oldest one from whoever has the most of them
            many = Tally(j.who for j in nothing); j = min(nothing, key=lambda j: (-many[j.who], j.born)); self.fake(j.who, "announced, never sent"); self.drop(j)
        j = Job(who, want, piece); self.jobs[j.id] = j
        if self.asks > ASKS_PER_DAY: self.late[who] -= 1; show(f"one more after the stop, {self.asks - ASKS_PER_DAY} of {MORE_ASKS} extra requests used")
        return 200, dict(id=j.id, piece=j.piece, wide=LANES, many=MANY), b""

    def put(self, j, n, data):
        if n in j.have: return (404, dict(error="gone"), b"") if self.too_often(j, "in", n) else (200, dict(ok=True), b"")      # sent twice because an answer got lost
        if j.state != "sending" or not 0 <= n < j.pieces or len(data) != min(j.piece, j.size - n * j.piece): return 409, dict(error="Bad request"), b""
        if n == 0 and not begins_right(j.photo, data):
            self.fake(j.who, "not a video or photo"); self.drop(j); return 415, dict(error=f"That isn't a QuestShade {j.kind}"), b""
        if shutil.disk_usage(JOBS).free < MIN_FREE // 2: return 503, dict(error="The server is out of space"), b""
        with open(j.src, "r+b") as f: f.seek(n * j.piece); f.write(data)      # they come in any order
        j.have.add(n); j.moved = time.time()
        if j.got == j.pieces:
            j.state = "waiting"; j.since = time.time()
            if j.size > 4 * limits.PIECE: (self.quick.add if j.size / max(0.1, j.since - j.born) >= QUICK else self.quick.discard)(j.who)
            self.line.append(j)
            self.loop.call_soon_threadsafe(self.wake.set)
        return 200, dict(ok=True), b""

    def describe(self, j):
        d = dict(state=j.state)
        if j.state == "waiting": d["ahead"] = self.ahead(j)
        if j.state == "working": d["at"] = j.r.at if j.r else 0; d["piece"] = BACK; d["ready"] = self.ready(j)
        if j.state == "done": d["size"] = j.dst.stat().st_size; d["piece"] = BACK
        if j.error: d["error"] = j.error
        j.told = (j.state, d.get("ahead"), d.get("ready", 0)); return d

    def ahead(self, j): return len([x for x in list(self.line) if x.photo >= j.photo and x.id != j.id and x.since < j.since])

    def news(self, j):
        """Is there anything the headset doesn't know yet? A few more finished pieces count too, it fetches several at the same time."""
        if j.told is None or j.state != j.told[0] or j.state not in ("waiting", "working") or self.jobs.get(j.id) is not j: return True
        return self.ahead(j) != j.told[1] if j.state == "waiting" else self.ready(j) >= j.told[2] + 3 * LANES

    def ready(self, j):
        """While it's still being made: pieces 1 to this one are finished. Piece 0 comes last, the length of the video gets written into it at the end."""
        return max(0, j.r.size() // BACK - 1) if j.r and not j.photo else 0

    def get(self, j, n):
        if j.state != "done" and not (j.state == "working" and 1 <= n <= self.ready(j)): return 409, dict(error="Bad request"), b""
        if self.too_often(j, "out", n): return 404, dict(error="gone"), b""
        with open(j.dst, "rb") as f: f.seek(n * BACK); b = f.read(BACK)
        return (200, {}, b) if b else (404, dict(error="gone"), b"")

    def drop(self, j):
        self.jobs.pop(j.id, None)
        if j.state == "sending": self.quick.discard(j.who)                  # didn't get through: smaller pieces next time
        if j in self.line: self.line.remove(j)
        if j.r and j.state == "working": j.r.kill()                        # its folder goes when the process has let go of it
        else: shutil.rmtree(j.dir, ignore_errors=True)

    # ---- work ----
    def pick(self):
        """Who goes next. Photos first (they take seconds), then whoever has the least going on right now, then whoever waited longest."""
        now = self.working(); busy = Tally(j.who for j in now); videos = sum(not j.photo for j in now); longs = sum(j.long for j in now)
        can = [j for j in list(self.line) if (len(now) - videos < 1 if j.photo else videos < self.places and not (j.long and longs >= max(1, self.places - 1)))]
        if self.most and len(now) >= self.most: return None                # picked by hand = that many of everything. Automatic: one photo may go next to the videos
        return min(can, key=lambda j: (not j.photo, busy[j.who], j.since), default=None)

    async def room(self, j):
        """The first one always goes. More at the same time only if the graphics card has memory to spare, so a game on this PC isn't pushed out of it."""
        now = self.working()
        if not now: return True
        if not self.game: return sum(map(takes, now)) + takes(j) <= self.total + (NEED["photo"] if j.photo else 0)      # Windows moves what nobody is looking at out of the way
        soon = sum(takes(x) for x in now if time.time() - x.began < 6)      # these have only just started and don't have theirs yet
        return await asyncio.to_thread(card) - soon >= takes(j) + SPARE

    def look(self):
        """A game on this PC comes first: fewer at the same time. The ones too many stand still until there is a place again."""
        now = [j for j in self.working() if j.r]; game = games.playing()
        if not game and self.total - card() - sum(map(takes, now)) > OTHERS: game = "something that uses the graphics card a lot"
        new = (game is None) != (self.game is None); self.game = game; self.places = self.allowed()
        if new: show(f"{game or 'no game'}{' is' if game else ''} running, " + (f"stays at {self.most} at a time" if self.most else f"up to {self.places} videos at once"))
        for n, j in enumerate(sorted((j for j in now if not j.photo), key=lambda j: j.began)):
            stop = n >= self.places
            if j.r.paused != stop and (not stop or time.time() - j.began > 10): j.r.pause(stop)      # not while it's still starting its programs

    async def guard(self):
        while True:
            try: await asyncio.to_thread(self.look)
            except Exception as e: show("problem:", repr(e))
            if self.line: self.wake.set()
            await asyncio.sleep(3 if self.jobs else 10)

    async def work(self):
        while True:
            self.wake.clear(); j = self.pick()
            if j is None or not await self.room(j):
                try: await asyncio.wait_for(self.wake.wait(), 3 if self.line else None)
                except asyncio.TimeoutError: pass
                continue
            if j.id not in self.jobs or j not in self.line: continue             # cancelled just now
            j.began = time.time(); j.state = "working"; self.line.remove(j)
            t = asyncio.create_task(self.one(j)); self.tasks.add(t); t.add_done_callback(self.tasks.discard)

    async def one(self, j):
        try:
            j.r = await asyncio.to_thread(Render, j.src, j.dst, j.settings)
            if j.id not in self.jobs: j.r.kill()
            info = await asyncio.to_thread(j.r.run)
            if j.id not in self.jobs: show("one was cancelled"); return
            j.src.unlink(missing_ok=True); j.heard = max(j.heard, time.time() - 60)
            if info:
                (j.dir / "done").write_text(str(j.who or ""), encoding="utf8")       # a restart keeps this one, see clear()
                j.state = "done"; j.moved = time.time(); s = j.settings; self.count.add(j.photo, info["seconds"], j.who)
                show(f"done: {'photo' if j.photo else str(info['seconds']) + ' s'} {info['w']}x{info['h']}, {s['look']}, {s['passes']} pass{'es' if s['passes'] > 1 else ''}, "
                     f"{'lossless' if info['lossless'] else 'compressed'}, {'3D data ' + str(info['exact']) + '%, ' if info.get('exact') else ''}{info['overlay'] + ' overlay kept, ' if info.get('overlay') else ''}took {time.time() - j.began:.0f} s. {len(self.working())} more being worked on, {len(self.line)} waiting. {self.count.text()} so far" + (f" | {j.r.why}" if j.r.why else ""))
            else:
                j.state = "failed"; j.error = j.r.error; show("one failed:", j.r.error, "|", j.r.why)
                if j.r.p.returncode == 2: self.fake(j.who, j.error)              # the file was the problem, see render.py
        except Exception as e:
            j.state = "failed"; j.error = "DLSS 5 couldn't do that one"; show("one failed:", repr(e))
        finally:
            if j.id not in self.jobs: shutil.rmtree(j.dir, ignore_errors=True)
            self.wake.set()

    async def tidy(self):
        while True:
            now = time.time()
            for j in list(self.jobs.values()):
                # A finished clip isn't kept for longer because somebody keeps asking about it, and an upload can't go on forever.
                if now - j.heard > GONE[j.state] or (j.state == "done" and now - j.moved > 3 * 3600) or (j.state == "sending" and now - j.born > 6 * 3600):
                    if j.state == "sending" and not j.have: self.fake(j.who, "announced, never sent")
                    self.drop(j)
            await asyncio.sleep(5)

    async def talk(self):
        import websockets
        key = KEY_FILE.read_text().strip(); wait = 2; was = None
        while True:
            self.switched.clear()
            if not self.on: await self.switched.wait(); wait = 2; continue
            try:
                async with websockets.connect(URL, additional_headers={"Authorization": "Bearer " + key}, max_size=8_400_000, ping_interval=20, ping_timeout=30, compression=None) as ws:
                    show(f"connected, the DLSS 5 server is on, up to {self.places} videos at once"); wait = 2; was = "on"; self.ws = ws; self.linked = True; sends = set()
                    await self.listen(ws, sends)
                why = "connection closed"
                if ws.close_code == 4001: show("another DLSS 5 server took over, so this one stopped"); return
            except websockets.exceptions.ConnectionClosed as e:
                if e.rcvd and e.rcvd.code == 4001: show("another DLSS 5 server took over, so this one stopped"); return
                why = "connection lost"
            except websockets.exceptions.InvalidStatus as e: why = f"the relay said no ({e.response.status_code})"
            except (OSError, asyncio.TimeoutError, websockets.exceptions.WebSocketException) as e: why = type(e).__name__
            finally: self.linked = False; self.ws = None
            if not self.on: continue
            if was != why: show(f"not connected: {why}. Trying again by itself"); was = why
            try: await asyncio.wait_for(self.switched.wait(), wait)
            except asyncio.TimeoutError: pass
            wait = min(30, wait * 2)

    async def listen(self, ws, sends):
        # Answers are made one at a time, sending them isn't: a slow download doesn't hold up everybody else.
        async for m in ws:
            n = struct.unpack_from("<I", m)[0]; q = json.loads(m[4:4 + n]); j = self.jobs.get(q.get("job")) if q.get("op") == "state" else None
            t = asyncio.create_task(self.later(ws, q, j) if j and not self.news(j) else self.send(ws, await self.made(q, m[4 + n:]))); sends.add(t); t.add_done_callback(sends.discard)

    async def made(self, q, data):
        async with self.turn:
            try: status, note, data = await asyncio.to_thread(self.answer, q, data)
            except Exception as e: show("problem:", repr(e)); status, note, data = 500, dict(error="Server problem"), b""
        head = json.dumps(dict(id=q["id"], status=status, say=note)).encode()
        return struct.pack("<I", len(head)) + head + data

    async def later(self, ws, q, j):
        """Nothing new for this headset: its question stays open until there is, see HOLD."""
        j.heard = time.time(); end = time.monotonic() + HOLD
        while time.monotonic() < end and not self.news(j): await asyncio.sleep(0.5)
        await self.send(ws, await self.made(q, b""))

    async def lane(self, k):
        """One more connection, only for pieces of video. If it's gone the relay uses the main one."""
        import websockets
        key = KEY_FILE.read_text().strip(); wait = 2
        while True:
            if not (self.on and self.linked): await asyncio.sleep(1); continue
            try:
                async with websockets.connect(f"{URL}/{k}", additional_headers={"Authorization": "Bearer " + key}, max_size=8_400_000, ping_interval=20, ping_timeout=30, compression=None) as ws:
                    self.lanes[k] = ws; wait = 2; await self.listen(ws, set())
            except (OSError, asyncio.TimeoutError, websockets.exceptions.WebSocketException): pass
            finally: self.lanes.pop(k, None)
            await asyncio.sleep(wait); wait = min(60, wait * 2)

    async def send(self, ws, b):
        try: await ws.send(b)
        except Exception: pass        # the connection went, the headset asks again

    def clear(self):
        """A restart keeps what is finished until the headset has it. Everything else goes."""
        JOBS.mkdir(parents=True, exist_ok=True); self.jobs = {}
        for d in list(JOBS.iterdir()):
            j = Job.back(d) if d.is_dir() else None
            if j: self.jobs[j.id] = j
            else: shutil.rmtree(d, ignore_errors=True)
        if self.jobs: show(f"{len(self.jobs)} finished before the restart, still here to be picked up")

    async def main(self):
        self.clear()
        side = [asyncio.create_task(self.work()), asyncio.create_task(self.tidy()), asyncio.create_task(self.guard()), asyncio.create_task(self.watch()), asyncio.create_task(ear.listen(URL, KEY_FILE.read_text().strip(), HOME, show)), *(asyncio.create_task(self.lane(k)) for k in range(1, LANES))]
        try: await self.talk()
        finally:
            for t in side: t.cancel()
            for j in list(self.jobs.values()):
                if j.r: j.r.kill()
            self.keep(); await asyncio.sleep(0.3)
            for d in list(JOBS.iterdir()):
                if not (d / "done").exists(): shutil.rmtree(d, ignore_errors=True)

    async def watch(self):
        """The icon next to the clock, and keeping the PC from falling asleep by itself while the server is on (the screen still may)."""
        icon = tray(self); was = None; awake = None
        while True:
            if awake != self.on: awake = self.on; ctypes.windll.kernel32.SetThreadExecutionState(0x80000001 if awake else 0x80000000)
            now = self.title()
            if icon and now != was: was = now; icon.title = now; icon.icon = icon.pictures[self.on]; icon.update_menu()
            await asyncio.sleep(2)


def tray(server):
    try: import pystray; from PIL import Image, ImageDraw
    except ImportError: return None
    def picture(color):
        i = Image.new("RGBA", (64, 64)); d = ImageDraw.Draw(i); d.rounded_rectangle((2, 2, 61, 61), 14, fill=color); d.text((32, 33), "5", fill="white", anchor="mm", font_size=50, stroke_width=2, stroke_fill="white"); return i
    def number(n): return lambda i, m: server.limit(n)       # pystray takes no more than these two
    item = pystray.MenuItem
    icon = pystray.Icon("questshade-dlss5", picture((90, 170, 30, 255)), "DLSS 5 server", pystray.Menu(
        *(item(lambda i, n=n: server.stats()[n], None, enabled=False) for n in range(3)), pystray.Menu.SEPARATOR,
        item(lambda i: f"How many at a time: {server.most or 'automatic'}", pystray.Menu(
            item(f"Automatic ({at_once_alone(server.total)}, or {at_once(server.total)} while a game runs)", lambda i, m: server.limit(None), checked=lambda i: server.most is None, radio=True),
            *(item(str(n), number(n), checked=lambda i, n=n: server.most == n, radio=True) for n in CHOICES))),
        item("Show the log", lambda i, m: os.startfile(HOME / "server.log")),
        item(lambda i: "Turn the server off (throws away what's on it)" if server.on else "Turn the server on", lambda i, m: server.switch(not server.on))))
    # Any click only opens the menu. A normal click used to switch the server off, and that threw away everybody's videos (2026-12-22).
    try:
        from pystray._util import win32
        icon._message_handlers[win32.WM_NOTIFY] = lambda w, l: icon._on_notify(w, win32.WM_RBUTTONUP if l == win32.WM_LBUTTONUP else l)
    except (ImportError, AttributeError): pass      # then a normal click does nothing
    icon.pictures = {True: picture((90, 170, 30, 255)), False: picture((110, 110, 110, 255))}
    icon.run_detached(); return icon


if __name__ == "__main__":
    if len(sys.argv) >= 4 and sys.argv[1] == "--file":
        t = time.time(); r = Render(sys.argv[2], sys.argv[3], limits.settings(json.loads(sys.argv[4]) if len(sys.argv) > 4 else {}))
        info = r.run(); print(json.dumps(info) if info else f"failed: {r.error} | {r.why}", f"total {time.time() - t:.1f} s"); sys.exit(0 if info else 1)
    HOME.mkdir(parents=True, exist_ok=True); LOG.setLevel(logging.INFO); LOG.propagate = False
    for h in [logging.handlers.RotatingFileHandler(HOME / "server.log", maxBytes=1_000_000, backupCount=2, encoding="utf8")] + ([logging.StreamHandler(sys.stdout)] if sys.stdout else []):
        h.setFormatter(logging.Formatter("%(asctime)s %(message)s", "%Y-%m-%d %H:%M:%S")); LOG.addHandler(h)
    logging.getLogger("websockets").setLevel(logging.CRITICAL)
    k = ctypes.WinDLL("kernel32", use_last_error=True); one = k.CreateMutexW(None, False, "Local\\QuestShadeDlss5Server")
    if ctypes.get_last_error() == 183: show("already running"); sys.exit(0)
    k.SetPriorityClass.argtypes = [ctypes.c_void_p, ctypes.c_uint32]; k.SetPriorityClass(-1, 0x4000)
    async def go(): await Server().main()
    try: asyncio.run(go())
    except KeyboardInterrupt: pass
    except Exception as e: show("stopped:", repr(e)); raise
