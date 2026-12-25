// Christmas 2026: the opening video that turns into the page, lights, snow, hats. Runs right after the top of the page is there.
(() => {
  const root = document.documentElement; if (!root.classList.contains("xmas")) return;
  const $ = (s, e = document) => e.querySelector(s), M = "media/xmas/", still = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const mk = (tag, cls, to) => { const e = document.createElement(tag); if (cls) e.className = cls; if (to) to.append(e); return e; };
  const img = (src, cls, to, alt = "") => { const e = mk("img", cls, to); e.src = M + src; e.alt = alt; e.decoding = "async"; return e; };
  const COL = ["#ff3c3c", "#5aeb50", "#ffc846", "#46aaff", "#ff5ac8"];
  const rnd = s => () => (s = (s * 16807) % 2147483647) / 2147483647;

  // ---- hats and title
  const hatted = el => { const w = mk("span", "xhatted"); el.replaceWith(w); w.append(el); img("hat-tilt.webp", "xhat", w); return w; };
  const logo = hatted($(".hero .logo")), small = hatted($(".brand img"));
  const h1 = $(".hero h1"); h1.classList.add("snowy"); h1.textContent = ""; const title = img("title.webp", "", h1, "QuestShade"); title.width = 1397; title.height = 348;

  // ---- the string of lights. The video has the same one in the same colours, so it can turn into this one.
  const VID = {
    wide: { W: 1920, H: 1080, icon: [829, 263, 263, 263], words: [["end-merry-wide", 84, 540, 1752, 337]], from: ["end-from-wide", 406, 828, 1113, 111], wire: [[-60, 70, 990, 34, 105, 14], [990, 34, 1990, 84, 112, 14]] },
    tall: { W: 1080, H: 1920, icon: [409, 532, 263, 262], words: [["end-merry-tall", 225, 809, 633, 301], ["end-christmas-tall", 38, 1004, 1004, 262]], from: ["end-from-tall", 67, 1271, 950, 95], wire: [[-50, 176, 560, 140, 92, 8], [560, 140, 1140, 190, 96, 8]] }
  };
  const string = mk("div"); string.id = "xlights"; string.setAttribute("aria-hidden", "true");
  string.innerHTML = '<svg><path/></svg>'; const wire = $("path", string); let bulbs = [], morph = 1, from = null, shape = "wide";
  const pick = () => innerHeight > innerWidth ? "tall" : "wide";
  const homeAt = u => { const n = Math.max(2, Math.min(7, Math.round(innerWidth / 230))), q = (u * n) % 1, x = -14 + u * (innerWidth + 28); return [x, 63 + (innerWidth < 640 ? 20 : 27) * 4 * q * (1 - q)]; };
  const vidAt = (u, b) => { const v = VID[shape], k = u * 2 >= 1 && u < 1 ? 1 : u >= 1 ? 1 : 0, w = v.wire[k], t = Math.min(1, u * 2 - k); return [b.x + b.s * (w[0] + (w[2] - w[0]) * t), b.y + b.s * (w[1] + (w[3] - w[1]) * t + w[4] * 4 * t * (1 - t))]; };
  const hang = () => {
    const N = bulbs.length, at = u => { const a = homeAt(u); if (!from) return a; const b = vidAt(u, from); return [b[0] + (a[0] - b[0]) * morph, b[1] + (a[1] - b[1]) * morph]; };
    let d = ""; const K = N * 5; for (let i = 0; i <= K; i++) { const p = at(i / K); d += (i ? "L" : "M") + p[0].toFixed(1) + " " + p[1].toFixed(1); } wire.setAttribute("d", d);
    const k = from ? 1 + (1.65 * from.s * 16.5 / bulbs[0].offsetWidth - 1) * (1 - morph) : 1;
    bulbs.forEach((b, i) => { const p = at(i / N); b.style.transform = `translate(${p[0].toFixed(1)}px,${(p[1] + 6 + (from ? (from.s * 12 - 6) * (1 - morph) : 0)).toFixed(1)}px) scale(${k.toFixed(3)})`; });
  };
  const bulb = (to, i) => { const b = mk("i", "xb" + (i % 2 ? " o" : ""), to); b.style.setProperty("--c", COL[i % 5]); return b; };
  const lights = () => { bulbs.forEach(b => b.remove()); bulbs = []; const n = VID[shape].wire[0][5] * 2; for (let i = 0; i < n; i++) bulbs.push(bulb(string, i)); hang(); };
  shape = pick(); document.body.append(string); lights();

  // ---- snow
  let snowOn = () => {};
  if (!still) {
    const c = mk("canvas"); c.id = "xsnow"; c.setAttribute("aria-hidden", "true"); document.body.append(c); const g = c.getContext("2d");
    const dot = mk("canvas"); dot.width = dot.height = 32; { const q = dot.getContext("2d"), r = q.createRadialGradient(16, 16, 0, 16, 16, 16); r.addColorStop(0, "#fff"); r.addColorStop(.45, "rgba(255,255,255,.95)"); r.addColorStop(1, "rgba(255,255,255,0)"); q.fillStyle = r; q.fillRect(0, 0, 32, 32); }
    let w = 0, h = 0, F = [], raf = 0, last = 0, sy = scrollY;
    const size = () => { const nw = innerWidth, nh = innerHeight; if (nw === w && Math.abs(nh - h) < 120) return; const d = Math.min(devicePixelRatio || 1, 1.5); w = nw; h = nh; c.width = w * d; c.height = h * d; g.setTransform(d, 0, 0, d, 0, 0);
      const n = Math.min(130, Math.round(w * h / 7500)), r = rnd(77); F = Array.from({ length: n }, () => { const z = r() ** 2.2; return { x: r() * w, y: r() * h, z, r: 1.3 + z * 3.6, v: 26 + z * 62, a: .45 + .5 * r(), p: r() * 6.3 }; }); };
    const step = t => {
      raf = 0; const dt = Math.min(.05, (t - last) / 1000 || 0); last = t; const ds = scrollY - sy; sy = scrollY; g.clearRect(0, 0, w, h);
      for (const f of F) { f.y += f.v * dt - ds * (.12 + .5 * f.z); f.x += (Math.sin(t / 1400 + f.p) * 9 - 7) * dt * (1 + f.z); const H = h + 20; f.y = ((f.y + 10) % H + H) % H - 10; f.x = ((f.x + 10) % (w + 20) + w + 20) % (w + 20) - 10; g.globalAlpha = f.a; g.drawImage(dot, f.x - f.r, f.y - f.r, f.r * 2, f.r * 2); }
      if (!document.hidden) raf = requestAnimationFrame(step);
    };
    snowOn = () => { size(); if (!raf && !document.hidden) { last = performance.now(); sy = scrollY; raf = requestAnimationFrame(step); } };
    document.addEventListener("visibilitychange", snowOn); addEventListener("resize", size);
    const calm = () => c.classList.toggle("calm", scrollY > innerHeight * .7); addEventListener("scroll", calm, { passive: true }); calm(); snowOn();
  }

  // ---- snow lying on boxes: drawn for each box's real width, following its round corners
  const NS = "http://www.w3.org/2000/svg"; let caps = [], gid = 0;
  const cap = (box, seed, thick = 1) => { const s = document.createElementNS(NS, "svg"); s.setAttribute("class", "xcap"); s.setAttribute("aria-hidden", "true"); box.append(s); caps.push([box, s, seed, thick, 0]); };
  const drawCap = q => {
    const [box, s, seed, k] = q, w = box.clientWidth + 2; if (!w || w === q[4]) return; q[4] = w;
    const r = Math.min(26, parseFloat(getComputedStyle(box).borderTopLeftRadius) || 0), R = rnd(seed * 7919 + 13), x0 = r * .16, x1 = w - r * .16, f = n => n.toFixed(1);
    const edge = x => { const d = x < r ? r - x : x > w - r ? x - (w - r) : 0; return r - Math.sqrt(Math.max(0, r * r - d * d)); }, end = x => Math.min(1, Math.min(x - x0, x1 - x) / (30 * k));
    // the top: soft mounds
    const top = [[x0, edge(x0) + 1]]; for (let x = x0 + 9 * k; x < x1 - 9 * k; x += (15 + 26 * R()) * k) top.push([x, edge(x) - (4 + 8.5 * R()) * k * (.35 + .65 * end(x))]); top.push([x1, edge(x1) + 1]);
    let d = `M${f(top[0][0])} ${f(top[0][1])}`; for (let i = 0; i < top.length - 1; i++) { const A = top[Math.max(0, i - 1)], B = top[i], C = top[i + 1], D = top[Math.min(top.length - 1, i + 2)]; d += `C${f(B[0] + (C[0] - A[0]) / 6)} ${f(B[1] + (C[1] - A[1]) / 6)} ${f(C[0] - (D[0] - B[0]) / 6)} ${f(C[1] - (D[1] - B[1]) / 6)} ${f(C[0])} ${f(C[1])}`; }
    // the bottom: round lobes that hang over the edge, some longer
    for (let x = x1, y = edge(x1) + 1; x > x0 + 1;) { let n = Math.max(x0, x - (11 + 20 * R()) * k); if (n - x0 < 9 * k) n = x0; const m = (x + n) / 2, h = (4 + (R() < .28 ? 13 : 5) * R()) * k * Math.max(.3, end(m)), Y = n === x0 ? edge(x0) + 1 : edge(n) + (1.5 + 2 * R()) * k, L = edge(m) + h, e = (x - n) * .5; d += `C${f(x - e * .06)} ${f(y + (L - y) * .75)} ${f(m + e * .5)} ${f(L)} ${f(m)} ${f(L)}S${f(n + e * .06)} ${f(Y + (L - Y) * .75)} ${f(n)} ${f(Y)}`; x = n; y = Y; }
    const id = "xg" + (++gid);
    s.innerHTML = `<defs><linearGradient id="${id}" gradientUnits="userSpaceOnUse" x1="0" y1="${-10 * k}" x2="0" y2="${13 * k}"><stop offset="0" stop-color="#fff"/><stop offset=".5" stop-color="#f3f7fd"/><stop offset=".78" stop-color="#cddaee"/><stop offset="1" stop-color="#a9bcd9"/></linearGradient><clipPath id="${id}c"><path d="${d}Z"/></clipPath></defs><path d="${d}Z" fill="url(#${id})"/><g clip-path="url(#${id}c)"><path d="${d}Z" fill="none" stroke="#8fa6c9" stroke-opacity=".55" stroke-width="${3 * k}" transform="translate(0,${1.2 * k})"/><path d="${d}Z" fill="#fff" transform="translate(0,${-3.2 * k})"/></g>`;
  };
  // ---- lights around the last box
  let ring = null;
  const drawRing = () => {
    if (!ring) return; const w = ring.clientWidth, h = ring.clientHeight, r = 26, a = w - 2 * r, b = h - 2 * r, q = Math.PI * r / 2, L = 2 * (a + b) + 4 * q, n = Math.round(L / 44 / 10) * 10; ring.textContent = "";
    for (let i = 0; i < n; i++) {
      let d = i / n * L, x, y; const arc = (cx, cy, s) => { const t = s + d / r; x = cx + r * Math.cos(t); y = cy + r * Math.sin(t); };
      if (d < a) { x = r + d; y = 0; } else if ((d -= a) < q) arc(w - r, r, -Math.PI / 2); else if ((d -= q) < b) { x = w; y = r + d; } else if ((d -= b) < q) arc(w - r, h - r, 0); else if ((d -= q) < a) { x = w - r - d; y = h; } else if ((d -= a) < q) arc(r, h - r, Math.PI / 2); else if ((d -= q) < b) { x = 0; y = h - r - d; } else { d -= b; arc(r, r, Math.PI); }
      bulb(ring, i).style.transform = `translate(${x.toFixed(1)}px,${y.toFixed(1)}px)`;
    }
  };
  // ---- the ground with trees, at the very end of the page
  const ground = () => {
    const R = rnd(4242), tree = (x, y, h, c, lit) => {
      let o = `<rect x="${x - h * .035}" y="${y - h * .1}" width="${h * .07}" height="${h * .13}" fill="#2a1d1a"/>`, s = "", l = "";
      for (let k = 0; k < 4; k++) { const t = y - h * .08 - h * .215 * k, w = h * (.30 - .062 * k), H = h * .335, j = w * .14; o += `<path d="M${x} ${t - H}C${x + w * .22} ${t - H * .55} ${x + w * .62} ${t - H * .2} ${x + w} ${t}Q${x + w * .72} ${t + j} ${x + w * .5} ${t - j * .1}Q${x + w * .25} ${t + j * 1.2} ${x} ${t + j * .2}Q${x - w * .25} ${t + j * 1.2} ${x - w * .5} ${t - j * .1}Q${x - w * .72} ${t + j} ${x - w} ${t}C${x - w * .62} ${t - H * .2} ${x - w * .22} ${t - H * .55} ${x} ${t - H}Z" fill="${c[k % 2]}"/>`;
        s += `<path d="M${x - w * .98} ${t}C${x - w * .62} ${t - H * .2} ${x - w * .22} ${t - H * .55} ${x} ${t - H}C${x + w * .06} ${t - H * .8} ${x + w * .1} ${t - H * .7} ${x + w * .16} ${t - H * .62}Q${x - w * .02} ${t - H * .6} ${x - w * .1} ${t - H * .44}Q${x - w * .3} ${t - H * .42} ${x - w * .42} ${t - H * .22}Q${x - w * .66} ${t - H * .2} ${x - w * .98} ${t}Z" fill="#eef4fc" opacity=".92"/>`;
        if (lit) for (let m = 0; m < 4 - (k > 1); m++) { const u = (m + .5) / (4 - (k > 1)), px = x + w * (u * 1.5 - .75), py = t - H * .1 - H * .26 * (1 - Math.abs(u * 2 - 1)) + 3, C = COL[(m + k * 2) % 5]; l += `<g class="tl${(m + k) % 2 ? " o" : ""}"><circle cx="${px}" cy="${py}" r="${h * .035}" fill="${C}" opacity=".28"/><circle cx="${px}" cy="${py}" r="${h * .0135}" fill="${C}"/><circle cx="${px}" cy="${py}" r="${h * .006}" fill="#fff"/></g>`; } }
      if (lit) { let p = ""; for (let i = 0; i < 10; i++) { const a = -Math.PI / 2 + i * Math.PI / 5, q = h * (i % 2 ? .02 : .05); p += (i ? "L" : "M") + (x + q * Math.cos(a)).toFixed(1) + " " + (y - h * 1.075 + q * Math.sin(a)).toFixed(1); } l += `<circle cx="${x}" cy="${y - h * 1.075}" r="${h * .13}" fill="url(#xstar)"/><path d="${p}Z" fill="#ffd76a"/>`; }
      return o + s + l;
    };
    const far = [], near = []; for (let i = 0; i < 26; i++) far.push(tree(R() * 1920, 232 - 16 * Math.sin(i * 1.1) + R() * 8, 70 + R() * 50, ["#1d3247", "#22394f"], false));
    [[150, 268, 176], [262, 280, 128], [470, 262, 118], [1500, 268, 134], [1652, 276, 196], [1790, 270, 140]].forEach(([x, y, h], i) => near.push(tree(x, y, h, ["#143d2c", "#1a4a35"], i === 0 || i === 4)));
    near.push(`<g class="xp">${tree(1196, 296, 186, ["#143d2c", "#1a4a35"], true)}</g>`); // phones only see the middle
    const e = mk("div", "xground"); e.setAttribute("aria-hidden", "true");
    e.innerHTML = `<svg viewBox="0 0 1920 320" preserveAspectRatio="xMidYMax slice"><defs><linearGradient id="xs1" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8fa6c6"/><stop offset="1" stop-color="#5f7698"/></linearGradient><linearGradient id="xs2" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fbfdff"/><stop offset="1" stop-color="#e9f0fa"/></linearGradient><radialGradient id="xstar"><stop offset="0" stop-color="#ffd76a" stop-opacity=".75"/><stop offset="1" stop-color="#ffd76a" stop-opacity="0"/></radialGradient></defs><g opacity=".8">${far.join("")}</g><path d="M0 236C200 196 420 214 640 232S1080 246 1290 220S1720 196 1920 230V320H0Z" fill="url(#xs1)"/>${near.join("")}<path d="M0 262C170 236 330 250 520 274S900 300 1130 282S1560 240 1740 252S1880 268 1920 262V321H0Z" fill="url(#xs2)"/></svg>`;
    return e;
  };

  const all = () => { caps.forEach(drawCap); drawRing(); hang(); };
  const dress = () => {
    const boxes = [[$(".hero .btn.primary"), .8], [$(".stats"), 1.25], ...[...document.querySelectorAll(".card")].map(c => [c, 1]), ...[...document.querySelectorAll(".discord")].map(c => [c, 1.25])];
    boxes.forEach(([b, k], i) => b && cap(b, i + 3, k));
    const cta = $(".cta"); if (cta) { ring = mk("div", "xring", cta); ring.setAttribute("aria-hidden", "true"); }
    const foot = $("footer"); foot.before(ground());
    const wish = mk("div", "xwish"); wish.append("Merry Christmas from Shutter & MonkeOnYT"); const again = mk("button", "xagain", wish); again.type = "button"; again.textContent = "Watch the Christmas video"; again.onclick = () => open(true); $(".wrap", foot).prepend(wish);
    all(); if (document.fonts) document.fonts.ready.then(all);
    let t = 0; addEventListener("resize", () => { clearTimeout(t); t = setTimeout(() => { if (!xo && pick() !== shape) { shape = pick(); lights(); } all(); }, 120); });
  };
  document.readyState === "loading" ? document.addEventListener("DOMContentLoaded", dress) : dress();

  // ---- the opening
  let xo = null;
  const CHANGE = 16;                                    // the last bell: from here on the pieces of the video are the page's own
  const hero = $(".hero video");
  const note = () => { try { localStorage.setItem("qs-xmas", new Date().toDateString()); } catch {} };
  function open(byHand) {
    if (xo) return; shape = pick(); const V = VID[shape]; scrollTo({ top: 0, behavior: "instant" }); root.classList.add("opening");
    const o = xo = mk("div"); o.id = "xo"; o.setAttribute("role", "dialog"); o.setAttribute("aria-modal", "true"); o.setAttribute("aria-label", "Christmas video");
    mk("div", "xbg", o); const v = mk("video", "", o); v.playsInline = true; v.setAttribute("playsinline", ""); v.muted = !byHand; v.preload = "auto"; v.disablePictureInPicture = true; v.src = M + "open-" + shape + ".mp4";
    const word = q => { const e = mk("div", "xl", o); img(q[0] + ".webp", "", e); return e; };
    const words = V.words.map(word), fromEl = word(V.from), fly = mk("div", "xl xfly", o); img("icon.webp", "i", fly); img("hat-tilt.webp", "h", fly);
    const top = mk("div", "xtop", o); top.innerHTML = '<button class="xbt" type="button"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M11 5 6 9H3v6h3l5 4z"/><path class="on" d="M15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9 9 0 0 1 0 13"/><path class="off" d="m16 9.5 5 5m0-5-5 5"/></svg><span></span></button><button class="xbt" type="button">Skip</button>';
    const [sound, skip] = top.children, play = mk("button", "xbt xplay", o); play.type = "button"; play.hidden = true; play.innerHTML = '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M7 4.5v15l13-7.5z"/></svg>Play';
    document.body.append(o); root.classList.add("xready"); if (hero) hero.pause();
    const others = [...document.body.children].filter(e => e !== o && e.tagName !== "SCRIPT" && !e.inert); others.forEach(e => e.inert = true);
    string.style.visibility = "hidden";

    let box = null, done = false, began = false, warmed = false, raf = 0, slow = 0;
    const put = (e, r) => { e.style.width = r[2] * box.s + "px"; e.style.height = r[3] * box.s + "px"; e.style.transform = `translate(${box.x + r[0] * box.s}px,${box.y + r[1] * box.s}px)`; };
    const fit = () => {                                 // fills the screen as long as no letters get cut off
      const w = o.clientWidth, h = o.clientHeight, s = Math.min(Math.max(w / V.W, h / V.H), w / (.9 * V.W), h / (.88 * V.H)); box = { s, x: (w - s * V.W) / 2, y: (h - s * V.H) / 2 };
      Object.assign(v.style, { left: box.x + "px", top: box.y + "px", width: s * V.W + "px", height: s * V.H + "px" }); V.words.forEach((q, i) => put(words[i], q.slice(1))); put(fromEl, V.from.slice(1)); put(fly, V.icon);
    };
    const label = () => { sound.lastElementChild.textContent = v.muted ? "Tap for sound" : "Sound on"; $(".on", sound).style.display = v.muted ? "none" : ""; $(".off", sound).style.display = v.muted ? "" : "none"; };
    // everything heavy happens 1.5 s before the change, behind the video, so the change itself never stutters
    const warm = () => {
      if (warmed) return; warmed = true; others.forEach(e => e.inert = false); o.classList.add("warm"); root.classList.add("xhold", "xland"); root.classList.remove("opening", "xready");
      if (hero) hero.play().catch(() => {}); if (bulbs.length !== V.wire[0][5] * 2) lights(); string.style.visibility = ""; [...words, fromEl, fly].forEach(e => { e.style.opacity = .01; e.style.visibility = "visible"; });
    };
    o.addEventListener("wheel", e => e.preventDefault(), { passive: false }); o.addEventListener("touchmove", e => e.preventDefault(), { passive: false });
    const finish = quick => {
      if (done) return; warm(); done = true; cancelAnimationFrame(raf); clearTimeout(slow); note(); removeEventListener("resize", fit); removeEventListener("keydown", esc); if (scrollY) scrollTo({ top: 0, behavior: "instant" });
      if (/^#christmas$/i.test(location.hash)) history.replaceState(null, "", location.pathname);
      o.classList.add("go"); if (quick) o.classList.add("quick");
      const landed = () => root.classList.remove("xhold");
      if (quick) { [...words, fromEl, fly].forEach(e => e.remove()); root.classList.remove("xland"); from = null; hang(); landed(); const v0 = v.volume, t0 = performance.now(); const off = setInterval(() => { const k = 1 - (performance.now() - t0) / 450; if (k <= 0) { clearInterval(off); v.pause(); } else v.volume = v0 * k; }, 40); setTimeout(() => { o.remove(); xo = null; }, 650); return; }
      // lights: from where the video has them to under the menu bar
      from = { ...box }; morph = 0; string.style.zIndex = 201; hang(); const t0 = performance.now(), ease = t => t < .5 ? 4 * t * t * t : 1 - (-2 * t + 2) ** 3 / 2;
      const run = t => { const k = Math.min(1, Math.max(0, (t - t0) / 1150)); morph = ease(k); hang(); if (k < 1) requestAnimationFrame(run); else { from = null; morph = 1; string.style.zIndex = ""; hang(); } }; requestAnimationFrame(run);
      // icon and hat fly onto the logo, the letters turn over into the title
      [...words, fromEl, fly].forEach(e => e.style.opacity = "");
      const goal = logo.getBoundingClientRect().width ? logo : small, at = (e, r) => { const a = e.getBoundingClientRect(); return { x: r.left, y: r.top, k: r.width / (parseFloat(e.style.width) || a.width) }; }, T = r => `translate(${r.x}px,${r.y}px) scale(${r.k ?? 1})`, now = e => e.style.transform + " scale(1)";
      const g = at(fly, goal.getBoundingClientRect()), a = fly.getBoundingClientRect(), mid = { x: (a.left * .45 + g.x * .55) + (goal === small ? 26 : 0), y: Math.min(a.top, g.y) * .9 + Math.max(a.top, g.y) * .1 - 26, k: 1 + (g.k - 1) * .5 };
      fly.animate([{ transform: now(fly), easing: "cubic-bezier(.5,0,.7,.6)" }, { transform: T(mid), offset: .55, easing: "cubic-bezier(.3,.4,.3,1)" }, { transform: T(g) }], { duration: 1150, fill: "forwards" }).finished.then(() => {
        landed(); const hat = $(".xhat", goal); hat.animate([{ transform: "translateY(0) rotate(0)" }, { transform: "translateY(9%) rotate(5deg) scaleY(.84)", offset: .25 }, { transform: "translateY(-5%) rotate(-3deg) scaleY(1.06)", offset: .55 }, { transform: "none" }], { duration: 520, easing: "ease-out" }); fly.remove();
      });
      const tr = title.getBoundingClientRect();
      words.forEach((e, i) => { const r = V.words[i], k = Math.min(1, tr.width * .94 / (r[3] * box.s)) * (words.length > 1 ? .8 : 1), w = r[3] * box.s * k, h = r[4] * box.s * k;
        e.animate([{ transform: now(e) }, { transform: `translate(${innerWidth / 2 - w / 2}px,${tr.top + tr.height / 2 - h / 2}px) scale(${k})` }], { duration: 620, easing: "cubic-bezier(.55,0,.85,.7)", fill: "forwards" });
        e.firstChild.animate([{ transform: "perspective(900px) rotateX(0deg)" }, { transform: "perspective(900px) rotateX(90deg)" }], { duration: 620, easing: "cubic-bezier(.6,0,.9,.75)", fill: "forwards" }).finished.then(() => e.remove()); });
      const ghost = mk("div", "xl", o), face = title.cloneNode(); ghost.append(face); Object.assign(ghost.style, { width: tr.width + "px", height: tr.height + "px", visibility: "visible", transform: `translate(${tr.left}px,${tr.top}px)` });
      face.animate([-90, 16, -6, 0].map((q, i) => ({ transform: `perspective(900px) rotateX(${q}deg)`, offset: [0, .55, .8, 1][i] })), { duration: 620, delay: 600, easing: "ease-out", fill: "both" });
      fromEl.animate([{ opacity: 1, transform: now(fromEl) }, { opacity: 0, transform: fromEl.style.transform + " translateY(30px) scale(1)" }], { duration: 420, easing: "ease-in", fill: "forwards" });
      setTimeout(() => ghost.remove(), 1260); setTimeout(() => { v.pause(); o.remove(); xo = null; landed(); }, 1950);
    };
    const esc = e => { if (e.key === "Escape") finish(true); };
    const watch = () => { if (done) return; if (v.currentTime >= CHANGE - 1.5) warm(); if (v.currentTime >= CHANGE) return finish(false); raf = requestAnimationFrame(watch); };
    const patience = ms => { clearTimeout(slow); slow = setTimeout(() => { if (!done && play.hidden) finish(true); }, ms); };   // a slow connection never keeps anyone from the page
    const start = () => { const p = v.play(); if (p) p.catch(e => { if (done) return; if (e.name === "NotAllowedError") { if (!v.muted) { v.muted = true; label(); return start(); } clearTimeout(slow); sound.hidden = true; v.poster = M + "open-" + shape + ".jpg"; play.hidden = false; } }); };
    const loud = () => { if (v.muted) { v.muted = false; if (v.currentTime < 4) v.currentTime = 0; } else v.muted = true; label(); if (v.paused) start(); };
    fit(); label(); addEventListener("resize", fit); addEventListener("keydown", esc); patience(byHand ? 15000 : 7000);
    v.addEventListener("playing", () => { clearTimeout(slow); if (!began) { began = true; raf = requestAnimationFrame(watch); } }); v.addEventListener("waiting", () => patience(6000)); v.addEventListener("error", () => finish(true)); v.addEventListener("ended", () => finish(true));
    sound.onclick = loud; v.onclick = () => { if (v.muted && play.hidden) loud(); }; skip.onclick = () => finish(true);
    play.onclick = () => { play.hidden = true; sound.hidden = false; v.muted = false; label(); patience(15000); start(); };
    const seen = () => { if (done) return document.removeEventListener("visibilitychange", seen); if (play.hidden) document.hidden ? v.pause() : start(); }; document.addEventListener("visibilitychange", seen);
    skip.focus({ preventScroll: true }); start();
  }
  addEventListener("hashchange", () => { if (/^#christmas$/i.test(location.hash)) open(true); });
  if (root.classList.contains("opening")) open(false);
})();
