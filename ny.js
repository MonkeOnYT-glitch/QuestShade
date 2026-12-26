// New Year's 2027: a countdown to midnight where the visitor is. At zero it blows up and slides down the screen; at the end of the page it crashes onto the city, which erupts
// with fireworks, and stays lying there in pieces. Runs right after the top of the page is there.
(() => {
  const root = document.documentElement; if (!root.classList.contains("ny")) return;
  const $ = (s, e = document) => e.querySelector(s), still = matchMedia("(prefers-reduced-motion: reduce)").matches, KEY = "qs-ny27";
  const mk = (tag, cls, to) => { const e = document.createElement(tag); if (cls) e.className = cls; if (to) to.append(e); return e; };
  const rnd = s => () => (s = (s * 16807) % 2147483647) / 2147483647, any = (a, b) => a + Math.random() * (b - a);
  const midnight = () => new Date(2027, 0, 1).getTime();                  // in the visitor's own time zone
  const GOLD = ["#ffd36b", "#fff1c9", "#ffb347"], PAPER = ["#ffd36b", "#fff1c9", "#ff8a1e", "#ffffff", "#e9a92c", "#7fb4ff", "#ff6b8b"];

  // ---- party hat
  const hatted = el => {
    const w = mk("span", "nhatted"); el.replaceWith(w); w.append(el);
    w.insertAdjacentHTML("beforeend", `<svg class="nhat" viewBox="0 0 100 126" aria-hidden="true"><defs><linearGradient id="nh1" x1="0" x2="1"><stop offset="0" stop-color="#ff9d2e"/><stop offset=".45" stop-color="#ffc34f"/><stop offset="1" stop-color="#d9731a"/></linearGradient><clipPath id="nhc"><path d="M50 14 90 108Q50 128 10 108Z"/></clipPath></defs><path d="M50 14 90 108Q50 128 10 108Z" fill="url(#nh1)"/><g clip-path="url(#nhc)"><g fill="none" stroke="#241a3a" stroke-width="9"><path d="M20 52 70 26M14 78 84 44M4 106 96 66M22 124 100 92"/></g><path d="M50 14 90 108Q74 117 62 118Z" fill="#000" opacity=".16"/></g><path d="M10 108Q50 128 90 108" fill="none" stroke="#fff1c9" stroke-width="7" stroke-linecap="round"/><g fill="#fff1c9">${[...Array(12)].map((_, i) => `<ellipse cx="50" cy="6" rx="3.4" ry="9.5" transform="rotate(${i * 30} 50 14)"/>`).join("")}</g><circle cx="50" cy="14" r="6" fill="#ffd36b"/></svg>`);
    return w;
  };
  hatted($(".hero .logo")); hatted($(".brand img"));

  // ---- gold lights under the menu bar, every fourth one a star
  const string = mk("div"); string.id = "nylights"; string.setAttribute("aria-hidden", "true"); string.innerHTML = "<svg><path/></svg>"; const wire = $("path", string); document.body.append(string);
  const hang = () => {
    string.querySelectorAll(".nb").forEach(b => b.remove()); const n = Math.max(2, Math.min(7, Math.round(innerWidth / 230))), N = n * (innerWidth < 640 ? 8 : 7), sag = innerWidth < 640 ? 18 : 25;
    const at = u => { const q = (u * n) % 1; return [-14 + u * (innerWidth + 28), 63 + sag * 4 * q * (1 - q)]; }; let d = "";
    for (let i = 0; i <= N * 5; i++) { const p = at(i / (N * 5)); d += (i ? "L" : "M") + p[0].toFixed(1) + " " + p[1].toFixed(1); } wire.setAttribute("d", d);
    for (let i = 0; i < N; i++) { const p = at((i + .5) / N), b = mk("i", "nb" + (i % 2 ? " o" : "") + (i % 4 === 1 ? " star" : ""), string); b.style.setProperty("--c", GOLD[i % 3]); b.style.transform = `translate(${p[0].toFixed(1)}px,${(p[1] + 5).toFixed(1)}px)`; }
  };
  hang();

  // ---- the sky: fireworks and falling gold paper on one canvas
  const sky = (() => {
    if (still) return { show() {}, erupt() {}, spark() {} };
    const c = mk("canvas"); c.id = "nysky"; c.setAttribute("aria-hidden", "true"); document.body.append(c); const g = c.getContext("2d");
    const COLOURS = [["#ffd36b", "#fff1c9"], ["#ffb347", "#ff8a1e"], ["#ffffff", "#bcd9ff"], ["#ff7a94", "#ffd0da"], ["#7fb4ff", "#dfeaff"], ["#ffe08a", "#fffbe8"]];
    let w = 0, h = 0, raf = 0, last = 0, next = 0, sy = scrollY, busy = 0, F = [], R = [], S = [], G = [];     // paper, rockets, sparks, glows
    const phone = () => w < 640, most = () => phone() ? 900 : 2200;
    const size = () => { const nw = innerWidth, nh = innerHeight; if (nw === w && Math.abs(nh - h) < 120) return; const d = Math.min(devicePixelRatio || 1, 1.5); w = nw; h = nh; c.width = w * d; c.height = h * d; g.setTransform(d, 0, 0, d, 0, 0);
      const r = rnd(77); F = Array.from({ length: Math.min(46, Math.round(w * h / 24000)) }, () => ({ x: r() * w, y: r() * h, z: .4 + r() * .8, a: r() * 6.3, va: (r() - .5) * 4, p: r() * 6.3, c: PAPER[Math.floor(r() * 5)] })); };
    const burst = (x, y, k = 1, kind = Math.floor(any(0, 4))) => {
      const [A, B] = COLOURS[kind === 2 ? 0 : Math.floor(any(0, COLOURS.length))], n = Math.min(most() - S.length, Math.round((phone() ? 62 : 128) * k)), v = (phone() ? 215 : 300) * (.8 + .4 * Math.random()) * Math.sqrt(k); if (n <= 0) return; G.push({ x, y, t: 0, r: v * .7, c: A });
      for (let i = 0; i < n; i++) {
        const a = any(0, 6.283), s = kind === 1 ? v * any(.92, 1) : v * Math.sqrt(any(.02, 1)), life = kind === 2 ? any(1.7, 2.7) : any(.9, 1.7);
        S.push({ x, y, vx: Math.cos(a) * s, vy: Math.sin(a) * s * (kind === 1 ? .62 : 1), t: 0, life, c: i % 4 ? A : B, w: kind === 2 ? 1.9 : 2.5, drag: kind === 2 ? 1.5 : 1.9, fall: kind === 2 ? 120 : 75, tw: Math.random() < .35 });
      }
    };
    const rocket = (x, y, k) => R.push({ x0: x + any(-60, 60), x, y0: h + 10, y, t: 0, d: any(.75, 1.05), k });
    const start = () => { size(); if (!raf && !document.hidden) { last = performance.now(); sy = scrollY; raf = requestAnimationFrame(step); } };
    // how much there is to see: 1 at the top of the page, 1 at the city, almost nothing where people read
    const look = () => { const top = scrollY < innerHeight * .65, end = scrollY + innerHeight > document.documentElement.scrollHeight - innerHeight * .55; return top || end ? 1 : 0; };
    const step = t => {
      raf = 0; const dt = Math.min(.05, (t - last) / 1000 || 0), on = look(), ds = scrollY - sy; last = t; sy = scrollY; g.clearRect(0, 0, w, h);
      if (on && t > next && !busy) { next = t + any(1100, 2300) * (phone() ? 1.35 : 1); const side = Math.random() < .5; rocket(phone() ? any(.12, .88) * w : side ? any(.06, .27) * w : any(.73, .94) * w, any(.16, .46) * h, any(.7, 1.05)); }
      for (const f of F) {
        f.y += (24 + 34 * f.z) * dt - ds * .35 * f.z; f.x += Math.sin(t / 900 + f.p) * 16 * dt; f.a += f.va * dt; f.y = ((f.y + 10) % (h + 20) + h + 20) % (h + 20) - 10; f.x = ((f.x + 10) % (w + 20) + w + 20) % (w + 20) - 10;
        const turn = Math.cos(t / 420 + f.p * 3); g.globalAlpha = on ? .8 : .28; g.fillStyle = f.c; g.save(); g.translate(f.x, f.y); g.rotate(f.a); g.scale(1, turn); g.fillRect(-3.6 * f.z, -2.2 * f.z, 7.2 * f.z, 4.4 * f.z); g.restore();
      }
      g.globalCompositeOperation = "lighter"; g.lineCap = "round";
      R = R.filter(r => { r.t += dt; const k = Math.min(1, r.t / r.d), e = 1 - (1 - k) ** 2.2, x = r.x0 + (r.x - r.x0) * e, y = r.y0 + (r.y - r.y0) * e, b = 1 - (1 - Math.max(0, k - .09)) ** 2.2; if (k >= 1) { burst(r.x, r.y, r.k); return false; } g.globalAlpha = .9; g.strokeStyle = "#ffdf9a"; g.lineWidth = 2.2; g.beginPath(); g.moveTo(r.x0 + (r.x - r.x0) * b, r.y0 + (r.y - r.y0) * b); g.lineTo(x, y); g.stroke(); return true; });
      G = G.filter(b => { b.t += dt; const k = b.t / .34; if (k >= 1) return false; const q = g.createRadialGradient(b.x, b.y, 0, b.x, b.y, b.r); q.addColorStop(0, b.c); q.addColorStop(1, "transparent"); g.globalAlpha = .42 * (1 - k); g.fillStyle = q; g.fillRect(b.x - b.r, b.y - b.r, b.r * 2, b.r * 2); return true; });
      S = S.filter(s => {
        s.t += dt; if (s.t >= s.life) return false; const px = s.x, py = s.y;
        if (s.to && s.t < s.hold) { const k = Math.min(1, s.t / .55), e = 1 - (1 - k) ** 3; s.x = s.sx + (s.to[0] - s.sx) * e; s.y = s.sy + (s.to[1] - s.sy) * e; if (k >= 1) { s.x += Math.sin(t / 130 + s.p) * .8; s.y += Math.cos(t / 150 + s.p) * .8; } }
        else { const q = Math.exp(-s.drag * dt); s.vx *= q; s.vy = s.vy * q + s.fall * dt; s.x += s.vx * dt; s.y += s.vy * dt; }
        const left = 1 - Math.max(0, s.t - (s.hold || 0)) / (s.life - (s.hold || 0)); if (s.tw && left < .5 && Math.random() < .45) return true;
        g.globalAlpha = Math.min(1, left * 1.6); g.strokeStyle = s.c; g.lineWidth = s.w; const m = s.to && s.t > .55 && s.t < s.hold ? 0 : 2.6; g.beginPath(); g.moveTo(s.x - (s.x - px) * m - .01, s.y - (s.y - py) * m); g.lineTo(s.x, s.y); g.stroke(); return true;
      });
      g.globalCompositeOperation = "source-over"; g.globalAlpha = 1; if (!document.hidden) raf = requestAnimationFrame(step);
    };
    // sparks that fly out and hang in the air as 2027
    const number = (text = "2027") => {
      start(); const W = Math.min(w * .9, 900), H = W * .36, q = mk("canvas"), x0 = (w - W) / 2, y0 = h * .44 - H / 2; q.width = W; q.height = H; const k = q.getContext("2d", { willReadFrequently: true }); k.font = `700 ${H * 1.02}px "Space Grotesk", Inter, sans-serif`; k.textAlign = "center"; k.textBaseline = "middle"; k.fillText(text, W / 2, H * .53, W);
      const d = k.getImageData(0, 0, q.width, q.height).data, P = [], gap = W < 500 ? 5 : 8; for (let y = 0; y < q.height; y += gap) for (let x = 0; x < q.width; x += gap) if (d[(y * q.width + x) * 4 + 3] > 120) P.push([x0 + x, y0 + y]);
      G.push({ x: w / 2, y: h * .44, t: 0, r: W * .5, c: "#ffd36b" });
      for (const p of P) { const a = any(0, 6.283), v = any(20, 170); S.push({ x: w / 2, y: h * .44, sx: w / 2, sy: h * .44, to: p, hold: any(2.3, 2.7), p: any(0, 6.3), vx: Math.cos(a) * v, vy: Math.sin(a) * v, t: 0, life: any(3.6, 4.7), c: GOLD[Math.floor(any(0, 3))], w: W < 500 ? 2.8 : 4.4, drag: .9, fall: 150, tw: true }); }
    };
    let off = 0;
    // the big show, in front of the page. The page goes dark for a moment while 2027 hangs in the air
    const show = (n = 16, ms = 9500) => {
      start(); busy++; clearTimeout(off); c.classList.add("over"); for (let i = 0; i < n; i++) setTimeout(() => { i % 3 ? rocket(any(.08, .92) * w, any(.12, .5) * h, any(.9, 1.35)) : burst(any(.1, .9) * w, any(.12, .55) * h, any(.9, 1.3)); }, i * (ms - 3000) / n);
      setTimeout(() => { if (seen) return; c.classList.add("veil"); number(); }, 2300); setTimeout(() => c.classList.remove("veil"), 5900); setTimeout(() => busy--, ms - 1500); off = setTimeout(() => c.classList.remove("over"), ms);
    };
    // fireworks and fountains out of the city, from behind its houses
    const erupt = (el, ms = 11000) => {
      start(); busy++; const end = performance.now() + ms; let k = 0;
      const go = () => {
        if (performance.now() > end || document.hidden) { busy--; return; } const b = el.getBoundingClientRect();
        if (b.top < h && b.bottom > 0) {
          for (let i = 0; i < (phone() ? 1 : 2); i++) { const x = any(.03, .97) * w; R.push({ x0: x, x: x + any(-130, 130), y0: b.top + b.height * any(.5, .8), y: Math.min(any(.07, .5) * h, b.top - 10), t: 0, d: any(.55, .85), k: any(.7, 1.3) }); }
          if (k++ % 2 === 0) { const x = any(.04, .96) * w, y = b.top + b.height * any(.45, .7), C = COLOURS[k % 4 ? 0 : 1]; for (let i = 0; i < (phone() ? 12 : 24) && S.length < most(); i++) S.push({ x, y, vx: any(-75, 75), vy: -any(330, 620), t: 0, life: any(.8, 1.5), c: C[i % 2], w: 2, drag: .5, fall: 520, tw: true }); }
        }
        setTimeout(go, any(110, 260) * (phone() ? 1.5 : 1));
      }; go();
    };
    const spark = (x, y) => burst(x, y, .4, 0);
    document.addEventListener("visibilitychange", start); addEventListener("resize", size); start(); next = performance.now() + 900;
    return { show, erupt, spark };
  })();

  // ---- breaking glass. Cuts a tile into pieces around the spot where it cracked; the same tile always breaks the same way.
  const cut = (tile, seed, k = 1) => {
    const face = $(".nyf", tile), W = tile.offsetWidth, H = tile.offsetHeight, r = rnd(seed * 7919 + 31), P = [W * (.34 + .32 * r()), H * (.32 + .3 * r())], n = 7 + Math.floor(r() * 2);
    const turn = r() * 6.283, A = [...Array(n)].map((_, i) => turn + (i + .62 * (r() - .5)) / n * 6.283), out = a => { const dx = Math.cos(a), dy = Math.sin(a), t = Math.min(dx > 0 ? (W - P[0]) / dx : dx < 0 ? -P[0] / dx : 1e9, dy > 0 ? (H - P[1]) / dy : dy < 0 ? -P[1] / dy : 1e9); return [P[0] + dx * t, P[1] + dy * t, t]; };
    const edge = A.map(out), mid = A.map((a, i) => { const f = .34 + .3 * r(); return [P[0] + (edge[i][0] - P[0]) * f, P[1] + (edge[i][1] - P[1]) * f]; }), corner = [[0, 0], [W, 0], [W, H], [0, H]].map(p => { let a = Math.atan2(p[1] - P[1], p[0] - P[0]); while (a < A[0]) a += 6.2832; while (a >= A[0] + 6.2832) a -= 6.2832; return [a, p]; }).sort((a, b) => a[0] - b[0]);
    const polys = []; for (let i = 0; i < n; i++) { const j = (i + 1) % n, a0 = A[i], a1 = j ? A[j] : A[0] + 6.2832; polys.push([P, mid[i], mid[j]]); polys.push([mid[i], edge[i].slice(0, 2), ...corner.filter(c => c[0] > a0 && c[0] < a1).map(c => c[1]), edge[j].slice(0, 2), mid[j]]); }
    const pieces = polys.map((q, i) => {
      const e = face.cloneNode(true), cx = q.reduce((s, p) => s + p[0], 0) / q.length, cy = q.reduce((s, p) => s + p[1], 0) / q.length, dx = cx - P[0], dy = cy - P[1], L = Math.hypot(dx, dy) || 1, low = cy / H;
      e.style.clipPath = `polygon(${q.map(p => `${(p[0] / W * 100).toFixed(2)}% ${(p[1] / H * 100).toFixed(2)}%`).join(",")})`; e.style.transformOrigin = `${cx.toFixed(1)}px ${cy.toFixed(1)}px`; e.setAttribute("aria-hidden", "true");
      const d = (1.2 + 3.4 * r()) * k, x = dx / L * d, y = dy / L * d + 3 * low * k, a = (r() - .5) * 15;
      e._rest = `translate(${x.toFixed(1)}px,${y.toFixed(1)}px) rotate(${a.toFixed(1)}deg)`; e._dir = [dx / L, dy / L]; e._mid = [cx, cy]; e._loose = i % 2 === 1 && r() < .42; e.style.transform = e._rest; return e;
    });
    face.style.visibility = "hidden"; tile.append(...pieces); tile.classList.add("broken"); return pieces;
  };
  // pieces shoot across the screen and are gone
  const blow = (tile, pieces, force = 1) => {
    tile.classList.add("fly"); const D = Math.max(innerWidth, innerHeight);
    return Promise.all(pieces.map(e => {
      const v = any(.35, .85) * D * force, x = e._dir[0] * v, y = e._dir[1] * v * .8 - any(0, .16) * D, z = any(-200, 640), s = `rotateX(${any(-900, 900)}deg) rotateY(${any(-900, 900)}deg) rotate(${any(-500, 500)}deg)`;
      return e.animate([{ transform: "none", opacity: 1, offset: 0, easing: "cubic-bezier(.05,.7,.35,1)" }, { transform: `translate3d(${x}px,${y + .1 * D}px,${z}px) ${s}`, opacity: 1, offset: .8, easing: "ease-in" }, { transform: `translate3d(${x * 1.1}px,${y + .4 * D}px,${z}px) ${s}`, opacity: 0, offset: 1 }], { duration: any(1500, 1900), fill: "both" }).finished.catch(() => { });
    }));
  };

  // ---- the countdown
  const NAMES = ["days", "hours", "minutes", "seconds"], face = (n, name) => `<div class="nyf"><b>${n}</b>${name ? `<i>${name}</i>` : ""}</div>`;
  const box = mk("div", "nyc"); box.innerHTML = `<div class="nyr">${NAMES.map(n => `<div class="nyt">${face("00", n)}</div>`).join("")}</div><p class="nyw"></p>`; $(".hero h1").after(box);
  const row = $(".nyr", box), tiles = [...row.children], words = $(".nyw", box); row.setAttribute("role", "timer");
  let big = null, over = false, playing = false, ready = false, seen = false, fell = false, town = null, layer = null;
  const set = s => [Math.floor(s / 86400), Math.floor(s / 3600) % 24, Math.floor(s / 60) % 60, s % 60].forEach((v, i) => { const b = $("b", tiles[i]), n = String(v).padStart(2, "0"); if (b.textContent === n) return; b.textContent = n; $("i", tiles[i]).textContent = v === 1 ? NAMES[i].slice(0, -1) : NAMES[i]; tiles[i].classList.remove("tick"); void tiles[i].offsetWidth; tiles[i].classList.add("tick"); });
  // the top of the page once it's over: the countdown isn't there any more. That it lies on the city is for people to find, nothing points there
  const after = () => { words.textContent = "Happy New Year! It's 2027."; box.classList.add("said"); };
  const gone = () => { after(); box.classList.add("done"); };
  const keep = k => { try { localStorage.setItem(KEY + k, "1"); } catch { } }, had = k => { try { return !!localStorage.getItem(KEY + k); } catch { return true; } };
  const boom = async plate => {
    if (playing) return; playing = true; keep(""); set(0); if (still) { gone(); land(false); return; }
    const parts = tiles.map((t, i) => { t.classList.remove("tick"); return cut(t, i + 5); });
    const flash = mk("div", "", document.body); flash.id = "nyflash"; flash.animate([{ opacity: 0 }, { opacity: .85, offset: .12 }, { opacity: 0 }], { duration: 800, easing: "ease-out", fill: "both" }).finished.then(() => flash.remove());
    $(".hero-inner").animate([0, 9, -8, 6, -4, 2, 0].map((x, i) => ({ transform: `translate(${x}px,${i % 2 ? -x * .7 : x * .6}px)` })), { duration: 620, easing: "ease-out" });
    if (plate) { const t = $(".nyt", plate); t.classList.remove("beat"); const p = cut(t, 3, 3); p.forEach(e => e.style.transform = "none"); plate.classList.add("gone"); blow(t, p, 1.15).then(() => plate.remove()); }
    sky.show(20); setTimeout(() => { ready = true; arrive(); }, 1900);
    // some pieces fly off, the rest slides down the screen and out at the bottom
    const down = box.closest(".hero").getBoundingClientRect().bottom - row.getBoundingClientRect().top + 140; box.style.zIndex = 3;
    await Promise.all(tiles.map((t, i) => { const a = any(-34, 34), x = any(-40, 40); blow(t, parts[i].filter(e => e._loose)); t.classList.remove("fly");
      return t.animate([{ transform: "none", easing: "ease-out" }, { transform: `translateY(-16px) rotate(${a * .1}deg)`, offset: .1, easing: "ease-in-out" }, { transform: `translate(${x * .15}px,${down * .06}px) rotate(${a * .3}deg)`, offset: .36, easing: "cubic-bezier(.45,.05,.85,.6)" }, { transform: `translate(${x}px,${down}px) rotate(${a}deg)` }], { duration: 2300, delay: i * 110, fill: "both" }).finished.catch(() => { }); }));
    after(); await row.animate([{ height: row.offsetHeight + "px" }, { height: "0px" }], { duration: 420, easing: "ease-in-out", fill: "both" }).finished.catch(() => { }); box.classList.add("done");
  };
  const tick = () => {
    const left = midnight() - Date.now(), s = Math.ceil(left / 1000);
    if (s > 0) {
      set(s); words.textContent = "until 2027, your time"; row.setAttribute("aria-label", `${Math.floor(s / 86400)} days, ${Math.floor(s / 3600) % 24} hours and ${Math.floor(s / 60) % 60} minutes until 2027, your time`);
      if (s <= 10 && !still && !document.hidden) { if (!big) { big = mk("div", "", document.body); big.id = "nybig"; big.setAttribute("aria-hidden", "true"); big.innerHTML = `<div class="nyt">${face(s)}</div>`; } const t = $(".nyt", big); $("b", t).textContent = s; t.classList.remove("beat"); void t.offsetWidth; t.classList.add("beat"); }
      return setTimeout(tick, Math.min(1000, (left % 1000 || 1000) + 4));
    }
    over = true; if (big) $("b", big).textContent = 0;
    // someone looking at another tab gets it when they come back
    if (document.hidden) { const back = () => { if (document.hidden) return; document.removeEventListener("visibilitychange", back); boom(big); }; document.addEventListener("visibilitychange", back); } else boom(big);
  };
  if (Date.now() < midnight()) tick();
  else {
    over = true; const today = Date.now() < midnight() + 864e5;
    // on New Year's Day it blows up once for everybody who opens the page and falls onto the city once, after that it lies there
    if (today && !still && !had("") && !location.hash) { set(0); words.textContent = ""; setTimeout(() => document.hidden ? document.addEventListener("visibilitychange", () => boom(), { once: true }) : boom(), 1300); }
    else { gone(); if (today && !still && !had("b")) ready = true; else fell = true; }
  }

  // ---- the countdown on the city: four broken tiles on the roofs, loose pieces around them. live = they fall from the sky, otherwise they already lie there.
  // Both work it out with the same steps, so it always ends the same way.
  let turn = 0;
  const land = live => {
    fell = true; if (!town) return; const my = ++turn; layer.textContent = ""; const r = rnd(4711), W = town.clientWidth, phone = W < 640, B = [], rect = town.getBoundingClientRect(), sky0 = -Math.max(rect.top, 200) - 160, G = phone ? 1500 : 1900;
    (phone ? [.13, .345, .68, .885] : [.165, .335, .655, .82]).forEach((u, i) => {
      const t = mk("div", "nyt", layer); t.innerHTML = face("00", NAMES[i]); const w = t.offsetWidth, h = t.offsetHeight, x = u * W - w / 2, parts = cut(t, i + 5); let y = 1e9; for (let q = -.3; q <= .31; q += .1) y = Math.min(y, town._roof(u * W + q * w));
      const b = { e: t, x, y: sky0, vy: 0, a: (r() - .5) * 220, to: (r() - .5) * 34, floor: y - h * .93, wait: (phone ? .35 : .3) * [1, 0, 3, 2][i], hop: 0, loose: parts.filter(p => p._loose), w, h }; B.push(b);
      for (const p of b.loose) { const l = mk("div", "nyl broken", layer); l.style.width = w + "px"; l.style.height = h + "px"; l.append(p); p.style.transform = "none"; l.style.transformOrigin = p.style.transformOrigin; l.style.visibility = "hidden"; p._l = l; p._v = [(p._dir[0] * 150 + (r() - .5) * 170) * (phone ? .7 : 1), -150 - 330 * r(), (r() - .5) * 1100, r()]; }
    });
    const L = [], hit = b => { for (const p of b.loose) L.push({ e: p._l, x: b.x, y: b.floor, mx: p._mid[0], my: p._mid[1], vx: p._v[0], vy: p._v[1], a: b.to, va: p._v[2], n: 0, q: p._v[3] }); if (live && my === turn) { const c = town.getBoundingClientRect(); sky.spark(c.left + b.x + b.w / 2, c.top + b.floor + b.h * .8); town.animate([0, 5, -3, 2, 0].map(v => ({ transform: `translateY(${v}px)` })), { duration: 260 }); } };
    const one = dt => {
      for (const b of B) { if (b.done) continue; if ((b.wait -= dt) > 0) continue; b.vy += G * dt; b.y += b.vy * dt; b.a += (b.to - b.a) * Math.min(1, dt * 2.6);
        if (b.y >= b.floor) { b.y = b.floor; if (!b.hop) { hit(b); b.hop = 1; b.vy *= -.13; b.a = b.to + (b.to > 0 ? 7 : -7); } else if (Math.abs(b.vy) < 60) { b.done = true; b.a = b.to; } else b.vy *= -.2; } }
      for (const l of L) { if (l.done) continue; l.vy += G * dt; const nx = l.x + l.vx * dt, top = town._roof(nx + l.mx); if (l.y + l.my > top + 7) l.vx *= -.4; else l.x = nx; l.y += l.vy * dt; l.a += l.va * dt; const f = town._roof(l.x + l.mx) - 3 - 4 * l.q - l.my; if (l.y >= f && l.vy > 0) { l.y = f; l.vy *= -.32; l.vx *= .5; l.va *= .35; if (++l.n > 5 || Math.abs(l.vy) < 45) { l.done = true; l.vx = l.va = 0; } } }
    };
    const draw = () => { for (const b of B) b.e.style.transform = `translate(${b.x.toFixed(1)}px,${b.y.toFixed(1)}px) rotate(${b.a.toFixed(1)}deg)`; for (const l of L) { l.e.style.visibility = ""; l.e.style.transform = `translate(${l.x.toFixed(1)}px,${l.y.toFixed(1)}px) rotate(${l.a.toFixed(1)}deg)`; } };
    const end = () => B.every(b => b.done) && L.every(l => l.done), S = 1 / 120; let left = 0, n = 0, t0 = performance.now();
    if (!live) { while (!end() && n++ < 3000) one(S); draw(); return; }
    draw(); const run = t => { if (my !== turn) return; left += Math.min(.05, Math.max(0, t - t0) / 1000); t0 = t; while (left > S) { one(S); left -= S; n++; } draw(); if (!end() && n < 3000) requestAnimationFrame(run); }; requestAnimationFrame(run);
  };
  const arrive = () => { if (!ready || !seen || fell) return; fell = true; keep("b"); sky.erupt(town); setTimeout(() => land(true), 500); };

  // ---- confetti lying on the boxes, drawn for each box's real width
  const NS = "http://www.w3.org/2000/svg", caps = [];
  const cap = (b, seed) => { const s = document.createElementNS(NS, "svg"); s.setAttribute("class", "nycap"); s.setAttribute("aria-hidden", "true"); b.append(s); caps.push([b, s, seed, 0]); };
  const drawCap = q => {
    const [b, s, seed] = q, w = b.clientWidth + 2; if (w < 3 || w === q[3]) return; q[3] = w; const R = rnd(seed * 7919 + 13), r = Math.min(26, parseFloat(getComputedStyle(b).borderTopLeftRadius) || 0); let o = "";
    for (let x = r * .7 + 6 * R(); x < w - r * .7; x += 9 + 46 * R() * R() + (R() < .16 ? 60 : 0)) {
      const d = x < r ? r - x : x > w - r ? x - w + r : 0, y = r - Math.sqrt(Math.max(0, r * r - d * d)), C = PAPER[Math.floor(R() * PAPER.length)], k = R(), up = R() < .25 ? 3.4 : 0;
      o += k < .66 ? `<rect x="-3.8" y="-1.5" width="7.6" height="3" rx=".5" fill="${C}" transform="translate(${x.toFixed(1)},${(y - 1 - up).toFixed(1)}) rotate(${((R() - .5) * 38).toFixed(0)})"/>` : k < .9 ? `<ellipse cx="${x.toFixed(1)}" cy="${(y - 1 - up).toFixed(1)}" rx="2.6" ry="1.5" fill="${C}"/>` : (() => { let p = `M${x.toFixed(1)} ${(y - 2).toFixed(1)}`; const n = 2 + Math.floor(R() * 3); for (let i = 0; i < n; i++) p += `q${i % 2 ? -7 : 7} 3.4 0 7`; return `<path d="${p}" fill="none" stroke="${C}" stroke-width="2.2" stroke-linecap="round"/>`; })();
    }
    s.innerHTML = o;
  };

  // ---- the city at the end of the page. The clock on the tower shows the visitor's time.
  const city = () => {
    const roofs = [], R = rnd(2027), row = (y0, lo, hi, w0, w1, fill, lit, gap) => {
      let b = "", A = "", B = "", C = ""; for (let x = -20; x < 1940;) {
        const w = w0 + (w1 - w0) * R(), mid = Math.abs(x + w / 2 - 960) / 960, H = lo + (hi - lo) * R() * (1.15 - .5 * mid), y = y0 - H, kind = R(); if (gap === 3) roofs.push([x, x + w, kind < .2 ? y - w * .17 : y]); b += `M${x.toFixed(0)} ${y0}V${y.toFixed(0)}` + (kind < .2 ? `l${(w / 2).toFixed(0)} ${(-w * .32).toFixed(0)}l${(w / 2).toFixed(0)} ${(w * .32).toFixed(0)}` : kind < .34 ? `h${(w * .24).toFixed(0)}v-12h${(w * .52).toFixed(0)}v12h${(w * .24).toFixed(0)}` : kind < .46 ? `h${(w * .48).toFixed(0)}v-34h3v34h${(w * .52 - 3).toFixed(0)}` : `h${w.toFixed(0)}`) + `V${y0}Z`;
        if (lit) for (let wy = y + 10; wy < y0 - 12; wy += 13) for (let wx = x + 8; wx < x + w - 10; wx += 11) { const q = R(); if (q > lit) continue; const p = `M${wx.toFixed(0)} ${wy.toFixed(0)}h5v7h-5z`; q < lit * .1 ? B += p : q < lit * .2 ? C += p : A += p; }
        x += w + gap * R();
      }
      return `<path d="${b}" fill="${fill}"/><path d="${A}" fill="#ffcf7a" opacity=".85"/><path class="tl" d="${B}" fill="#fff0c4"/><path class="tl o" d="${C}" fill="#ffb052"/>`;
    };
    const e = mk("div", "nycity"); e.setAttribute("aria-hidden", "true");
    e.innerHTML = `<div class="nyview"><svg viewBox="0 0 1920 350" preserveAspectRatio="xMidYMax slice">${row(350, 90, 230, 46, 104, "#1d1b33", .13, 6)}<g><path d="M922 350V120h12V96h52v24h12v230zM926 96 960 34 994 96z" fill="#141226"/><path d="M958.6 12h2.8v26h-2.8z" fill="#141226"/><circle cx="960" cy="10" r="4" fill="#ffd36b" class="tl"/><circle cx="960" cy="150" r="27" fill="#fff3d0"/><circle cx="960" cy="150" r="27" fill="none" stroke="#d79a2f" stroke-width="3.5"/><g stroke="#241a3a" stroke-linecap="round"><path class="hh" d="M960 150V136" stroke-width="4"/><path class="mh" d="M960 150V129" stroke-width="2.6"/></g><path d="M944 200h8v12h-8zM968 200h8v12h-8zM944 232h8v12h-8zM968 232h8v12h-8z" fill="#ffcf7a"/></g>${row(350, 34, 122, 52, 128, "#0b0a16", .26, 3)}</svg></div>`;
    layer = mk("div", "nyfall", e); const svg = $("svg", e);
    e._roof = px => { const W = e.clientWidth, w = svg.clientWidth, h = svg.clientHeight, s = Math.max(w / 1920, h / 350), v = (px - (W - w) / 2 - (w - 1920 * s) / 2) / s, o = roofs.find(q => v >= q[0] && v < q[1]), y = Math.min(o ? o[2] : 338, v > 922 && v < 998 ? 100 : 400); return h - (350 - y) * s; };
    const clock = () => { const d = new Date(), m = d.getMinutes(); $(".mh", e).setAttribute("transform", `rotate(${m * 6} 960 150)`); $(".hh", e).setAttribute("transform", `rotate(${(d.getHours() % 12) * 30 + m / 2} 960 150)`); }; clock(); setInterval(clock, 15000); return e;
  };

  // the gold lights around the last box
  let ring = null;
  const all = () => { caps.forEach(drawCap); hang(); };
  const dress = () => {
    [$(".stats"), ...document.querySelectorAll(".card"), ...document.querySelectorAll(".discord"), $(".cta")].forEach((b, i) => b && cap(b, i + 3));
    const foot = $("footer"); town = city(); foot.before(town); if (over && fell) land(false);
    new IntersectionObserver(l => { seen = l[l.length - 1].isIntersecting; arrive(); }, { threshold: .55 }).observe(town);
    const wish = mk("div", "nywish"); wish.append("Happy New Year from Shutter & MonkeOnYT"); if (!still) { const more = mk("button", "nymore", wish); more.type = "button"; more.textContent = "Set off fireworks"; more.onclick = () => { sky.erupt(town); if (over) setTimeout(() => land(true), 400); }; } $(".wrap", foot).prepend(wish);
    all(); if (document.fonts) document.fonts.ready.then(all); let t = 0; addEventListener("resize", () => { clearTimeout(t); t = setTimeout(() => { all(); if (fell) land(false); }, 120); });
  };
  document.readyState === "loading" ? document.addEventListener("DOMContentLoaded", dress) : dress();
})();
